using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Models;

public sealed class XrefItemInfo
{
    public string Name { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public bool IsUnloaded { get; set; }
    public bool IsResolved { get; set; }
    public bool IsSelected { get; set; }

    public string DisplayLabel
    {
        get
        {
            if (IsUnloaded)
                return $"{Name} [Unloaded]";
            if (!IsResolved)
                return $"{Name} [Chưa tìm thấy]";
            return Name;
        }
    }

    public override string ToString() => DisplayLabel;
}

public sealed class FrameCheckOptions
{
    /// <summary>Attached XREF names selected as Main Frame sources (case-insensitive).</summary>
    public HashSet<string> SelectedFrameXrefNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Maximum allowed gap (mm) to treat an auxiliary structure as connected to Frame or another steel.</summary>
    public double ConnectToleranceMm { get; set; } = 5.0;

    /// <summary>Maximum allowed penetration depth (mm) before an interference is reported as a Hard Clash.</summary>
    public double ClashToleranceMm { get; set; } = 2.0;

    /// <summary>Minimum intersection volume (mm³) required to report a Hard Clash (filters thin slivers).</summary>
    public double MinClashVolumeMm3 { get; set; } = 10.0;

    /// <summary>When true, auxiliary steel connected through other auxiliary steel to the Frame counts as connected.</summary>
    public bool AllowIndirectChainConnection { get; set; } = true;

    public bool IncludePlant3DStructure { get; set; } = true;
    public bool IncludeAdvanceSteel { get; set; } = true;
    public bool IncludeGenericSolid3d { get; set; } = true;
    public bool IgnoreHiddenOrFrozenLayers { get; set; } = true;

    /// <summary>Optional comma/semicolon-separated layer substrings to filter auxiliary structures in current DWG.</summary>
    public string StructureLayerFilter { get; set; } = string.Empty;

    /// <summary>Optional comma/semicolon-separated layer substrings to filter Frame elements inside selected XREFs.</summary>
    public string FrameLayerFilter { get; set; } = string.Empty;
}

public sealed class FrameElementCandidate
{
    public ObjectId ObjectId { get; set; }
    public string Handle { get; set; } = string.Empty;
    public string XrefName { get; set; } = string.Empty;
    public string BlockPath { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Layer { get; set; } = string.Empty;
    public string RxClassName { get; set; } = string.Empty;
    public Aabb3 WorldExtents { get; set; }
    public Matrix3d AccumulatedTransform { get; set; } = Matrix3d.Identity;
}

public enum FrameConnectivityStatus
{
    DirectToFrame,
    IndirectViaSteel,
    Disconnected,
    WarningFallback
}

public sealed class FrameConnectivityResult
{
    public ObjectId StructureObjectId { get; set; }
    public string Handle { get; set; } = string.Empty;
    public string StructureName { get; set; } = string.Empty;
    public string Layer { get; set; } = string.Empty;
    public FrameConnectivityStatus Status { get; set; }
    public int HopCount { get; set; } = -1;
    public string ConnectedFrameInfo { get; set; } = string.Empty;
    public string XrefName { get; set; } = string.Empty;
    public string ConnectionChain { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;

    public string StatusDisplay => Status switch
    {
        FrameConnectivityStatus.DirectToFrame => "Trực tiếp (Đạt)",
        FrameConnectivityStatus.IndirectViaSteel => "Gián tiếp (Đạt)",
        FrameConnectivityStatus.Disconnected => "Chưa liên kết Frame",
        FrameConnectivityStatus.WarningFallback => "Cảnh báo (Kiểm tra tay)",
        _ => Status.ToString()
    };

    public string HopCountDisplay => Status switch
    {
        FrameConnectivityStatus.DirectToFrame => "0 (Trực tiếp)",
        FrameConnectivityStatus.IndirectViaSteel when HopCount > 0 => $"{HopCount} thanh phụ",
        _ => HopCount == 0 ? "0 (Trực tiếp)" : (HopCount > 0 ? $"{HopCount} thanh phụ" : "-")
    };
}

public enum FrameClashSeverity
{
    HardClash,
    WarningFallback
}

public sealed class FrameClashResult
{
    public ObjectId StructureObjectId { get; set; }
    public string Handle { get; set; } = string.Empty;
    public string StructureName { get; set; } = string.Empty;
    public string Layer { get; set; } = string.Empty;
    public FrameClashSeverity Severity { get; set; }
    public double PenetrationDepthMm { get; set; }
    public double ClashVolumeCm3 { get; set; }
    public string FrameElementName { get; set; } = string.Empty;
    public string FrameXrefName { get; set; } = string.Empty;
    public string FrameLayer { get; set; } = string.Empty;
    public Aabb3 ClashBoxWcs { get; set; }
    public Vec3 ClashCenterWcs { get; set; }
    public string Note { get; set; } = string.Empty;

    public string SeverityDisplay => Severity switch
    {
        FrameClashSeverity.HardClash => "Va chạm",
        FrameClashSeverity.WarningFallback => "Cảnh báo hình học",
        _ => Severity.ToString()
    };

    public string PenetrationDepthDisplay => PenetrationDepthMm > 0.0
        ? $"{PenetrationDepthMm:F1}"
        : "-";

    public string ClashVolumeDisplay => ClashVolumeCm3 > 0.0
        ? $"{ClashVolumeCm3:F2}"
        : "-";
}

public sealed class FrameScanSummary
{
    private int? _totalStructures;
    private int? _totalClashes;

    public List<FrameConnectivityResult> ConnectivityResults { get; } = new();
    public List<FrameClashResult> ClashResults { get; } = new();
    public List<string> Warnings { get; } = new();

    public int TotalStructures
    {
        get => _totalStructures ?? ConnectivityResults.Count;
        set => _totalStructures = value;
    }

    public int DirectConnectedCount { get; set; }
    public int IndirectConnectedCount { get; set; }
    public int DisconnectedCount { get; set; }
    public int WarningCount { get; set; }

    public int TotalClashes
    {
        get => _totalClashes ?? ClashResults.Count;
        set => _totalClashes = value;
    }

    public int TotalFrameElementsScanned { get; set; }
    public DrawingLengthUnit DetectedUnit { get; set; } = DrawingLengthUnit.Millimeters;
    public TimeSpan Elapsed { get; set; }
}
