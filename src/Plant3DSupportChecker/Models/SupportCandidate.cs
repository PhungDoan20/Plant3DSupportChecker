using Autodesk.AutoCAD.DatabaseServices;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Models;

public sealed class SupportCandidate
{
    public ObjectId ObjectId { get; init; }
    public string Handle { get; init; } = string.Empty;
    public string RxClassName { get; init; } = string.Empty;
    public string Layer { get; init; } = string.Empty;
    public string TagOrName { get; init; } = string.Empty;
    public Aabb3 WorldExtents { get; init; }
}
