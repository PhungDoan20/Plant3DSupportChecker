using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Plant3DSupportChecker.Core;
using Plant3DSupportChecker.Models;

namespace Plant3DSupportChecker.Services;

/// <summary>
/// Orchestrates broad-phase (SpatialGrid2D + Z-window) and narrow-phase (-Z Solid3d interference)
/// validation for all supports or selected supports, with per-run cached structure geometry and
/// guaranteed deterministic disposal of all transient solids.
/// </summary>
public sealed class SupportCheckEngine
{
    public ScanSummary RunFullCheck(Database db, CheckOptions options, IProgress<ScanProgress>? progress = null)
    {
        var sw = Stopwatch.StartNew();
        var summary = new ScanSummary();
        DrawingLengthUnit unit = UnitConversionService.DetectDrawingUnit(db);
        summary.DetectedUnit = unit;

        using Transaction tr = db.TransactionManager.StartTransaction();
        progress?.Report(new ScanProgress { Current = 0, Total = 1, Message = "Đang thu thập Support và Structure (gồm XREF)..." });

        var collector = new DrawingCollector();
        CollectionResult collected = collector.Collect(db, tr, options);
        summary.Warnings.AddRange(collected.Warnings);
        summary.TotalStructuresScanned = collected.Structures.Count;
        summary.XrefCountScanned = collected.XrefCount;

        if (collected.Structures.Count == 0)
        {
            summary.Warnings.Add("Không tìm thấy thanh Structure nào (kiểm tra lại bộ lọc Layer/Loại đối tượng hoặc XREF).");
        }

        double cellSizeDu = UnitConversionService.MmToDu(2000.0, unit);
        var grid = new SpatialGrid2D<StructureCandidate>(Math.Max(cellSizeDu, 1.0));
        for (int i = 0; i < collected.Structures.Count; i++)
        {
            grid.Add(collected.Structures[i], collected.Structures[i].WorldExtents);
        }

        var structureCache = new Dictionary<string, ExtractedStructureGeometry>();
        int lineModeCount = 0;

        try
        {
            int total = collected.Supports.Count;
            for (int i = 0; i < total; i++)
            {
                SupportCandidate sup = collected.Supports[i];
                if (i % 10 == 0 || i == total - 1)
                {
                    progress?.Report(new ScanProgress
                    {
                        Current = i + 1,
                        Total = Math.Max(total, 1),
                        Message = $"Đang kiểm tra support {i + 1}/{total}..."
                    });
                }

                SupportCheckResult res = EvaluateSingleSupport(
                    sup, tr, grid, structureCache, options, unit, ref lineModeCount);
                summary.Results.Add(res);

                switch (res.Status)
                {
                    case SupportCheckStatus.Ok: summary.OkCount++; break;
                    case SupportCheckStatus.MissingStructure: summary.MissingCount++; break;
                    case SupportCheckStatus.WarningFallback: summary.WarningCount++; break;
                }
            }
        }
        finally
        {
            DisposeCache(structureCache);
        }

        summary.LineModeStructureCount = lineModeCount;
        if (lineModeCount > 0)
        {
            summary.Warnings.Add(
                $"Phát hiện {lineModeCount} thanh kết cấu đang ở chế độ hiển thị Line/Symbol (không có khối Solid3d) — nên chuyển Structure sang chế độ Shape để kiểm tra chính xác tuyệt đối.");
        }

        tr.Commit();
        sw.Stop();
        summary.Elapsed = sw.Elapsed;
        return summary;
    }

    public List<SupportCheckResult> RecheckSupports(
        Database db,
        IReadOnlyList<ObjectId> supportIds,
        CheckOptions options,
        out List<string> warnings)
    {
        warnings = new List<string>();
        var results = new List<SupportCheckResult>();
        if (supportIds.Count == 0)
            return results;

        DrawingLengthUnit unit = UnitConversionService.DetectDrawingUnit(db);
        using Transaction tr = db.TransactionManager.StartTransaction();

        var collector = new DrawingCollector();
        CollectionResult collected = collector.Collect(db, tr, options);
        warnings.AddRange(collected.Warnings);

        double cellSizeDu = UnitConversionService.MmToDu(2000.0, unit);
        var grid = new SpatialGrid2D<StructureCandidate>(Math.Max(cellSizeDu, 1.0));
        for (int i = 0; i < collected.Structures.Count; i++)
        {
            grid.Add(collected.Structures[i], collected.Structures[i].WorldExtents);
        }

        var structureCache = new Dictionary<string, ExtractedStructureGeometry>();
        int lineModeCount = 0;

        try
        {
            for (int i = 0; i < supportIds.Count; i++)
            {
                SupportCandidate? sup = collector.TryCollectSingleSupport(tr, supportIds[i]);
                if (sup == null) continue;

                SupportCheckResult res = EvaluateSingleSupport(
                    sup, tr, grid, structureCache, options, unit, ref lineModeCount);
                results.Add(res);
            }
        }
        finally
        {
            DisposeCache(structureCache);
        }

        tr.Commit();
        return results;
    }

    private static SupportCheckResult EvaluateSingleSupport(
        SupportCandidate sup,
        Transaction tr,
        SpatialGrid2D<StructureCandidate> grid,
        Dictionary<string, ExtractedStructureGeometry> structureCache,
        CheckOptions options,
        DrawingLengthUnit unit,
        ref int lineModeCount)
    {
        double gapTolDu = UnitConversionService.MmToDu(options.GapToleranceMm, unit);
        double embedTolDu = UnitConversionService.MmToDu(options.EmbedToleranceMm, unit);
        double xyTolDu = UnitConversionService.MmToDu(options.HorizontalToleranceMm, unit);
        double bottomBandDu = UnitConversionService.MmToDu(options.BottomBandHeightMm, unit);
        double searchDepthDu = UnitConversionService.MmToDu(options.NearestSearchRangeMm, unit);
        double minDimDu = UnitConversionService.MmToDu(1.0, unit);
        double lineModeRadiusDu = UnitConversionService.MmToDu(150.0, unit);

        var entity = tr.GetObject(sup.ObjectId, OpenMode.ForRead, false) as Entity;
        SupportBottomFootprint footprint = entity != null
            ? SolidGeometryHelper.ExtractSupportBottomFootprint(entity, sup.WorldExtents, bottomBandDu)
            : new SupportBottomFootprint
            {
                MinZ = sup.WorldExtents.Min.Z,
                BottomCenterWcs = new Vec3(sup.WorldExtents.Center.X, sup.WorldExtents.Center.Y, sup.WorldExtents.Min.Z),
                CombinedBottomAabb = sup.WorldExtents,
                UsedFallbackExtents = true
            };

        if (footprint.BottomBoxes.Count == 0)
            footprint.BottomBoxes.Add(footprint.CombinedBottomAabb);

        double bottomZMm = UnitConversionService.DuToMm(footprint.MinZ, unit);
        List<StructureCandidate> xyCandidates = grid.QueryXY(footprint.CombinedBottomAabb, xyTolDu);

        // 1. Build downward -Z contact probes for [supMinZ - gapTol, supMinZ + embedTol]
        (double probeMinZ, double probeMaxZ) = CheckPolicy.BuildDownwardProbeZBand(
            footprint.MinZ, gapTolDu, embedTolDu, minDimDu);

        var probes = new List<Solid3d>(footprint.BottomBoxes.Count);
        try
        {
            for (int b = 0; b < footprint.BottomBoxes.Count; b++)
            {
                Solid3d? probe = SolidGeometryHelper.CreateProbeBox(
                    footprint.BottomBoxes[b], probeMinZ, probeMaxZ, xyTolDu, minDimDu);
                if (probe != null)
                    probes.Add(probe);
            }

            // 2. Test candidates whose Z-range intersects the downward support window
            StructureCandidate? fallbackMatchedCandidate = null;
            string? fallbackNote = null;

            for (int c = 0; c < xyCandidates.Count; c++)
            {
                StructureCandidate sc = xyCandidates[c];
                if (!CheckPolicy.IsWithinDownwardZWindow(
                        footprint.MinZ, sc.WorldExtents.Min.Z, sc.WorldExtents.Max.Z, gapTolDu, embedTolDu))
                {
                    continue;
                }

                ExtractedStructureGeometry geo = GetOrExtractStructureGeometry(sc, tr, structureCache, ref lineModeCount);

                if (geo.Solids.Count > 0 && probes.Count > 0)
                {
                    bool anyModelingError = false;
                    for (int p = 0; p < probes.Count; p++)
                    {
                        if (SolidGeometryHelper.IntersectsAnySolid(probes[p], geo.Solids, out bool err))
                        {
                            double approxGapMm = UnitConversionService.DuToMm(
                                Math.Max(0.0, footprint.MinZ - sc.WorldExtents.Max.Z), unit);

                            return new SupportCheckResult
                            {
                                SupportObjectId = sup.ObjectId,
                                Handle = sup.Handle,
                                TagOrName = sup.TagOrName,
                                Layer = sup.Layer,
                                BottomCenterWcs = footprint.BottomCenterWcs,
                                BottomZMm = bottomZMm,
                                Status = SupportCheckStatus.Ok,
                                VerticalGapMm = approxGapMm,
                                SupportingStructure = sc.DisplayName,
                                SourceDrawing = sc.SourceName,
                                Note = footprint.UsedFallbackExtents
                                    ? "Tiếp xúc Solid3d (dùng BBox đáy support)"
                                    : "Tiếp xúc Solid3d hướng -Z"
                            };
                        }
                        if (err) anyModelingError = true;
                    }

                    if (anyModelingError && fallbackMatchedCandidate == null)
                    {
                        fallbackMatchedCandidate = sc;
                        fallbackNote = "CheckInterference lỗi hình học — trùng vùng AABB (cần kiểm tra trực quan)";
                    }
                }
                else if (geo.IsLineModeOnly)
                {
                    if (SolidGeometryHelper.MatchesLineModeCurveBelow(
                            footprint, geo.Curves, gapTolDu, embedTolDu, lineModeRadiusDu, out double lineGapDu))
                    {
                        fallbackMatchedCandidate = sc;
                        fallbackNote = $"Thép ở chế độ Line/Symbol (khoảng cách tâm {UnitConversionService.DuToMm(lineGapDu, unit):F1} mm)";
                    }
                }
                else if (geo.ExtractionFailed && fallbackMatchedCandidate == null)
                {
                    fallbackMatchedCandidate = sc;
                    fallbackNote = "Không Explode được Solid3d — chỉ khớp vùng AABB (kiểm tra thủ công)";
                }
            }

            if (fallbackMatchedCandidate != null)
            {
                return new SupportCheckResult
                {
                    SupportObjectId = sup.ObjectId,
                    Handle = sup.Handle,
                    TagOrName = sup.TagOrName,
                    Layer = sup.Layer,
                    BottomCenterWcs = footprint.BottomCenterWcs,
                    BottomZMm = bottomZMm,
                    Status = SupportCheckStatus.WarningFallback,
                    VerticalGapMm = UnitConversionService.DuToMm(
                        footprint.MinZ - fallbackMatchedCandidate.WorldExtents.Max.Z, unit),
                    SupportingStructure = fallbackMatchedCandidate.DisplayName,
                    SourceDrawing = fallbackMatchedCandidate.SourceName,
                    Note = fallbackNote ?? "Cần kiểm tra thủ công"
                };
            }
        }
        finally
        {
            for (int p = 0; p < probes.Count; p++)
            {
                try { probes[p].Dispose(); } catch { }
            }
        }

        // 3. No structure found within tolerance -> measure nearest steel directly below (within NearestSearchRangeMm)
        double? bestGapDu = null;
        StructureCandidate? nearestBelow = null;

        if (searchDepthDu > gapTolDu)
        {
            for (int c = 0; c < xyCandidates.Count; c++)
            {
                StructureCandidate sc = xyCandidates[c];
                // Must have at least part of the member below support MinZ and within searchDepthDu
                if (sc.WorldExtents.Max.Z < footprint.MinZ - searchDepthDu || sc.WorldExtents.Min.Z > footprint.MinZ)
                    continue;

                ExtractedStructureGeometry geo = GetOrExtractStructureGeometry(sc, tr, structureCache, ref lineModeCount);
                if (geo.Solids.Count == 0) continue;

                double? measuredDu = SolidGeometryHelper.MeasureDownwardGapToSolid(
                    footprint.BottomBoxes,
                    footprint.MinZ,
                    xyTolDu,
                    minDimDu,
                    bestGapDu ?? searchDepthDu,
                    geo.Solids);

                if (measuredDu.HasValue && (!bestGapDu.HasValue || measuredDu.Value < bestGapDu.Value))
                {
                    bestGapDu = measuredDu.Value;
                    nearestBelow = sc;
                }
            }
        }

        double? gapMm = bestGapDu.HasValue ? UnitConversionService.DuToMm(bestGapDu.Value, unit) : null;
        string note = nearestBelow != null && gapMm.HasValue
            ? $"Hở {gapMm.Value:F1} mm so với {nearestBelow.DisplayName} bên dưới (vượt dung sai {options.GapToleranceMm:F0} mm)"
            : $"Không có thanh Structure nào trong {options.NearestSearchRangeMm:F0} mm bên dưới";

        return new SupportCheckResult
        {
            SupportObjectId = sup.ObjectId,
            Handle = sup.Handle,
            TagOrName = sup.TagOrName,
            Layer = sup.Layer,
            BottomCenterWcs = footprint.BottomCenterWcs,
            BottomZMm = bottomZMm,
            Status = SupportCheckStatus.MissingStructure,
            VerticalGapMm = gapMm,
            SupportingStructure = nearestBelow?.DisplayName ?? "(Không có)",
            SourceDrawing = nearestBelow?.SourceName ?? "-",
            Note = note
        };
    }

    private static ExtractedStructureGeometry GetOrExtractStructureGeometry(
        StructureCandidate sc,
        Transaction tr,
        Dictionary<string, ExtractedStructureGeometry> cache,
        ref int lineModeCount)
    {
        string key = BuildCacheKey(sc.ObjectId, sc.AccumulatedTransform);
        if (cache.TryGetValue(key, out ExtractedStructureGeometry? existing))
            return existing;

        ExtractedStructureGeometry geo;
        if (tr.GetObject(sc.ObjectId, OpenMode.ForRead, false) is Entity ent && !ent.IsErased)
        {
            geo = SolidGeometryHelper.ExtractGeometry(ent, sc.AccumulatedTransform);
            if (geo.IsLineModeOnly)
                lineModeCount++;
        }
        else
        {
            geo = new ExtractedStructureGeometry();
        }

        cache[key] = geo;
        return geo;
    }

    private static string BuildCacheKey(ObjectId id, Matrix3d transform)
    {
        if (transform.IsEqualTo(Matrix3d.Identity))
            return id.Handle.ToString();

        double[] m = transform.ToArray();
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0}|{1:F2},{2:F2},{3:F2},{4:F3},{5:F3}",
            id.Handle, m[3], m[7], m[11], m[0], m[5]);
    }

    private static void DisposeCache(Dictionary<string, ExtractedStructureGeometry> cache)
    {
        foreach (ExtractedStructureGeometry geo in cache.Values)
        {
            try { geo.Dispose(); } catch { }
        }
        cache.Clear();
    }
}
