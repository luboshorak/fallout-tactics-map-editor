using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace FTFormats.Ent;

/// <summary>
/// A lossless reader/writer for Fallout Tactics .ent definitions. Unknown property
/// payloads are preserved byte-for-byte; the editor only exposes self-describing
/// primitive ESH values that can be written safely.
/// </summary>
public sealed class EntDefinition
{
    private static ReadOnlySpan<byte> EntitySignature => "<entity>\0"u8;
    private static ReadOnlySpan<byte> EshSignature => "<esh>\0"u8;

    private readonly EshBlock _root;
    private readonly byte[] _trailingData;
    private readonly Dictionary<int, PropertyNode> _editableNodes;

    private EntDefinition(
        string sourcePath,
        string version,
        string className,
        EshBlock root,
        byte[] trailingData)
    {
        SourcePath = sourcePath;
        Version = version;
        ClassName = className;
        _root = root;
        _trailingData = trailingData;
        var properties = new List<EntEditableProperty>();
        _editableNodes = [];
        int nextId = 1;
        CollectEditable(root, string.Empty, properties, _editableNodes, ref nextId);
        EditableProperties = properties;
    }

    public string SourcePath { get; }

    public string Version { get; }

    public string ClassName { get; }

    public IReadOnlyList<EntEditableProperty> EditableProperties { get; }

    /// <summary>
    /// Returns a root-level primitive value without confusing it with equally named
    /// properties inside weapon modes or other nested definition blocks.
    /// </summary>
    public string? GetRootValue(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return EditableProperties.FirstOrDefault(property =>
            property.Path.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
    }

    /// <summary>
    /// Serializes the definition's ESH object in the form used by an occupied
    /// entity-file record. Standalone definitions cannot own mission entity
    /// indices, so reference values are deliberately cleared during import.
    /// </summary>
    public byte[] CreateMissionEshPayload()
    {
        using var output = new MemoryStream();
        WriteEsh(output, _root, clearEntityReferences: true);
        return output.ToArray();
    }

    public static EntDefinition Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        byte[] data = File.ReadAllBytes(path);
        var reader = new Reader(data);
        reader.Expect(EntitySignature);
        string version = reader.ReadZeroTerminatedAscii(16);
        string className = reader.ReadFString();
        EshBlock root = ReadEsh(ref reader, depth: 0);
        byte[] trailing = data.AsSpan(reader.Position).ToArray();
        return new EntDefinition(path, version, className, root, trailing);
    }

    public void SaveCopy(string path, IReadOnlyDictionary<int, string> editedValues)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(editedValues);

        if (Path.GetFullPath(path).Equals(Path.GetFullPath(SourcePath), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Choose a different file name. The editor deliberately keeps the original game definition untouched.");
        }

        var replacements = new Dictionary<PropertyNode, byte[]>();

        foreach ((int id, string value) in editedValues)
        {
            if (!_editableNodes.TryGetValue(id, out PropertyNode? node))
                throw new InvalidOperationException($"Unknown .ent property id {id}.");

            replacements[node] = EncodeValue(node, value);
        }

        Dictionary<PropertyNode, byte[]> originals = replacements.Keys
            .ToDictionary(node => node, node => node.Data);

        byte[] serialized;

        try
        {
            foreach ((PropertyNode node, byte[] value) in replacements)
                node.Data = value;

            using var output = new MemoryStream();
            output.Write(EntitySignature);
            WriteZeroTerminatedAscii(output, Version);
            WriteFString(output, ClassName);
            WriteEsh(output, _root);
            output.Write(_trailingData);
            serialized = output.ToArray();
        }
        finally
        {
            foreach ((PropertyNode node, byte[] value) in originals)
                node.Data = value;
        }

        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath) ??
            throw new InvalidOperationException("The destination directory could not be resolved.");
        string temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllBytes(temporaryPath, serialized);

            // Validate the new bytes before replacing an existing destination.
            _ = Load(temporaryPath);
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static EshBlock ReadEsh(ref Reader reader, int depth)
    {
        if (depth > 32)
            throw new InvalidDataException("The .ent definition contains too many nested ESH blocks.");

        reader.Expect(EshSignature);
        string version = reader.ReadZeroTerminatedAscii(16);
        int propertyCount = reader.ReadInt32();

        if (propertyCount < 0 || propertyCount > 100_000)
            throw new InvalidDataException($"Invalid ESH property count {propertyCount}.");

        var properties = new List<PropertyNode>(propertyCount);

        for (int index = 0; index < propertyCount; index++)
        {
            string name = reader.ReadFString();
            int type = reader.ReadInt32();
            int size = reader.ReadInt32();
            byte[] data = reader.ReadBytes(size);
            EshBlock? nested = null;
            bool nestedHasLengthPrefix = false;

            if (type == 11)
            {
                int nestedOffset = 0;

                if (data.AsSpan().StartsWith(EshSignature))
                {
                    nestedOffset = 0;
                }
                else if (data.Length >= sizeof(int) + EshSignature.Length &&
                         BinaryPrimitives.ReadInt32LittleEndian(data) == data.Length - sizeof(int) &&
                         data.AsSpan(sizeof(int)).StartsWith(EshSignature))
                {
                    nestedOffset = sizeof(int);
                    nestedHasLengthPrefix = true;
                }
                else
                {
                    nestedOffset = -1;
                }

                if (nestedOffset >= 0)
                {
                    var nestedReader = new Reader(data, nestedOffset);
                    EshBlock candidate = ReadEsh(ref nestedReader, depth + 1);

                    if (nestedReader.Position == data.Length)
                        nested = candidate;
                }
            }

            properties.Add(new PropertyNode(name, type, data, nested, nestedHasLengthPrefix));
        }

        return new EshBlock(version, properties);
    }

    private static void CollectEditable(
        EshBlock block,
        string parentPath,
        List<EntEditableProperty> output,
        Dictionary<int, PropertyNode> nodes,
        ref int nextId)
    {
        foreach (PropertyNode property in block.Properties)
        {
            string path = parentPath.Length == 0 ? property.Name : $"{parentPath} / {property.Name}";

            if (property.Nested is not null)
            {
                CollectEditable(property.Nested, path, output, nodes, ref nextId);
                continue;
            }

            if (!TryDecodeValue(property, out string? value, out string? typeName))
                continue;

            int id = nextId++;
            nodes.Add(id, property);
            output.Add(new EntEditableProperty(id, path, property.Name, typeName, value));
        }
    }

    private static bool TryDecodeValue(
        PropertyNode property,
        out string value,
        out string typeName)
    {
        ReadOnlySpan<byte> data = property.Data;
        value = string.Empty;
        typeName = string.Empty;

        if (property.Type == 1 && data.Length == 1)
        {
            value = data[0] == 0 ? "false" : "true";
            typeName = "Boolean";
            return true;
        }

        if (property.Type == 2 && data.Length == sizeof(float))
        {
            value = BitConverter.Int32BitsToSingle(
                BinaryPrimitives.ReadInt32LittleEndian(data)).ToString("0.######", CultureInfo.InvariantCulture);
            typeName = "Number";
            return true;
        }

        if (property.Type == 3 && data.Length == sizeof(int))
        {
            value = BinaryPrimitives.ReadInt32LittleEndian(data).ToString(CultureInfo.InvariantCulture);
            typeName = "Integer";
            return true;
        }

        if (property.Type is 4 or 8 or 9 && TryReadFString(data, out value, out _))
        {
            typeName = "Text";
            return true;
        }

        return false;
    }

    private static byte[] EncodeValue(PropertyNode property, string value)
    {
        if (property.Type == 1 && property.Data.Length == 1)
        {
            bool parsed = value.Trim().ToLowerInvariant() switch
            {
                "true" or "yes" or "1" => true,
                "false" or "no" or "0" => false,
                _ => throw new FormatException($"'{property.Name}' must be true or false.")
            };
            return [parsed ? (byte)1 : (byte)0];
        }

        if (property.Type == 2 && property.Data.Length == sizeof(float))
        {
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
                !float.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed))
            {
                throw new FormatException($"'{property.Name}' must be a number.");
            }

            byte[] encoded = new byte[sizeof(float)];
            BinaryPrimitives.WriteInt32LittleEndian(encoded, BitConverter.SingleToInt32Bits(parsed));
            return encoded;
        }

        if (property.Type == 3 && property.Data.Length == sizeof(int))
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                throw new FormatException($"'{property.Name}' must be a whole number.");

            byte[] encoded = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(encoded, parsed);
            return encoded;
        }

        if (property.Type is 4 or 8 or 9 &&
            TryReadFString(property.Data, out _, out FStringEncoding encoding))
        {
            return EncodeFString(value, encoding.Unicode, encoding.HadTerminator);
        }

        throw new InvalidOperationException($"'{property.Name}' is not an editable primitive value.");
    }

    private static bool TryReadFString(
        ReadOnlySpan<byte> data,
        out string value,
        out FStringEncoding encoding)
    {
        value = string.Empty;
        encoding = default;

        if (data.Length < sizeof(int))
            return false;

        uint storedLength = BinaryPrimitives.ReadUInt32LittleEndian(data);
        bool unicode = (storedLength & 0x8000_0000) != 0;
        int count;
        int byteCount;

        try
        {
            count = checked((int)(storedLength & 0x7fff_ffff));
            byteCount = checked(count * (unicode ? 2 : 1));
        }
        catch (OverflowException)
        {
            return false;
        }

        if (byteCount != data.Length - sizeof(int))
            return false;

        bool terminated = count > 0 && (unicode
            ? data[^2] == 0 && data[^1] == 0
            : data[^1] == 0);
        value = unicode
            ? Encoding.Unicode.GetString(data[sizeof(int)..]).TrimEnd('\0')
            : Encoding.ASCII.GetString(data[sizeof(int)..]).TrimEnd('\0');

        // Some ESH type-4 payloads are length-prefixed embedded entities rather
        // than text. Do not expose binary blobs as an editable string merely
        // because their outer byte count happens to look like an FString.
        if (value.Any(character => character < ' ' || character == '\u007f'))
        {
            value = string.Empty;
            return false;
        }

        encoding = new FStringEncoding(unicode, terminated);
        return true;
    }

    private static byte[] EncodeFString(string value, bool unicode, bool terminated)
    {
        if (!unicode && !value.All(char.IsAscii))
            throw new FormatException("This text field is ASCII. Use basic Latin letters, numbers and punctuation.");

        int characterCount = checked(value.Length + (terminated ? 1 : 0));
        int width = unicode ? 2 : 1;
        byte[] data = new byte[checked(sizeof(int) + characterCount * width)];
        uint length = checked((uint)characterCount) | (unicode ? 0x8000_0000u : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(data, length);

        if (unicode)
            Encoding.Unicode.GetBytes(value, data.AsSpan(sizeof(int)));
        else
            Encoding.ASCII.GetBytes(value, data.AsSpan(sizeof(int)));

        return data;
    }

    private static void WriteEsh(
        Stream output,
        EshBlock block,
        bool clearEntityReferences = false)
    {
        output.Write(EshSignature);
        WriteZeroTerminatedAscii(output, block.Version);
        WriteInt32(output, block.Properties.Count);

        foreach (PropertyNode property in block.Properties)
        {
            WriteFString(output, property.Name);
            WriteInt32(output, property.Type);
            byte[] data = property.Nested is not null
                ? SerializeNested(
                    property.Nested,
                    property.NestedHasLengthPrefix,
                    clearEntityReferences)
                : clearEntityReferences && property.Type == 12 && property.Data.Length == 4
                    ? new byte[4]
                    : property.Data;
            WriteInt32(output, data.Length);
            output.Write(data);
        }
    }

    private static byte[] SerializeNested(
        EshBlock nested,
        bool lengthPrefix,
        bool clearEntityReferences = false)
    {
        using var stream = new MemoryStream();

        if (lengthPrefix)
            stream.Position = sizeof(int);

        WriteEsh(stream, nested, clearEntityReferences);

        if (lengthPrefix)
        {
            stream.Position = 0;
            WriteInt32(stream, checked((int)stream.Length - sizeof(int)));
        }

        return stream.ToArray();
    }

    private static void WriteFString(Stream output, string value)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        WriteInt32(output, bytes.Length);
        output.Write(bytes);
    }

    private static void WriteZeroTerminatedAscii(Stream output, string value)
    {
        output.Write(Encoding.ASCII.GetBytes(value));
        output.WriteByte(0);
    }

    private static void WriteInt32(Stream output, int value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        output.Write(buffer);
    }

    private sealed record EshBlock(string Version, IReadOnlyList<PropertyNode> Properties);

    private sealed class PropertyNode(
        string name,
        int type,
        byte[] data,
        EshBlock? nested,
        bool nestedHasLengthPrefix)
    {
        public string Name { get; } = name;
        public int Type { get; } = type;
        public byte[] Data { get; set; } = data;
        public EshBlock? Nested { get; } = nested;
        public bool NestedHasLengthPrefix { get; } = nestedHasLengthPrefix;
    }

    private readonly record struct FStringEncoding(bool Unicode, bool HadTerminator);

    private ref struct Reader
    {
        private readonly ReadOnlySpan<byte> _data;

        public Reader(ReadOnlySpan<byte> data, int position = 0)
        {
            _data = data;
            Position = position;
        }

        public int Position { get; private set; }

        public void Expect(ReadOnlySpan<byte> signature)
        {
            Ensure(signature.Length);

            if (!_data.Slice(Position, signature.Length).SequenceEqual(signature))
                throw new InvalidDataException($"Expected '{Encoding.ASCII.GetString(signature).TrimEnd('\0')}'.");

            Position += signature.Length;
        }

        public string ReadZeroTerminatedAscii(int maximumLength)
        {
            int start = Position;
            int count = 0;

            while (count <= maximumLength)
            {
                Ensure(1);

                if (_data[Position++] == 0)
                    return Encoding.ASCII.GetString(_data.Slice(start, count));

                count++;
            }

            throw new InvalidDataException("A version string in the .ent definition is not terminated.");
        }

        public int ReadInt32()
        {
            Ensure(sizeof(int));
            int value = BinaryPrimitives.ReadInt32LittleEndian(_data.Slice(Position, sizeof(int)));
            Position += sizeof(int);
            return value;
        }

        public string ReadFString()
        {
            int length = ReadInt32();

            if (length < 0 || length > 1_000_000)
                throw new InvalidDataException($"Invalid .ent string length {length}.");

            Ensure(length);
            string value = Encoding.ASCII.GetString(_data.Slice(Position, length)).TrimEnd('\0');
            Position += length;
            return value;
        }

        public byte[] ReadBytes(int length)
        {
            if (length < 0)
                throw new InvalidDataException($"Invalid .ent data length {length}.");

            Ensure(length);
            byte[] value = _data.Slice(Position, length).ToArray();
            Position += length;
            return value;
        }

        private void Ensure(int count)
        {
            if (count < 0 || Position > _data.Length - count)
                throw new EndOfStreamException("The .ent definition ends unexpectedly.");
        }
    }
}

public sealed record EntEditableProperty(
    int Id,
    string Path,
    string Name,
    string TypeName,
    string Value);
