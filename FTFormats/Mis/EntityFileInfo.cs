namespace FTFormats.Mis;

public sealed class EntityFileInfo
{
    internal EntityFileInfo(
        IReadOnlyList<string> classNames,
        IReadOnlyList<EntityInstance> entities,
        int storedEntityCount,
        int occupiedRecordCount,
        int occupiedCountOffset,
        int freeHeadIndex,
        int freeHeadOffset,
        IReadOnlyList<EntityRecordInfo> records,
        IReadOnlyList<EntitySlotInfo> slots,
        IReadOnlyList<EntityObjectInfo> objects)
    {
        ClassNames = classNames;
        Entities = entities;
        StoredEntityCount = storedEntityCount;
        OccupiedRecordCount = occupiedRecordCount;
        OccupiedCountOffset = occupiedCountOffset;
        FreeHeadIndex = freeHeadIndex;
        FreeHeadOffset = freeHeadOffset;
        Records = records;
        Slots = slots;
        Objects = objects;
    }

    internal int OccupiedCountOffset { get; }

    internal int FreeHeadIndex { get; }

    internal int FreeHeadOffset { get; }

    internal IReadOnlyList<EntityRecordInfo> Records { get; }

    internal IReadOnlyList<EntitySlotInfo> Slots { get; }

    public IReadOnlyList<string> ClassNames { get; }

    public IReadOnlyList<EntityInstance> Entities { get; }

    public IReadOnlyList<EntityObjectInfo> Objects { get; }

    public int StoredEntityCount { get; }

    public int OccupiedRecordCount { get; }

    public EntityObjectInfo? FindObject(int index)
    {
        return index > 0 && index < StoredEntityCount
            ? Objects.FirstOrDefault(item => item.Index == index)
            : null;
    }

    public EntityObjectInfo? ResolveReference(EntityObjectInfo source, string referenceName)
    {
        ArgumentNullException.ThrowIfNull(source);
        int? targetIndex = source.GetReferenceIndex(referenceName);
        return targetIndex is null ? null : FindObject(targetIndex.Value);
    }

    public bool SetReference(
        EntityObjectInfo source,
        string referenceName,
        EntityObjectInfo? target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceName);

        if (!Objects.Any(item => ReferenceEquals(item, source)) ||
            target is not null && !Objects.Any(item => ReferenceEquals(item, target)))
        {
            throw new ArgumentException("The entity does not belong to this mission.");
        }

        return source.TrySetReference(referenceName, target);
    }

    public bool SetInt32Property(EntityObjectInfo source, string propertyName, int value)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);

        if (!Objects.Any(item => ReferenceEquals(item, source)))
            throw new ArgumentException("The entity does not belong to this mission.");

        return source.TrySetInt32Property(propertyName, value);
    }

    public bool SetBooleanProperty(EntityObjectInfo source, string propertyName, bool value)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);

        if (!Objects.Any(item => ReferenceEquals(item, source)))
            throw new ArgumentException("The entity does not belong to this mission.");

        return source.TrySetBooleanProperty(propertyName, value);
    }
}
