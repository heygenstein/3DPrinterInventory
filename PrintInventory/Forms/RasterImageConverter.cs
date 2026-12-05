using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PrintInventory.Geometry;

namespace PrintInventory.Forms;

public static class RasterImageConverter
{
    // RasterImage pixels are 0xAARRGGBB, the same layout as a 32-bit ARGB bitmap.
    public static Bitmap ToBitmap(RasterImage image)
    {
        var bitmap = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, image.Width, image.Height),
            ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < image.Height; y++)
            {
                Marshal.Copy(image.Pixels, y * image.Width, data.Scan0 + y * data.Stride, image.Width);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return bitmap;
    }
}
