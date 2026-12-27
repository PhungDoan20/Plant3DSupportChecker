using System;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Services;

/// <summary>
/// Navigates the active 3D viewport to a flagged Pipe Support while preserving the current
/// 3D ViewDirection, ViewTwist, and Perspective mode, and selects it for immediate editing.
/// </summary>
public static class ViewNavigationService
{
    public static bool ZoomAndSelectSupport(Document doc, ObjectId supportId, out string statusMessage)
    {
        statusMessage = string.Empty;
        if (doc == null)
        {
            statusMessage = "Không có bản vẽ nào đang mở.";
            return false;
        }

        if (supportId.IsNull || supportId.IsErased)
        {
            statusMessage = "Support không còn tồn tại trong bản vẽ (đã bị xóa).";
            return false;
        }

        try
        {
            using (doc.LockDocument())
            {
                Database db = doc.Database;
                Editor ed = doc.Editor;
                DrawingLengthUnit unit = UnitConversionService.DetectDrawingUnit(db);
                double minSpanDu = UnitConversionService.MmToDu(1500.0, unit);

                Extents3d ext;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    if (tr.GetObject(supportId, OpenMode.ForRead, false) is not Entity ent || ent.IsErased)
                    {
                        statusMessage = "Support đã bị xóa hoặc không thể đọc.";
                        return false;
                    }

                    ext = ent.GeometricExtents;
                    tr.Commit();
                }

                ZoomToExtentsPreserving3DView(ed, ext, marginFactor: 3.5, minSpanDu);

                ed.SetImpliedSelection(new[] { supportId });
                ed.UpdateScreen();

                try
                {
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                }
                catch
                {
                    // Non-fatal if AutoCAD window cannot take focus
                }

                statusMessage = "Đã Zoom & Select đến Support.";
                return true;
            }
        }
        catch (Exception ex)
        {
            statusMessage = $"Lỗi khi Zoom & Select: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Zooms the active 3D viewport to any ModelSpace entity (Structure, Support, Solid3d)
    /// while preserving current 3D view orientation, and selects it.
    /// </summary>
    public static bool ZoomAndSelectEntity(Document doc, ObjectId entityId, out string statusMessage)
    {
        statusMessage = string.Empty;
        if (doc == null)
        {
            statusMessage = "Không có bản vẽ nào đang mở.";
            return false;
        }

        if (entityId.IsNull || entityId.IsErased)
        {
            statusMessage = "Đối tượng không còn tồn tại trong bản vẽ (đã bị xóa).";
            return false;
        }

        try
        {
            using (doc.LockDocument())
            {
                Database db = doc.Database;
                Editor ed = doc.Editor;
                DrawingLengthUnit unit = UnitConversionService.DetectDrawingUnit(db);
                double minSpanDu = UnitConversionService.MmToDu(1500.0, unit);

                Extents3d ext;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    if (tr.GetObject(entityId, OpenMode.ForRead, false) is not Entity ent || ent.IsErased)
                    {
                        statusMessage = "Đối tượng đã bị xóa hoặc không thể đọc.";
                        return false;
                    }

                    ext = ent.GeometricExtents;
                    tr.Commit();
                }

                ZoomToExtentsPreserving3DView(ed, ext, marginFactor: 3.5, minSpanDu);

                ed.SetImpliedSelection(new[] { entityId });
                ed.UpdateScreen();

                try
                {
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                }
                catch
                {
                    // Non-fatal if AutoCAD window cannot take focus
                }

                statusMessage = "Đã Zoom & Select đến đối tượng.";
                return true;
            }
        }
        catch (Exception ex)
        {
            statusMessage = $"Lỗi khi Zoom & Select: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Zooms the active 3D viewport directly to a 3D clash zone (preserving 3D ViewDirection/ViewTwist/Perspective
    /// with 3.5x margin and 800mm minimum span), selects the clashing auxiliary structure, and optionally
    /// displays a temporary 3D wireframe box & crosshair marker via ClashMarkerService.
    /// </summary>
    public static bool ZoomToClashZone(
        Document doc,
        ObjectId structureId,
        Aabb3 clashBoxWcs,
        bool show3DMarker,
        out string statusMessage)
    {
        statusMessage = string.Empty;
        if (doc == null)
        {
            statusMessage = "Không có bản vẽ nào đang mở.";
            return false;
        }

        try
        {
            using (doc.LockDocument())
            {
                Database db = doc.Database;
                Editor ed = doc.Editor;
                DrawingLengthUnit unit = UnitConversionService.DetectDrawingUnit(db);
                double minSpanDu = UnitConversionService.MmToDu(800.0, unit);
                double minMarkerSizeDu = UnitConversionService.MmToDu(50.0, unit);

                bool structureValid = false;
                Extents3d? fallbackStructExt = null;

                if (!structureId.IsNull && !structureId.IsErased)
                {
                    using Transaction tr = db.TransactionManager.StartTransaction();
                    if (tr.GetObject(structureId, OpenMode.ForRead, false) is Entity ent && !ent.IsErased)
                    {
                        structureValid = true;
                        try { fallbackStructExt = ent.GeometricExtents; } catch { }
                    }
                    tr.Commit();
                }

                bool hasValidClashBox = IsFiniteAabb(clashBoxWcs);
                Extents3d targetExt;
                Aabb3 markerBox;

                if (hasValidClashBox)
                {
                    targetExt = new Extents3d(
                        new Point3d(clashBoxWcs.Min.X, clashBoxWcs.Min.Y, clashBoxWcs.Min.Z),
                        new Point3d(clashBoxWcs.Max.X, clashBoxWcs.Max.Y, clashBoxWcs.Max.Z));
                    markerBox = clashBoxWcs;
                }
                else if (fallbackStructExt.HasValue)
                {
                    targetExt = fallbackStructExt.Value;
                    markerBox = new Aabb3(
                        targetExt.MinPoint.X, targetExt.MinPoint.Y, targetExt.MinPoint.Z,
                        targetExt.MaxPoint.X, targetExt.MaxPoint.Y, targetExt.MaxPoint.Z);
                }
                else
                {
                    statusMessage = "Không có tọa độ vùng va chạm hợp lệ và thanh Structure đã bị xóa.";
                    return false;
                }

                ZoomToExtentsPreserving3DView(ed, targetExt, marginFactor: 3.5, minSpanDu);

                if (structureValid)
                {
                    ed.SetImpliedSelection(new[] { structureId });
                }

                if (show3DMarker)
                {
                    ClashMarkerService.ShowClashBox(markerBox, minMarkerSizeDu);
                }
                else
                {
                    ClashMarkerService.ClearMarkers();
                }

                ed.UpdateScreen();

                try
                {
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                }
                catch
                {
                    // Non-fatal if AutoCAD window cannot take focus
                }

                statusMessage = structureValid
                    ? "Đã Zoom đến vùng va chạm và chọn thanh Structure."
                    : "Đã Zoom đến vùng va chạm (thanh Structure gốc không còn trong bản vẽ).";
                return true;
            }
        }
        catch (Exception ex)
        {
            statusMessage = $"Lỗi khi Zoom vùng va chạm: {ex.Message}";
            return false;
        }
    }

    private static bool IsFiniteAabb(Aabb3 box)
    {
        return double.IsFinite(box.Min.X) && double.IsFinite(box.Min.Y) && double.IsFinite(box.Min.Z)
            && double.IsFinite(box.Max.X) && double.IsFinite(box.Max.Y) && double.IsFinite(box.Max.Z)
            && (box.SizeX > 0.0 || box.SizeY > 0.0 || box.SizeZ > 0.0
                || box.Min.X != 0.0 || box.Min.Y != 0.0 || box.Min.Z != 0.0);
    }

    private static void ZoomToExtentsPreserving3DView(
        Editor ed,
        Extents3d wcsExtents,
        double marginFactor,
        double minSpanDu)
    {
        using ViewTableRecord view = ed.GetCurrentView();

        Point3d centerWcs = new(
            (wcsExtents.MinPoint.X + wcsExtents.MaxPoint.X) * 0.5,
            (wcsExtents.MinPoint.Y + wcsExtents.MaxPoint.Y) * 0.5,
            (wcsExtents.MinPoint.Z + wcsExtents.MaxPoint.Z) * 0.5);

        // Preserve user's 3D view direction, twist, and perspective state
        Vector3d viewDir = view.ViewDirection;
        if (viewDir.Length < 1e-9)
            viewDir = Vector3d.ZAxis;
        else
            viewDir = viewDir.GetNormal();

        // Build orthonormal DCS basis (X right, Y up, Z towards viewer)
        Vector3d worldUp = Math.Abs(viewDir.DotProduct(Vector3d.ZAxis)) > 0.999
            ? Vector3d.YAxis
            : Vector3d.ZAxis;
        Vector3d xAxis = worldUp.CrossProduct(viewDir).GetNormal();
        Vector3d yAxis = viewDir.CrossProduct(xAxis).GetNormal();

        if (Math.Abs(view.ViewTwist) > 1e-9)
        {
            Matrix3d twistMat = Matrix3d.Rotation(-view.ViewTwist, viewDir, Point3d.Origin);
            xAxis = xAxis.TransformBy(twistMat);
            yAxis = yAxis.TransformBy(twistMat);
        }

        Point3d[] corners =
        {
            new(wcsExtents.MinPoint.X, wcsExtents.MinPoint.Y, wcsExtents.MinPoint.Z),
            new(wcsExtents.MaxPoint.X, wcsExtents.MinPoint.Y, wcsExtents.MinPoint.Z),
            new(wcsExtents.MinPoint.X, wcsExtents.MaxPoint.Y, wcsExtents.MinPoint.Z),
            new(wcsExtents.MaxPoint.X, wcsExtents.MaxPoint.Y, wcsExtents.MinPoint.Z),
            new(wcsExtents.MinPoint.X, wcsExtents.MinPoint.Y, wcsExtents.MaxPoint.Z),
            new(wcsExtents.MaxPoint.X, wcsExtents.MinPoint.Y, wcsExtents.MaxPoint.Z),
            new(wcsExtents.MinPoint.X, wcsExtents.MaxPoint.Y, wcsExtents.MaxPoint.Z),
            new(wcsExtents.MaxPoint.X, wcsExtents.MaxPoint.Y, wcsExtents.MaxPoint.Z)
        };

        double minU = double.PositiveInfinity, maxU = double.NegativeInfinity;
        double minV = double.PositiveInfinity, maxV = double.NegativeInfinity;

        for (int i = 0; i < corners.Length; i++)
        {
            Vector3d rel = corners[i] - centerWcs;
            double u = rel.DotProduct(xAxis);
            double v = rel.DotProduct(yAxis);
            if (u < minU) minU = u;
            if (u > maxU) maxU = u;
            if (v < minV) minV = v;
            if (v > maxV) maxV = v;
        }

        double aspect = view.Height > 1e-9 ? view.Width / view.Height : 1.6;
        double targetW = Math.Max((maxU - minU) * marginFactor, minSpanDu);
        double targetH = Math.Max((maxV - minV) * marginFactor, minSpanDu / Math.Max(aspect, 0.5));

        if (targetW / targetH > aspect)
            targetH = targetW / aspect;
        else
            targetW = targetH * aspect;

        view.Target = centerWcs;
        view.CenterPoint = Point2d.Origin;
        view.Width = targetW;
        view.Height = targetH;

        ed.SetCurrentView(view);
    }
}
