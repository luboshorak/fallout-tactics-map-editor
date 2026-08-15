using FTFormats.Mis;
using System.IO.Compression;
using System.Text;

namespace FTFormats.Spr;

/// <summary>
/// Reads one useful still frame from Fallout Tactics' layered legacy SPR format.
/// The format layout was cross-checked against FreeFT's legacy sprite converter.
/// </summary>
public static class SprFile
{
    private static readonly byte[] SpriteSignature = Encoding.ASCII.GetBytes("<sprite>\0");
    private static readonly byte[] AnimationSignature = Encoding.ASCII.GetBytes("<spranim>\01\0");
    private static readonly byte[] ImageSignature = Encoding.ASCII.GetBytes("<spranim_img>\0");
    private static readonly byte[] ZarSignature = Encoding.ASCII.GetBytes("<zar>\0");

    public static SprFrame LoadPreview(
        Stream stream,
        int direction = 0,
        int? sequenceIndex = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return ParsePreview(copy.ToArray(), direction, sequenceIndex);
    }

    public static SprFrame ParsePreview(
        ReadOnlyMemory<byte> data,
        int direction = 0,
        int? sequenceIndex = null)
    {
        using var stream = new MemoryStream(data.ToArray(), writable: false);
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        Expect(reader, SpriteSignature);
        reader.ReadInt16();
        int sizeZ = reader.ReadByte();
        int sizeY = reader.ReadByte();
        int sizeX = reader.ReadByte();
        int spriteOffsetX = reader.ReadInt32();
        int spriteOffsetY = reader.ReadInt32();
        ReadExactly(reader, 3);

        int sequenceCount = reader.ReadInt32();

        if (sequenceCount is < 1 or > 100_000)
            throw new MisFormatException($"Invalid SPR sequence count {sequenceCount}.");

        var sequences = new List<SequenceInfo>(sequenceCount);

        for (int sequenceNumber = 0; sequenceNumber < sequenceCount; sequenceNumber++)
        {
            int storedFrameCount = reader.ReadInt16();
            reader.ReadInt16();

            if (storedFrameCount is < 1 or > 100_000)
                throw new MisFormatException($"Invalid SPR frame count {storedFrameCount}.");

            short[] frameData = new short[storedFrameCount];

            for (int index = 0; index < frameData.Length; index++)
                frameData[index] = reader.ReadInt16();

            SkipExactly(reader, checked(storedFrameCount * sizeof(int)));
            string name = ReadString(reader);
            int collectionIndex = reader.ReadInt16();
            sequences.Add(new SequenceInfo(name, collectionIndex, frameData));
        }

        int collectionCount = reader.ReadInt32();

        if (collectionCount is < 1 or > 100_000)
            throw new MisFormatException($"Invalid SPR collection count {collectionCount}.");

        var collections = new List<CollectionInfo>(collectionCount);

        for (int collectionIndex = 0; collectionIndex < collectionCount; collectionIndex++)
        {
            Expect(reader, AnimationSignature);
            int dataOffset = reader.ReadInt32();
            string name = ReadString(reader);
            int frameCount = reader.ReadInt32();
            int directionCount = reader.ReadInt32();

            if (frameCount is < 1 or > 100_000 || directionCount is < 1 or > 128)
                throw new MisFormatException(
                    $"Invalid SPR collection dimensions {frameCount} × {directionCount}.");

            var rectangles = new FrameRectangle[checked(frameCount * directionCount)];

            for (int index = 0; index < rectangles.Length; index++)
            {
                rectangles[index] = new FrameRectangle(
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32());
            }

            collections.Add(new CollectionInfo(
                name,
                dataOffset,
                frameCount,
                directionCount,
                rectangles));
        }

        SequenceInfo sequence = FindPreviewSequence(sequences, collectionCount, sequenceIndex);
        CollectionInfo collection = collections[sequence.CollectionIndex];
        int frameIndex = sequence.FrameData.FirstOrDefault(value => value >= 0);
        frameIndex = Math.Clamp(frameIndex, 0, collection.FrameCount - 1);
        int directionIndex = ((direction % collection.DirectionCount) + collection.DirectionCount) %
            collection.DirectionCount;
        FrameRectangle rectangle = collection.Rectangles[
            frameIndex * collection.DirectionCount + directionIndex];

        if (rectangle.Width is < 1 or > 16_384 || rectangle.Height is < 1 or > 16_384)
            throw new MisFormatException(
                $"Invalid SPR preview dimensions {rectangle.Width} × {rectangle.Height}.");

        int collectionEnd = sequence.CollectionIndex + 1 < collections.Count
            ? collections[sequence.CollectionIndex + 1].DataOffset
            : checked((int)stream.Length);
        byte[] output = new byte[checked(rectangle.Width * rectangle.Height * 4)];
        (byte[] imageData, char imageType) = ReadCollectionData(
            reader,
            collection.DataOffset,
            collectionEnd);
        int imageCountPerLayer = checked(collection.FrameCount * collection.DirectionCount);
        int totalImageCount = checked(imageCountPerLayer * 4);
        int[] targetImages = new int[4];

        for (int layer = 0; layer < targetImages.Length; layer++)
        {
            targetImages[layer] = imageType == '1'
                ? checked((frameIndex * collection.DirectionCount + directionIndex) * 4 + layer)
                : checked(
                    layer * imageCountPerLayer +
                    directionIndex * collection.FrameCount +
                    frameIndex);
        }

        using var imageStream = new MemoryStream(imageData, writable: false);
        using var imageReader = new BinaryReader(imageStream, Encoding.ASCII, leaveOpen: true);

        byte[][] palettes = new byte[4][];

        for (int layer = 0; layer < palettes.Length; layer++)
        {
            int colorCount = imageReader.ReadInt32();

            if (colorCount is < 0 or > 256)
                throw new MisFormatException($"Invalid SPR palette size {colorCount}.");

            palettes[layer] = ReadExactly(imageReader, checked(colorCount * 4));
        }

        for (int imageIndex = 0;
             imageIndex < totalImageCount && imageStream.Position < imageStream.Length;
             imageIndex++)
        {
            byte itemType = imageReader.ReadByte();

            if (itemType == 0)
                continue;

            if (itemType == (byte)'<')
                break;

            if (itemType != 1)
                throw new MisFormatException($"Unknown SPR image item type {itemType}.");

            int pointX = imageReader.ReadInt32();
            int pointY = imageReader.ReadInt32();
            int layer = Array.IndexOf(targetImages, imageIndex);
            PackedLayer? packed;

            try
            {
                packed = ReadPackedLayer(imageReader, layer >= 0 ? palettes[layer] : null);
            }
            catch (MisFormatException exception)
            {
                throw new MisFormatException(
                    $"SPR image {imageIndex} in collection '{collection.Name}' is invalid: " +
                    exception.Message);
            }

            if (layer >= 0 && packed is not null)
            {
                BlendLayer(
                    output,
                    rectangle.Width,
                    rectangle.Height,
                    packed,
                    pointX,
                    pointY);
            }
        }

        int adjustedOffsetX = spriteOffsetX - 6 * (sizeX - sizeZ);
        int adjustedOffsetY = spriteOffsetY - 3 * (sizeX + sizeZ);
        return new SprFrame(
            rectangle.Width,
            rectangle.Height,
            rectangle.Left - adjustedOffsetX,
            rectangle.Top - adjustedOffsetY,
            sizeX,
            sizeY,
            sizeZ,
            output);
    }

    private static SequenceInfo FindPreviewSequence(
        IReadOnlyList<SequenceInfo> sequences,
        int collectionCount,
        int? sequenceIndex)
    {
        SequenceInfo? result = sequenceIndex is >= 0 && sequenceIndex < sequences.Count
            ? sequences[sequenceIndex.Value]
            : null;

        if (result is not null &&
            (result.CollectionIndex < 0 || result.CollectionIndex >= collectionCount ||
             !result.FrameData.Any(value => value >= 0)))
        {
            result = null;
        }

        result ??= sequences.FirstOrDefault(sequence =>
            sequence.Name.Equals("Stand", StringComparison.OrdinalIgnoreCase) &&
            sequence.CollectionIndex >= 0 &&
            sequence.CollectionIndex < collectionCount);

        result ??= sequences.FirstOrDefault(sequence =>
            sequence.Name.StartsWith("StandBreathe", StringComparison.OrdinalIgnoreCase) &&
            sequence.CollectionIndex >= 0 &&
            sequence.CollectionIndex < collectionCount);

        result ??= sequences.FirstOrDefault(sequence =>
            sequence.CollectionIndex >= 0 &&
            sequence.CollectionIndex < collectionCount &&
            sequence.FrameData.Any(value => value >= 0));

        return result ?? throw new MisFormatException("SPR contains no renderable sequence.");
    }

    private static (byte[] Data, char ImageType) ReadCollectionData(
        BinaryReader reader,
        int offset,
        int end)
    {
        if (offset < 0 || end <= offset || end > reader.BaseStream.Length)
            throw new MisFormatException("Invalid SPR collection offset.");

        reader.BaseStream.Position = offset;
        Expect(reader, ImageSignature);
        char imageType = (char)reader.ReadInt16();

        if (imageType is not ('1' or '2'))
            throw new MisFormatException($"Unsupported SPR image block type '{imageType}'.");

        int storedSize = checked(end - offset - ImageSignature.Length - sizeof(short));
        byte[] data;

        if (imageType == '1')
        {
            data = ReadExactly(reader, storedSize);
        }
        else
        {
            int expectedSize = reader.ReadInt32();

            if (expectedSize is < 1 or > 512 * 1024 * 1024)
                throw new MisFormatException($"Invalid decompressed SPR size {expectedSize}.");

            using var limited = new MemoryStream(ReadExactly(reader, storedSize - sizeof(int)), writable: false);
            using var zlib = new ZLibStream(limited, CompressionMode.Decompress);
            using var decompressed = new MemoryStream(expectedSize);
            zlib.CopyTo(decompressed);
            data = decompressed.ToArray();

            if (data.Length != expectedSize)
                throw new MisFormatException(
                    $"SPR decompressed size mismatch ({data.Length} instead of {expectedSize}).");
        }

        return (data, imageType);
    }

    private static PackedLayer? ReadPackedLayer(BinaryReader reader, byte[]? palette)
    {
        Expect(reader, ZarSignature);
        byte version = reader.ReadByte();
        reader.ReadByte();
        int width = reader.ReadInt32();
        int height = reader.ReadInt32();
        bool hasPalette = reader.ReadByte() != 0;

        if (version is not ((byte)'3') and not ((byte)'4'))
            throw new MisFormatException($"Unsupported embedded ZAR version '{(char)version}'.");

        if (width is < 1 or > 16_384 || height is < 1 or > 16_384)
            throw new MisFormatException($"Invalid embedded ZAR dimensions {width} × {height}.");

        if (hasPalette)
        {
            int colors = reader.ReadInt32();

            if (colors is < 0 or > 256)
                throw new MisFormatException($"Invalid embedded palette size {colors}.");

            byte[] embedded = ReadExactly(reader, checked(colors * 4));

            if (palette is not null)
                palette = embedded;
        }

        byte defaultIndex = (byte)(reader.ReadUInt32() & 0xff);
        int totalPixels = checked(width * height);
        byte[]? pixels = palette is null ? null : new byte[checked(totalPixels * 4)];
        int outputPixel = 0;

        while (outputPixel < totalPixels)
        {
            byte commandByte = reader.ReadByte();
            int runLength = commandByte >> 2;
            int command = commandByte & 3;

            // Zero-length commands occur as harmless padding in original SPR files.
            if (outputPixel > totalPixels - runLength)
                throw new MisFormatException("Invalid embedded ZAR run length.");

            if (pixels is null)
            {
                SkipExactly(reader, command switch
                {
                    0 => 0,
                    1 or 3 => runLength,
                    2 => checked(runLength * 2),
                    _ => 0
                });
                outputPixel += runLength;
                continue;
            }

            switch (command)
            {
                case 0:
                    outputPixel += runLength;
                    break;

                case 1:
                    for (int index = 0; index < runLength; index++)
                        WriteColor(pixels, outputPixel++, palette!, reader.ReadByte(), 255);
                    break;

                case 2:
                    for (int index = 0; index < runLength; index++)
                    {
                        byte paletteIndex = reader.ReadByte();
                        byte alpha = reader.ReadByte();
                        WriteColor(pixels, outputPixel++, palette!, paletteIndex, alpha);
                    }
                    break;

                case 3:
                    for (int index = 0; index < runLength; index++)
                        WriteColor(pixels, outputPixel++, palette!, defaultIndex, reader.ReadByte());
                    break;
            }
        }

        return pixels is null ? null : new PackedLayer(width, height, pixels);
    }

    private static void WriteColor(
        byte[] output,
        int pixelIndex,
        byte[] palette,
        byte paletteIndex,
        byte alpha)
    {
        int source = checked(paletteIndex * 4);

        if (source > palette.Length - 4)
            throw new MisFormatException($"SPR palette index {paletteIndex} is out of range.");

        int target = checked(pixelIndex * 4);
        output[target] = palette[source];
        output[target + 1] = palette[source + 1];
        output[target + 2] = palette[source + 2];
        output[target + 3] = alpha;
    }

    private static void BlendLayer(
        byte[] target,
        int targetWidth,
        int targetHeight,
        PackedLayer source,
        int pointX,
        int pointY)
    {
        for (int y = 0; y < source.Height; y++)
        {
            int targetY = pointY + y;

            if (targetY < 0 || targetY >= targetHeight)
                continue;

            for (int x = 0; x < source.Width; x++)
            {
                int targetX = pointX + x;

                if (targetX < 0 || targetX >= targetWidth)
                    continue;

                int sourceOffset = (y * source.Width + x) * 4;
                byte sourceAlpha = source.Pixels[sourceOffset + 3];

                if (sourceAlpha == 0)
                    continue;

                int targetOffset = (targetY * targetWidth + targetX) * 4;

                if (sourceAlpha == 255 || target[targetOffset + 3] == 0)
                {
                    source.Pixels.AsSpan(sourceOffset, 4).CopyTo(target.AsSpan(targetOffset, 4));
                    continue;
                }

                int destinationAlpha = target[targetOffset + 3];
                int inverseAlpha = 255 - sourceAlpha;
                int outputAlpha = sourceAlpha + destinationAlpha * inverseAlpha / 255;

                for (int channel = 0; channel < 3; channel++)
                {
                    int sourcePremultiplied = source.Pixels[sourceOffset + channel] * sourceAlpha;
                    int destinationPremultiplied =
                        target[targetOffset + channel] * destinationAlpha * inverseAlpha / 255;
                    target[targetOffset + channel] =
                        (byte)((sourcePremultiplied + destinationPremultiplied) / outputAlpha);
                }

                target[targetOffset + 3] = (byte)outputAlpha;
            }
        }
    }

    private static string ReadString(BinaryReader reader)
    {
        int length = reader.ReadInt32();

        if (length is < 0 or > 1_048_576)
            throw new MisFormatException($"Invalid SPR string length {length}.");

        return Encoding.ASCII.GetString(ReadExactly(reader, length)).TrimEnd('\0');
    }

    private static void Expect(BinaryReader reader, byte[] expected)
    {
        long offset = reader.BaseStream.Position;

        if (!ReadExactly(reader, expected.Length).AsSpan().SequenceEqual(expected))
            throw new MisFormatException($"Unexpected SPR data at offset {offset}.");
    }

    private static byte[] ReadExactly(BinaryReader reader, int count)
    {
        if (count < 0)
            throw new MisFormatException("Invalid SPR data length.");

        byte[] data = reader.ReadBytes(count);

        if (data.Length != count)
            throw new MisFormatException("Unexpected end of SPR data.");

        return data;
    }

    private static void SkipExactly(BinaryReader reader, int count)
    {
        if (count < 0 || reader.BaseStream.Position > reader.BaseStream.Length - count)
            throw new MisFormatException("Unexpected end of SPR data.");

        reader.BaseStream.Position += count;
    }

    private sealed record SequenceInfo(string Name, int CollectionIndex, short[] FrameData);

    private sealed class CollectionInfo
    {
        public CollectionInfo(
            string name,
            int dataOffset,
            int frameCount,
            int directionCount,
            FrameRectangle[] rectangles)
        {
            Name = name;
            DataOffset = dataOffset;
            FrameCount = frameCount;
            DirectionCount = directionCount;
            Rectangles = rectangles;
        }

        public string Name { get; }

        public int DataOffset { get; }

        public int FrameCount { get; }

        public int DirectionCount { get; }

        public FrameRectangle[] Rectangles { get; }

    }

    private readonly record struct FrameRectangle(int Left, int Top, int Right, int Bottom)
    {
        public int Width => checked(Right - Left);

        public int Height => checked(Bottom - Top);
    }

    private sealed record PackedLayer(int Width, int Height, byte[] Pixels);
}
