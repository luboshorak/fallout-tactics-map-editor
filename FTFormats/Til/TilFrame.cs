namespace FTFormats.Til;

public sealed class TilFrame
{
    internal TilFrame(int width, int height, int offsetX, int offsetY, byte[] bgraPixels)
    {
        Width = width;
        Height = height;
        OffsetX = offsetX;
        OffsetY = offsetY;
        BgraPixels = bgraPixels;
    }

    public int Width { get; }

    public int Height { get; }

    public int OffsetX { get; }

    public int OffsetY { get; }

    public ReadOnlyMemory<byte> BgraPixels { get; }
}
