using System.Windows.Media.Imaging;

namespace Skynet_Tactics_Editor;

public sealed class TileVisual
{
    private readonly byte[] _bgraPixels;

    public TileVisual(BitmapSource image, int offsetX, int offsetY, byte[] bgraPixels)
    {
        Image = image;
        OffsetX = offsetX;
        OffsetY = offsetY;
        _bgraPixels = bgraPixels;
        MagentaRatio = CalculateMagentaRatio(bgraPixels);
        LooksLikeMissingTexture = MagentaRatio >= 0.125;
    }

    public BitmapSource Image { get; }

    public int OffsetX { get; }

    public int OffsetY { get; }

    public bool LooksLikeMissingTexture { get; }

    public double MagentaRatio { get; }

    public bool IsOpaque(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Image.PixelWidth || y >= Image.PixelHeight)
            return false;

        int alphaOffset = checked((x + y * Image.PixelWidth) * 4 + 3);
        return _bgraPixels[alphaOffset] >= 24;
    }

    private static double CalculateMagentaRatio(byte[] pixels)
    {
        int opaque = 0;
        int magenta = 0;

        for (int offset = 0; offset + 3 < pixels.Length; offset += 4)
        {
            if (pixels[offset + 3] < 24)
                continue;

            opaque++;

            if (pixels[offset] >= 100 && pixels[offset + 1] <= 75 && pixels[offset + 2] >= 175)
                magenta++;
        }

        return magenta < 16 ? 0 : (double)magenta / Math.Max(1, opaque);
    }
}
