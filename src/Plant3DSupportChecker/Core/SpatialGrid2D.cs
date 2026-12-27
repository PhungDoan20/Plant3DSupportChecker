using System;
using System.Collections.Generic;

namespace Plant3DSupportChecker.Core;

/// <summary>
/// 2D XY spatial hash grid for fast broad-phase lookup of structural candidates beneath a support.
/// </summary>
public sealed class SpatialGrid2D<T>
{
    private readonly double _cellSize;
    private readonly Dictionary<(int, int), List<int>> _cells = new();
    private readonly List<(T Item, Aabb3 Bounds)> _items = new();

    public SpatialGrid2D(double cellSize)
    {
        if (cellSize <= 0 || double.IsNaN(cellSize) || double.IsInfinity(cellSize))
            throw new ArgumentOutOfRangeException(nameof(cellSize), "Cell size must be a positive finite number.");

        _cellSize = cellSize;
    }

    public int Count => _items.Count;

    public void Add(T item, Aabb3 bounds)
    {
        int index = _items.Count;
        _items.Add((item, bounds));

        int minCx = ToCell(bounds.Min.X);
        int maxCx = ToCell(bounds.Max.X);
        int minCy = ToCell(bounds.Min.Y);
        int maxCy = ToCell(bounds.Max.Y);

        // Guard against absurdly huge bounding boxes flooding millions of cells
        const int maxSpan = 200;
        if ((long)(maxCx - minCx + 1) * (maxCy - minCy + 1) > maxSpan * maxSpan)
        {
            // Store in sentinel overflow bucket
            AddToCell((int.MinValue, int.MinValue), index);
            return;
        }

        for (int cx = minCx; cx <= maxCx; cx++)
        {
            for (int cy = minCy; cy <= maxCy; cy++)
            {
                AddToCell((cx, cy), index);
            }
        }
    }

    public List<T> QueryXY(Aabb3 queryBounds, double marginXY = 0.0)
    {
        Aabb3 expanded = queryBounds.ExpandXY(marginXY);
        int minCx = ToCell(expanded.Min.X);
        int maxCx = ToCell(expanded.Max.X);
        int minCy = ToCell(expanded.Min.Y);
        int maxCy = ToCell(expanded.Max.Y);

        var visited = new HashSet<int>();
        var results = new List<T>();

        void InspectBucket((int, int) key)
        {
            if (!_cells.TryGetValue(key, out List<int>? list))
                return;

            for (int i = 0; i < list.Count; i++)
            {
                int idx = list[i];
                if (!visited.Add(idx))
                    continue;

                var entry = _items[idx];
                if (entry.Bounds.OverlapsXY(queryBounds, marginXY))
                {
                    results.Add(entry.Item);
                }
            }
        }

        InspectBucket((int.MinValue, int.MinValue));

        for (int cx = minCx; cx <= maxCx; cx++)
        {
            for (int cy = minCy; cy <= maxCy; cy++)
            {
                InspectBucket((cx, cy));
            }
        }

        return results;
    }

    private void AddToCell((int, int) key, int index)
    {
        if (!_cells.TryGetValue(key, out List<int>? list))
        {
            list = new List<int>(4);
            _cells[key] = list;
        }
        list.Add(index);
    }

    private int ToCell(double coord) => (int)Math.Floor(coord / _cellSize);
}
