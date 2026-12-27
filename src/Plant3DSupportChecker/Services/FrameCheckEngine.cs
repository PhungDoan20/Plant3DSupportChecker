using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Plant3DSupportChecker.Core;
using Plant3DSupportChecker.Models;

namespace Plant3DSupportChecker.Services;

/// <summary>
/// Orchestrates unified Structure-to-Frame Connectivity (direct + multi-hop BFS chain)
/// and Structure-vs-Frame Hard Clash detection in a single pass with SpatialGrid2D broad-phase,
/// per-run cached ExtractedStructureGeometry, and strict deterministic disposal in finally.
/// </summary>
public sealed class FrameCheckEngine
{
    public FrameScanSummary RunFrameCheck(
        Database db,
        FrameCheckOptions options,
        IProgress<ScanProgress>? progress = null)
    {
        var sw = Stopwatch.StartNew();
        var summary = new FrameScanSummary();
        DrawingLengthUnit unit = UnitConversionService.DetectDrawingUnit(db);
        summary.DetectedUnit = unit;

        using Transaction tr = db.TransactionManager.StartTransaction();
        progress?.Report(new ScanProgress
        {
            Current = 0,
            Total = 1,
            Message = "Đang thu thập thanh Structure và Khung Frame (XREF)..."
        });

        var collector = new DrawingCollector();
        FrameCollectionResult collected = collector.CollectForFrameCheck(db, tr, options);
        summary.Warnings.AddRange(collected.Warnings);
        summary.TotalFrameElementsScanned = collected.FrameElements.Count;

        if (collected.Structures.Count == 0)
        {
            summary.Warnings.Add("Không tìm thấy thanh Structure phụ trợ nào trong ModelSpace của bản vẽ hiện tại.");
        }

        if (options.SelectedFrameXrefNames.Count > 0 && collected.FrameElements.Count == 0)
        {
            summary.Warnings.Add("Không tìm thấy phần tử Solid3d/Block kết cấu nào trong các file XREF Khung Frame đã chọn (kiểm tra lại bộ lọc Layer hoặc trạng thái XREF).");
        }

        double connectTolDu = UnitConversionService.MmToDu(Math.Max(0.0, options.ConnectToleranceMm), unit);
        double cellSizeDu = Math.Max(UnitConversionService.MmToDu(2000.0, unit), 1.0);

        var frameGrid = new SpatialGrid2D<FrameElementCandidate>(cellSizeDu);
        for (int i = 0; i < collected.FrameElements.Count; i++)
        {
            frameGrid.Add(collected.FrameElements[i], collected.FrameElements[i].WorldExtents);
        }

        var auxGrid = new SpatialGrid2D<int>(cellSizeDu);
        for (int i = 0; i < collected.Structures.Count; i++)
        {
            auxGrid.Add(i, collected.Structures[i].WorldExtents);
        }

        var structureCache = new Dictionary<string, ExtractedStructureGeometry>();
        var frameCache = new Dictionary<string, ExtractedStructureGeometry>();
        int lineModeStructCount = 0;
        int lineModeFrameCount = 0;

        try
        {
            int n = collected.Structures.Count;
            var directFrameSeeds = new Dictionary<int, (string FrameName, string XrefName)>();
            var directSeedIsClash = new Dictionary<int, bool>();
            var directClashCountByStruct = new Dictionary<int, int>();
            var structWarnings = new Dictionary<int, string>();

            // Phase 1: Auxiliary Structure vs Selected Frame XREF elements (Clashes + Direct Seeds)
            for (int i = 0; i < n; i++)
            {
                if (i % 10 == 0 || i == n - 1)
                {
                    progress?.Report(new ScanProgress
                    {
                        Current = i + 1,
                        Total = Math.Max(n, 1),
                        Message = $"Pha 1/2: Kiểm tra thanh Structure {i + 1}/{n} với Khung Frame..."
                    });
                }

                EvaluateStructureAgainstFrame(
                    i,
                    collected.Structures[i],
                    tr,
                    frameGrid,
                    structureCache,
                    frameCache,
                    options,
                    connectTolDu,
                    unit,
                    computeClashDetails: true,
                    directFrameSeeds,
                    directSeedIsClash,
                    directClashCountByStruct,
                    structWarnings,
                    summary.ClashResults,
                    ref lineModeStructCount,
                    ref lineModeFrameCount);
            }

            // Phase 2: Aux-to-Aux touching edges (fast, no BoolIntersect) + BFS connectivity
            var auxEdges = new List<(int U, int V)>();
            if (options.AllowIndirectChainConnection && n > 1 && directFrameSeeds.Count > 0)
            {
                for (int i = 0; i < n; i++)
                {
                    if (i % 20 == 0 || i == n - 1)
                    {
                        progress?.Report(new ScanProgress
                        {
                            Current = i + 1,
                            Total = n,
                            Message = $"Pha 2/2: Phân tích liên kết gián tiếp cụm thép phụ {i + 1}/{n}..."
                        });
                    }

                    StructureCandidate scI = collected.Structures[i];
                    List<int> neighbors = auxGrid.QueryXY(scI.WorldExtents, connectTolDu);
                    if (neighbors.Count == 0)
                        continue;

                    ExtractedStructureGeometry? geoI = null;

                    for (int k = 0; k < neighbors.Count; k++)
                    {
                        int j = neighbors[k];
                        if (j <= i)
                            continue;

                        // Both already directly anchored to Frame (HopCount = 0) -> edge cannot shorten any BFS path
                        if (directFrameSeeds.ContainsKey(i) && directFrameSeeds.ContainsKey(j))
                            continue;

                        StructureCandidate scJ = collected.Structures[j];
                        if (!scI.WorldExtents.Overlaps(scJ.WorldExtents, connectTolDu))
                            continue;

                        geoI ??= GetOrExtractGeometry(scI.ObjectId, scI.SourceName, scI.AccumulatedTransform, tr, structureCache, ref lineModeStructCount);
                        if (geoI.Solids.Count == 0)
                            break;

                        ExtractedStructureGeometry geoJ = GetOrExtractGeometry(
                            scJ.ObjectId, scJ.SourceName, scJ.AccumulatedTransform, tr, structureCache, ref lineModeStructCount);
                        if (geoJ.Solids.Count == 0)
                            continue;

                        SolidPairAnalysisResult auxContact = SolidPairAnalyzer.AnalyzePair(
                            geoI.Solids,
                            geoJ.Solids,
                            connectTolDu,
                            options.ClashToleranceMm,
                            options.MinClashVolumeMm3,
                            unit,
                            computeClashDetails: false);

                        if (auxContact.Kind != PairContactKind.None)
                        {
                            auxEdges.Add((i, j));
                        }
                    }
                }
            }

            ConnectivityNodeResult[] solved = ConnectivityGraphSolver.Solve(
                n,
                directFrameSeeds,
                auxEdges,
                options.AllowIndirectChainConnection);

            BuildConnectivityResults(
                collected.Structures,
                solved,
                directClashCountByStruct,
                structWarnings,
                options,
                summary);
        }
        finally
        {
            DisposeCache(structureCache);
            DisposeCache(frameCache);
        }

        if (lineModeStructCount > 0)
        {
            summary.Warnings.Add(
                $"Phát hiện {lineModeStructCount} thanh Structure đang ở chế độ Line/Symbol (không có khối Solid3d) — nên chuyển sang chế độ Shape để kiểm tra chính xác.");
        }

        if (lineModeFrameCount > 0)
        {
            summary.Warnings.Add(
                $"Phát hiện {lineModeFrameCount} phần tử Khung Frame đang ở chế độ Line/Symbol (không có khối Solid3d).");
        }

        summary.TotalStructures = summary.ConnectivityResults.Count;
        summary.TotalClashes = summary.ClashResults.Count;

        tr.Commit();
        sw.Stop();
        summary.Elapsed = sw.Elapsed;
        return summary;
    }

    /// <summary>
    /// Fast incremental re-check for selected auxiliary structure IDs. Preserves indirect BFS chain
    /// accuracy by expanding only the connected auxiliary steel cluster around the requested IDs.
    /// </summary>
    public FrameScanSummary RecheckStructures(
        Database db,
        IReadOnlyList<ObjectId> structureIds,
        FrameCheckOptions options,
        out List<string> warnings)
    {
        var sw = Stopwatch.StartNew();
        warnings = new List<string>();
        var summary = new FrameScanSummary();
        DrawingLengthUnit unit = UnitConversionService.DetectDrawingUnit(db);
        summary.DetectedUnit = unit;

        if (structureIds == null || structureIds.Count == 0)
            return summary;

        var targetIdSet = new HashSet<ObjectId>(structureIds);

        using Transaction tr = db.TransactionManager.StartTransaction();
        var collector = new DrawingCollector();
        FrameCollectionResult collected = collector.CollectForFrameCheck(db, tr, options);
        warnings.AddRange(collected.Warnings);
        summary.Warnings.AddRange(collected.Warnings);
        summary.TotalFrameElementsScanned = collected.FrameElements.Count;

        var targetIndices = new List<int>();
        for (int i = 0; i < collected.Structures.Count; i++)
        {
            if (targetIdSet.Contains(collected.Structures[i].ObjectId))
                targetIndices.Add(i);
        }

        if (targetIndices.Count == 0)
        {
            tr.Commit();
            sw.Stop();
            summary.Elapsed = sw.Elapsed;
            return summary;
        }

        double connectTolDu = UnitConversionService.MmToDu(Math.Max(0.0, options.ConnectToleranceMm), unit);
        double cellSizeDu = Math.Max(UnitConversionService.MmToDu(2000.0, unit), 1.0);

        var frameGrid = new SpatialGrid2D<FrameElementCandidate>(cellSizeDu);
        for (int i = 0; i < collected.FrameElements.Count; i++)
        {
            frameGrid.Add(collected.FrameElements[i], collected.FrameElements[i].WorldExtents);
        }

        var auxGrid = new SpatialGrid2D<int>(cellSizeDu);
        for (int i = 0; i < collected.Structures.Count; i++)
        {
            auxGrid.Add(i, collected.Structures[i].WorldExtents);
        }

        var structureCache = new Dictionary<string, ExtractedStructureGeometry>();
        var frameCache = new Dictionary<string, ExtractedStructureGeometry>();
        int lineModeStructCount = 0;
        int lineModeFrameCount = 0;

        try
        {
            // Discover only the local aux-steel cluster(s) containing targetIndices
            var globalToLocal = new Dictionary<int, int>();
            var clusterGlobalIndices = new List<int>();
            var clusterEdges = new List<(int U, int V)>();
            var seenEdgeKeys = new HashSet<(int, int)>();
            var bfsQueue = new Queue<int>();

            int AddToCluster(int globalIdx)
            {
                if (globalToLocal.TryGetValue(globalIdx, out int existing))
                    return existing;
                int localIdx = clusterGlobalIndices.Count;
                globalToLocal[globalIdx] = localIdx;
                clusterGlobalIndices.Add(globalIdx);
                bfsQueue.Enqueue(globalIdx);
                return localIdx;
            }

            for (int i = 0; i < targetIndices.Count; i++)
                AddToCluster(targetIndices[i]);

            if (options.AllowIndirectChainConnection)
            {
                while (bfsQueue.Count > 0)
                {
                    int curGlobal = bfsQueue.Dequeue();
                    int curLocal = globalToLocal[curGlobal];
                    StructureCandidate scCur = collected.Structures[curGlobal];

                    List<int> neighbors = auxGrid.QueryXY(scCur.WorldExtents, connectTolDu);
                    if (neighbors.Count == 0)
                        continue;

                    ExtractedStructureGeometry geoCur = GetOrExtractGeometry(
                        scCur.ObjectId, scCur.SourceName, scCur.AccumulatedTransform, tr, structureCache, ref lineModeStructCount);
                    if (geoCur.Solids.Count == 0)
                        continue;

                    for (int k = 0; k < neighbors.Count; k++)
                    {
                        int nbGlobal = neighbors[k];
                        if (nbGlobal == curGlobal)
                            continue;

                        int minG = Math.Min(curGlobal, nbGlobal);
                        int maxG = Math.Max(curGlobal, nbGlobal);
                        if (!seenEdgeKeys.Add((minG, maxG)))
                            continue;

                        StructureCandidate scNb = collected.Structures[nbGlobal];
                        if (!scCur.WorldExtents.Overlaps(scNb.WorldExtents, connectTolDu))
                            continue;

                        ExtractedStructureGeometry geoNb = GetOrExtractGeometry(
                            scNb.ObjectId, scNb.SourceName, scNb.AccumulatedTransform, tr, structureCache, ref lineModeStructCount);
                        if (geoNb.Solids.Count == 0)
                            continue;

                        SolidPairAnalysisResult auxContact = SolidPairAnalyzer.AnalyzePair(
                            geoCur.Solids,
                            geoNb.Solids,
                            connectTolDu,
                            options.ClashToleranceMm,
                            options.MinClashVolumeMm3,
                            unit,
                            computeClashDetails: false);

                        if (auxContact.Kind != PairContactKind.None)
                        {
                            int nbLocal = AddToCluster(nbGlobal);
                            clusterEdges.Add((curLocal, nbLocal));
                        }
                    }
                }
            }

            var clusterStructures = new List<StructureCandidate>(clusterGlobalIndices.Count);
            for (int i = 0; i < clusterGlobalIndices.Count; i++)
                clusterStructures.Add(collected.Structures[clusterGlobalIndices[i]]);

            var directFrameSeeds = new Dictionary<int, (string FrameName, string XrefName)>();
            var directSeedIsClash = new Dictionary<int, bool>();
            var directClashCountByStruct = new Dictionary<int, int>();
            var structWarnings = new Dictionary<int, string>();

            for (int localIdx = 0; localIdx < clusterStructures.Count; localIdx++)
            {
                StructureCandidate sc = clusterStructures[localIdx];
                bool isTarget = targetIdSet.Contains(sc.ObjectId);

                EvaluateStructureAgainstFrame(
                    localIdx,
                    sc,
                    tr,
                    frameGrid,
                    structureCache,
                    frameCache,
                    options,
                    connectTolDu,
                    unit,
                    computeClashDetails: isTarget,
                    directFrameSeeds,
                    directSeedIsClash,
                    directClashCountByStruct,
                    structWarnings,
                    summary.ClashResults,
                    ref lineModeStructCount,
                    ref lineModeFrameCount);
            }

            ConnectivityNodeResult[] solved = ConnectivityGraphSolver.Solve(
                clusterStructures.Count,
                directFrameSeeds,
                clusterEdges,
                options.AllowIndirectChainConnection);

            // Emit connectivity results ONLY for the requested target structureIds
            for (int localIdx = 0; localIdx < clusterStructures.Count; localIdx++)
            {
                if (!targetIdSet.Contains(clusterStructures[localIdx].ObjectId))
                    continue;

                FrameConnectivityResult connRes = BuildSingleConnectivityResult(
                    localIdx,
                    clusterStructures,
                    solved,
                    directClashCountByStruct,
                    structWarnings,
                    options);

                summary.ConnectivityResults.Add(connRes);
                IncrementSummaryCount(summary, connRes.Status);
            }
        }
        finally
        {
            DisposeCache(structureCache);
            DisposeCache(frameCache);
        }

        if (lineModeStructCount > 0)
        {
            string msg = $"Phát hiện {lineModeStructCount} thanh Structure đang ở chế độ Line/Symbol (không có khối Solid3d).";
            warnings.Add(msg);
            summary.Warnings.Add(msg);
        }

        if (lineModeFrameCount > 0)
        {
            string msg = $"Phát hiện {lineModeFrameCount} phần tử Khung Frame đang ở chế độ Line/Symbol (không có khối Solid3d).";
            warnings.Add(msg);
            summary.Warnings.Add(msg);
        }

        summary.TotalStructures = summary.ConnectivityResults.Count;
        summary.TotalClashes = summary.ClashResults.Count;

        tr.Commit();
        sw.Stop();
        summary.Elapsed = sw.Elapsed;
        return summary;
    }

    private static void EvaluateStructureAgainstFrame(
        int structIndex,
        StructureCandidate sc,
        Transaction tr,
        SpatialGrid2D<FrameElementCandidate> frameGrid,
        Dictionary<string, ExtractedStructureGeometry> structureCache,
        Dictionary<string, ExtractedStructureGeometry> frameCache,
        FrameCheckOptions options,
        double connectTolDu,
        DrawingLengthUnit unit,
        bool computeClashDetails,
        Dictionary<int, (string FrameName, string XrefName)> directFrameSeeds,
        Dictionary<int, bool> directSeedIsClash,
        Dictionary<int, int> directClashCountByStruct,
        Dictionary<int, string> structWarnings,
        List<FrameClashResult> clashResults,
        ref int lineModeStructCount,
        ref int lineModeFrameCount)
    {
        ExtractedStructureGeometry structGeo = GetOrExtractGeometry(
            sc.ObjectId, sc.SourceName, sc.AccumulatedTransform, tr, structureCache, ref lineModeStructCount);

        if (structGeo.IsLineModeOnly)
        {
            structWarnings[structIndex] =
                "Thanh Structure đang ở chế độ hiển thị Line/Symbol (không có Solid3d) — cần chuyển sang Shape để kiểm tra chính xác.";
            return;
        }

        if (structGeo.ExtractionFailed)
        {
            structWarnings[structIndex] =
                "Không thể trích xuất hình học Solid3d từ thanh Structure này — cần kiểm tra thủ công.";
            return;
        }

        List<FrameElementCandidate> xyFrames = frameGrid.QueryXY(sc.WorldExtents, connectTolDu);
        if (xyFrames.Count == 0)
            return;

        for (int f = 0; f < xyFrames.Count; f++)
        {
            FrameElementCandidate fe = xyFrames[f];
            if (!sc.WorldExtents.Overlaps(fe.WorldExtents, connectTolDu))
                continue;

            ExtractedStructureGeometry frameGeo = GetOrExtractGeometry(
                fe.ObjectId, fe.XrefName, fe.AccumulatedTransform, tr, frameCache, ref lineModeFrameCount);

            if (frameGeo.Solids.Count == 0)
            {
                if (!structWarnings.ContainsKey(structIndex))
                {
                    structWarnings[structIndex] =
                        $"Trùng vùng AABB với phần tử Frame '{fe.DisplayName}' nhưng không trích xuất được Solid3d từ Frame.";
                }
                continue;
            }

            SolidPairAnalysisResult pair = SolidPairAnalyzer.AnalyzePair(
                structGeo.Solids,
                frameGeo.Solids,
                connectTolDu,
                options.ClashToleranceMm,
                options.MinClashVolumeMm3,
                unit,
                computeClashDetails);

            if (pair.Kind == PairContactKind.HardClash)
            {
                if (computeClashDetails)
                {
                    FrameClashSeverity severity = pair.ModelingWarning
                        ? FrameClashSeverity.WarningFallback
                        : FrameClashSeverity.HardClash;

                    string clashNote = pair.ModelingWarning && !string.IsNullOrEmpty(pair.WarningDetail)
                        ? $"{pair.WarningDetail} (xuyên ~{pair.PenetrationDepthMm:F1} mm, thể tích ~{pair.ClashVolumeCm3:F2} cm³)"
                        : $"Đâm xuyên {pair.PenetrationDepthMm:F1} mm (> dung sai {options.ClashToleranceMm:F1} mm), thể tích {pair.ClashVolumeCm3:F2} cm³";

                    clashResults.Add(new FrameClashResult
                    {
                        StructureObjectId = sc.ObjectId,
                        Handle = sc.Handle,
                        StructureName = sc.DisplayName,
                        Layer = sc.Layer,
                        Severity = severity,
                        PenetrationDepthMm = pair.PenetrationDepthMm,
                        ClashVolumeCm3 = pair.ClashVolumeCm3,
                        FrameElementName = fe.DisplayName,
                        FrameXrefName = fe.XrefName,
                        FrameLayer = fe.Layer,
                        ClashBoxWcs = pair.ClashBoxWcs,
                        ClashCenterWcs = pair.ClashCenterWcs,
                        Note = clashNote
                    });
                }

                directClashCountByStruct[structIndex] =
                    directClashCountByStruct.TryGetValue(structIndex, out int curCount) ? curCount + 1 : 1;

                // Hard clash still physically connects to the Frame; keep a non-clash contact as preferred label if already found
                if (!directFrameSeeds.ContainsKey(structIndex))
                {
                    directFrameSeeds[structIndex] = (fe.DisplayName, fe.XrefName);
                    directSeedIsClash[structIndex] = true;
                }
            }
            else if (pair.Kind == PairContactKind.TouchingOrNear)
            {
                // Prefer a clean non-clashing contact label over a clashing seed if available
                if (!directFrameSeeds.ContainsKey(structIndex) ||
                    (directSeedIsClash.TryGetValue(structIndex, out bool wasClash) && wasClash))
                {
                    directFrameSeeds[structIndex] = (fe.DisplayName, fe.XrefName);
                    directSeedIsClash[structIndex] = false;
                }

                // When only checking fast connectivity (non-target cluster members in Recheck), one direct hit suffices
                if (!computeClashDetails)
                    return;
            }
            else if (pair.ModelingWarning && !structWarnings.ContainsKey(structIndex))
            {
                structWarnings[structIndex] = !string.IsNullOrEmpty(pair.WarningDetail)
                    ? pair.WarningDetail
                    : "Lỗi phân tích hình học ACIS với phần tử Frame — cần kiểm tra trực quan.";
            }
        }
    }

    private static void BuildConnectivityResults(
        IReadOnlyList<StructureCandidate> structures,
        ConnectivityNodeResult[] solved,
        Dictionary<int, int> directClashCountByStruct,
        Dictionary<int, string> structWarnings,
        FrameCheckOptions options,
        FrameScanSummary summary)
    {
        for (int i = 0; i < structures.Count; i++)
        {
            FrameConnectivityResult res = BuildSingleConnectivityResult(
                i, structures, solved, directClashCountByStruct, structWarnings, options);
            summary.ConnectivityResults.Add(res);
            IncrementSummaryCount(summary, res.Status);
        }
    }

    private static FrameConnectivityResult BuildSingleConnectivityResult(
        int index,
        IReadOnlyList<StructureCandidate> structures,
        ConnectivityNodeResult[] solved,
        Dictionary<int, int> directClashCountByStruct,
        Dictionary<int, string> structWarnings,
        FrameCheckOptions options)
    {
        StructureCandidate sc = structures[index];
        ConnectivityNodeResult node = solved[index];
        int clashCount = directClashCountByStruct.TryGetValue(index, out int cc) ? cc : 0;

        if (node.IsConnected && node.HopCount == 0)
        {
            string note = clashCount > 0
                ? $"Liên kết trực tiếp vào {node.AnchorFrameName} (phát hiện {clashCount} vị trí va chạm — xem Tab 3)"
                : $"Liên kết trực tiếp với Khung Frame ({node.AnchorFrameName}) trong dung sai {options.ConnectToleranceMm:F1} mm";

            return new FrameConnectivityResult
            {
                StructureObjectId = sc.ObjectId,
                Handle = sc.Handle,
                StructureName = sc.DisplayName,
                Layer = sc.Layer,
                Status = FrameConnectivityStatus.DirectToFrame,
                HopCount = 0,
                ConnectedFrameInfo = node.AnchorFrameName,
                XrefName = node.AnchorXrefName,
                ConnectionChain = $"Trực tiếp → {node.AnchorFrameName}",
                Note = note
            };
        }

        if (node.IsConnected && node.HopCount > 0)
        {
            string chain = FormatIndirectChain(index, structures, solved);
            string firstViaHandle = (node.ViaNodeIndex >= 0 && node.ViaNodeIndex < structures.Count)
                ? structures[node.ViaNodeIndex].Handle
                : "?";

            return new FrameConnectivityResult
            {
                StructureObjectId = sc.ObjectId,
                Handle = sc.Handle,
                StructureName = sc.DisplayName,
                Layer = sc.Layer,
                Status = FrameConnectivityStatus.IndirectViaSteel,
                HopCount = node.HopCount,
                ConnectedFrameInfo = node.AnchorFrameName,
                XrefName = node.AnchorXrefName,
                ConnectionChain = chain,
                Note = $"Liên kết gián tiếp qua {node.HopCount} thanh thép phụ (qua Handle {firstViaHandle}) → {node.AnchorFrameName}"
            };
        }

        if (structWarnings.TryGetValue(index, out string? warnMsg))
        {
            return new FrameConnectivityResult
            {
                StructureObjectId = sc.ObjectId,
                Handle = sc.Handle,
                StructureName = sc.DisplayName,
                Layer = sc.Layer,
                Status = FrameConnectivityStatus.WarningFallback,
                HopCount = -1,
                ConnectedFrameInfo = "(Cảnh báo)",
                XrefName = "-",
                ConnectionChain = "Cần kiểm tra thủ công",
                Note = warnMsg
            };
        }

        string disconnectedNote = options.AllowIndirectChainConnection
            ? $"Chưa liên kết trực tiếp hoặc gián tiếp với Khung Frame (dung sai nối {options.ConnectToleranceMm:F1} mm)"
            : $"Chưa chạm trực tiếp Khung Frame (dung sai nối {options.ConnectToleranceMm:F1} mm; đang tắt liên kết gián tiếp)";

        return new FrameConnectivityResult
        {
            StructureObjectId = sc.ObjectId,
            Handle = sc.Handle,
            StructureName = sc.DisplayName,
            Layer = sc.Layer,
            Status = FrameConnectivityStatus.Disconnected,
            HopCount = -1,
            ConnectedFrameInfo = "(Không có)",
            XrefName = "-",
            ConnectionChain = "Lơ lửng (chưa nối vào Frame)",
            Note = disconnectedNote
        };
    }

    private static string FormatIndirectChain(
        int startIndex,
        IReadOnlyList<StructureCandidate> structures,
        ConnectivityNodeResult[] solved)
    {
        ConnectivityNodeResult startNode = solved[startIndex];
        var hops = new List<string>();
        var visited = new HashSet<int> { startIndex };

        int cur = startNode.ViaNodeIndex;
        int guard = 0;
        while (cur >= 0 && cur < structures.Count && visited.Add(cur) && guard < 32)
        {
            hops.Add($"Handle {structures[cur].Handle}");
            if (solved[cur].HopCount == 0)
                break;
            cur = solved[cur].ViaNodeIndex;
            guard++;
        }

        var sb = new StringBuilder();
        sb.Append($"Gián tiếp (qua {startNode.HopCount} thanh: ");
        if (hops.Count <= 3)
        {
            sb.Append(string.Join(" → ", hops));
        }
        else
        {
            sb.Append(hops[0]);
            sb.Append(" → ... → ");
            sb.Append(hops[hops.Count - 1]);
        }
        sb.Append(") → ");
        sb.Append(startNode.AnchorFrameName);
        return sb.ToString();
    }

    private static void IncrementSummaryCount(FrameScanSummary summary, FrameConnectivityStatus status)
    {
        switch (status)
        {
            case FrameConnectivityStatus.DirectToFrame:
                summary.DirectConnectedCount++;
                break;
            case FrameConnectivityStatus.IndirectViaSteel:
                summary.IndirectConnectedCount++;
                break;
            case FrameConnectivityStatus.Disconnected:
                summary.DisconnectedCount++;
                break;
            case FrameConnectivityStatus.WarningFallback:
                summary.WarningCount++;
                break;
        }
    }

    private static ExtractedStructureGeometry GetOrExtractGeometry(
        ObjectId id,
        string sourceKey,
        Matrix3d transform,
        Transaction tr,
        Dictionary<string, ExtractedStructureGeometry> cache,
        ref int lineModeCount)
    {
        string key = BuildCacheKey(id, sourceKey, transform);
        if (cache.TryGetValue(key, out ExtractedStructureGeometry? existing))
            return existing;

        ExtractedStructureGeometry geo;
        if (tr.GetObject(id, OpenMode.ForRead, false) is Entity ent && !ent.IsErased)
        {
            geo = SolidGeometryHelper.ExtractGeometry(ent, transform);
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

    private static string BuildCacheKey(ObjectId id, string sourceKey, Matrix3d transform)
    {
        long ptr = id.OldIdPtr.ToInt64();
        if (transform.IsEqualTo(Matrix3d.Identity))
            return $"{ptr:X}|{sourceKey}|{id.Handle}";

        double[] m = transform.ToArray();
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:X}|{1}|{2}|{3:F4},{4:F4},{5:F4},{6:F2},{7:F4},{8:F4},{9:F4},{10:F2},{11:F4},{12:F4},{13:F4},{14:F2}",
            ptr, sourceKey, id.Handle,
            m[0], m[1], m[2], m[3],
            m[4], m[5], m[6], m[7],
            m[8], m[9], m[10], m[11]);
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
