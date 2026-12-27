using System;
using System.Collections.Generic;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Models;

public sealed class ScanSummary
{
    public List<SupportCheckResult> Results { get; } = new();
    public List<string> Warnings { get; } = new();
    public int TotalSupports => Results.Count;
    public int OkCount { get; set; }
    public int MissingCount { get; set; }
    public int WarningCount { get; set; }
    public int TotalStructuresScanned { get; set; }
    public int XrefCountScanned { get; set; }
    public int LineModeStructureCount { get; set; }
    public DrawingLengthUnit DetectedUnit { get; set; } = DrawingLengthUnit.Millimeters;
    public TimeSpan Elapsed { get; set; }
}

public readonly struct ScanProgress
{
    public int Current { get; init; }
    public int Total { get; init; }
    public string Message { get; init; }
}
