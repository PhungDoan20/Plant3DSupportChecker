using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Services;

public sealed class SupportBottomFootprint
{
    public double MinZ { get; init; }
    public Vec3 BottomCenterWcs { get; init; }
    public List<Aabb3> BottomBoxes { get; } = new();
    public Aabb3 CombinedBottomAabb { get; init; }
    public bool UsedFallbackExtents { get; init; }
}

public sealed class ExtractedStructureGeometry : IDisposable
{
    public List<Solid3d> Solids { get; } = new();
    public List<Curve> Curves { get; } = new();
    public bool IsLineModeOnly => Solids.Count == 0 && Curves.Count > 0;
    public bool ExtractionFailed => Solids.Count == 0 && Curves.Count == 0;

    public void Dispose()
    {
        for (int i = 0; i < Solids.Count; i++)
        {
            try { Solids[i].Dispose(); } catch { }
        }
        Solids.Clear();

        for (int i = 0; i < Curves.Count; i++)
        {
            try { Curves[i].Dispose(); } catch { }
        }
        Curves.Clear();
    }
}

/// <summary>
/// Safe transient geometry extraction, bottom-band isolation, downward -Z Solid3d box probes,
/// and Solid3d.CheckInterference with strict deterministic disposal of all non-DB-resident objects.
/// </summary>
public static class SolidGeometryHelper
{
    private const int MaxExplodeDepth = 6;

    /// <summary>
    /// Extracts the true bottom contact footprint of a Pipe Support so a wide upper pipe clamp
    /// does not inflate the bottom shoe contact check. All temporary exploded entities are disposed.
    /// </summary>
    public static SupportBottomFootprint ExtractSupportBottomFootprint(
        Entity supportEntity,
        Aabb3 fallbackExtents,
        double bottomBandHeightDu)
    {
        using var exploded = ExtractGeometry(supportEntity, Matrix3d.Identity);
        if (exploded.Solids.Count == 0)
        {
            return new SupportBottomFootprint
            {
                MinZ = fallbackExtents.Min.Z,
                BottomCenterWcs = new Vec3(fallbackExtents.Center.X, fallbackExtents.Center.Y, fallbackExtents.Min.Z),
                CombinedBottomAabb = fallbackExtents,
                UsedFallbackExtents = true
            };
        }

        var solidBoxes = new List<Aabb3>(exploded.Solids.Count);
        double minZ = double.PositiveInfinity;

        for (int i = 0; i < exploded.Solids.Count; i++)
        {
            if (TryGetSolidAabb(exploded.Solids[i], out Aabb3 box))
            {
                solidBoxes.Add(box);
                if (box.Min.Z < minZ)
                    minZ = box.Min.Z;
            }
        }

        if (solidBoxes.Count == 0 || double.IsPositiveInfinity(minZ))
        {
            return new SupportBottomFootprint
            {
                MinZ = fallbackExtents.Min.Z,
                BottomCenterWcs = new Vec3(fallbackExtents.Center.X, fallbackExtents.Center.Y, fallbackExtents.Min.Z),
                CombinedBottomAabb = fallbackExtents,
                UsedFallbackExtents = true
            };
        }

        double bandLimitZ = minZ + Math.Max(bottomBandHeightDu, 1e-3);
        var bottomBoxes = new List<Aabb3>();
        Aabb3? union = null;

        for (int i = 0; i < solidBoxes.Count; i++)
        {
            Aabb3 b = solidBoxes[i];
            if (b.Min.Z <= bandLimitZ)
            {
                bottomBoxes.Add(b);
                union = union.HasValue ? Aabb3.Union(union.Value, b) : b;
            }
        }

        if (bottomBoxes.Count == 0)
        {
            bottomBoxes.Add(fallbackExtents);
            union = fallbackExtents;
        }

        Aabb3 combined = union!.Value;
        var result = new SupportBottomFootprint
        {
            MinZ = minZ,
            BottomCenterWcs = new Vec3(combined.Center.X, combined.Center.Y, minZ),
            CombinedBottomAabb = combined,
            UsedFallbackExtents = false
        };
        result.BottomBoxes.AddRange(bottomBoxes);
        return result;
    }

    /// <summary>
    /// Extracts transient WCS Solid3d (and Curve fallback for Line-mode structural members).
    /// Always explodes in local space FIRST, then applies TransformBy on resulting Solid3d/Curve
    /// to avoid TransformBy issues on custom Plant 3D / Advance Steel entities.
    /// Caller owns and MUST dispose the returned ExtractedStructureGeometry.
    /// </summary>
    public static ExtractedStructureGeometry ExtractGeometry(Entity entity, Matrix3d wcsTransform)
    {
        var geo = new ExtractedStructureGeometry();
        bool hasTransform = !wcsTransform.IsEqualTo(Matrix3d.Identity);

        try
        {
            if (entity is Solid3d directSolid)
            {
                if (directSolid.Clone() is Solid3d clone)
                {
                    if (hasTransform)
                        clone.TransformBy(wcsTransform);
                    geo.Solids.Add(clone);
                }
                return geo;
            }

            if (entity is Curve directCurve)
            {
                if (directCurve.Clone() is Curve clone)
                {
                    if (hasTransform)
                        clone.TransformBy(wcsTransform);
                    geo.Curves.Add(clone);
                }
                return geo;
            }

            ExplodeRecursive(entity, wcsTransform, hasTransform, depth: 0, geo);
        }
        catch
        {
            // Return whatever was cleanly extracted; caller handles empty fallback
        }

        return geo;
    }

    private static void ExplodeRecursive(
        Entity source,
        Matrix3d wcsTransform,
        bool hasTransform,
        int depth,
        ExtractedStructureGeometry output)
    {
        if (depth > MaxExplodeDepth)
            return;

        var explodedObjs = new DBObjectCollection();
        try
        {
            source.Explode(explodedObjs);
        }
        catch
        {
            DisposeCollection(explodedObjs);
            return;
        }

        for (int i = 0; i < explodedObjs.Count; i++)
        {
            DBObject obj = explodedObjs[i];
            bool ownershipTransferred = false;
            try
            {
                if (obj is Solid3d s)
                {
                    if (hasTransform)
                        s.TransformBy(wcsTransform);
                    output.Solids.Add(s);
                    ownershipTransferred = true;
                }
                else if (obj is Curve c)
                {
                    if (hasTransform)
                        c.TransformBy(wcsTransform);
                    output.Curves.Add(c);
                    ownershipTransferred = true;
                }
                else if (obj is Entity subEnt && depth < MaxExplodeDepth)
                {
                    ExplodeRecursive(subEnt, wcsTransform, hasTransform, depth + 1, output);
                }
            }
            catch
            {
                // Ignore individual malformed sub-entities
            }
            finally
            {
                if (!ownershipTransferred)
                {
                    try { obj.Dispose(); } catch { }
                }
            }
        }
    }

    /// <summary>
    /// Creates a transient box Solid3d covering [xyBox] expanded by xyTolDu and spanning Z in [zMin, zMax].
    /// Caller MUST dispose the returned Solid3d.
    /// </summary>
    public static Solid3d? CreateProbeBox(Aabb3 xyBox, double zMin, double zMax, double xyTolDu, double minDimDu)
    {
        double lenX = Math.Max((xyBox.Max.X - xyBox.Min.X) + (2.0 * xyTolDu), minDimDu);
        double lenY = Math.Max((xyBox.Max.Y - xyBox.Min.Y) + (2.0 * xyTolDu), minDimDu);
        double lenZ = Math.Max(zMax - zMin, minDimDu);

        double cx = (xyBox.Min.X + xyBox.Max.X) * 0.5;
        double cy = (xyBox.Min.Y + xyBox.Max.Y) * 0.5;
        double cz = (zMin + zMax) * 0.5;

        var probe = new Solid3d();
        try
        {
            probe.CreateBox(lenX, lenY, lenZ);
            probe.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cz)));
            return probe;
        }
        catch
        {
            probe.Dispose();
            return null;
        }
    }

    /// <summary>
    /// Checks whether a probe Solid3d interferes with any Solid3d in a structure's extracted geometry.
    /// </summary>
    public static bool IntersectsAnySolid(Solid3d probe, IReadOnlyList<Solid3d> targetSolids, out bool modelingError)
    {
        modelingError = false;
        for (int i = 0; i < targetSolids.Count; i++)
        {
            Solid3d target = targetSolids[i];
            try
            {
                if (probe.CheckInterference(target))
                    return true;
            }
            catch
            {
                modelingError = true;
            }
        }
        return false;
    }

    /// <summary>
    /// Fallback check when a structural member is displayed in Line/Symbol mode (exploded only to Curves).
    /// Checks whether any curve point lies horizontally under the support footprint and within the Z window.
    /// </summary>
    public static bool MatchesLineModeCurveBelow(
        SupportBottomFootprint footprint,
        IReadOnlyList<Curve> curves,
        double gapTolDu,
        double embedTolDu,
        double lateralSearchRadiusDu,
        out double verticalGapDu)
    {
        verticalGapDu = double.PositiveInfinity;
        var basePt = new Point3d(footprint.BottomCenterWcs.X, footprint.BottomCenterWcs.Y, footprint.MinZ);

        for (int i = 0; i < curves.Count; i++)
        {
            try
            {
                Point3d closest = curves[i].GetClosestPointTo(basePt, extend: false);
                double dx = closest.X - basePt.X;
                double dy = closest.Y - basePt.Y;
                double horizDist = Math.Sqrt((dx * dx) + (dy * dy));
                double halfFootprint = Math.Max(footprint.CombinedBottomAabb.SizeX, footprint.CombinedBottomAabb.SizeY) * 0.5;

                if (horizDist <= halfFootprint + lateralSearchRadiusDu)
                {
                    double gap = footprint.MinZ - closest.Z;
                    if (gap >= -embedTolDu && gap <= gapTolDu + lateralSearchRadiusDu)
                    {
                        if (Math.Abs(gap) < Math.Abs(verticalGapDu))
                            verticalGapDu = gap;
                        return true;
                    }
                }
            }
            catch
            {
                // Skip invalid curves
            }
        }

        return false;
    }

    /// <summary>
    /// Measures the exact downward vertical gap (in drawing units) from support bottom to the nearest
    /// structural solid surface below within maxSearchDepthDu using binary search with CreateBox probes.
    /// Returns null if no structural solid lies beneath the support within maxSearchDepthDu.
    /// </summary>
    public static double? MeasureDownwardGapToSolid(
        IReadOnlyList<Aabb3> bottomBoxes,
        double supMinZ,
        double xyTolDu,
        double minDimDu,
        double maxSearchDepthDu,
        IReadOnlyList<Solid3d> targetSolids)
    {
        // Quick full-column test first: does anything exist in [supMinZ - maxSearchDepthDu, supMinZ]?
        if (!AnyBoxIntersectsZBand(bottomBoxes, supMinZ - maxSearchDepthDu, supMinZ, xyTolDu, minDimDu, targetSolids))
            return null;

        // Binary search smallest depth d in [0, maxSearchDepthDu] where [supMinZ - d, supMinZ] hits the solid
        double lo = 0.0;
        double hi = maxSearchDepthDu;
        for (int iter = 0; iter < 8; iter++)
        {
            double mid = (lo + hi) * 0.5;
            if (AnyBoxIntersectsZBand(bottomBoxes, supMinZ - mid, supMinZ, xyTolDu, minDimDu, targetSolids))
                hi = mid;
            else
                lo = mid;
        }
        return hi;
    }

    private static bool AnyBoxIntersectsZBand(
        IReadOnlyList<Aabb3> bottomBoxes,
        double zMin,
        double zMax,
        double xyTolDu,
        double minDimDu,
        IReadOnlyList<Solid3d> targetSolids)
    {
        for (int i = 0; i < bottomBoxes.Count; i++)
        {
            using Solid3d? probe = CreateProbeBox(bottomBoxes[i], zMin, zMax, xyTolDu, minDimDu);
            if (probe == null) continue;
            if (IntersectsAnySolid(probe, targetSolids, out _))
                return true;
        }
        return false;
    }

    private static bool TryGetSolidAabb(Solid3d solid, out Aabb3 aabb)
    {
        aabb = default;
        try
        {
            Extents3d ext = solid.GeometricExtents;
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

    private static void DisposeCollection(DBObjectCollection col)
    {
        foreach (DBObject obj in col)
        {
            try { obj.Dispose(); } catch { }
        }
    }
}
