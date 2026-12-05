using System.Globalization;
using System.Numerics;
using System.Text;

namespace PrintInventory.Geometry;

// Reads binary and text (ASCII) STL files and writes binary STL files.
public static class StlFile
{
    // 4 million triangles is about 200 MB as binary STL; anything bigger is not a printable model.
    public const int MaxTriangles = 4_000_000;

    public static Mesh Read(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Read(stream);
    }

    // Throws InvalidDataException with a Turkish message when the file is not a usable STL.
    public static Mesh Read(Stream stream)
    {
        // Some binary files also start with "solid", so the size decides first.
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();

        Mesh mesh;
        if (bytes.Length >= 84)
        {
            uint count = BitConverter.ToUInt32(bytes, 80);
            if (count > 0 && count <= MaxTriangles && bytes.Length == 84 + 50L * count)
            {
                mesh = ReadBinary(bytes, (int)count);
                return Validate(mesh);
            }
        }

        string start = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 256)).TrimStart();
        if (!start.StartsWith("solid", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Bu dosya STL değil veya bozuk.");
        }
        mesh = ReadAscii(bytes);
        return Validate(mesh);
    }

    private static Mesh ReadBinary(byte[] bytes, int count)
    {
        var corners = new Vector3[count * 3];
        ReadOnlySpan<byte> span = bytes;
        for (int t = 0; t < count; t++)
        {
            int offset = 84 + t * 50 + 12; // skip the stored normal; it is often wrong
            for (int c = 0; c < 3; c++)
            {
                int o = offset + c * 12;
                corners[t * 3 + c] = new Vector3(
                    BitConverter.ToSingle(span.Slice(o, 4)),
                    BitConverter.ToSingle(span.Slice(o + 4, 4)),
                    BitConverter.ToSingle(span.Slice(o + 8, 4)));
            }
        }
        return new Mesh(corners);
    }

    private static Mesh ReadAscii(byte[] bytes)
    {
        var corners = new List<Vector3>();
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.ASCII);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            ReadOnlySpan<char> text = line.AsSpan().Trim();
            if (!text.StartsWith("vertex", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            string[] parts = text[6..].ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3
                || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                || !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
            {
                throw new InvalidDataException($"STL dosyasında okunamayan satır: {line.Trim()}");
            }
            corners.Add(new Vector3(x, y, z));
            if (corners.Count > MaxTriangles * 3)
            {
                throw new InvalidDataException("Model çok büyük (en fazla 4 milyon üçgen).");
            }
        }
        if (corners.Count % 3 != 0)
        {
            throw new InvalidDataException("STL dosyası yarım kalmış.");
        }
        return new Mesh(corners.ToArray());
    }

    private static Mesh Validate(Mesh mesh)
    {
        if (mesh.TriangleCount == 0)
        {
            throw new InvalidDataException("STL dosyasında hiç üçgen yok.");
        }
        foreach (Vector3 corner in mesh.Corners)
        {
            if (!float.IsFinite(corner.X) || !float.IsFinite(corner.Y) || !float.IsFinite(corner.Z))
            {
                throw new InvalidDataException("STL dosyasında geçersiz sayılar var.");
            }
        }
        return mesh;
    }

    public static void WriteBinary(string path, Mesh mesh, string header = "PrintInventory")
    {
        string partial = path + ".part";
        using (FileStream stream = File.Create(partial))
        {
            WriteBinary(stream, mesh, header);
        }
        File.Move(partial, path, overwrite: true);
    }

    public static void WriteBinary(Stream stream, Mesh mesh, string header = "PrintInventory")
    {
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        var headerBytes = new byte[80];
        Encoding.ASCII.GetBytes(header, 0, Math.Min(header.Length, 80), headerBytes, 0);
        writer.Write(headerBytes);
        writer.Write((uint)mesh.TriangleCount);
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            Vector3 normal = mesh.CrossOf(t);
            normal = normal == Vector3.Zero ? Vector3.Zero : Vector3.Normalize(normal);
            Write(writer, normal);
            Write(writer, mesh.Corners[3 * t]);
            Write(writer, mesh.Corners[3 * t + 1]);
            Write(writer, mesh.Corners[3 * t + 2]);
            writer.Write((ushort)0);
        }
    }

    private static void Write(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }
}
