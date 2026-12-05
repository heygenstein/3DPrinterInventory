using System.IO.Compression;
using System.Numerics;

namespace PrintInventory.Geometry;

// A picture as plain pixels: 0xAARRGGBB per pixel, row by row from the top.
public sealed class RasterImage(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int[] Pixels { get; } = new int[width * height];

    // Writes the picture as a PNG file (no image library needed).
    public void SavePng(Stream stream)
    {
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        WriteBigEndian(header, 0, (uint)Width);
        WriteBigEndian(header, 4, (uint)Height);
        header[8] = 8; // bits per channel
        header[9] = 6; // RGBA
        WriteChunk(stream, "IHDR", header);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[1 + Width * 4]; // filter byte 0 ("none") + pixels
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int argb = Pixels[y * Width + x];
                    int o = 1 + x * 4;
                    row[o] = (byte)(argb >> 16);
                    row[o + 1] = (byte)(argb >> 8);
                    row[o + 2] = (byte)argb;
                    row[o + 3] = (byte)(argb >> 24);
                }
                zlib.Write(row);
            }
        }
        WriteChunk(stream, "IDAT", compressed.ToArray());
        WriteChunk(stream, "IEND", []);
    }

    public void SavePng(string path)
    {
        string partial = path + ".part";
        using (FileStream file = File.Create(partial))
        {
            SavePng(file);
        }
        File.Move(partial, path, overwrite: true);
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var buffer = new byte[4];
        WriteBigEndian(buffer, 0, (uint)data.Length);
        stream.Write(buffer);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        uint crc = Crc32(typeBytes, 0xFFFFFFFF, finish: false); // the CRC covers type and data
        crc = Crc32(data, crc, finish: true);
        WriteBigEndian(buffer, 0, crc);
        stream.Write(buffer);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32(byte[] data, uint crc, bool finish)
    {
        foreach (byte b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return finish ? crc ^ 0xFFFFFFFF : crc;
    }

    private static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }
}
