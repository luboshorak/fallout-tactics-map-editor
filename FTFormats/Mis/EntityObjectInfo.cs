using System.Buffers.Binary;

namespace FTFormats.Mis;

public sealed class EntityObjectInfo
{
    private readonly byte[] _data;
    private readonly Action _onModified;
    private readonly IReadOnlyList<EntityPropertyStorage> _propertyStorage;
    private readonly List<EntityPropertyInfo> _properties;
    private readonly List<EntityReference> _references;

    internal EntityObjectInfo(
        int index,
        int classIndex,
        int generation,
        string className,
        string displayName,
        string entityPath,
        string spritePath,
        IReadOnlyList<EntityPropertyInfo> properties,
        IReadOnlyList<EntityReference> references,
        IReadOnlyList<EntityPropertyStorage> propertyStorage,
        byte[] data,
        Action onModified)
    {
        _data = data;
        _onModified = onModified;
        _propertyStorage = propertyStorage;
        _properties = properties.ToList();
        _references = references.ToList();
        Index = index;
        ClassIndex = classIndex;
        Generation = generation;
        ClassName = className;
        DisplayName = displayName;
        EntityPath = entityPath;
        SpritePath = spritePath;
    }

    public int Index { get; }

    public int ClassIndex { get; }

    public int Generation { get; }

    public string ClassName { get; }

    public string DisplayName { get; }

    public string EntityPath { get; }

    public string SpritePath { get; }

    public IReadOnlyList<EntityPropertyInfo> Properties => _properties;

    public IReadOnlyList<EntityReference> References => _references;

    public string? GetProperty(string name)
    {
        return Properties.FirstOrDefault(property =>
            property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
    }

    public int? GetReferenceIndex(string name)
    {
        int target = References.FirstOrDefault(reference =>
            reference.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.TargetIndex ?? 0;
        return target > 0 ? target : null;
    }

    public int? GetInt32Property(string name)
    {
        EntityPropertyStorage? property = _propertyStorage.FirstOrDefault(item =>
            item.Type == 3 &&
            item.DataSize == sizeof(int) &&
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return property is null
            ? null
            : BinaryPrimitives.ReadInt32LittleEndian(
                _data.AsSpan(property.DataOffset, sizeof(int)));
    }

    public bool? GetBooleanProperty(string name)
    {
        EntityPropertyStorage? property = _propertyStorage.FirstOrDefault(item =>
            item.Type == 1 &&
            item.DataSize == sizeof(byte) &&
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return property is null ? null : _data[property.DataOffset] != 0;
    }

    internal bool TrySetInt32Property(string name, int value)
    {
        EntityPropertyStorage? property = _propertyStorage.FirstOrDefault(item =>
            item.Type == 3 &&
            item.DataSize == sizeof(int) &&
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (property is null)
            return false;

        int current = BinaryPrimitives.ReadInt32LittleEndian(
            _data.AsSpan(property.DataOffset, sizeof(int)));

        if (current == value)
            return true;

        BinaryPrimitives.WriteInt32LittleEndian(
            _data.AsSpan(property.DataOffset, sizeof(int)),
            value);
        int publicIndex = _properties.FindIndex(item =>
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (publicIndex >= 0)
            _properties[publicIndex] = _properties[publicIndex] with { Value = value.ToString() };

        _onModified();
        return true;
    }

    internal bool TrySetBooleanProperty(string name, bool value)
    {
        EntityPropertyStorage? property = _propertyStorage.FirstOrDefault(item =>
            item.Type == 1 &&
            item.DataSize == sizeof(byte) &&
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (property is null)
            return false;

        byte storedValue = value ? (byte)1 : (byte)0;

        if (_data[property.DataOffset] == storedValue)
            return true;

        _data[property.DataOffset] = storedValue;
        int publicIndex = _properties.FindIndex(item =>
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (publicIndex >= 0)
            _properties[publicIndex] = _properties[publicIndex] with
            {
                Value = value ? "yes" : "no"
            };

        _onModified();
        return true;
    }

    internal bool TrySetReference(string name, EntityObjectInfo? target)
    {
        EntityPropertyStorage? property = _propertyStorage.FirstOrDefault(item =>
            item.Type == 12 &&
            item.DataSize == 4 &&
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (property is null)
            return false;

        int targetIndex = target?.Index ?? 0;
        int targetGeneration = target?.Generation ?? 0;
        BinaryPrimitives.WriteUInt16LittleEndian(
            _data.AsSpan(property.DataOffset, sizeof(ushort)),
            checked((ushort)targetIndex));
        BinaryPrimitives.WriteUInt16LittleEndian(
            _data.AsSpan(property.DataOffset + sizeof(ushort), sizeof(ushort)),
            checked((ushort)targetGeneration));
        int referenceIndex = _references.FindIndex(item =>
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var replacement = new EntityReference(name, targetIndex, targetGeneration);

        if (referenceIndex >= 0)
            _references[referenceIndex] = replacement;
        else
            _references.Add(replacement);

        int publicIndex = _properties.FindIndex(item =>
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (publicIndex >= 0)
        {
            _properties[publicIndex] = _properties[publicIndex] with
            {
                Value = targetIndex == 0 ? "—" : $"reference #{targetIndex}"
            };
        }

        _onModified();
        return true;
    }
}

public sealed record EntityPropertyInfo(
    string Name,
    int Type,
    int DataSize,
    string Value,
    IReadOnlyList<EntityPropertyInfo>? Children = null);

public sealed record EntityReference(
    string Name,
    int TargetIndex,
    int TargetGeneration);
