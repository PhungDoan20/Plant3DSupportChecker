using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Models;

public enum StructureCategory
{
    Plant3DStructure,
    AdvanceSteel,
    GenericSolid3d
}

public sealed class StructureCandidate
{
    public ObjectId ObjectId { get; init; }
    public string Handle { get; init; } = string.Empty;
    public string RxClassName { get; init; } = string.Empty;
    public StructureCategory Category { get; init; }
    public string Layer { get; init; } = string.Empty;
    public string SourceName { get; init; } = "Current DWG";
    public bool IsFromXref { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public Aabb3 WorldExtents { get; init; }
    public Matrix3d AccumulatedTransform { get; init; } = Matrix3d.Identity;
}
