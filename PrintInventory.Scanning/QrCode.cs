using QRCoder;

namespace PrintInventory.Scanning;

public static class QrCode
{
    // A PNG picture of a QR code for the text (pixelsPerModule: size of one square).
    public static byte[] Png(string text, int pixelsPerModule = 8)
    {
        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(pixelsPerModule);
    }
}
