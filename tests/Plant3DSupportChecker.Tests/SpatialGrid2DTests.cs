using System.Collections.Generic;
using Plant3DSupportChecker.Core;
using Xunit;

namespace Plant3DSupportChecker.Tests;

public class SpatialGrid2DTests
{
    [Fact]
    public void QueryXY_FindsLongBeamsAcrossMultipleCells_WithoutDuplicates()
    {
        var grid = new SpatialGrid2D<string>(cellSize: 1000.0);
        grid.Add("Beam_Long", new Aabb3(-2500, 0, 0, 3500, 200, 300));
        grid.Add("Beam_Far", new Aabb3(10000, 10000, 0, 11000, 10200, 300));

        var supportFootprint = new Aabb3(-100, -50, 300, 1500, 250, 500);
        List<string> hits = grid.QueryXY(supportFootprint, marginXY: 5.0);

        Assert.Single(hits);
        Assert.Equal("Beam_Long", hits[0]);
    }

    [Fact]
    public void QueryXY_RespectsMarginXY_AndNegativeCoordinates()
    {
        var grid = new SpatialGrid2D<string>(cellSize: 500.0);
        grid.Add("Beam_Neg", new Aabb3(-1000, -1000, 0, -800, -800, 200));

        var nearSupport = new Aabb3(-795, -900, 200, -700, -850, 400);

        Assert.Empty(grid.QueryXY(nearSupport, marginXY: 2.0));
        Assert.Single(grid.QueryXY(nearSupport, marginXY: 10.0));
    }
}
