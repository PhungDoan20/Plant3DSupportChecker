using Autodesk.AutoCAD.DatabaseServices;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Models;

public enum SupportCheckStatus
{
    Ok,
    MissingStructure,
    WarningFallback
}

public sealed class SupportCheckResult
{
    public ObjectId SupportObjectId { get; set; }
    public string Handle { get; set; } = string.Empty;
    public string TagOrName { get; set; } = string.Empty;
    public string Layer { get; set; } = string.Empty;
    public Vec3 BottomCenterWcs { get; set; }
    public double BottomZMm { get; set; }
    public SupportCheckStatus Status { get; set; }
    public double? VerticalGapMm { get; set; }
    public string SupportingStructure { get; set; } = string.Empty;
    public string SourceDrawing { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;

    public string StatusDisplay => Status switch
    {
        SupportCheckStatus.Ok => "Đạt (Có Structure)",
        SupportCheckStatus.MissingStructure => "Thiếu Structure",
        SupportCheckStatus.WarningFallback => "Cảnh báo (Kiểm tra tay)",
        _ => Status.ToString()
    };

    public string VerticalGapDisplay => VerticalGapMm.HasValue
        ? $"{VerticalGapMm.Value:F1}"
        : "-";
}
