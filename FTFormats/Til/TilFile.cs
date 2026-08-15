using FTFormats.Mis;
using System.Buffers.Binary;

namespace FTFormats.Til;

public sealed class TilFile
{
    private static ReadOnlySpan<byte> TileSignature => "<tile>\0"u8;
    private static ReadOnlySpan<byte> TileDataSignature => "<tiledata>\01"u8;
    private static ReadOnlySpan<byte> ZarSignature => "<zar>\0"u8;

    private TilFile(
        int sizeX,
        int sizeY,
        int sizeZ,
        int typeId,
        int surfaceId,
        IReadOnlyList<TilFrame> frames)
    {
        SizeX = sizeX;
        SizeY = sizeY;
        SizeZ = sizeZ;
        TypeId = typeId;
        SurfaceId = surfaceId;
        Frames = frames;
    }

    public int SizeX { get; }
    public int SizeY { get; }
    public int SizeZ { get; }
    public int TypeId { get; }
    public int SurfaceId { get; }
    public IReadOnlyList<TilFrame> Frames { get; }
    public TilFrame FirstFrame => Frames[0];

    public static TilFile Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllBytes(path));
    }

    public static TilFile Parse(ReadOnlySpan<byte> data)
    {
        var reader = new SpanReader(data);
        reader.Expect(TileSignature);
        short version = reader.ReadInt16();

        if (version == 0x3031)
            reader.ExpectByte(0);

        int sizeZ = reader.ReadByte();
        int sizeY = reader.ReadByte();
        int sizeX = reader.ReadByte();
        int tileOffsetX = reader.ReadInt32();
        int tileOffsetY = reader.ReadInt32();

        // Overall image bounds. Individual ZAR frames carry their own dimensions.
        reader.Skip(8);

        int typeId = reader.ReadByte();
        int surfaceId = reader.ReadByte();
        reader.Skip(1); // flags

        int unknownSize = version switch
        {
            (short)'9' => 0,
            (short)'7' => 2,
            (short)'6' => 3,
            _ => 1
        };

        reader.Skip(unknownSize);
        reader.Expect(TileDataSignature);
        reader.ExpectByte(0);

        int frameCount = reader.ReadInt32();

        if (frameCount is < 1 or > 10_000)
            throw new MisFormatException($"Invalid TIL frame count {frameCount}.");

        var frames = new List<TilFrame>(frameCount);
        int adjustedTileOffsetX = tileOffsetX - 6 * (sizeX - sizeZ);
        int adjustedTileOffsetY = tileOffsetY - 3 * (sizeX + sizeZ);

        for (int index = 0; index < frameCount; index++)
        {
            PackedImage image = ReadPackedImage(ref reader);
            int frameOffsetX = reader.ReadInt32();
            int frameOffsetY = reader.ReadInt32();

            frames.Add(new TilFrame(
                image.Width,
                image.Height,
                frameOffsetX - adjustedTileOffsetX,
                frameOffsetY - adjustedTileOffsetY,
                image.Pixels));
        }

        return new TilFile(sizeX, sizeY, sizeZ, typeId, surfaceId, frames);
    }

    private static PackedImage ReadPackedImage(ref SpanReader reader)
    {
        reader.Expect(ZarSignature);
        byte zarVersion = reader.ReadByte();
        reader.Skip(1); // zero separator
        int width = reader.ReadInt32();
        int height = reader.ReadInt32();
        bool hasPalette = reader.ReadByte() != 0;

        if (zarVersion is not ((byte)'3') and not ((byte)'4'))
            throw new MisFormatException($"Unsupported ZAR version {(char)zarVersion}.");

        if (width <= 0 || height <= 0 || width > 16_384 || height > 16_384)
            throw new MisFormatException($"Invalid ZAR dimensions {width} × {height}.");

        byte[] palette = hasPalette ? ReadPalette(ref reader) : [];

        if (!hasPalette)
            throw new MisFormatException("A TIL frame without an embedded palette is not supported.");

        int defaultIndex = zarVersion == (byte)'4' && hasPalette
            ? reader.ReadByte()
            : 0;
        uint encodedLength = reader.ReadUInt32();

        if (encodedLength > int.MaxValue || encodedLength > reader.Remaining)
            throw new MisFormatException($"Invalid ZAR data length {encodedLength}.");

        int encodedEnd = checked(reader.Position + (int)encodedLength);
        int totalPixels = checked(width * height);
        byte[] pixels = new byte[checked(totalPixels * 4)];
        int outputPixel = 0;

        while (outputPixel < totalPixels && reader.Position < encodedEnd)
        {
            byte encoded = reader.ReadByte();
            int runLength = encoded >> 2;
            int command = encoded & 3;

            if (outputPixel > totalPixels - runLength)
                throw new MisFormatException("Invalid ZAR run length.");

            switch (command)
            {
                case 0:
                    outputPixel += runLength;
                    break;

                case 1:
                    for (int index = 0; index < runLength; index++)
                        WritePaletteColor(pixels, outputPixel++, palette, reader.ReadByte(), 255);
                    break;

                case 2:
                    for (int index = 0; index < runLength; index++)
                    {
                        int paletteIndex = reader.ReadByte();
                        byte alpha = reader.ReadByte();
                        WritePaletteColor(pixels, outputPixel++, palette, paletteIndex, alpha);
                    }
                    break;

                case 3:
                    for (int index = 0; index < runLength; index++)
                        WritePaletteColor(pixels, outputPixel++, palette, defaultIndex, reader.ReadByte());
                    break;
            }
        }

        if (reader.Position > encodedEnd)
            throw new MisFormatException("The ZAR stream exceeds its declared data length.");

        reader.Skip(encodedEnd - reader.Position);

        return new PackedImage(width, height, pixels);
    }

    private static byte[] ReadPalette(ref SpanReader reader)
    {
        int colorCount = reader.ReadInt32();

        if (colorCount is < 1 or > 256)
            throw new MisFormatException($"Invalid palette size {colorCount}.");

        return reader.ReadBytes(checked(colorCount * 4)).ToArray();
    }

    private static void WritePaletteColor(
        Span<byte> output,
        int outputPixel,
        ReadOnlySpan<byte> palette,
        int paletteIndex,
        byte? alpha)
    {
        int paletteOffset = checked(paletteIndex * 4);

        if (paletteOffset > palette.Length - 4)
            throw new MisFormatException($"Palette index {paletteIndex} is out of range.");

        int outputOffset = checked(outputPixel * 4);

        // Legacy palettes are stored as BGRA, which is also WPF's native byte order.
        output[outputOffset] = palette[paletteOffset];
        output[outputOffset + 1] = palette[paletteOffset + 1];
        output[outputOffset + 2] = palette[paletteOffset + 2];
        output[outputOffset + 3] = alpha ?? palette[paletteOffset + 3];
    }

    private readonly record struct PackedImage(int Width, int Height, byte[] Pixels);

    private ref struct SpanReader
    {
        private readonly ReadOnlySpan<byte> _data;

        public SpanReader(ReadOnlySpan<byte> data)
        {
            _data = data;
            Position = 0;
        }

        public int Position { get; private set; }

        public int Remaining => _data.Length - Position;

        public byte ReadByte() => ReadBytes(1)[0];

        public short ReadInt16() => BinaryPrimitives.ReadInt16LittleEndian(ReadBytes(2));

        public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(ReadBytes(4));

        public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian(ReadBytes(4));

        public ReadOnlySpan<byte> ReadBytes(int length)
        {
            EnsureAvailable(length);
            ReadOnlySpan<byte> result = _data.Slice(Position, length);
            Position += length;
            return result;
        }

        public void Skip(int length)
        {
            EnsureAvailable(length);
            Position += length;
        }

        public void Expect(ReadOnlySpan<byte> expected)
        {
            int offset = Position;

            if (!ReadBytes(expected.Length).SequenceEqual(expected))
                throw new MisFormatException($"Unexpected TIL data at offset {offset}.");
        }

        public void ExpectByte(byte expected)
        {
            int offset = Position;

            if (ReadByte() != expected)
                throw new MisFormatException($"Unexpected TIL data at offset {offset}.");
        }

        private void EnsureAvailable(int length)
        {
            if (length < 0 || Position > _data.Length - length)
                throw new MisFormatException("Unexpected end of TIL data.");
        }
    }
}
