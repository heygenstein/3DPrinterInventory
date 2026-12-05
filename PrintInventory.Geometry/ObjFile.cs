using System.Globalization;
using System.Numerics;

namespace PrintInventory.Geometry;

// Reads the shape (vertices and faces) of a Wavefront .obj file. Textures and normals are ignored.
// Faces with more than three corners are split into triangles.
public static class ObjFile
{
    public static Mesh Read(string path)
    {
        using var reader = new StreamReader(path);
        return Read(reader);
    }

    // Throws InvalidDataException with a Turkish message when the file is not a usable OBJ.
    public static Mesh Read(TextReader reader)
    {
        var vertices = new List<Vector3>();
        var corners = new List<Vector3>();
        string? line;
        int lineNumber = 0;
        while ((line = reader.ReadLine()) != null)
        {
            lineNumber++;
            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                continue;
            }
            if (parts[0] == "v")
            {
                if (parts.Length < 4 || !TryFloat(parts[1], out float x) || !TryFloat(parts[2], out float y) || !TryFloat(parts[3], out float z))
                {
                    throw new InvalidDataException($"OBJ dosyasında okunamayan köşe (satır {lineNumber}).");
                }
                vertices.Add(new Vector3(x, y, z));
            }
            else if (parts[0] == "f")
            {
                if (parts.Length < 4)
                {
                    throw new InvalidDataException($"OBJ dosyasında eksik yüz (satır {lineNumber}).");
                }
                var face = new Vector3[parts.Length - 1];
                for (int i = 1; i < parts.Length; i++)
                {
                    face[i - 1] = vertices[Index(parts[i], vertices.Count, lineNumber)];
                }
                for (int i = 1; i < face.Length - 1; i++) // fan: (0,1,2), (0,2,3), ...
                {
                    corners.Add(face[0]);
                    corners.Add(face[i]);
                    corners.Add(face[i + 1]);
                }
                if (corners.Count > StlFile.MaxTriangles * 3)
                {
                    throw new InvalidDataException("Model çok büyük (en fazla 4 milyon üçgen).");
                }
            }
        }
        if (corners.Count == 0)
        {
            throw new InvalidDataException("OBJ dosyasında hiç yüz yok.");
        }
        return new Mesh(corners.ToArray());
    }

    // "7", "7/2", "7//3" or "-1" (counted from the end) → 0-based index.
    private static int Index(string token, int vertexCount, int lineNumber)
    {
        string first = token.Split('/')[0];
        if (!int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) || index == 0)
        {
            throw new InvalidDataException($"OBJ dosyasında geçersiz yüz (satır {lineNumber}).");
        }
        int zeroBased = index > 0 ? index - 1 : vertexCount + index;
        if (zeroBased < 0 || zeroBased >= vertexCount)
        {
            throw new InvalidDataException($"OBJ dosyasında olmayan köşeye başvuru (satır {lineNumber}).");
        }
        return zeroBased;
    }

    private static bool TryFloat(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
}
