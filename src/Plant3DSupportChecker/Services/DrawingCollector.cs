using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.DatabaseServices.Filters;
using Autodesk.AutoCAD.Geometry;
using Plant3DSupportChecker.Core;
using Plant3DSupportChecker.Models;

namespace Plant3DSupportChecker.Services;

public sealed class CollectionResult
{
    public List<SupportCandidate> Supports { get; } = new();
    public List<StructureCandidate> Structures { get; } = new();
    public List<string> Warnings { get; } = new();
    public int XrefCount { get; set; }
}

public sealed class FrameCollectionResult
{
    public List<StructureCandidate> Structures { get; } = new();
    public List<FrameElementCandidate> FrameElements { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Collects Pipe Supports from ModelSpace and Structural elements from both ModelSpace
/// and recursively resolved nested XREFs / Blocks with full 8-corner world AABB transforms
/// and XCLIP SpatialFilter awareness.
/// </summary>
public sealed class DrawingCollector
{
    private const int MaxBlockNestDepth = 12;

    public CollectionResult Collect(Database db, Transaction tr, CheckOptions options)
    {
        var result = new CollectionResult();
        var blockTable = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var modelSpace = (BlockTableRecord)tr.GetObject(blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);

        var layerHiddenCache = BuildHiddenLayerCache(db, tr);
        var seenXrefNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var warnedUnloadedXrefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (ObjectId entId in modelSpace)
        {
            if (entId.IsErased) continue;
            if (tr.GetObject(entId, OpenMode.ForRead, false) is not Entity ent) continue;

            if (options.IgnoreHiddenOrFrozenLayers && IsLayerHidden(ent, layerHiddenCache))
                continue;

            // 1. Check Pipe Support
            if (RxClassInspector.IsPipeSupport(ent))
            {
                string label = RxClassInspector.ReadSupportLabel(ent);
                if (RxClassInspector.MatchesExclusionFilter(ent.Layer, label, options.ExcludeSupportFilter))
                    continue;

                if (TryGetLocalAabb(ent, out Aabb3 aabb))
                {
                    result.Supports.Add(new SupportCandidate
                    {
                        ObjectId = ent.ObjectId,
                        Handle = ent.Handle.ToString(),
                        RxClassName = RxClassInspector.GetRxClassName(ent),
                        Layer = ent.Layer,
                        TagOrName = label,
                        WorldExtents = aabb
                    });
                }
                continue;
            }

            // 2. Check Structure directly in ModelSpace
            if (RxClassInspector.TryClassifyStructure(ent, options, ent.Layer, out StructureCategory cat))
            {
                if (TryGetLocalAabb(ent, out Aabb3 aabb))
                {
                    string rxName = RxClassInspector.GetRxClassName(ent);
                    result.Structures.Add(new StructureCandidate
                    {
                        ObjectId = ent.ObjectId,
                        Handle = ent.Handle.ToString(),
                        RxClassName = rxName,
                        Category = cat,
                        Layer = ent.Layer,
                        SourceName = "Current DWG",
                        IsFromXref = false,
                        DisplayName = RxClassInspector.ReadStructureLabel(ent, rxName),
                        WorldExtents = aabb,
                        AccumulatedTransform = Matrix3d.Identity
                    });
                }
                continue;
            }

            // 3. Traverse BlockReferences & XREFs for structural elements
            if (ent is BlockReference br)
            {
                var visiting = new HashSet<ObjectId>();
                var activeClips = new List<XclipConstraint>();
                TraverseBlockReference(
                    br,
                    tr,
                    options,
                    layerHiddenCache,
                    Matrix3d.Identity,
                    currentSource: "Current DWG",
                    isInsideXref: false,
                    depth: 0,
                    visiting,
                    activeClips,
                    seenXrefNames,
                    warnedUnloadedXrefs,
                    result);
            }
        }

        result.XrefCount = seenXrefNames.Count;
        return result;
    }

    public SupportCandidate? TryCollectSingleSupport(Transaction tr, ObjectId supportId)
    {
        if (supportId.IsNull || supportId.IsErased)
            return null;

        if (tr.GetObject(supportId, OpenMode.ForRead, false) is not Entity ent || ent.IsErased)
            return null;

        if (!TryGetLocalAabb(ent, out Aabb3 aabb))
            return null;

        return new SupportCandidate
        {
            ObjectId = ent.ObjectId,
            Handle = ent.Handle.ToString(),
            RxClassName = RxClassInspector.GetRxClassName(ent),
            Layer = ent.Layer,
            TagOrName = RxClassInspector.ReadSupportLabel(ent),
            WorldExtents = aabb
        };
    }

    /// <summary>
    /// Lists all external references (XREFs) inserted in ModelSpace, deduplicated by BTR name,
    /// reporting Name, FilePath, IsUnloaded, and IsResolved for Frame XREF selection UI.
    /// </summary>
    public List<XrefItemInfo> ListAttachedXrefs(Database db, Transaction tr)
    {
        var items = new List<XrefItemInfo>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var blockTable = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var modelSpace = (BlockTableRecord)tr.GetObject(blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);

        foreach (ObjectId entId in modelSpace)
        {
            if (entId.IsErased) continue;
            if (tr.GetObject(entId, OpenMode.ForRead, false) is not BlockReference br || br.IsErased)
                continue;

            ObjectId btrId = br.BlockTableRecord;
            if (btrId.IsNull || btrId.IsErased) continue;
            if (tr.GetObject(btrId, OpenMode.ForRead, false) is not BlockTableRecord btr)
                continue;

            if (!btr.IsFromExternalReference)
                continue;

            if (!seenNames.Add(btr.Name))
                continue;

            items.Add(new XrefItemInfo
            {
                Name = btr.Name,
                FilePath = btr.PathName ?? string.Empty,
                IsUnloaded = btr.IsUnloaded,
                IsResolved = btr.IsResolved
            });
        }

        items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    /// <summary>
    /// Collects auxiliary Structures exclusively from the current DWG's ModelSpace (NOT from XREFs),
    /// and recursively collects Frame elements (Solid3d, nested BlockReferences, and Plant 3D / Advance Steel
    /// structure entities) from attached XREFs selected in options.SelectedFrameXrefNames.
    /// </summary>
    public FrameCollectionResult CollectForFrameCheck(Database db, Transaction tr, FrameCheckOptions options)
    {
        var result = new FrameCollectionResult();
        var blockTable = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var modelSpace = (BlockTableRecord)tr.GetObject(blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);

        var layerHiddenCache = BuildHiddenLayerCache(db, tr);
        var selectedXrefs = new HashSet<string>(
            options.SelectedFrameXrefNames ?? (IEnumerable<string>)Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);
        var foundSelectedXrefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var warnedUnloadedXrefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var auxFilterOptions = new CheckOptions
        {
            IncludePlant3DStructure = options.IncludePlant3DStructure,
            IncludeAdvanceSteel = options.IncludeAdvanceSteel,
            IncludeGenericSolid3d = options.IncludeGenericSolid3d,
            IgnoreHiddenOrFrozenLayers = options.IgnoreHiddenOrFrozenLayers,
            StructureLayerFilter = options.StructureLayerFilter,
            IncludeXrefs = false
        };

        var frameFilterOptions = new CheckOptions
        {
            IncludePlant3DStructure = true,
            IncludeAdvanceSteel = true,
            IncludeGenericSolid3d = true,
            IgnoreHiddenOrFrozenLayers = options.IgnoreHiddenOrFrozenLayers,
            StructureLayerFilter = options.FrameLayerFilter,
            IncludeXrefs = true
        };

        foreach (ObjectId entId in modelSpace)
        {
            if (entId.IsErased) continue;
            if (tr.GetObject(entId, OpenMode.ForRead, false) is not Entity ent || ent.IsErased)
                continue;

            if (options.IgnoreHiddenOrFrozenLayers && IsLayerHidden(ent, layerHiddenCache))
                continue;

            // 1. Selected Frame XREFs (recursively collect Solid3d, nested Blocks, and structural members)
            if (ent is BlockReference br)
            {
                ObjectId btrId = br.BlockTableRecord;
                if (btrId.IsNull || btrId.IsErased)
                    continue;

                if (tr.GetObject(btrId, OpenMode.ForRead, false) is not BlockTableRecord btr)
                    continue;

                if (!btr.IsFromExternalReference)
                    continue;

                if (!selectedXrefs.Contains(btr.Name))
                    continue;

                foundSelectedXrefs.Add(btr.Name);

                if (btr.IsUnloaded || !btr.IsResolved)
                {
                    if (warnedUnloadedXrefs.Add(btr.Name))
                    {
                        result.Warnings.Add(
                            $"XREF Khung Frame '{btr.Name}' đang bị Unload hoặc chưa Resolve — không thể kiểm tra phần tử bên trong.");
                    }
                    continue;
                }

                var visiting = new HashSet<ObjectId>();
                var activeClips = new List<XclipConstraint>();
                TraverseFrameXrefBlock(
                    br,
                    tr,
                    frameFilterOptions,
                    layerHiddenCache,
                    Matrix3d.Identity,
                    rootXrefName: btr.Name,
                    currentXrefName: btr.Name,
                    parentEffectiveLayer: br.Layer,
                    blockPath: string.Empty,
                    depth: 0,
                    visiting,
                    activeClips,
                    warnedUnloadedXrefs,
                    result);
                continue;
            }

            // 2. Auxiliary Structures ONLY from current DWG ModelSpace (never from XREFs)
            if (RxClassInspector.TryClassifyStructure(ent, auxFilterOptions, ent.Layer, out StructureCategory cat))
            {
                if (TryGetLocalAabb(ent, out Aabb3 aabb))
                {
                    string rxName = RxClassInspector.GetRxClassName(ent);
                    result.Structures.Add(new StructureCandidate
                    {
                        ObjectId = ent.ObjectId,
                        Handle = ent.Handle.ToString(),
                        RxClassName = rxName,
                        Category = cat,
                        Layer = ent.Layer,
                        SourceName = "Current DWG",
                        IsFromXref = false,
                        DisplayName = RxClassInspector.ReadStructureLabel(ent, rxName),
                        WorldExtents = aabb,
                        AccumulatedTransform = Matrix3d.Identity
                    });
                }
            }
        }

        if (selectedXrefs.Count == 0)
        {
            result.Warnings.Add("Chưa tích chọn file XREF Khung Frame nào để kiểm tra.");
        }
        else
        {
            foreach (string sel in selectedXrefs)
            {
                if (!foundSelectedXrefs.Contains(sel))
                {
                    result.Warnings.Add($"Không tìm thấy XREF Khung Frame '{sel}' trong ModelSpace của bản vẽ hiện tại.");
                }
            }
        }

        return result;
    }

    private void TraverseFrameXrefBlock(
        BlockReference br,
        Transaction tr,
        CheckOptions frameFilterOptions,
        HashSet<string> hiddenLayers,
        Matrix3d parentTransform,
        string rootXrefName,
        string currentXrefName,
        string parentEffectiveLayer,
        string blockPath,
        int depth,
        HashSet<ObjectId> visiting,
        List<XclipConstraint> activeClips,
        HashSet<string> warnedUnloadedXrefs,
        FrameCollectionResult result)
    {
        if (depth > MaxBlockNestDepth || br.IsErased)
            return;

        string effectiveInsertLayer = ResolveEffectiveLayerName(br.Layer, parentEffectiveLayer, isXref: depth > 0, currentXrefName);
        if (frameFilterOptions.IgnoreHiddenOrFrozenLayers &&
            IsLayerHiddenByName(effectiveInsertLayer, br.Layer, hiddenLayers))
            return;

        ObjectId btrId = br.BlockTableRecord;
        if (btrId.IsNull || btrId.IsErased)
            return;

        if (tr.GetObject(btrId, OpenMode.ForRead, false) is not BlockTableRecord btr)
            return;

        bool thisIsXref = btr.IsFromExternalReference;
        if (thisIsXref && (btr.IsUnloaded || !btr.IsResolved))
        {
            if (warnedUnloadedXrefs.Add(btr.Name))
            {
                result.Warnings.Add(
                    $"XREF lồng nhau '{btr.Name}' trong Khung Frame '{rootXrefName}' đang bị Unload hoặc chưa Resolve.");
            }
            return;
        }

        if (!visiting.Add(btrId))
            return;

        Matrix3d totalTransform = parentTransform * br.BlockTransform;
        string nextXrefName = thisIsXref ? btr.Name : currentXrefName;
        string nextBlockPath = blockPath;
        if (depth > 0)
        {
            string segment = thisIsXref ? $"XREF:{btr.Name}" : btr.Name;
            nextBlockPath = string.IsNullOrEmpty(blockPath) ? segment : $"{blockPath} > {segment}";
        }

        XclipConstraint? addedClip = TryExtractSpatialClip(br, tr, parentTransform);
        if (addedClip != null)
            activeClips.Add(addedClip);

        try
        {
            double[] matArray = totalTransform.ToArray();

            foreach (ObjectId childId in btr)
            {
                if (childId.IsErased) continue;
                if (tr.GetObject(childId, OpenMode.ForRead, false) is not Entity childEnt || childEnt.IsErased)
                    continue;

                string resolvedLayer = ResolveEffectiveLayerName(childEnt.Layer, effectiveInsertLayer, isXref: true, nextXrefName);
                if (frameFilterOptions.IgnoreHiddenOrFrozenLayers &&
                    IsLayerHiddenByName(resolvedLayer, childEnt.Layer, hiddenLayers))
                    continue;

                if (childEnt is BlockReference nestedBr)
                {
                    TraverseFrameXrefBlock(
                        nestedBr,
                        tr,
                        frameFilterOptions,
                        hiddenLayers,
                        totalTransform,
                        rootXrefName,
                        nextXrefName,
                        effectiveInsertLayer,
                        nextBlockPath,
                        depth + 1,
                        visiting,
                        activeClips,
                        warnedUnloadedXrefs,
                        result);
                    continue;
                }

                if (RxClassInspector.TryClassifyStructure(childEnt, frameFilterOptions, resolvedLayer, out _))
                {
                    if (!TryGetLocalAabb(childEnt, out Aabb3 localAabb))
                        continue;

                    Aabb3 worldAabb = Aabb3.TransformByRowMajor4x4(localAabb, matArray);
                    if (!PassesAllXclips(worldAabb, activeClips))
                        continue;

                    string rxName = RxClassInspector.GetRxClassName(childEnt);
                    string baseLabel = RxClassInspector.ReadStructureLabel(childEnt, rxName);
                    string handle = childEnt.Handle.ToString();
                    string displayName = string.IsNullOrEmpty(nextBlockPath)
                        ? $"{baseLabel} [{handle}]"
                        : $"Block: {nextBlockPath} ({baseLabel})";

                    result.FrameElements.Add(new FrameElementCandidate
                    {
                        ObjectId = childEnt.ObjectId,
                        Handle = handle,
                        XrefName = rootXrefName,
                        BlockPath = nextBlockPath,
                        DisplayName = displayName,
                        Layer = resolvedLayer,
                        RxClassName = rxName,
                        WorldExtents = worldAabb,
                        AccumulatedTransform = totalTransform
                    });
                }
            }
        }
        finally
        {
            if (addedClip != null)
                activeClips.RemoveAt(activeClips.Count - 1);
            visiting.Remove(btrId);
        }
    }

    private void TraverseBlockReference(
        BlockReference br,
        Transaction tr,
        CheckOptions options,
        HashSet<string> hiddenLayers,
        Matrix3d parentTransform,
        string currentSource,
        bool isInsideXref,
        int depth,
        HashSet<ObjectId> visiting,
        List<XclipConstraint> activeClips,
        HashSet<string> seenXrefNames,
        HashSet<string> warnedUnloadedXrefs,
        CollectionResult result)
    {
        if (depth > MaxBlockNestDepth || br.IsErased)
            return;

        if (options.IgnoreHiddenOrFrozenLayers && IsLayerHidden(br, hiddenLayers))
            return;

        ObjectId btrId = br.BlockTableRecord;
        if (btrId.IsNull || btrId.IsErased)
            return;

        if (tr.GetObject(btrId, OpenMode.ForRead, false) is not BlockTableRecord btr)
            return;

        bool thisIsXref = btr.IsFromExternalReference;
        if (thisIsXref && !options.IncludeXrefs)
            return;

        if (thisIsXref)
        {
            if (btr.IsUnloaded || !btr.IsResolved)
            {
                if (warnedUnloadedXrefs.Add(btr.Name))
                {
                    result.Warnings.Add($"XREF '{btr.Name}' đang bị Unload hoặc chưa Resolve — kết cấu bên trong sẽ không được kiểm tra.");
                }
                return;
            }
            seenXrefNames.Add(btr.Name);
        }

        if (!visiting.Add(btrId))
            return;

        Matrix3d totalTransform = parentTransform * br.BlockTransform;
        string nextSource = thisIsXref ? btr.Name : currentSource;
        bool nextIsXref = isInsideXref || thisIsXref;

        XclipConstraint? addedClip = TryExtractSpatialClip(br, tr, parentTransform);
        if (addedClip != null)
            activeClips.Add(addedClip);

        try
        {
            double[] matArray = totalTransform.ToArray();

            foreach (ObjectId childId in btr)
            {
                if (childId.IsErased) continue;
                if (tr.GetObject(childId, OpenMode.ForRead, false) is not Entity childEnt) continue;

                string resolvedLayer = ResolveEffectiveLayerName(childEnt.Layer, br.Layer, nextIsXref, nextSource);
                if (options.IgnoreHiddenOrFrozenLayers && IsLayerHiddenByName(resolvedLayer, childEnt.Layer, hiddenLayers))
                    continue;

                if (childEnt is BlockReference nestedBr)
                {
                    TraverseBlockReference(
                        nestedBr,
                        tr,
                        options,
                        hiddenLayers,
                        totalTransform,
                        nextSource,
                        nextIsXref,
                        depth + 1,
                        visiting,
                        activeClips,
                        seenXrefNames,
                        warnedUnloadedXrefs,
                        result);
                    continue;
                }

                if (RxClassInspector.TryClassifyStructure(childEnt, options, resolvedLayer, out StructureCategory cat))
                {
                    if (!TryGetLocalAabb(childEnt, out Aabb3 localAabb))
                        continue;

                    Aabb3 worldAabb = Aabb3.TransformByRowMajor4x4(localAabb, matArray);

                    if (!PassesAllXclips(worldAabb, activeClips))
                        continue;

                    string rxName = RxClassInspector.GetRxClassName(childEnt);
                    result.Structures.Add(new StructureCandidate
                    {
                        ObjectId = childEnt.ObjectId,
                        Handle = childEnt.Handle.ToString(),
                        RxClassName = rxName,
                        Category = cat,
                        Layer = resolvedLayer,
                        SourceName = nextSource,
                        IsFromXref = nextIsXref,
                        DisplayName = RxClassInspector.ReadStructureLabel(childEnt, rxName),
                        WorldExtents = worldAabb,
                        AccumulatedTransform = totalTransform
                    });
                }
            }
        }
        finally
        {
            if (addedClip != null)
                activeClips.RemoveAt(activeClips.Count - 1);
            visiting.Remove(btrId);
        }
    }

    private static HashSet<string> BuildHiddenLayerCache(Database db, Transaction tr)
    {
        var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var layerTable = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        foreach (ObjectId layerId in layerTable)
        {
            if (layerId.IsErased) continue;
            if (tr.GetObject(layerId, OpenMode.ForRead, false) is LayerTableRecord ltr)
            {
                if (ltr.IsOff || ltr.IsFrozen)
                    hidden.Add(ltr.Name);
            }
        }
        return hidden;
    }

    private static bool IsLayerHidden(Entity ent, HashSet<string> hiddenLayers)
    {
        return !string.IsNullOrEmpty(ent.Layer) && hiddenLayers.Contains(ent.Layer);
    }

    private static bool IsLayerHiddenByName(string resolvedLayer, string rawLayer, HashSet<string> hiddenLayers)
    {
        if (!string.IsNullOrEmpty(resolvedLayer) && hiddenLayers.Contains(resolvedLayer))
            return true;
        if (!string.IsNullOrEmpty(rawLayer) && hiddenLayers.Contains(rawLayer))
            return true;
        return false;
    }

    private static string ResolveEffectiveLayerName(string childLayer, string insertLayer, bool isXref, string xrefName)
    {
        if (childLayer == "0")
            return insertLayer;
        if (isXref && !childLayer.Contains('|') && !string.IsNullOrEmpty(xrefName) && xrefName != "Current DWG")
            return $"{xrefName}|{childLayer}";
        return childLayer;
    }

    private static bool TryGetLocalAabb(Entity ent, out Aabb3 aabb)
    {
        aabb = default;
        try
        {
            Extents3d ext = ent.GeometricExtents;
            if (double.IsNaN(ext.MinPoint.X) || double.IsInfinity(ext.MinPoint.X) ||
                double.IsNaN(ext.MaxPoint.X) || double.IsInfinity(ext.MaxPoint.X))
                return false;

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

    private sealed class XclipConstraint
    {
        public Matrix3d WorldToClip { get; init; }
        public List<(double X, double Y)> Polygon { get; init; } = new();
        public bool Inverted { get; init; }
    }

    private static XclipConstraint? TryExtractSpatialClip(BlockReference br, Transaction tr, Matrix3d parentTransform)
    {
        try
        {
            if (br.ExtensionDictionary.IsNull || br.ExtensionDictionary.IsErased)
                return null;

            if (tr.GetObject(br.ExtensionDictionary, OpenMode.ForRead, false) is not DBDictionary extDict)
                return null;

            if (!extDict.Contains("ACAD_FILTER"))
                return null;

            if (tr.GetObject(extDict.GetAt("ACAD_FILTER"), OpenMode.ForRead, false) is not DBDictionary filterDict)
                return null;

            if (!filterDict.Contains("SPATIAL"))
                return null;

            if (tr.GetObject(filterDict.GetAt("SPATIAL"), OpenMode.ForRead, false) is not SpatialFilter sf)
                return null;

            SpatialFilterDefinition def = sf.Definition;
            if (!def.Enabled)
                return null;

            Point2dCollection pts = def.GetPoints();
            if (pts == null || pts.Count < 2)
                return null;

            var poly = new List<(double X, double Y)>();
            if (pts.Count == 2)
            {
                // Rectangular clip boundary defined by 2 diagonal corners
                double minX = Math.Min(pts[0].X, pts[1].X);
                double maxX = Math.Max(pts[0].X, pts[1].X);
                double minY = Math.Min(pts[0].Y, pts[1].Y);
                double maxY = Math.Max(pts[0].Y, pts[1].Y);
                poly.Add((minX, minY));
                poly.Add((maxX, minY));
                poly.Add((maxX, maxY));
                poly.Add((minX, maxY));
            }
            else
            {
                foreach (Point2d p in pts)
                    poly.Add((p.X, p.Y));
            }

            Matrix3d clipToWcs = parentTransform * sf.ClipSpaceToWorldCoordinateSystemTransform;
            if (clipToWcs.IsSingular())
                return null;

            return new XclipConstraint
            {
                WorldToClip = clipToWcs.Inverse(),
                Polygon = poly,
                Inverted = sf.Inverted
            };
        }
        catch
        {
            return null;
        }
    }

    private static bool PassesAllXclips(Aabb3 worldAabb, List<XclipConstraint> clips)
    {
        if (clips.Count == 0)
            return true;

        Vec3[] samplePoints =
        {
            worldAabb.Center,
            new Vec3(worldAabb.Min.X, worldAabb.Min.Y, worldAabb.Center.Z),
            new Vec3(worldAabb.Max.X, worldAabb.Min.Y, worldAabb.Center.Z),
            new Vec3(worldAabb.Max.X, worldAabb.Max.Y, worldAabb.Center.Z),
            new Vec3(worldAabb.Min.X, worldAabb.Max.Y, worldAabb.Center.Z)
        };

        for (int c = 0; c < clips.Count; c++)
        {
            XclipConstraint clip = clips[c];
            bool anySampleVisible = false;

            for (int i = 0; i < samplePoints.Length; i++)
            {
                var wcsPt = new Point3d(samplePoints[i].X, samplePoints[i].Y, samplePoints[i].Z);
                Point3d clipPt = wcsPt.TransformBy(clip.WorldToClip);
                bool inside = CheckPolicy.IsPointInPolygon2D(clipPt.X, clipPt.Y, clip.Polygon);
                bool visible = clip.Inverted ? !inside : inside;
                if (visible)
                {
                    anySampleVisible = true;
                    break;
                }
            }

            if (!anySampleVisible)
                return false;
        }

        return true;
    }
}
