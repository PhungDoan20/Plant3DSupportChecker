using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Services;

/// <summary>
/// Renders temporary non-database 3D wireframe box and crosshair markers at clash zones
/// via AutoCAD's TransientManager. All transient drawables are strictly erased and disposed
/// when replaced, cleared, or when the palette/document changes.
/// </summary>
public static class ClashMarkerService
{
    private const int SubDrawingMode = 128;
    private static readonly object SyncRoot = new();
    private static readonly List<Line> ActiveMarkers = new();

    public static bool HasActiveMarkers
    {
        get
        {
            lock (SyncRoot)
            {
                return ActiveMarkers.Count > 0;
            }
        }
    }

    /// <summary>
    /// Clears any previous clash markers and draws a red 3D wireframe box around clashBoxWcs
    /// (expanded to at least minSizeDu on each axis) plus a yellow 3D crosshair through the clash center.
    /// </summary>
    public static void ShowClashBox(Aabb3 clashBoxWcs, double minSizeDu)
    {
        lock (SyncRoot)
        {
            ClearMarkersInternal();

            if (!IsFinite(clashBoxWcs))
                return;

            TransientManager? tm = TryGetTransientManager();
            if (tm == null)
                return;

            double safeMinSize = double.IsFinite(minSizeDu) && minSizeDu > 1e-3 ? minSizeDu : 1e-3;
            Vec3 center = clashBoxWcs.Center;

            double halfX = Math.Max(clashBoxWcs.SizeX * 0.5, safeMinSize * 0.5);
            double halfY = Math.Max(clashBoxWcs.SizeY * 0.5, safeMinSize * 0.5);
            double halfZ = Math.Max(clashBoxWcs.SizeZ * 0.5, safeMinSize * 0.5);

            double minX = center.X - halfX;
            double maxX = center.X + halfX;
            double minY = center.Y - halfY;
            double maxY = center.Y + halfY;
            double minZ = center.Z - halfZ;
            double maxZ = center.Z + halfZ;

            var p000 = new Point3d(minX, minY, minZ);
            var p100 = new Point3d(maxX, minY, minZ);
            var p110 = new Point3d(maxX, maxY, minZ);
            var p010 = new Point3d(minX, maxY, minZ);
            var p001 = new Point3d(minX, minY, maxZ);
            var p101 = new Point3d(maxX, minY, maxZ);
            var p111 = new Point3d(maxX, maxY, maxZ);
            var p011 = new Point3d(minX, maxY, maxZ);

            var lines = new List<Line>(15)
            {
                // 4 bottom edges (Red = ColorIndex 1)
                CreateColoredLine(p000, p100, 1),
                CreateColoredLine(p100, p110, 1),
                CreateColoredLine(p110, p010, 1),
                CreateColoredLine(p010, p000, 1),

                // 4 top edges (Red = ColorIndex 1)
                CreateColoredLine(p001, p101, 1),
                CreateColoredLine(p101, p111, 1),
                CreateColoredLine(p111, p011, 1),
                CreateColoredLine(p011, p001, 1),

                // 4 vertical edges (Red = ColorIndex 1)
                CreateColoredLine(p000, p001, 1),
                CreateColoredLine(p100, p101, 1),
                CreateColoredLine(p110, p111, 1),
                CreateColoredLine(p010, p011, 1)
            };

            // 3 crosshair lines through clash center (Yellow = ColorIndex 2)
            double arm = Math.Max(Math.Max(halfX, Math.Max(halfY, halfZ)) * 1.5, safeMinSize * 0.75);
            lines.Add(CreateColoredLine(
                new Point3d(center.X - arm, center.Y, center.Z),
                new Point3d(center.X + arm, center.Y, center.Z),
                2));
            lines.Add(CreateColoredLine(
                new Point3d(center.X, center.Y - arm, center.Z),
                new Point3d(center.X, center.Y + arm, center.Z),
                2));
            lines.Add(CreateColoredLine(
                new Point3d(center.X, center.Y, center.Z - arm),
                new Point3d(center.X, center.Y, center.Z + arm),
                2));

            var vpNumbers = new IntegerCollection();
            for (int i = 0; i < lines.Count; i++)
            {
                Line line = lines[i];
                try
                {
                    tm.AddTransient(line, TransientDrawingMode.DirectTopmost, SubDrawingMode, vpNumbers);
                    ActiveMarkers.Add(line);
                }
                catch
                {
                    try { line.Dispose(); } catch { }
                }
            }
        }
    }

    /// <summary>
    /// Erases all active transient clash markers from the viewport and disposes all transient Line objects.
    /// </summary>
    public static void ClearMarkers()
    {
        lock (SyncRoot)
        {
            ClearMarkersInternal();
        }
    }

    private static void ClearMarkersInternal()
    {
        if (ActiveMarkers.Count == 0)
            return;

        TransientManager? tm = TryGetTransientManager();
        var vpNumbers = new IntegerCollection();

        for (int i = 0; i < ActiveMarkers.Count; i++)
        {
            Line line = ActiveMarkers[i];
            try
            {
                tm?.EraseTransient(line, vpNumbers);
            }
            catch
            {
                // Ignore if viewport/document has already closed
            }

            try
            {
                line.Dispose();
            }
            catch
            {
            }
        }

        ActiveMarkers.Clear();
    }

    private static Line CreateColoredLine(Point3d start, Point3d end, short colorIndex)
    {
        var line = new Line(start, end)
        {
            ColorIndex = colorIndex
        };
        return line;
    }

    private static TransientManager? TryGetTransientManager()
    {
        try
        {
            return TransientManager.CurrentTransientManager;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsFinite(Aabb3 box)
    {
        return double.IsFinite(box.Min.X) && double.IsFinite(box.Min.Y) && double.IsFinite(box.Min.Z)
            && double.IsFinite(box.Max.X) && double.IsFinite(box.Max.Y) && double.IsFinite(box.Max.Z);
    }
}
