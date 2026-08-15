using System.Buffers.Binary;
using System.Text;

namespace FTFormats.Mis;

internal static class EntityFileReader
{
    private static ReadOnlySpan<byte> EntityFileSignature => "<entity_file>\0"u8;
    private static ReadOnlySpan<byte> EshSignature => "<esh>\0"u8;

    public static EntityFileInfo Read(byte[] data, MisSection section, Action onModified)
    {
        var reader = new SpanReader(data, section.Offset, section.Offset + section.Size);
        reader.Expect(EntityFileSignature);
        reader.SkipVersion();

        int classCount = reader.ReadInt32();

        if (classCount < 0 || classCount > 10_000)
            throw new MisFormatException($"Invalid entity class count {classCount}.");

        var classNames = new List<string>(classCount);

        for (int index = 0; index < classCount; index++)
            classNames.Add(reader.ReadFString());

        int storedEntityCount = reader.ReadUInt16();
        int occupiedCountOffset = reader.Position;
        int occupiedRecordCount = reader.ReadUInt16();
        int freeHeadOffset = reader.Position;
        int freeHeadIndex = reader.ReadUInt16();
        var entities = new List<EntityInstance>(Math.Max(0, storedEntityCount - 1));
        var records = new List<EntityRecordInfo>(occupiedRecordCount);
        var slots = new List<EntitySlotInfo>(Math.Max(0, storedEntityCount - 1));
        var objects = new List<EntityObjectInfo>(occupiedRecordCount);

        for (int index = 1; index < storedEntityCount; index++)
        {
            int recordOffset = reader.Position;
            int nextFreeIndex = reader.ReadUInt16();
            int generation = reader.ReadUInt16();
            int classIndex = reader.ReadUInt16();

            // Empty slots are kept in the file's entity index table as six-byte records.
            if (classIndex == ushort.MaxValue)
            {
                slots.Add(new EntitySlotInfo(
                    index,
                    recordOffset,
                    nextFreeIndex,
                    generation,
                    true));
                continue;
            }

            slots.Add(new EntitySlotInfo(
                index,
                recordOffset,
                nextFreeIndex,
                generation,
                false));

            if (classIndex < 0 || classIndex >= classNames.Count)
                throw new MisFormatException(
                    $"Invalid entity class index {classIndex} for record {index} at offset {recordOffset}.");

            IReadOnlyList<EshProperty> properties = ReadEsh(
                ref reader,
                out int propertyCountOffset);
            var references = properties
                .Where(property => property.Type == 12 && property.DataSize == 4)
                .Select(property => new EntityReferenceInfo(
                    property.Name,
                    property.DataOffset,
                    BinaryPrimitives.ReadUInt16LittleEndian(
                        data.AsSpan(property.DataOffset, sizeof(ushort))),
                    BinaryPrimitives.ReadUInt16LittleEndian(
                        data.AsSpan(property.DataOffset + sizeof(ushort), sizeof(ushort)))))
                .ToArray();
            records.Add(new EntityRecordInfo(
                index,
                classIndex,
                generation,
                recordOffset,
                reader.Position,
                propertyCountOffset,
                references,
                properties.Select(property => new EntityPropertyStorage(
                    property.Name,
                    property.Type,
                    property.DataOffset,
                    property.DataSize)).ToArray()));
            string displayName = GetStringProperty(data, properties, "Display Name");
            string entityPath = GetStringProperty(data, properties, "EntPath");
            string spritePath = GetStringProperty(data, properties, "Sprite");
            var objectInfo = new EntityObjectInfo(
                index,
                classIndex,
                generation,
                classNames[classIndex],
                displayName,
                entityPath,
                spritePath,
                properties.Select(property => ToPublicProperty(data, property, 0)).ToArray(),
                references.Select(reference => new EntityReference(
                    reference.Name,
                    reference.TargetIndex,
                    reference.TargetGeneration)).ToArray(),
                properties.Select(property => new EntityPropertyStorage(
                    property.Name,
                    property.Type,
                    property.DataOffset,
                    property.DataSize)).ToArray(),
                data,
                onModified);
            objects.Add(objectInfo);
            EshProperty? frame = properties.FirstOrDefault(property =>
                property.Type == 13 &&
                property.DataSize == 48 &&
                property.Name.Equals("frame", StringComparison.OrdinalIgnoreCase));

            if (frame is null)
                continue;

            entities.Add(new EntityInstance(
                data,
                recordOffset,
                reader.Position,
                index,
                classIndex,
                classNames[classIndex],
                frame.DataOffset,
                objectInfo,
                onModified));
        }

        if (records.Count != occupiedRecordCount)
        {
            throw new MisFormatException(
                $"Entity record count mismatch ({records.Count} parsed, {occupiedRecordCount} declared).");
        }

        return new EntityFileInfo(
            classNames,
            entities,
            storedEntityCount,
            occupiedRecordCount,
            occupiedCountOffset,
            freeHeadIndex,
            freeHeadOffset,
            records,
            slots,
            objects);
    }

    private static EntityPropertyInfo ToPublicProperty(
        byte[] data,
        EshProperty property,
        int depth)
    {
        ReadOnlySpan<byte> value = data.AsSpan(property.DataOffset, property.DataSize);
        IReadOnlyList<EntityPropertyInfo>? children = null;

        int nestedOffset = property.DataOffset;
        int nestedSize = property.DataSize;

        if (value.Length >= sizeof(int) + EshSignature.Length &&
            BinaryPrimitives.ReadUInt32LittleEndian(value) == value.Length - sizeof(int) &&
            value.Slice(sizeof(int)).StartsWith(EshSignature))
        {
            nestedOffset += sizeof(int);
            nestedSize -= sizeof(int);
        }

        if (property.Type == 11 && depth < 3 &&
            data.AsSpan(nestedOffset, nestedSize).StartsWith(EshSignature))
        {
            var nestedReader = new SpanReader(
                data,
                nestedOffset,
                nestedOffset + nestedSize);
            children = ReadEsh(ref nestedReader)
                .Select(child => ToPublicProperty(data, child, depth + 1))
                .ToArray();
        }

        string display;

        if (property.Type is 4 or 8 or 9 && TryReadFString(value, out string? text))
        {
            display = text;
        }
        else if (property.Type == 12 && property.DataSize == 4)
        {
            int targetIndex = BinaryPrimitives.ReadUInt16LittleEndian(value);
            display = targetIndex == 0 ? "—" : $"odkaz #{targetIndex}";
        }
        else if (children is not null)
        {
            display = $"{children.Count:N0} items";
        }
        else
        {
            display = (property.Type, property.DataSize) switch
            {
                (_, 0) => "—",
                (1, 1) => value[0] == 0 ? "no" : "yes",
                (2, 4) => BitConverter.Int32BitsToSingle(
                    BinaryPrimitives.ReadInt32LittleEndian(value)).ToString("0.###"),
                (3, 4) => BinaryPrimitives.ReadInt32LittleEndian(value).ToString(),
                (_, 1) => value[0].ToString(),
                (_, 2) => BinaryPrimitives.ReadInt16LittleEndian(value).ToString(),
                _ => $"data block ({property.DataSize:N0} B)"
            };
        }

        return new EntityPropertyInfo(
            property.Name,
            property.Type,
            property.DataSize,
            display,
            children);
    }

    private static IReadOnlyList<EshProperty> ReadEsh(ref SpanReader reader)
    {
        return ReadEsh(ref reader, out _);
    }

    private static IReadOnlyList<EshProperty> ReadEsh(
        ref SpanReader reader,
        out int propertyCountOffset)
    {
        reader.Expect(EshSignature);
        reader.SkipVersion();
        propertyCountOffset = reader.Position;
        int propertyCount = reader.ReadInt32();

        if (propertyCount < 0 || propertyCount > 100_000)
            throw new MisFormatException($"Invalid ESH property count {propertyCount}.");

        var properties = new List<EshProperty>(propertyCount);

        for (int index = 0; index < propertyCount; index++)
        {
            string name = reader.ReadFString();
            int type = reader.ReadInt32();
            int dataSize = reader.ReadInt32();

            if (dataSize < 0 || dataSize > reader.Remaining)
                throw new MisFormatException($"Invalid ESH data size {dataSize} for '{name}'.");

            int dataOffset = reader.Position;
            reader.Skip(dataSize);
            properties.Add(new EshProperty(name, type, dataOffset, dataSize));
        }

        return properties;
    }

    private static string GetStringProperty(
        byte[] data,
        IReadOnlyList<EshProperty> properties,
        string name)
    {
        EshProperty? property = properties.FirstOrDefault(item =>
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (property is null || property.DataSize < sizeof(int))
            return string.Empty;

        return ReadFString(data.AsSpan(property.DataOffset, property.DataSize));
    }

    private static string ReadFString(ReadOnlySpan<byte> data)
    {
        if (data.Length < sizeof(int))
            return string.Empty;

        uint storedLength = BinaryPrimitives.ReadUInt32LittleEndian(data);
        bool unicode = (storedLength & 0x8000_0000) != 0;
        int characterCount = checked((int)(storedLength & 0x7fff_ffff));
        int byteCount = checked(characterCount * (unicode ? 2 : 1));

        if (byteCount < 0 || byteCount > data.Length - sizeof(int))
            return string.Empty;

        return unicode
            ? Encoding.Unicode.GetString(data.Slice(sizeof(int), byteCount)).TrimEnd('\0')
            : Encoding.ASCII.GetString(data.Slice(sizeof(int), byteCount)).TrimEnd('\0');
    }

    private static bool TryReadFString(ReadOnlySpan<byte> data, out string text)
    {
        text = string.Empty;

        if (data.Length < sizeof(int))
            return false;

        uint storedLength = BinaryPrimitives.ReadUInt32LittleEndian(data);
        bool unicode = (storedLength & 0x8000_0000) != 0;
        int characterCount;
        int byteCount;

        try
        {
            characterCount = checked((int)(storedLength & 0x7fff_ffff));
            byteCount = checked(characterCount * (unicode ? 2 : 1));
        }
        catch (OverflowException)
        {
            return false;
        }

        if (byteCount != data.Length - sizeof(int))
            return false;

        text = unicode
            ? Encoding.Unicode.GetString(data.Slice(sizeof(int), byteCount)).TrimEnd('\0')
            : Encoding.ASCII.GetString(data.Slice(sizeof(int), byteCount)).TrimEnd('\0');
        return true;
    }

    private sealed record EshProperty(string Name, int Type, int DataOffset, int DataSize);

    private ref struct SpanReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private readonly int _end;

        public SpanReader(ReadOnlySpan<byte> data, int position, int end)
        {
            _data = data;
            Position = position;
            _end = Math.Min(end, data.Length);
        }

        public int Position { get; private set; }

        public int Remaining => _end - Position;

        public ushort ReadUInt16()
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(ReadBytes(sizeof(ushort)));
        }

        public int ReadInt32()
        {
            return BinaryPrimitives.ReadInt32LittleEndian(ReadBytes(sizeof(int)));
        }

        public string ReadFString()
        {
            uint storedLength = unchecked((uint)ReadInt32());
            bool unicode = (storedLength & 0x8000_0000) != 0;
            int characterCount = checked((int)(storedLength & 0x7fff_ffff));
            int byteCount = checked(characterCount * (unicode ? 2 : 1));
            ReadOnlySpan<byte> bytes = ReadBytes(byteCount);
            return unicode
                ? Encoding.Unicode.GetString(bytes).TrimEnd('\0')
                : Encoding.ASCII.GetString(bytes).TrimEnd('\0');
        }

        public void SkipVersion()
        {
            int start = Position;

            while (Position < _end && _data[Position] != 0)
            {
                byte value = _data[Position++];

                if (value is < (byte)'0' or > (byte)'9' || Position - start > 8)
                    throw new MisFormatException("Invalid tagged-section version.");
            }

            if (Position == start || Position >= _end)
                throw new MisFormatException("Missing tagged-section version.");

            Position++;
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
                throw new MisFormatException($"Unexpected entity data at offset {Position - expected.Length}.");
        }

        private void EnsureAvailable(int length)
        {
            if (length < 0 || Position > _end - length)
                throw new MisFormatException("Unexpected end of entity data.");
        }
    }
}
