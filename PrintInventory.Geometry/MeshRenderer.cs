using System.Numerics;

namespace PrintInventory.Geometry;

public sealed record RenderOptions(
    int Width,
    int Height,
    int ModelColor = unchecked((int)0xFF00D4FF),     // ARGB
    int BackgroundColor = unchecked((int)0xFF0E1117),
    int BedColor = unchecked((int)0xFF1C212B),
    int GridColor = unchecked((int)0xFF2A303C),
    int OverhangColor = unchecked((int)0xFFFF4D5E),
    bool HighlightOverhangs = true,
    double OverhangDegrees = OrientationFinder.DefaultOverhangDegrees,
    BedSize? Bed = null);

// Draws a mesh standing on the bed, seen from the front right and a little above.
// A small software renderer with a depth buffer; drawn at double size and scaled down for smooth edges.
public static class MeshRenderer
{
    private const int Supersample = 2;
    private const float AzimuthDegrees = 35, ElevationDegrees = 28;

    public static RasterImage Render(Mesh mesh, Matrix4x4 rotation, RenderOptions options)
    {
        Mesh placed = mesh.Transform(rotation).PlaceOnBed();
        int w = options.Width * Supersample, h = options.Height * Supersample;

        float az = AzimuthDegrees * MathF.PI / 180, el = ElevationDegrees * MathF.PI / 180;
        var toCamera = new Vector3(MathF.Cos(el) * MathF.Sin(az), -MathF.Cos(el) * MathF.Cos(az), MathF.Sin(el));
        Vector3 right = Vector3.Normalize(Vector3.Cross(-toCamera, Vector3.UnitZ));
        Vector3 up = Vector3.Cross(right, -toCamera);
        Vector3 light = Vector3.Normalize(toCamera - 0.4f * right + 0.6f * up);

        // The area to show: the model, and the bed when there is one.
        var points = new List<Vector3>();
        Bounds bounds = placed.GetBounds();
        AddBoxCorners(points, bounds.Min, bounds.Max);
        Vector3[]? bedCorners = null;
        if (options.Bed is BedSize bed)
        {
            float hx = (float)bed.X / 2, hy = (float)bed.Y / 2;
            bedCorners = [new(-hx, -hy, 0), new(hx, -hy, 0), new(hx, hy, 0), new(-hx, hy, 0)];
            points.AddRange(bedCorners);
        }
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        foreach (Vector3 p in points)
        {
            float sx = Vector3.Dot(p, right), sy = Vector3.Dot(p, up);
            minX = MathF.Min(minX, sx); maxX = MathF.Max(maxX, sx);
            minY = MathF.Min(minY, sy); maxY = MathF.Max(maxY, sy);
        }
        float scale = 0.9f * MathF.Min(w / MathF.Max(maxX - minX, 1e-3f), h / MathF.Max(maxY - minY, 1e-3f));
        float offsetX = w / 2f - (minX + maxX) / 2 * scale;
        float offsetY = h / 2f + (minY + maxY) / 2 * scale;

        Vector3 Project(Vector3 p) =>
            new(Vector3.Dot(p, right) * scale + offsetX, offsetY - Vector3.Dot(p, up) * scale, Vector3.Dot(p, toCamera));

        var color = new int[w * h];
        var depth = new float[w * h];
        Array.Fill(color, options.BackgroundColor);
        Array.Fill(depth, float.NegativeInfinity);

        if (bedCorners != null)
        {
            Vector3[] screen = bedCorners.Select(Project).ToArray();
            DrawBed(color, depth, w, h, screen, bedCorners, options);
        }

        float overhangLimit = -MathF.Cos((float)(options.OverhangDegrees * Math.PI / 180));
        for (int t = 0; t < placed.TriangleCount; t++)
        {
            Vector3 a = placed.Corners[3 * t], b = placed.Corners[3 * t + 1], c = placed.Corners[3 * t + 2];
            Vector3 cross = Vector3.Cross(b - a, c - a);
            float length = cross.Length();
            if (length <= 0)
            {
                continue;
            }
            Vector3 n = cross / length;

            int baseColor = options.ModelColor;
            float highest = MathF.Max(a.Z, MathF.Max(b.Z, c.Z));
            if (options.HighlightOverhangs && n.Z < overhangLimit && highest > 0.3f)
            {
                baseColor = options.OverhangColor;
            }

            // Two-sided light: a face seen from behind (open meshes) is drawn darker, not black.
            float facing = Vector3.Dot(n, toCamera);
            float diffuse = MathF.Max(0, Vector3.Dot(facing >= 0 ? n : -n, light));
            float brightness = (facing >= 0 ? 0.32f : 0.18f) + 0.68f * diffuse;
            FillTriangle(color, depth, w, h, Project(a), Project(b), Project(c), Shade(baseColor, brightness));
        }

        return Downsample(color, w, h, options.Width, options.Height);
    }

    private static void AddBoxCorners(List<Vector3> points, Vector3 min, Vector3 max)
    {
        for (int i = 0; i < 8; i++)
        {
            points.Add(new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z));
        }
    }

    private static int Shade(int argb, float brightness)
    {
        int r = Math.Clamp((int)(((argb >> 16) & 0xFF) * brightness), 0, 255);
        int g = Math.Clamp((int)(((argb >> 8) & 0xFF) * brightness), 0, 255);
        int b = Math.Clamp((int)((argb & 0xFF) * brightness), 0, 255);
        return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
    }

    private static float Edge(Vector3 a, Vector3 b, float x, float y) => (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);

    private static void FillTriangle(int[] color, float[] depth, int w, int h, Vector3 a, Vector3 b, Vector3 c, int argb)
    {
        float area = Edge(a, b, c.X, c.Y);
        if (MathF.Abs(area) < 1e-6f)
        {
            return;
        }
        int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
        int x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
        int y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));

        for (int y = y0; y <= y1; y++)
        {
            float py = y + 0.5f;
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f;
                float wa = Edge(b, c, px, py) / area;
                float wb = Edge(c, a, px, py) / area;
                float wc = 1 - wa - wb;
                if (wa < 0 || wb < 0 || wc < 0)
                {
                    continue;
                }
                float z = wa * a.Z + wb * b.Z + wc * c.Z;
                int i = y * w + x;
                if (z > depth[i])
                {
                    depth[i] = z;
                    color[i] = argb;
                }
            }
        }
    }

    // The bed: a flat plate with a 10 mm grid, drawn below everything else.
    private static void DrawBed(int[] color, float[] depth, int w, int h, Vector3[] screen, Vector3[] world, RenderOptions options)
    {
        foreach ((int i, int j, int k) in new[] { (0, 1, 2), (0, 2, 3) })
        {
            Vector3 a = screen[i], b = screen[j], c = screen[k];
            float area = Edge(a, b, c.X, c.Y);
            if (MathF.Abs(area) < 1e-6f)
            {
                continue;
            }
            int x0 = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X)));
            int x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
            int y0 = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)));
            int y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
            float lineWidth = 0.35f; // mm, on the bed
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    float wa = Edge(b, c, x + 0.5f, y + 0.5f) / area;
                    float wb = Edge(c, a, x + 0.5f, y + 0.5f) / area;
                    float wc = 1 - wa - wb;
                    if (wa < 0 || wb < 0 || wc < 0)
                    {
                        continue;
                    }
                    Vector3 p = wa * world[i] + wb * world[j] + wc * world[k];
                    float gx = MathF.Abs(p.X - MathF.Round(p.X / 10) * 10);
                    float gy = MathF.Abs(p.Y - MathF.Round(p.Y / 10) * 10);
                    int index = y * w + x;
                    color[index] = gx < lineWidth || gy < lineWidth ? options.GridColor : options.BedColor;
                    depth[index] = float.MinValue; // the bed is behind everything
                }
            }
        }
    }

    private static RasterImage Downsample(int[] color, int w, int h, int outW, int outH)
    {
        var image = new RasterImage(outW, outH);
        for (int y = 0; y < outH; y++)
        {
            for (int x = 0; x < outW; x++)
            {
                int r = 0, g = 0, b = 0;
                for (int dy = 0; dy < Supersample; dy++)
                {
                    for (int dx = 0; dx < Supersample; dx++)
                    {
                        int p = color[(y * Supersample + dy) * w + x * Supersample + dx];
                        r += (p >> 16) & 0xFF;
                        g += (p >> 8) & 0xFF;
                        b += p & 0xFF;
                    }
                }
                int n = Supersample * Supersample;
                image.Pixels[y * outW + x] = unchecked((int)0xFF000000) | (r / n << 16) | (g / n << 8) | (b / n);
            }
        }
        return image;
    }
}
