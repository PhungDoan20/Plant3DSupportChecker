using System;
using System.Collections.Generic;
using Plant3DSupportChecker.Core;
using Xunit;

namespace Plant3DSupportChecker.Tests;

public class GeometryAndPolicyTests
{
    [Fact]
    public void TransformAabb_90DegreeRotationZ_WithTranslation_RecomputesAll8CornersCorrectly()
    {
        // Local beam along X: [0..1000, -50..50, 0..200]
        var local = new Aabb3(0, -50, 0, 1000, 50, 200);

        // Rotate +90 deg around Z and translate by (500, 200, 3000)
        // x' = -y + 500, y' = x + 200, z' = z + 3000
        double[] m =
        {
            0, -1, 0, 500,
            1,  0, 0, 200,
            0,  0, 1, 3000,
            0,  0, 0, 1
        };

        Aabb3 world = Aabb3.TransformByRowMajor4x4(local, m);

        Assert.Equal(450, world.Min.X, 6);
        Assert.Equal(550, world.Max.X, 6);
        Assert.Equal(200, world.Min.Y, 6);
        Assert.Equal(1200, world.Max.Y, 6);
        Assert.Equal(3000, world.Min.Z, 6);
        Assert.Equal(3200, world.Max.Z, 6);
    }

    [Fact]
    public void TransformAabb_45DegreeRotation_ExpandsWorldBoundsProperly()
    {
        var local = new Aabb3(-100, -100, 0, 100, 100, 50);
        double c = Math.Cos(Math.PI / 4.0);
        double s = Math.Sin(Math.PI / 4.0);
        double[] m =
        {
            c, -s, 0, 0,
            s,  c, 0, 0,
            0,  0, 1, 0,
            0,  0, 0, 1
        };

        Aabb3 world = Aabb3.TransformByRowMajor4x4(local, m);
        double expectedHalf = 100.0 * Math.Sqrt(2.0);

        Assert.Equal(-expectedHalf, world.Min.X, 5);
        Assert.Equal(expectedHalf, world.Max.X, 5);
        Assert.Equal(-expectedHalf, world.Min.Y, 5);
        Assert.Equal(expectedHalf, world.Max.Y, 5);
    }

    [Theory]
    [InlineData(1000.0, 800.0, 1000.0, 10.0, 25.0, true)]   // Flush resting on top
    [InlineData(1008.0, 800.0, 1000.0, 10.0, 25.0, true)]   // 8mm gap within 10mm tolerance
    [InlineData(1015.0, 800.0, 1000.0, 10.0, 25.0, false)]  // 15mm floating > 10mm tolerance
    [InlineData(985.0,  800.0, 1000.0, 10.0, 25.0, true)]   // 15mm embedded within 25mm embed tolerance
    [InlineData(1000.0, 1050.0, 1250.0, 10.0, 25.0, false)] // Beam is ABOVE support (hanger beam, not supporting from below)
    [InlineData(1000.0, 500.0, 700.0, 10.0, 25.0, false)]   // Beam far below
    public void IsWithinDownwardZWindow_ClassifiesAllRestingCasesAccurately(
        double supportMinZ,
        double structMinZ,
        double structMaxZ,
        double gapTol,
        double embedTol,
        bool expected)
    {
        bool actual = CheckPolicy.IsWithinDownwardZWindow(
            supportMinZ, structMinZ, structMaxZ, gapTol, embedTol);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(25.4, DrawingLengthUnit.Inches, 1.0)]
    [InlineData(304.8, DrawingLengthUnit.Feet, 1.0)]
    [InlineData(1000.0, DrawingLengthUnit.Meters, 1.0)]
    [InlineData(10.0, DrawingLengthUnit.Centimeters, 1.0)]
    [InlineData(15.0, DrawingLengthUnit.Millimeters, 15.0)]
    public void UnitConversion_RoundTripsAccurately(double mm, DrawingLengthUnit unit, double expectedDu)
    {
        double du = CheckPolicy.MillimetersToDrawingUnits(mm, unit);
        Assert.Equal(expectedDu, du, 6);

        double backMm = CheckPolicy.DrawingUnitsToMillimeters(du, unit);
        Assert.Equal(mm, backMm, 6);
    }

    [Fact]
    public void IsPointInPolygon2D_HandlesRectangleClipBoundary()
    {
        var rect = new List<(double X, double Y)>
        {
            (0, 0), (1000, 0), (1000, 500), (0, 500)
        };

        Assert.True(CheckPolicy.IsPointInPolygon2D(500, 250, rect));
        Assert.False(CheckPolicy.IsPointInPolygon2D(1200, 250, rect));
        Assert.False(CheckPolicy.IsPointInPolygon2D(-10, 250, rect));
    }
}
