using System;
using System.Collections.Generic;

namespace Plant3DSupportChecker.Core;

public enum DrawingLengthUnit
{
    Millimeters,
    Centimeters,
    Meters,
    Inches,
    Feet
}

public enum PairContactKind
{
    None,
    TouchingOrNear,
    HardClash
}

/// <summary>
/// Pure math & tolerance rules for downward (-Z) support-on-structure validation.
/// </summary>
public static class CheckPolicy
{
    /// <summary>
    /// Returns how many drawing units correspond to 1 millimeter.
    /// </summary>
    public static double MillimetersToDrawingUnits(double mm, DrawingLengthUnit unit)
    {
        return unit switch
        {
            DrawingLengthUnit.Millimeters => mm,
            DrawingLengthUnit.Centimeters => mm / 10.0,
            DrawingLengthUnit.Meters => mm / 1000.0,
            DrawingLengthUnit.Inches => mm / 25.4,
            DrawingLengthUnit.Feet => mm / 304.8,
            _ => mm
        };
    }

    /// <summary>
    /// Converts a length in drawing units to millimeters.
    /// </summary>
    public static double DrawingUnitsToMillimeters(double drawingUnits, DrawingLengthUnit unit)
    {
        return unit switch
        {
            DrawingLengthUnit.Millimeters => drawingUnits,
            DrawingLengthUnit.Centimeters => drawingUnits * 10.0,
            DrawingLengthUnit.Meters => drawingUnits * 1000.0,
            DrawingLengthUnit.Inches => drawingUnits * 25.4,
            DrawingLengthUnit.Feet => drawingUnits * 304.8,
            _ => drawingUnits
        };
    }

    /// <summary>
    /// Broad-phase Z-window check: a structure can support a pipe support from below (-Z)
    /// only if its vertical extent intersects [supportMinZ - gapTol, supportMinZ + embedTol].
    /// Structures completely above (structMinZ > supportMinZ + embedTol) or completely too far
    /// below (structMaxZ < supportMinZ - gapTol) are rejected.
    /// </summary>
    public static bool IsWithinDownwardZWindow(
        double supportMinZ,
        double structMinZ,
        double structMaxZ,
        double gapTolerance,
        double embedTolerance)
    {
        double windowMinZ = supportMinZ - Math.Max(0.0, gapTolerance);
        double windowMaxZ = supportMinZ + Math.Max(0.0, embedTolerance);
        return structMaxZ >= windowMinZ && structMinZ <= windowMaxZ;
    }

    /// <summary>
    /// Computes vertical gap from support bottom to structure top:
    /// positive = support floating above structure, 0 = flush contact, negative = embedded/overlapping.
    /// </summary>
    public static double ComputeVerticalGap(double supportMinZ, double structTopZ)
    {
        return supportMinZ - structTopZ;
    }

    /// <summary>
    /// Builds the Z-band [probeMinZ, probeMaxZ] for the downward contact probe beneath a support's base.
    /// </summary>
    public static (double ProbeMinZ, double ProbeMaxZ) BuildDownwardProbeZBand(
        double supportMinZ,
        double gapTolerance,
        double embedTolerance,
        double minimumThickness = 1e-3)
    {
        double zMin = supportMinZ - Math.Max(0.0, gapTolerance);
        double zMax = supportMinZ + Math.Max(0.0, embedTolerance);
        if (zMax - zMin < minimumThickness)
        {
            double half = minimumThickness * 0.5;
            zMin = supportMinZ - half;
            zMax = supportMinZ + half;
        }
        return (zMin, zMax);
    }

    /// <summary>
    /// 2D point-in-polygon ray casting test (used for XCLIP SpatialFilter boundary validation).
    /// </summary>
    public static bool IsPointInPolygon2D(double px, double py, IReadOnlyList<(double X, double Y)> polygon)
    {
        if (polygon == null || polygon.Count < 3)
            return true;

        bool inside = false;
        int n = polygon.Count;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            double xi = polygon[i].X, yi = polygon[i].Y;
            double xj = polygon[j].X, yj = polygon[j].Y;

            bool intersect = ((yi > py) != (yj > py))
                && (px < ((xj - xi) * (py - yi) / ((yj - yi) + 1e-18)) + xi);

            if (intersect)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>
    /// Converts a volume in cubic drawing units to cubic millimeters (mm^3).
    /// </summary>
    public static double DrawingVolumeToCubicMillimeters(double volumeDrawingUnitsCubed, DrawingLengthUnit unit)
    {
        double scaleMmPerDu = DrawingUnitsToMillimeters(1.0, unit);
        return volumeDrawingUnitsCubed * scaleMmPerDu * scaleMmPerDu * scaleMmPerDu;
    }

    /// <summary>
    /// Classifies a detected Solid3d interference between an auxiliary structure and a Frame element
    /// into either a true HardClash (penetration exceeds clashToleranceMm and intersection volume
    /// meets minClashVolumeMm3) or TouchingOrNear (flush weld/contact or negligible modeling sliver).
    /// </summary>
    public static PairContactKind ClassifyInterference(
        double penetrationDepthMm,
        double clashVolumeMm3,
        double clashToleranceMm,
        double minClashVolumeMm3 = 10.0)
    {
        if (!double.IsFinite(penetrationDepthMm) || !double.IsFinite(clashVolumeMm3))
            return PairContactKind.TouchingOrNear;

        double safeClashTol = double.IsFinite(clashToleranceMm) ? Math.Max(0.0, clashToleranceMm) : 0.0;
        double safeMinVol = double.IsFinite(minClashVolumeMm3) ? Math.Max(0.0, minClashVolumeMm3) : 0.0;

        if (penetrationDepthMm > safeClashTol && clashVolumeMm3 >= safeMinVol)
            return PairContactKind.HardClash;

        return PairContactKind.TouchingOrNear;
    }
}
