using System;
using System.Collections.Generic;
using System.Reflection;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using Plant3DSupportChecker.Models;

namespace Plant3DSupportChecker.Services;

/// <summary>
/// Late-bound RXClass and reflection inspector for Plant 3D Supports, Plant 3D Structures,
/// Advance Steel members, and generic Solid3d entities. Requires zero compile-time dependency
/// on Plant 3D version-specific managed DLLs.
/// </summary>
public static class RxClassInspector
{
    private static readonly string[] PlantSupportClasses =
    {
        "AcPpDb3dSupport"
    };

    private static readonly string[] PlantStructureClasses =
    {
        "AcPpDb3dStructure",
        "AcPpDb3dStructureElement",
        "AcPpDb3dStructureMember",
        "AcPpDb3dStructurePlate",
        "AcPpDb3dStructureGrating",
        "AcPpDb3dStructureAnchorage"
    };

    private static readonly string[] AdvanceSteelClasses =
    {
        "AstBeam",
        "AstStraightBeam",
        "AstCurvedBeam",
        "AstCompoundBeam",
        "AstPolyBeam",
        "AstPlate",
        "AstFoldedPlate",
        "AstGrating",
        "AstConcreteBeam",
        "AstConcreteColumn",
        "AstConcreteSlab",
        "AstConcreteWall",
        "AstConcreteFooting",
        "AstBeamBase"
    };

    public static string GetRxClassName(DBObject obj)
    {
        try
        {
            return obj.GetRXClass()?.Name ?? obj.GetType().Name;
        }
        catch
        {
            return obj.GetType().Name;
        }
    }

    public static bool IsDerivedFromAny(DBObject obj, IReadOnlyList<string> classNames)
    {
        RXClass? rx = null;
        try
        {
            rx = obj.GetRXClass();
        }
        catch
        {
            return false;
        }

        while (rx != null)
        {
            string? name = rx.Name;
            if (!string.IsNullOrEmpty(name))
            {
                for (int i = 0; i < classNames.Count; i++)
                {
                    if (name.Equals(classNames[i], StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            rx = rx.MyParent;
        }

        return false;
    }

    public static bool IsPipeSupport(Entity entity)
    {
        if (entity == null || entity.IsErased)
            return false;

        if (IsDerivedFromAny(entity, PlantSupportClasses))
            return true;

        // Fallback if managed wrapper name explicitly indicates Plant 3D Support
        string typeName = entity.GetType().FullName ?? string.Empty;
        return typeName.Equals("Autodesk.ProcessPower.PnP3dObjects.Support", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("Autodesk.ProcessPower.P3dObjects.Support", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryClassifyStructure(
        Entity entity,
        CheckOptions options,
        string resolvedLayer,
        out StructureCategory category)
    {
        category = StructureCategory.GenericSolid3d;
        if (entity == null || entity.IsErased)
            return false;

        // Never treat a Pipe Support or Pipe/Equipment as a supporting structure
        if (IsPipeSupport(entity) || IsDerivedFromAny(entity, new[] { "AcPpDb3dPipe", "AcPpDb3dPipeInlineAsset", "AcPpDb3dEquipment", "AcPpDb3dConnector" }))
            return false;

        if (options.IncludePlant3DStructure && IsDerivedFromAny(entity, PlantStructureClasses))
        {
            category = StructureCategory.Plant3DStructure;
            return MatchesOptionalLayerFilter(resolvedLayer, options.StructureLayerFilter);
        }

        if (options.IncludeAdvanceSteel && IsDerivedFromAny(entity, AdvanceSteelClasses))
        {
            category = StructureCategory.AdvanceSteel;
            return MatchesOptionalLayerFilter(resolvedLayer, options.StructureLayerFilter);
        }

        if (options.IncludeGenericSolid3d && entity is Solid3d)
        {
            category = StructureCategory.GenericSolid3d;
            return MatchesOptionalLayerFilter(resolvedLayer, options.StructureLayerFilter);
        }

        return false;
    }

    public static bool MatchesOptionalLayerFilter(string layerName, string filterText)
    {
        if (string.IsNullOrWhiteSpace(filterText))
            return true;

        string[] tokens = filterText.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return true;

        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i].Trim();
            if (token.Length > 0 && layerName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    public static bool MatchesExclusionFilter(string layerName, string tagOrName, string excludeFilter)
    {
        if (string.IsNullOrWhiteSpace(excludeFilter))
            return false;

        string[] tokens = excludeFilter.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i].Trim();
            if (token.Length == 0) continue;
            if (layerName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0 ||
                tagOrName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }
        return false;
    }

    public static string ReadSupportLabel(Entity entity)
    {
        string? tag = TryGetStringProperty(entity, "Tag");
        string? desc = TryGetStringProperty(entity, "ShortDescription")
            ?? TryGetStringProperty(entity, "PartSizeLongDesc")
            ?? TryGetStringProperty(entity, "PartFamilyLongDesc");

        if (!string.IsNullOrWhiteSpace(tag) && !string.IsNullOrWhiteSpace(desc))
            return $"{tag} ({desc})";
        if (!string.IsNullOrWhiteSpace(tag))
            return tag;
        if (!string.IsNullOrWhiteSpace(desc))
            return desc;

        return GetRxClassName(entity);
    }

    public static string ReadStructureLabel(Entity entity, string rxClassName)
    {
        string? shapeSize = TryGetStringProperty(entity, "ShapeSize")
            ?? TryGetStringProperty(entity, "ProfileName")
            ?? TryGetStringProperty(entity, "SectionName");
        string? shapeType = TryGetStringProperty(entity, "ShapeType");

        if (!string.IsNullOrWhiteSpace(shapeType) && !string.IsNullOrWhiteSpace(shapeSize))
            return $"{shapeType} {shapeSize}";
        if (!string.IsNullOrWhiteSpace(shapeSize))
            return shapeSize;

        return rxClassName switch
        {
            "AcPpDb3dStructureMember" => "StructureMember",
            "AcPpDb3dStructurePlate" => "StructurePlate",
            "AcPpDb3dStructureGrating" => "StructureGrating",
            "AcPpDb3dStructureAnchorage" => "StructureFooting",
            "AcDb3dSolid" => "3D Solid",
            _ => rxClassName
        };
    }

    private static string? TryGetStringProperty(object obj, string propertyName)
    {
        try
        {
            PropertyInfo? prop = obj.GetType().GetProperty(
                propertyName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop == null || !prop.CanRead)
                return null;

            object? val = prop.GetValue(obj);
            string? str = val?.ToString()?.Trim();
            return string.IsNullOrWhiteSpace(str) ? null : str;
        }
        catch
        {
            return null;
        }
    }
}
