namespace PrintInventory.Scanning.Scans;

// Checks that an uploaded file really is a photo: both the name extension and the first bytes must agree.
public static class PhotoType
{
    // Returns the extension to store the file with, or null when the file is not accepted.
    public static string? Detect(string? fileName, ReadOnlySpan<byte> header)
    {
        string extension = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        return extension switch
        {
            ".jpg" or ".jpeg" when IsJpeg(header) => ".jpg",
            ".png" when IsPng(header) => ".png",
            ".heic" or ".heif" when IsHeic(header) => ".heic",
            _ => null
        };
    }

    private static bool IsJpeg(ReadOnlySpan<byte> h) => h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF;

    private static bool IsPng(ReadOnlySpan<byte> h) =>
        h.Length >= 8 && h[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

    // HEIC files start with an "ftyp" box that names the brand.
    private static bool IsHeic(ReadOnlySpan<byte> h)
    {
        if (h.Length < 12 || !h.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            return false;
        }
        ReadOnlySpan<byte> brand = h.Slice(8, 4);
        return brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8) || brand.SequenceEqual("heim"u8)
               || brand.SequenceEqual("heis"u8) || brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8);
    }
}
