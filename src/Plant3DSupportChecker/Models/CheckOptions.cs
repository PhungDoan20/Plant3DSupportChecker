using System;

namespace Plant3DSupportChecker.Models;

public sealed class CheckOptions
{
    /// <summary>Maximum allowed downward vertical gap (mm) between support bottom and structure top.</summary>
    public double GapToleranceMm { get; set; } = 10.0;

    /// <summary>Maximum allowed embedment/overlap (mm) of support bottom inside structure top.</summary>
    public double EmbedToleranceMm { get; set; } = 25.0;

    /// <summary>Horizontal XY tolerance (mm) for broad-phase and probe footprint.</summary>
    public double HorizontalToleranceMm { get; set; } = 2.0;

    /// <summary>Maximum downward search range (mm) to report nearest steel below a failing support.</summary>
    public double NearestSearchRangeMm { get; set; } = 1000.0;

    /// <summary>Thickness (mm) above support MinZ used to isolate bottom shoe/base sub-solids.</summary>
    public double BottomBandHeightMm { get; set; } = 25.0;

    public bool IncludeXrefs { get; set; } = true;
    public bool IncludePlant3DStructure { get; set; } = true;
    public bool IncludeAdvanceSteel { get; set; } = true;
    public bool IncludeGenericSolid3d { get; set; } = true;
    public bool IgnoreHiddenOrFrozenLayers { get; set; } = true;

    /// <summary>Optional comma/semicolon-separated layer substrings to filter generic Solid3d or all structures.</summary>
    public string StructureLayerFilter { get; set; } = string.Empty;

    /// <summary>Optional comma/semicolon-separated layer/tag substrings to skip specific supports (e.g. HANGER).</summary>
    public string ExcludeSupportFilter { get; set; } = string.Empty;
}
