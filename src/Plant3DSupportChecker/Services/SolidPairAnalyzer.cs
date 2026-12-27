using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Services;

public sealed class SolidPairAnalysisResult
{
    public PairContactKind Kind { get; init; }
    public double PenetrationDepthMm { get; init; }
    public double ClashVolumeMm3 { get; init; }
    public double ClashVolumeCm3 => ClashVolumeMm3 / 1000.0;
    public Aabb3 ClashBoxWcs { get; init; }
    public Vec3 ClashCenterWcs => ClashBoxWcs.Center;
    public bool ModelingWarning { get; init; }
    public string WarningDetail { get; init; } = string.Empty;
}

/// <summary>
/// Performs exact Solid3d-to-Solid3d contact and clash analysis:
/// - Step 1: Direct CheckInterference; when computeClashDetails is enabled, clones both solids
///   and runs BooleanOperation(BoolIntersect) with strict disposal to measure true penetration
///   depth (mm), intersection volume (mm³), and 3D clash bounding box.
/// - Step 2: When no direct interference exists, performs a 6-direction micro-shift (±connectTolDu
///   along X, Y, Z) reusing a single transient clone to detect flush or near-gap weld contact.
/// </summary>
public static class SolidPairAnalyzer
{
    private const double DirectAabbEpsilon = 1e-4;

    public static SolidPairAnalysisResult AnalyzePair(
        IReadOnlyList<Solid3d> solidsA,
        IReadOnlyList<Solid3d> solidsB,
        double connectTolDu,
        double clashTolMm,
        double minClashVolMm3,
        DrawingLengthUnit unit,
        bool computeClashDetails)
    {
        if (solidsA == null || solidsB == null || solidsA.Count == 0 || solidsB.Count == 0)
            return new SolidPairAnalysisResult { Kind = PairContactKind.None };

        double safeConnectTolDu = double.IsFinite(connectTolDu) ? Math.Max(0.0, connectTolDu) : 0.0;
        double directAabbEpsDu = Math.Max(UnitConversionService.MmToDu(0.05, unit), DirectAabbEpsilon);

        var boxesA = BuildSolidBoxes(solidsA);
        var boxesB = BuildSolidBoxes(solidsB);

        bool anyHardClash = false;
        bool anyTouching = false;
        bool modelingWarning = false;
        string warningDetail = string.Empty;

        double maxPenetrationMm = 0.0;
        double totalClashVolMm3 = 0.0;
        Aabb3? combinedClashBox = null;

        // Pass 1: Direct interference check across all sub-solid pairs
        for (int i = 0; i < solidsA.Count; i++)
        {
            Solid3d a = solidsA[i];
            (bool hasBoxA, Aabb3 boxA) = boxesA[i];

            for (int j = 0; j < solidsB.Count; j++)
            {
                (bool hasBoxB, Aabb3 boxB) = boxesB[j];
                if (hasBoxA && hasBoxB && !boxA.Overlaps(boxB, directAabbEpsDu))
                    continue;

                Solid3d b = solidsB[j];
                bool interferes;
                try
                {
                    interferes = a.CheckInterference(b);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception acEx)
                {
                    modelingWarning = true;
                    if (string.IsNullOrEmpty(warningDetail))
                        warningDetail = $"CheckInterference lỗi ACIS ({acEx.ErrorStatus})";
                    continue;
                }
                catch (System.Exception ex)
                {
                    modelingWarning = true;
                    if (string.IsNullOrEmpty(warningDetail))
                        warningDetail = $"CheckInterference lỗi ({ex.Message})";
                    continue;
                }

                if (!interferes)
                    continue;

                if (!computeClashDetails)
                {
                    return new SolidPairAnalysisResult
                    {
                        Kind = PairContactKind.TouchingOrNear,
                        ModelingWarning = modelingWarning,
                        WarningDetail = warningDetail
                    };
                }

                // Detailed Boolean intersection on transient clones to separate HardClash from flush touch
                Solid3d? cloneA = null;
                Solid3d? cloneB = null;
                try
                {
                    cloneA = a.Clone() as Solid3d;
                    cloneB = b.Clone() as Solid3d;

                    if (cloneA == null || cloneB == null)
                    {
                        modelingWarning = true;
                        if (string.IsNullOrEmpty(warningDetail))
                            warningDetail = "Không thể Clone Solid3d để đo giao cắt — dùng ước lượng AABB.";
                        ApplyAabbFallback(
                            hasBoxA, boxA, hasBoxB, boxB,
                            clashTolMm, minClashVolMm3, unit,
                            ref anyHardClash, ref anyTouching,
                            ref maxPenetrationMm, ref totalClashVolMm3, ref combinedClashBox);
                        continue;
                    }

                    cloneA.BooleanOperation(BooleanOperationType.BoolIntersect, cloneB);

                    if (cloneA.IsNull)
                    {
                        // Tangent face/edge contact with zero 3D overlap body
                        anyTouching = true;
                        continue;
                    }

                    if (!TryGetSolidAabb(cloneA, out Aabb3 interBox))
                    {
                        anyTouching = true;
                        continue;
                    }

                    double volDu3;
                    try
                    {
                        volDu3 = cloneA.MassProperties.Volume;
                    }
                    catch
                    {
                        modelingWarning = true;
                        if (string.IsNullOrEmpty(warningDetail))
                            warningDetail = "Không đọc được MassProperties.Volume — ước lượng thể tích theo hộp bao giao cắt.";
                        volDu3 = interBox.SizeX * interBox.SizeY * interBox.SizeZ;
                    }

                    double dxMm = UnitConversionService.DuToMm(interBox.SizeX, unit);
                    double dyMm = UnitConversionService.DuToMm(interBox.SizeY, unit);
                    double dzMm = UnitConversionService.DuToMm(interBox.SizeZ, unit);
                    double minDimMm = Math.Min(dxMm, Math.Min(dyMm, dzMm));
                    double volMm3 = CheckPolicy.DrawingVolumeToCubicMillimeters(Math.Max(0.0, volDu3), unit);

                    PairContactKind subKind = CheckPolicy.ClassifyInterference(
                        minDimMm, volMm3, clashTolMm, minClashVolMm3);

                    if (subKind == PairContactKind.HardClash)
                    {
                        anyHardClash = true;
                        if (minDimMm > maxPenetrationMm)
                            maxPenetrationMm = minDimMm;
                        totalClashVolMm3 += volMm3;
                        combinedClashBox = combinedClashBox.HasValue
                            ? Aabb3.Union(combinedClashBox.Value, interBox)
                            : interBox;
                    }
                    else
                    {
                        anyTouching = true;
                    }
                }
                catch (Autodesk.AutoCAD.Runtime.Exception acEx) when (acEx.ErrorStatus == ErrorStatus.GeneralModelingFailure)
                {
                    modelingWarning = true;
                    warningDetail = "BooleanOperation gặp eGeneralModelingFailure — ước lượng vùng va chạm theo giao AABB.";
                    ApplyAabbFallback(
                        hasBoxA, boxA, hasBoxB, boxB,
                        clashTolMm, minClashVolMm3, unit,
                        ref anyHardClash, ref anyTouching,
                        ref maxPenetrationMm, ref totalClashVolMm3, ref combinedClashBox);
                }
                catch (System.Exception ex)
                {
                    modelingWarning = true;
                    warningDetail = $"BooleanOperation lỗi ({ex.Message}) — ước lượng vùng va chạm theo giao AABB.";
                    ApplyAabbFallback(
                        hasBoxA, boxA, hasBoxB, boxB,
                        clashTolMm, minClashVolMm3, unit,
                        ref anyHardClash, ref anyTouching,
                        ref maxPenetrationMm, ref totalClashVolMm3, ref combinedClashBox);
                }
                finally
                {
                    if (cloneA != null) { try { cloneA.Dispose(); } catch { } }
                    if (cloneB != null) { try { cloneB.Dispose(); } catch { } }
                }
            }
        }

        if (anyHardClash)
        {
            return new SolidPairAnalysisResult
            {
                Kind = PairContactKind.HardClash,
                PenetrationDepthMm = maxPenetrationMm,
                ClashVolumeMm3 = totalClashVolMm3,
                ClashBoxWcs = combinedClashBox ?? default,
                ModelingWarning = modelingWarning,
                WarningDetail = warningDetail
            };
        }

        if (anyTouching)
        {
            return new SolidPairAnalysisResult
            {
                Kind = PairContactKind.TouchingOrNear,
                ModelingWarning = modelingWarning,
                WarningDetail = warningDetail
            };
        }

        // Pass 2: 6-direction micro-shift (±connectTolDu along X, Y, Z) reusing a SINGLE transient clone per solid A
        if (safeConnectTolDu > 1e-9)
        {
            double d = safeConnectTolDu;
            // Cumulative offsets: (+d,0,0), (-d,0,0), (0,+d,0), (0,-d,0), (0,0,+d), (0,0,-d)
            Vector3d[] relativeSteps =
            {
                new Vector3d(d, 0.0, 0.0),
                new Vector3d(-2.0 * d, 0.0, 0.0),
                new Vector3d(d, d, 0.0),
                new Vector3d(0.0, -2.0 * d, 0.0),
                new Vector3d(0.0, d, d),
                new Vector3d(0.0, 0.0, -2.0 * d)
            };

            var nearCandidates = new List<Solid3d>(solidsB.Count);

            for (int i = 0; i < solidsA.Count; i++)
            {
                nearCandidates.Clear();
                (bool hasBoxA, Aabb3 boxA) = boxesA[i];

                for (int j = 0; j < solidsB.Count; j++)
                {
                    (bool hasBoxB, Aabb3 boxB) = boxesB[j];
                    if (!hasBoxA || !hasBoxB || boxA.Overlaps(boxB, safeConnectTolDu))
                        nearCandidates.Add(solidsB[j]);
                }

                if (nearCandidates.Count == 0)
                    continue;

                Solid3d? shiftedA = null;
                try
                {
                    shiftedA = solidsA[i].Clone() as Solid3d;
                    if (shiftedA == null)
                        continue;

                    for (int step = 0; step < relativeSteps.Length; step++)
                    {
                        shiftedA.TransformBy(Matrix3d.Displacement(relativeSteps[step]));

                        for (int k = 0; k < nearCandidates.Count; k++)
                        {
                            try
                            {
                                if (shiftedA.CheckInterference(nearCandidates[k]))
                                {
                                    return new SolidPairAnalysisResult
                                    {
                                        Kind = PairContactKind.TouchingOrNear,
                                        ModelingWarning = modelingWarning,
                                        WarningDetail = warningDetail
                                    };
                                }
                            }
                            catch
                            {
                                modelingWarning = true;
                            }
                        }
                    }
                }
                catch
                {
                    modelingWarning = true;
                }
                finally
                {
                    if (shiftedA != null) { try { shiftedA.Dispose(); } catch { } }
                }
            }
        }

        return new SolidPairAnalysisResult
        {
            Kind = PairContactKind.None,
            ModelingWarning = modelingWarning,
            WarningDetail = warningDetail
        };
    }

    private static void ApplyAabbFallback(
        bool hasBoxA,
        Aabb3 boxA,
        bool hasBoxB,
        Aabb3 boxB,
        double clashTolMm,
        double minClashVolMm3,
        DrawingLengthUnit unit,
        ref bool anyHardClash,
        ref bool anyTouching,
        ref double maxPenetrationMm,
        ref double totalClashVolMm3,
        ref Aabb3? combinedClashBox)
    {
        if (hasBoxA && hasBoxB && TryComputeAabbIntersection(boxA, boxB, out Aabb3 overlapBox))
        {
            double dxMm = UnitConversionService.DuToMm(overlapBox.SizeX, unit);
            double dyMm = UnitConversionService.DuToMm(overlapBox.SizeY, unit);
            double dzMm = UnitConversionService.DuToMm(overlapBox.SizeZ, unit);
            double minDimMm = Math.Min(dxMm, Math.Min(dyMm, dzMm));
            double volMm3 = dxMm * dyMm * dzMm;

            PairContactKind kind = CheckPolicy.ClassifyInterference(minDimMm, volMm3, clashTolMm, minClashVolMm3);
            if (kind == PairContactKind.HardClash)
            {
                anyHardClash = true;
                if (minDimMm > maxPenetrationMm)
                    maxPenetrationMm = minDimMm;
                totalClashVolMm3 += volMm3;
                combinedClashBox = combinedClashBox.HasValue
                    ? Aabb3.Union(combinedClashBox.Value, overlapBox)
                    : overlapBox;
                return;
            }
        }

        anyTouching = true;
    }

    private static bool TryComputeAabbIntersection(Aabb3 a, Aabb3 b, out Aabb3 intersection)
    {
        double minX = Math.Max(a.Min.X, b.Min.X);
        double minY = Math.Max(a.Min.Y, b.Min.Y);
        double minZ = Math.Max(a.Min.Z, b.Min.Z);
        double maxX = Math.Min(a.Max.X, b.Max.X);
        double maxY = Math.Min(a.Max.Y, b.Max.Y);
        double maxZ = Math.Min(a.Max.Z, b.Max.Z);

        if (maxX < minX || maxY < minY || maxZ < minZ)
        {
            intersection = default;
            return false;
        }

        intersection = new Aabb3(minX, minY, minZ, maxX, maxY, maxZ);
        return true;
    }

    private static (bool HasBox, Aabb3 Box)[] BuildSolidBoxes(IReadOnlyList<Solid3d> solids)
    {
        var result = new (bool HasBox, Aabb3 Box)[solids.Count];
        for (int i = 0; i < solids.Count; i++)
        {
            bool ok = TryGetSolidAabb(solids[i], out Aabb3 box);
            result[i] = (ok, box);
        }
        return result;
    }

    private static bool TryGetSolidAabb(Solid3d solid, out Aabb3 aabb)
    {
        aabb = default;
        try
        {
            if (solid.IsNull)
                return false;

            Extents3d ext = solid.GeometricExtents;
            if (!double.IsFinite(ext.MinPoint.X) || !double.IsFinite(ext.MinPoint.Y) || !double.IsFinite(ext.MinPoint.Z) ||
                !double.IsFinite(ext.MaxPoint.X) || !double.IsFinite(ext.MaxPoint.Y) || !double.IsFinite(ext.MaxPoint.Z))
            {
                return false;
            }

            aabb = new Aabb3(
                ext.MinPoint.X, ext.MinPoint.Y, ext.MinPoint.Z,
                ext.MaxPoint.X, ext.MaxPoint.Y, ext.MaxPoint.Z);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
