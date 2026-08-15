namespace FTFormats.Spr;

public sealed class SprFrame
{
    internal SprFrame(
        int width,
        int height,
        int offsetX,
        int offsetY,
        int sizeX,
        int sizeY,
        int sizeZ,
        byte[] bgraPixels)
    {
        Width = width;
        Height = height;
        OffsetX = offsetX;
        OffsetY = offsetY;
        SizeX = sizeX;
        SizeY = sizeY;
        SizeZ = sizeZ;
        BgraPixels = bgraPixels;
    }

    public int Width { get; }

    public int Height { get; }

    public int OffsetX { get; }

    public int OffsetY { get; }

    public int SizeX { get; }

    public int SizeY { get; }

    public int SizeZ { get; }

    public ReadOnlyMemory<byte> BgraPixels { get; }
}
