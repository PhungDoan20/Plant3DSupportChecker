using System;
using System.Collections.Generic;
using Plant3DSupportChecker.Core;
using Xunit;

namespace Plant3DSupportChecker.Tests;

public class FrameConnectivityAndClashTests
{
    [Fact]
    public void Solve_DirectSeedOnly_ReturnsHopZeroAndNoViaNode()
    {
        var seeds = new Dictionary<int, (string FrameName, string XrefName)>
        {
            [0] = ("COL_H300", "FRAME-MAIN")
        };

        ConnectivityNodeResult[] results = ConnectivityGraphSolver.Solve(
            nodeCount: 2,
            directFrameSeeds: seeds,
            auxEdges: Array.Empty<(int U, int V)>(),
            allowIndirectChain: true);

        Assert.Equal(2, results.Length);

        Assert.True(results[0].IsConnected);
        Assert.Equal(0, results[0].HopCount);
        Assert.Equal(-1, results[0].ViaNodeIndex);
        Assert.Equal("COL_H300", results[0].AnchorFrameName);
        Assert.Equal("FRAME-MAIN", results[0].AnchorXrefName);

        Assert.False(results[1].IsConnected);
        Assert.Equal(-1, results[1].HopCount);
        Assert.Equal(-1, results[1].ViaNodeIndex);
        Assert.Equal(string.Empty, results[1].AnchorFrameName);
        Assert.Equal(string.Empty, results[1].AnchorXrefName);
    }

    [Fact]
    public void Solve_MultiHopHFrame_PropagatesHopsAndAnchorInfoAlongChain()
    {
        // H-frame + cantilever:
        //   Node 0 (left post) -> direct to FRAME-A
        //   Node 1 (right post) -> direct to FRAME-B
        //   Node 2 (crossbeam) welded to Node 0 and Node 1 (1 hop, tie-breaks to Node 0)
        //   Node 3 (secondary strut) welded to Node 2 (2 hops via Node 2)
        //   Node 4 (brace) welded to Node 3 (3 hops via Node 3)
        var seeds = new Dictionary<int, (string FrameName, string XrefName)>
        {
            [0] = ("BEAM-L", "XREF-FRAME-A"),
            [1] = ("BEAM-R", "XREF-FRAME-B")
        };
        var edges = new List<(int U, int V)>
        {
            (0, 2),
            (1, 2),
            (2, 3),
            (3, 4)
        };

        ConnectivityNodeResult[] results = ConnectivityGraphSolver.Solve(
            nodeCount: 5,
            directFrameSeeds: seeds,
            auxEdges: edges,
            allowIndirectChain: true);

        Assert.True(results[0].IsConnected);
        Assert.Equal(0, results[0].HopCount);

        Assert.True(results[1].IsConnected);
        Assert.Equal(0, results[1].HopCount);

        Assert.True(results[2].IsConnected);
        Assert.Equal(1, results[2].HopCount);
        Assert.Equal(0, results[2].ViaNodeIndex);
        Assert.Equal("BEAM-L", results[2].AnchorFrameName);
        Assert.Equal("XREF-FRAME-A", results[2].AnchorXrefName);

        Assert.True(results[3].IsConnected);
        Assert.Equal(2, results[3].HopCount);
        Assert.Equal(2, results[3].ViaNodeIndex);
        Assert.Equal("BEAM-L", results[3].AnchorFrameName);

        Assert.True(results[4].IsConnected);
        Assert.Equal(3, results[4].HopCount);
        Assert.Equal(3, results[4].ViaNodeIndex);
        Assert.Equal("XREF-FRAME-A", results[4].AnchorXrefName);
    }

    [Fact]
    public void Solve_DisconnectedIsland_RemainsDisconnectedWithoutInfiniteLoop()
    {
        // Component 1: Node 0 (direct) -- Node 1
        // Component 2 (floating island): Node 2 -- Node 3 -- Node 4 -- Node 2 (cycle)
        var seeds = new Dictionary<int, (string FrameName, string XrefName)>
        {
            [0] = ("MAIN-COL", "FRAME-01")
        };
        var edges = new List<(int U, int V)>
        {
            (0, 1),
            (2, 3),
            (3, 4),
            (4, 2)
        };

        ConnectivityNodeResult[] results = ConnectivityGraphSolver.Solve(
            nodeCount: 5,
            directFrameSeeds: seeds,
            auxEdges: edges,
            allowIndirectChain: true);

        Assert.True(results[0].IsConnected);
        Assert.True(results[1].IsConnected);
        Assert.Equal(1, results[1].HopCount);

        for (int i = 2; i <= 4; i++)
        {
            Assert.False(results[i].IsConnected);
            Assert.Equal(-1, results[i].HopCount);
            Assert.Equal(-1, results[i].ViaNodeIndex);
            Assert.Equal(string.Empty, results[i].AnchorFrameName);
            Assert.Equal(string.Empty, results[i].AnchorXrefName);
        }
    }

    [Fact]
    public void Solve_ClosedCycleAttachedToFrame_FindsShortestHopCountCleanly()
    {
        // Closed square frame: 0 -- 1 -- 2 -- 3 -- 0, with Node 0 touching Frame.
        // Expected hops: 0 -> 0, 1 -> 1 (via 0), 3 -> 1 (via 0), 2 -> 2 (via 1).
        var seeds = new Dictionary<int, (string FrameName, string XrefName)>
        {
            [0] = ("FRAME-BEAM", "XREF-MAIN")
        };
        var edges = new List<(int U, int V)>
        {
            (0, 1),
            (1, 2),
            (2, 3),
            (3, 0),
            (1, 1), // self-loop should be ignored
            (0, 1)  // duplicate edge should be ignored
        };

        ConnectivityNodeResult[] results = ConnectivityGraphSolver.Solve(
            nodeCount: 4,
            directFrameSeeds: seeds,
            auxEdges: edges,
            allowIndirectChain: true);

        Assert.Equal(0, results[0].HopCount);
        Assert.Equal(1, results[1].HopCount);
        Assert.Equal(0, results[1].ViaNodeIndex);
        Assert.Equal(1, results[3].HopCount);
        Assert.Equal(0, results[3].ViaNodeIndex);
        Assert.Equal(2, results[2].HopCount);
        Assert.Equal(1, results[2].ViaNodeIndex);
        Assert.All(results, r => Assert.True(r.IsConnected));
    }

    [Fact]
    public void Solve_AllowIndirectChainFalse_MarksIndirectNeighborsDisconnected()
    {
        var seeds = new Dictionary<int, (string FrameName, string XrefName)>
        {
            [0] = ("COL-01", "FRAME-XREF")
        };
        var edges = new List<(int U, int V)>
        {
            (0, 1),
            (1, 2)
        };

        ConnectivityNodeResult[] results = ConnectivityGraphSolver.Solve(
            nodeCount: 3,
            directFrameSeeds: seeds,
            auxEdges: edges,
            allowIndirectChain: false);

        Assert.True(results[0].IsConnected);
        Assert.Equal(0, results[0].HopCount);

        Assert.False(results[1].IsConnected);
        Assert.Equal(-1, results[1].HopCount);
        Assert.Equal(-1, results[1].ViaNodeIndex);

        Assert.False(results[2].IsConnected);
        Assert.Equal(-1, results[2].HopCount);
        Assert.Equal(-1, results[2].ViaNodeIndex);
    }

    [Fact]
    public void Solve_EdgeCases_EmptyAndOutOfRangeIndicesHandledSafely()
    {
        Assert.Empty(ConnectivityGraphSolver.Solve(
            0,
            new Dictionary<int, (string, string)>(),
            Array.Empty<(int, int)>(),
            allowIndirectChain: true));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ConnectivityGraphSolver.Solve(
                -1,
                new Dictionary<int, (string, string)>(),
                Array.Empty<(int, int)>(),
                allowIndirectChain: true));

        var seeds = new Dictionary<int, (string FrameName, string XrefName)>
        {
            [-1] = ("BAD", "BAD"),
            [99] = ("BAD", "BAD"),
            [0] = ("GOOD", "XREF")
        };
        var edges = new List<(int U, int V)>
        {
            (-1, 0),
            (0, 99),
            (0, 1)
        };

        ConnectivityNodeResult[] results = ConnectivityGraphSolver.Solve(2, seeds, edges, allowIndirectChain: true);
        Assert.True(results[0].IsConnected);
        Assert.True(results[1].IsConnected);
        Assert.Equal(1, results[1].HopCount);
    }

    [Theory]
    [InlineData(5.0, 250.0, 2.0, 10.0, PairContactKind.HardClash)]      // Deep penetration + substantial volume -> HardClash
    [InlineData(2.01, 10.0, 2.0, 10.0, PairContactKind.HardClash)]      // Just above clash tolerance + meets min volume -> HardClash
    [InlineData(2.0, 500.0, 2.0, 10.0, PairContactKind.TouchingOrNear)] // Exactly at tolerance boundary -> not HardClash
    [InlineData(0.0, 0.0, 2.0, 10.0, PairContactKind.TouchingOrNear)]   // Flush face-to-face touch -> TouchingOrNear
    [InlineData(0.2, 1.5, 2.0, 10.0, PairContactKind.TouchingOrNear)]   // Minor weld overlap -> TouchingOrNear
    [InlineData(1.5, 500.0, 2.0, 10.0, PairContactKind.TouchingOrNear)] // Thin overlap within clash tolerance -> TouchingOrNear
    [InlineData(5.0, 3.5, 2.0, 10.0, PairContactKind.TouchingOrNear)]   // Modeling sliver below minClashVolumeMm3 -> TouchingOrNear
    [InlineData(0.0, 0.0, 0.0, 0.0, PairContactKind.TouchingOrNear)]    // Zero penetration even at zero tolerance -> TouchingOrNear
    [InlineData(double.NaN, 100.0, 2.0, 10.0, PairContactKind.TouchingOrNear)]
    [InlineData(5.0, double.NaN, 2.0, 10.0, PairContactKind.TouchingOrNear)]
    public void ClassifyInterference_DistinguishesHardClashFromFlushTouchAndNoise(
        double penetrationDepthMm,
        double clashVolumeMm3,
        double clashToleranceMm,
        double minClashVolumeMm3,
        PairContactKind expected)
    {
        PairContactKind actual = CheckPolicy.ClassifyInterference(
            penetrationDepthMm,
            clashVolumeMm3,
            clashToleranceMm,
            minClashVolumeMm3);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(1.0, DrawingLengthUnit.Millimeters, 1.0)]
    [InlineData(1.0, DrawingLengthUnit.Centimeters, 1000.0)]
    [InlineData(1.0, DrawingLengthUnit.Meters, 1_000_000_000.0)]
    [InlineData(1.0, DrawingLengthUnit.Inches, 16387.064)]
    public void DrawingVolumeToCubicMillimeters_ConvertsAccurately(
        double volDu3,
        DrawingLengthUnit unit,
        double expectedMm3)
    {
        double actual = CheckPolicy.DrawingVolumeToCubicMillimeters(volDu3, unit);
        Assert.Equal(expectedMm3, actual, 3);
    }
}
