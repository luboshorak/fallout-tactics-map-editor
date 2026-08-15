using System.Buffers.Binary;
using System.Text;

namespace FTFormats.Mis;

internal static class MapManagerReader
{
    private static ReadOnlySpan<byte> TileSignature => "<tile>\010\0"u8;
    private static ReadOnlySpan<byte> RegionSignature => "<region>\08\0"u8;

    public static MapManagerInfo Read(byte[] data, MisSection section, Action onModified)
    {
        var reader = new SpanReader(data, section.Offset + "<mapManager>\0"u8.Length);

        // Version (2 bytes), unknown data (49 bytes), three unknown Int32 values.
        reader.Skip(2 + 49 + 12);

        int storedPrototypeCount = reader.ReadInt32();
        int zero = reader.ReadInt32();

        if (storedPrototypeCount < 1 || storedPrototypeCount > 1_000_000)
            throw new MisFormatException($"Invalid map prototype count {storedPrototypeCount}.");

        if (zero != 0)
            throw new MisFormatException("The expected zero after the map prototype count is missing.");

        int prototypeCount = storedPrototypeCount - 1;
        var paths = new List<string>(prototypeCount);

        for (int index = 0; index < prototypeCount; index++)
        {
            int length = reader.ReadInt32();

            if (length < 0 || length > 32_768)
                throw new MisFormatException($"Invalid tile prototype path length {length}.");

            string path = Encoding.ASCII.GetString(reader.ReadBytes(length));

            if (!path.StartsWith("tiles/", StringComparison.OrdinalIgnoreCase) ||
                !path.EndsWith(".til", StringComparison.OrdinalIgnoreCase))
            {
                throw new MisFormatException($"Invalid tile prototype path '{path}'.");
            }

            paths.Add(path);
        }

        var prototypes = new List<TilePrototype>(prototypeCount);

        for (int index = 0; index < prototypeCount; index++)
        {
            reader.Expect(TileSignature);
            ReadOnlySpan<byte> parameters = reader.ReadBytes(23);
            int sizeZ = parameters[0];
            int sizeY = parameters[1];
            int sizeX = parameters[2];
            prototypes.Add(new TilePrototype(index, paths[index], sizeX, sizeY, sizeZ));
        }

        reader.Skip(28);
        int regionCount = reader.ReadInt32();

        if (regionCount < 0 || regionCount > 1_000_000)
            throw new MisFormatException($"Invalid map region count {regionCount}.");

        var instances = new List<TileInstance>();
        var regions = new List<MapRegionInfo>(regionCount);
        int unresolvedInstanceCount = 0;

        for (int regionIndex = 0; regionIndex < regionCount; regionIndex++)
        {
            reader.Expect(RegionSignature);
            int countOffset = reader.Position;
            int regionInstanceCount = reader.ReadInt32();

            if (regionInstanceCount < 0 || regionInstanceCount > 10_000_000)
                throw new MisFormatException($"Invalid tile instance count {regionInstanceCount}.");

            for (int instanceIndex = 0; instanceIndex < regionInstanceCount; instanceIndex++)
            {
                int instanceOffset = reader.Position;
                short storedTileId = BinaryPrimitives.ReadInt16LittleEndian(reader.ReadBytes(2));
                reader.Skip(54);

                if (storedTileId == 0)
                {
                    unresolvedInstanceCount++;
                    continue;
                }

                int tileId = storedTileId - 1;

                if (tileId < 0 || tileId >= prototypes.Count)
                {
                    unresolvedInstanceCount++;
                    continue;
                }

                instances.Add(new TileInstance(
                    data,
                    instanceOffset,
                    regionIndex,
                    instanceIndex,
                    onModified));
            }

            regions.Add(new MapRegionInfo(
                regionIndex,
                regionInstanceCount,
                countOffset,
                reader.Position));
        }

        if (reader.Position > section.Offset + section.Size)
            throw new MisFormatException("The map manager extends beyond its section.");

        return new MapManagerInfo(prototypes, instances, regions, unresolvedInstanceCount);
    }

    private ref struct SpanReader
    {
        private readonly ReadOnlySpan<byte> _data;

        public SpanReader(ReadOnlySpan<byte> data, int position)
        {
            _data = data;
            Position = position;
        }

        public int Position { get; private set; }

        public int ReadInt32()
        {
            return BinaryPrimitives.ReadInt32LittleEndian(ReadBytes(4));
        }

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
            if (!ReadBytes(expected.Length).SequenceEqual(expected))
                throw new MisFormatException($"Unexpected data at offset {Position - expected.Length}.");
        }

        private void EnsureAvailable(int length)
        {
            if (length < 0 || Position > _data.Length - length)
                throw new MisFormatException("Unexpected end of decompressed MIS data.");
        }
    }
}
