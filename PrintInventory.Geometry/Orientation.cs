using System.Numerics;

namespace PrintInventory.Geometry;

public readonly record struct BedSize(double X, double Y, double Z);

// One way to put the model on the bed, with what it means for printing.
public sealed record OrientationResult(
    Matrix4x4 Rotation,          // turns the original model into this orientation (around its origin)
    string Description,          // Turkish, for the screen
    bool IsOriginal,             // the orientation the file already had
    double SupportAreaMm2,       // overhang area (projected on the bed) that needs support
    double SupportVolumeMm3,     // rough volume under the overhangs (where support would be)
    double ContactAreaMm2,       // area that lies flat on the bed
    double HorizontalAreaMm2,    // flat-ish surfaces: printed as top/bottom layers
    double SideAreaMm2,          // steep surfaces: printed as walls
    Vector3 Size,                // width (X), depth (Y), height (Z) after rotation
    double ZTurnDegrees,         // extra turn around the vertical axis needed to fit the bed
    bool FitsBed,
    double Score);               // lower is better

// Tries a number of ways to lay the model on the bed and ranks them:
// least support first, then a wide flat base, then a low height (faster, fewer layers).
public static class OrientationFinder
{
    public const double DefaultOverhangDegrees = 45;
    private const double BedMarginMm = 5; // keep away from the bed edges (clips, brim)

    public static IReadOnlyList<OrientationResult> Evaluate(Mesh mesh, BedSize bed, double overhangDegrees = DefaultOverhangDegrees)
    {
        double totalArea = Math.Max(mesh.SurfaceArea(), 1e-6);
        var results = new List<OrientationResult>();
        foreach ((Vector3 down, string description) in CandidateDirections(mesh, totalArea))
        {
            Matrix4x4 rotation = RotationToBed(down);
            results.Add(Measure(mesh, rotation, description, down == -Vector3.UnitZ, bed, overhangDegrees, totalArea));
        }
        return results.OrderBy(r => r.FitsBed ? 0 : 1).ThenBy(r => r.Score).ToList();
    }

    // The six sides of the box, plus the biggest flat faces of the model itself
    // (a flat face on the bed is usually the best base).
    private static List<(Vector3 Down, string Description)> CandidateDirections(Mesh mesh, double totalArea)
    {
        var candidates = new List<(Vector3, string)>
        {
            (-Vector3.UnitZ, "Dosyadaki gibi"),
            (Vector3.UnitZ, "Ters çevrilmiş"),
            (Vector3.UnitX, "Sağ yanına yatırılmış"),
            (-Vector3.UnitX, "Sol yanına yatırılmış"),
            (Vector3.UnitY, "Arkasına yatırılmış"),
            (-Vector3.UnitY, "Önüne yatırılmış")
        };

        // Group triangles by their (rounded) normal and add up the area of each group.
        var groups = new Dictionary<(int, int, int), (Vector3 Sum, double Area)>();
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            Vector3 cross = mesh.CrossOf(t);
            float length = cross.Length();
            if (length <= 0)
            {
                continue;
            }
            Vector3 n = cross / length;
            var key = ((int)MathF.Round(n.X * 50), (int)MathF.Round(n.Y * 50), (int)MathF.Round(n.Z * 50));
            (Vector3 sum, double area) = groups.GetValueOrDefault(key);
            groups[key] = (sum + cross / 2, area + length / 2);
        }

        foreach ((Vector3 sum, double area) in groups.Values.OrderByDescending(g => g.Area).Take(8))
        {
            if (area < totalArea * 0.02)
            {
                break;
            }
            Vector3 normal = Vector3.Normalize(sum);
            bool alreadyThere = candidates.Any(c => Vector3.Dot(c.Item1, normal) > 0.999f);
            if (!alreadyThere)
            {
                candidates.Add((normal, "Geniş düz yüzü tabanda"));
            }
        }
        return candidates;
    }

    // A rotation that turns the direction "down" so it points to -Z (onto the bed).
    public static Matrix4x4 RotationToBed(Vector3 down)
    {
        down = Vector3.Normalize(down);
        Vector3 target = -Vector3.UnitZ;
        float dot = Vector3.Dot(down, target);
        if (dot > 0.99999f)
        {
            return Matrix4x4.Identity;
        }
        if (dot < -0.99999f)
        {
            return Matrix4x4.CreateRotationX(MathF.PI); // upside down
        }
        Vector3 axis = Vector3.Normalize(Vector3.Cross(down, target));
        return Matrix4x4.CreateFromAxisAngle(axis, MathF.Acos(dot));
    }

    private static OrientationResult Measure(Mesh mesh, Matrix4x4 rotation, string description, bool isOriginal,
        BedSize bed, double overhangDegrees, double totalArea)
    {
        Vector3[] corners = new Vector3[mesh.Corners.Length];
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (int i = 0; i < corners.Length; i++)
        {
            corners[i] = Vector3.Transform(mesh.Corners[i], rotation);
            min = Vector3.Min(min, corners[i]);
            max = Vector3.Max(max, corners[i]);
        }

        double overhangLimit = -Math.Cos(overhangDegrees * Math.PI / 180); // n.z below this needs support
        double support = 0, supportVolume = 0, contact = 0, horizontal = 0, side = 0;
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            Vector3 a = corners[3 * t], b = corners[3 * t + 1], c = corners[3 * t + 2];
            Vector3 cross = Vector3.Cross(b - a, c - a);
            double length = cross.Length();
            if (length <= 0)
            {
                continue;
            }
            double area = length / 2;
            double nz = cross.Z / length;

            double highest = Math.Max(a.Z, Math.Max(b.Z, c.Z)) - min.Z;

            if (Math.Abs(nz) > 0.7)
            {
                horizontal += area;
            }
            else
            {
                side += area;
            }

            if (nz < -0.985 && highest < 0.15)
            {
                contact += area;
            }
            else if (nz < overhangLimit && highest > 0.3) // not lying on the bed
            {
                double projected = area * -nz;
                support += projected;
                supportVolume += projected * ((a.Z + b.Z + c.Z) / 3 - min.Z);
            }
        }

        Vector3 size = max - min;
        double zTurn = FindTurnThatFits(corners, size, bed, out bool fits);
        if (zTurn != 0)
        {
            rotation *= Matrix4x4.CreateRotationZ((float)(zTurn * Math.PI / 180));
            size = MeasureTurned(corners, zTurn);
        }

        // Support costs the most (material, time, ugly surface), then a weak base, then height.
        double maxSide = Math.Max(size.X, Math.Max(size.Y, size.Z));
        double score = support / totalArea * 100
                       - Math.Min(contact / totalArea * 100, 10) * 0.5
                       + size.Z / Math.Max(maxSide, 1e-6) * 2;

        return new OrientationResult(rotation, description, isOriginal, support, supportVolume, contact,
            horizontal, side, size, zTurn, fits, score);
    }

    // 0 when the footprint already fits; otherwise the smallest turn (degrees) that makes it fit.
    private static double FindTurnThatFits(Vector3[] corners, Vector3 size, BedSize bed, out bool fits)
    {
        double maxX = bed.X - 2 * BedMarginMm, maxY = bed.Y - 2 * BedMarginMm;
        if (size.Z > bed.Z)
        {
            fits = false;
            return 0;
        }
        for (int degrees = 0; degrees < 180; degrees += 5)
        {
            Vector3 turned = degrees == 0 ? size : MeasureTurned(corners, degrees);
            if (turned.X <= maxX && turned.Y <= maxY)
            {
                fits = true;
                return degrees;
            }
        }
        fits = false;
        return 0;
    }

    private static Vector3 MeasureTurned(Vector3[] corners, double degrees)
    {
        double radians = degrees * Math.PI / 180;
        float cos = (float)Math.Cos(radians), sin = (float)Math.Sin(radians);
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (Vector3 p in corners)
        {
            float x = p.X * cos - p.Y * sin;
            float y = p.X * sin + p.Y * cos;
            minX = MathF.Min(minX, x); maxX = MathF.Max(maxX, x);
            minY = MathF.Min(minY, y); maxY = MathF.Max(maxY, y);
            minZ = MathF.Min(minZ, p.Z); maxZ = MathF.Max(maxZ, p.Z);
        }
        return new Vector3(maxX - minX, maxY - minY, maxZ - minZ);
    }
}
