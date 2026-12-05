using System.Numerics;

namespace PrintInventory.Geometry;

public readonly record struct Bounds(Vector3 Min, Vector3 Max)
{
    public Vector3 Size => Max - Min;
    public Vector3 Center => (Min + Max) / 2;
}

// A triangle mesh stored the way STL stores it: every triangle has its own three corners.
// Units are millimetres. A mesh is never changed; every operation returns a new one.
public sealed class Mesh
{
    public Mesh(Vector3[] corners)
    {
        if (corners.Length % 3 != 0)
        {
            throw new ArgumentException("The number of corners must be a multiple of 3.", nameof(corners));
        }
        Corners = corners;
    }

    // Corners[3t], Corners[3t+1], Corners[3t+2] are triangle t, counter-clockwise seen from outside.
    public Vector3[] Corners { get; }

    public int TriangleCount => Corners.Length / 3;

    public Bounds GetBounds()
    {
        if (Corners.Length == 0)
        {
            return new Bounds(Vector3.Zero, Vector3.Zero);
        }
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (Vector3 corner in Corners)
        {
            min = Vector3.Min(min, corner);
            max = Vector3.Max(max, corner);
        }
        return new Bounds(min, max);
    }

    // The not normalized normal of triangle t; its length is twice the triangle's area.
    public Vector3 CrossOf(int t)
    {
        Vector3 a = Corners[3 * t];
        return Vector3.Cross(Corners[3 * t + 1] - a, Corners[3 * t + 2] - a);
    }

    public double SurfaceArea()
    {
        double area = 0;
        for (int t = 0; t < TriangleCount; t++)
        {
            area += CrossOf(t).Length() / 2;
        }
        return area;
    }

    // Volume in mm³ (sum of signed tetrahedra). Only meaningful for a closed mesh.
    public double Volume()
    {
        double sixTimesVolume = 0;
        for (int t = 0; t < TriangleCount; t++)
        {
            Vector3 a = Corners[3 * t], b = Corners[3 * t + 1], c = Corners[3 * t + 2];
            sixTimesVolume += (double)a.X * ((double)b.Y * c.Z - (double)b.Z * c.Y)
                              - (double)a.Y * ((double)b.X * c.Z - (double)b.Z * c.X)
                              + (double)a.Z * ((double)b.X * c.Y - (double)b.Y * c.X);
        }
        return Math.Abs(sixTimesVolume / 6);
    }

    public Mesh Transform(Matrix4x4 matrix)
    {
        var result = new Vector3[Corners.Length];
        for (int i = 0; i < Corners.Length; i++)
        {
            result[i] = Vector3.Transform(Corners[i], matrix);
        }
        return new Mesh(result);
    }

    public Mesh Scale(double factor) => Transform(Matrix4x4.CreateScale((float)factor));

    // Moves the mesh so it stands on z = 0 with its footprint centred on x = 0, y = 0.
    // That is where a slicer puts a model on the middle of the bed.
    public Mesh PlaceOnBed()
    {
        Bounds bounds = GetBounds();
        var offset = new Vector3(-bounds.Center.X, -bounds.Center.Y, -bounds.Min.Z);
        return Transform(Matrix4x4.CreateTranslation(offset));
    }
}
