using System;

namespace Plant3DSupportChecker.Core;

public readonly struct Vec3
{
    public double X { get; }
    public double Y { get; }
    public double Z { get; }

    public Vec3(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);

    public double Dot(Vec3 other) => (X * other.X) + (Y * other.Y) + (Z * other.Z);

    public Vec3 Cross(Vec3 other) => new(
        (Y * other.Z) - (Z * other.Y),
        (Z * other.X) - (X * other.Z),
        (X * other.Y) - (Y * other.X));

    public double Length => Math.Sqrt((X * X) + (Y * Y) + (Z * Z));

    public Vec3 Normalized()
    {
        double len = Length;
        return len > 1e-12 ? new Vec3(X / len, Y / len, Z / len) : new Vec3(0, 0, 1);
    }

    public override string ToString() => $"({X:F2}, {Y:F2}, {Z:F2})";
}

public readonly struct Aabb3
{
    public Vec3 Min { get; }
    public Vec3 Max { get; }

    public Aabb3(Vec3 min, Vec3 max)
    {
        Min = new Vec3(Math.Min(min.X, max.X), Math.Min(min.Y, max.Y), Math.Min(min.Z, max.Z));
        Max = new Vec3(Math.Max(min.X, max.X), Math.Max(min.Y, max.Y), Math.Max(min.Z, max.Z));
    }

    public Aabb3(double minX, double minY, double minZ, double maxX, double maxY, double maxZ)
        : this(new Vec3(minX, minY, minZ), new Vec3(maxX, maxY, maxZ))
    {
    }

    public double SizeX => Max.X - Min.X;
    public double SizeY => Max.Y - Min.Y;
    public double SizeZ => Max.Z - Min.Z;

    public Vec3 Center => new(
        (Min.X + Max.X) * 0.5,
        (Min.Y + Max.Y) * 0.5,
        (Min.Z + Max.Z) * 0.5);

    public bool OverlapsXY(Aabb3 other, double toleranceXY = 0.0)
    {
        return Max.X + toleranceXY >= other.Min.X
            && Min.X - toleranceXY <= other.Max.X
            && Max.Y + toleranceXY >= other.Min.Y
            && Min.Y - toleranceXY <= other.Max.Y;
    }

    public bool Overlaps(Aabb3 other, double tolerance = 0.0)
    {
        return OverlapsXY(other, tolerance)
            && Max.Z + tolerance >= other.Min.Z
            && Min.Z - tolerance <= other.Max.Z;
    }

    public Aabb3 ExpandXY(double marginXY)
    {
        return new Aabb3(
            Min.X - marginXY, Min.Y - marginXY, Min.Z,
            Max.X + marginXY, Max.Y + marginXY, Max.Z);
    }

    public Vec3[] GetCorners()
    {
        return new[]
        {
            new Vec3(Min.X, Min.Y, Min.Z),
            new Vec3(Max.X, Min.Y, Min.Z),
            new Vec3(Min.X, Max.Y, Min.Z),
            new Vec3(Max.X, Max.Y, Min.Z),
            new Vec3(Min.X, Min.Y, Max.Z),
            new Vec3(Max.X, Min.Y, Max.Z),
            new Vec3(Min.X, Max.Y, Max.Z),
            new Vec3(Max.X, Max.Y, Max.Z),
        };
    }

    /// <summary>
    /// Transforms all 8 corners of an AABB using a row-major 4x4 matrix (16 elements, matching AutoCAD Matrix3d.ToArray())
    /// and returns the recomputed world-axis-aligned bounding box.
    /// </summary>
    public static Aabb3 TransformByRowMajor4x4(Aabb3 local, double[] m)
    {
        if (m == null || m.Length != 16)
            throw new ArgumentException("Matrix must have 16 elements in row-major order.", nameof(m));

        Vec3[] corners = local.GetCorners();
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;

        for (int i = 0; i < corners.Length; i++)
        {
            Vec3 c = corners[i];
            double tx = (m[0] * c.X) + (m[1] * c.Y) + (m[2] * c.Z) + m[3];
            double ty = (m[4] * c.X) + (m[5] * c.Y) + (m[6] * c.Z) + m[7];
            double tz = (m[8] * c.X) + (m[9] * c.Y) + (m[10] * c.Z) + m[11];

            if (tx < minX) minX = tx;
            if (ty < minY) minY = ty;
            if (tz < minZ) minZ = tz;
            if (tx > maxX) maxX = tx;
            if (ty > maxY) maxY = ty;
            if (tz > maxZ) maxZ = tz;
        }

        return new Aabb3(minX, minY, minZ, maxX, maxY, maxZ);
    }

    public static Aabb3 Union(Aabb3 a, Aabb3 b)
    {
        return new Aabb3(
            Math.Min(a.Min.X, b.Min.X),
            Math.Min(a.Min.Y, b.Min.Y),
            Math.Min(a.Min.Z, b.Min.Z),
            Math.Max(a.Max.X, b.Max.X),
            Math.Max(a.Max.Y, b.Max.Y),
            Math.Max(a.Max.Z, b.Max.Z));
    }
}
