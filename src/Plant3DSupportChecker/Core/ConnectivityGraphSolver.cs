using System;
using System.Collections.Generic;

namespace Plant3DSupportChecker.Core;

public sealed class ConnectivityNodeResult
{
    public int NodeIndex { get; init; }
    public bool IsConnected { get; init; }
    public int HopCount { get; init; }
    public int ViaNodeIndex { get; init; }
    public string AnchorFrameName { get; init; } = string.Empty;
    public string AnchorXrefName { get; init; } = string.Empty;
}

/// <summary>
/// Pure-C# multi-source BFS solver that determines whether each auxiliary structure member
/// connects directly to a Frame element (HopCount = 0) or indirectly through a welded/touching
/// chain of other auxiliary structure members (HopCount >= 1).
/// </summary>
public static class ConnectivityGraphSolver
{
    public static ConnectivityNodeResult[] Solve(
        int nodeCount,
        IReadOnlyDictionary<int, (string FrameName, string XrefName)> directFrameSeeds,
        IReadOnlyList<(int U, int V)> auxEdges,
        bool allowIndirectChain)
    {
        if (nodeCount < 0)
            throw new ArgumentOutOfRangeException(nameof(nodeCount), "Node count cannot be negative.");

        if (nodeCount == 0)
            return Array.Empty<ConnectivityNodeResult>();

        var visited = new bool[nodeCount];
        var hopCount = new int[nodeCount];
        var viaNode = new int[nodeCount];
        var anchorFrame = new string[nodeCount];
        var anchorXref = new string[nodeCount];

        for (int i = 0; i < nodeCount; i++)
        {
            hopCount[i] = -1;
            viaNode[i] = -1;
            anchorFrame[i] = string.Empty;
            anchorXref[i] = string.Empty;
        }

        var queue = new Queue<int>();

        if (directFrameSeeds != null && directFrameSeeds.Count > 0)
        {
            // Sort seed indices ascending for deterministic shortest-path tie-breaking.
            var sortedSeeds = new List<int>(directFrameSeeds.Count);
            foreach (int key in directFrameSeeds.Keys)
            {
                if (key >= 0 && key < nodeCount)
                    sortedSeeds.Add(key);
            }
            sortedSeeds.Sort();

            for (int i = 0; i < sortedSeeds.Count; i++)
            {
                int seed = sortedSeeds[i];
                if (visited[seed])
                    continue;

                (string frameName, string xrefName) = directFrameSeeds[seed];
                visited[seed] = true;
                hopCount[seed] = 0;
                viaNode[seed] = -1;
                anchorFrame[seed] = frameName ?? string.Empty;
                anchorXref[seed] = xrefName ?? string.Empty;
                queue.Enqueue(seed);
            }
        }

        if (allowIndirectChain && auxEdges != null && auxEdges.Count > 0 && queue.Count > 0)
        {
            var adjacency = new List<int>?[nodeCount];
            for (int i = 0; i < auxEdges.Count; i++)
            {
                (int u, int v) = auxEdges[i];
                if (u < 0 || u >= nodeCount || v < 0 || v >= nodeCount || u == v)
                    continue;

                (adjacency[u] ??= new List<int>()).Add(v);
                (adjacency[v] ??= new List<int>()).Add(u);
            }

            for (int i = 0; i < nodeCount; i++)
            {
                adjacency[i]?.Sort();
            }

            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                List<int>? neighbors = adjacency[current];
                if (neighbors == null)
                    continue;

                int nextHop = hopCount[current] + 1;
                for (int i = 0; i < neighbors.Count; i++)
                {
                    int next = neighbors[i];
                    if (visited[next])
                        continue;

                    visited[next] = true;
                    hopCount[next] = nextHop;
                    viaNode[next] = current;
                    anchorFrame[next] = anchorFrame[current];
                    anchorXref[next] = anchorXref[current];
                    queue.Enqueue(next);
                }
            }
        }

        var results = new ConnectivityNodeResult[nodeCount];
        for (int i = 0; i < nodeCount; i++)
        {
            results[i] = new ConnectivityNodeResult
            {
                NodeIndex = i,
                IsConnected = visited[i],
                HopCount = hopCount[i],
                ViaNodeIndex = viaNode[i],
                AnchorFrameName = anchorFrame[i],
                AnchorXrefName = anchorXref[i]
            };
        }

        return results;
    }
}
