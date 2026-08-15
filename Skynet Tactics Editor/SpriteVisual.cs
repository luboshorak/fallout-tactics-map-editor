using System.Windows.Media.Imaging;

namespace Skynet_Tactics_Editor;

public sealed class SpriteVisual
{
    private readonly byte[] _bgraPixels;

    public SpriteVisual(
        BitmapSource image,
        int offsetX,
        int offsetY,
        int sizeX,
        int sizeY,
        int sizeZ,
        byte[] bgraPixels)
    {
        Image = image;
        OffsetX = offsetX;
        OffsetY = offsetY;
        SizeX = sizeX;
        SizeY = sizeY;
        SizeZ = sizeZ;
        _bgraPixels = bgraPixels;
    }

    public BitmapSource Image { get; }

    public int OffsetX { get; }

    public int OffsetY { get; }

    public int SizeX { get; }

    public int SizeY { get; }

    public int SizeZ { get; }

    public bool IsOpaque(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Image.PixelWidth || y >= Image.PixelHeight)
            return false;

        int alphaOffset = checked((x + y * Image.PixelWidth) * 4 + 3);
        return _bgraPixels[alphaOffset] >= 24;
    }
}
