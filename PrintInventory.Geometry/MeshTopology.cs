using System.Numerics;

namespace PrintInventory.Geometry;

// How the triangles of a mesh hang together. STL has no shared corners, so corners that lie
// on the same point (within Tolerance) are first merged ("welded").
public sealed class MeshTopology
{
    private const float Tolerance = 0.001f; // mm

    private readonly int[] cornerToVertex; // index into the welded vertex list, per corner

    public MeshTopology(Mesh mesh)
    {
        Mesh = mesh;
        cornerToVertex = new int[mesh.Corners.Length];
        var vertexIds = new Dictionary<(long, long, long), int>(mesh.Corners.Length / 2);
        for (int i = 0; i < mesh.Corners.Length; i++)
        {
            Vector3 c = mesh.Corners[i];
            var key = ((long)MathF.Round(c.X / Tolerance), (long)MathF.Round(c.Y / Tolerance), (long)MathF.Round(c.Z / Tolerance));
            if (!vertexIds.TryGetValue(key, out int id))
            {
                id = vertexIds.Count;
                vertexIds.Add(key, id);
            }
            cornerToVertex[i] = id;
        }
        VertexCount = vertexIds.Count;
    }

    public Mesh Mesh { get; }
    public int VertexCount { get; }

    // True when every edge belongs to exactly two triangles: the surface has no holes,
    // so the volume (and the gram estimate) can be trusted.
    public bool IsWatertight()
    {
        var edgeUse = new Dictionary<long, int>(Mesh.TriangleCount * 2);
        for (int t = 0; t < Mesh.TriangleCount; t++)
        {
            for (int e = 0; e < 3; e++)
            {
                int a = cornerToVertex[3 * t + e];
                int b = cornerToVertex[3 * t + (e + 1) % 3];
                if (a == b)
                {
                    continue; // collapsed edge of a degenerate triangle
                }
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                edgeUse[key] = edgeUse.GetValueOrDefault(key) + 1;
            }
        }
        return edgeUse.Count > 0 && edgeUse.Values.All(count => count == 2);
    }

    // Groups the triangles into separate bodies (parts that do not touch).
    // Returns, per triangle, the number of its body; bodies are numbered 0..count-1.
    public int[] FindBodies(out int bodyCount)
    {
        var parent = new int[VertexCount];
        for (int i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        for (int t = 0; t < Mesh.TriangleCount; t++)
        {
            int a = Find(cornerToVertex[3 * t]);
            int b = Find(cornerToVertex[3 * t + 1]);
            int c = Find(cornerToVertex[3 * t + 2]);
            parent[b] = a;
            parent[Find(c)] = a;
        }

        var bodyOfRoot = new Dictionary<int, int>();
        var bodies = new int[Mesh.TriangleCount];
        for (int t = 0; t < Mesh.TriangleCount; t++)
        {
            int root = Find(cornerToVertex[3 * t]);
            if (!bodyOfRoot.TryGetValue(root, out int body))
            {
                body = bodyOfRoot.Count;
                bodyOfRoot.Add(root, body);
            }
            bodies[t] = body;
        }
        bodyCount = bodyOfRoot.Count;
        return bodies;
    }
}

public sealed record CleanResult(Mesh Mesh, int RemovedBodies, int RemovedTriangles);

// Tidies up a scanned mesh.
public static class MeshCleaner
{
    // Removes loose bodies that are much smaller than the biggest one (crumbs and bits of the
    // table around a scanned object). minShare = 0.05: a body with less than 5 % of the biggest
    // body's surface is removed. Bodies that are big enough stay, so multi-part models survive.
    public static CleanResult RemoveSmallBodies(Mesh mesh, double minShare = 0.05)
    {
        var topology = new MeshTopology(mesh);
        int[] bodies = topology.FindBodies(out int bodyCount);
        if (bodyCount <= 1)
        {
            return new CleanResult(mesh, 0, 0);
        }

        var area = new double[bodyCount];
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            area[bodies[t]] += mesh.CrossOf(t).Length() / 2;
        }
        double limit = area.Max() * minShare;

        var kept = new List<Vector3>(mesh.Corners.Length);
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            if (area[bodies[t]] >= limit)
            {
                kept.Add(mesh.Corners[3 * t]);
                kept.Add(mesh.Corners[3 * t + 1]);
                kept.Add(mesh.Corners[3 * t + 2]);
            }
        }
        int removedBodies = area.Count(a => a < limit);
        return new CleanResult(new Mesh(kept.ToArray()), removedBodies, mesh.TriangleCount - kept.Count / 3);
    }

    // Scales the mesh evenly so that its longest side becomes targetMm long.
    // Photos alone cannot tell the real size, so the user measures one side of the object.
    public static Mesh ScaleLongestSide(Mesh mesh, double targetMm)
    {
        if (targetMm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetMm));
        }
        Vector3 size = mesh.GetBounds().Size;
        float longest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        if (longest <= 0)
        {
            throw new InvalidOperationException("Mesh has no size.");
        }
        return mesh.Scale(targetMm / longest);
    }
}
