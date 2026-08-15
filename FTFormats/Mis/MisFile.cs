using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using FTFormats.Ent;

namespace FTFormats.Mis;

public sealed class MisFile
{
    private const int HeaderSize = 19;
    private const int MaximumUncompressedSize = 512 * 1024 * 1024;

    private static ReadOnlySpan<byte> WorldSignature => "<world>\0"u8;

    private static readonly string[] KnownSectionNames =
    [
        "mph",
        "zar",
        "mapManager",
        "entity_file",
        "speechList",
        "TriggerManager"
    ];

    private byte[] _contents;

    private MisFile(string version, byte[] contents)
    {
        _contents = contents;
        Version = version;
        ParseStructure();
    }

    public string Version { get; }

    public int UncompressedSize => _contents.Length;

    public ReadOnlyMemory<byte> Contents => _contents;

    public IReadOnlyList<MisSection> Sections { get; private set; } = [];

    public MapManagerInfo? MapManager { get; private set; }

    public EntityFileInfo? EntityFile { get; private set; }

    public bool IsModified { get; private set; }

    public MisSnapshot CreateSnapshot()
    {
        return new MisSnapshot((byte[])_contents.Clone(), IsModified);
    }

    public void RestoreSnapshot(MisSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _contents = (byte[])snapshot.Contents.Clone();
        IsModified = snapshot.IsModified;
        ParseStructure();
    }

    public static MisFile Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using FileStream stream = File.OpenRead(path);
        return Load(stream);
    }

    public static MisFile Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (!stream.CanRead)
            throw new ArgumentException("The stream must be readable.", nameof(stream));

        Span<byte> header = stackalloc byte[HeaderSize];

        try
        {
            stream.ReadExactly(header);
        }
        catch (EndOfStreamException exception)
        {
            throw new MisFormatException("The file is too short to contain a MIS header.", exception);
        }

        if (!header[..WorldSignature.Length].SequenceEqual(WorldSignature))
            throw new MisFormatException("The file does not start with the <world> signature.");

        string version = Encoding.ASCII.GetString(header.Slice(8, 2));

        if (header[10] != 0)
            throw new MisFormatException("The MIS version is not terminated by a zero byte.");

        int size1 = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(11, 4));
        int size2 = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(15, 4));

        if (size1 != size2)
            throw new MisFormatException($"The two uncompressed-size fields differ ({size1} and {size2}).");

        if (size1 < 0 || size1 > MaximumUncompressedSize)
            throw new MisFormatException($"The declared uncompressed size {size1} is outside the supported range.");

        byte[] contents = new byte[size1];

        try
        {
            using var zlib = new ZLibStream(stream, CompressionMode.Decompress, leaveOpen: true);
            zlib.ReadExactly(contents);

            if (zlib.ReadByte() != -1)
                throw new MisFormatException("The decompressed MIS data is larger than declared in the header.");
        }
        catch (InvalidDataException exception)
        {
            throw new MisFormatException("The MIS payload is not a valid zlib stream.", exception);
        }
        catch (EndOfStreamException exception)
        {
            throw new MisFormatException("The decompressed MIS data is shorter than declared in the header.", exception);
        }

        return new MisFile(version, contents);
    }

    public TileInstance AddTileFromPrototype(
        int prototypeId,
        int worldX,
        int worldY,
        int worldZ,
        int? preferredRegionIndex = null)
    {
        MapManagerInfo map = MapManager ??
            throw new InvalidOperationException("The mission does not contain a map manager.");

        if (prototypeId < 0 || prototypeId >= map.TilePrototypes.Count)
            throw new ArgumentOutOfRangeException(nameof(prototypeId));

        TileInstance source = map.TileInstances.FirstOrDefault(instance => instance.TileId == prototypeId) ??
            throw new InvalidOperationException(
                "This tile prototype has no instance in the mission that can be cloned safely.");

        int regionIndex = preferredRegionIndex is >= 0 && preferredRegionIndex < map.RegionCount
            ? preferredRegionIndex.Value
            : source.RegionIndex;
        MapRegionInfo region = map.Regions[regionIndex];
        byte[] sourceRecord = source.CopyRecord();
        // Exit is a placement-specific flag. A normal catalog clone must never
        // accidentally turn into another mission exit just because its source did.
        short placementFlags = BinaryPrimitives.ReadInt16LittleEndian(sourceRecord.AsSpan(2));
        BinaryPrimitives.WriteInt16LittleEndian(
            sourceRecord.AsSpan(2),
            (short)(placementFlags & ~0x0100));
        byte[] expanded = new byte[checked(_contents.Length + TileInstance.RecordSize)];

        _contents.AsSpan(0, region.RecordsEndOffset).CopyTo(expanded);
        sourceRecord.CopyTo(expanded.AsSpan(region.RecordsEndOffset));
        _contents.AsSpan(region.RecordsEndOffset).CopyTo(
            expanded.AsSpan(region.RecordsEndOffset + TileInstance.RecordSize));
        BinaryPrimitives.WriteInt32LittleEndian(
            expanded.AsSpan(region.CountOffset, sizeof(int)),
            checked(region.InstanceCount + 1));

        _contents = expanded;
        ParseStructure();
        IsModified = true;

        TileInstance added = MapManager!.TileInstances.First(instance =>
            instance.RegionIndex == regionIndex &&
            instance.IndexInRegion == region.InstanceCount);
        added.MoveWorld(
            checked(worldX - added.WorldX),
            checked(worldY - added.WorldY),
            checked(worldZ - added.WorldZ));
        return added;
    }

    public EntityInstance AddEntityFromExisting(
        int sourceEntityIndex,
        float worldX,
        float worldY,
        float worldZ)
    {
        EntityFileInfo entityFile = EntityFile ??
            throw new InvalidOperationException("The mission does not contain an entity file.");
        EntityInstance sourceEntity = entityFile.Entities.FirstOrDefault(
            entity => entity.Index == sourceEntityIndex) ??
            throw new ArgumentOutOfRangeException(nameof(sourceEntityIndex));
        float sourceX = sourceEntity.WorldX;
        float sourceY = sourceEntity.WorldY;
        float sourceZ = sourceEntity.WorldZ;
        EntityCloneResult clone = CloneEntityGraph(sourceEntityIndex);
        float deltaX = worldX - sourceX;
        float deltaY = worldY - sourceY;
        float deltaZ = worldZ - sourceZ;

        foreach (EntityInstance entity in EntityFile!.Entities.Where(
                     entity => clone.NewIndices.Contains(entity.Index)))
        {
            entity.MoveWorld(deltaX, deltaY, deltaZ);
        }

        return EntityFile.Entities.First(entity => entity.Index == clone.RootIndex);
    }

    public EntityObjectInfo CloneEntityObject(int sourceEntityIndex)
    {
        EntityFileInfo entityFile = EntityFile ??
            throw new InvalidOperationException("The mission does not contain an entity file.");

        if (entityFile.FindObject(sourceEntityIndex) is null)
            throw new ArgumentOutOfRangeException(nameof(sourceEntityIndex));

        EntityCloneResult clone = CloneEntityGraph(sourceEntityIndex);
        return EntityFile!.FindObject(clone.RootIndex)!;
    }

    public EntityObjectInfo AddInventoryItem(int actorIndex, int sourceItemIndex)
    {
        EntityFileInfo entityFile = EntityFile ??
            throw new InvalidOperationException("The mission does not contain an entity file.");
        EntityObjectInfo actor = entityFile.FindObject(actorIndex) ??
            throw new ArgumentOutOfRangeException(nameof(actorIndex));
        EntityObjectInfo inventory = entityFile.ResolveReference(actor, "Inventory") ??
            throw new InvalidOperationException("This character has no inventory container.");
        EntityObjectInfo source = entityFile.FindObject(sourceItemIndex) ??
            throw new ArgumentOutOfRangeException(nameof(sourceItemIndex));

        if (source.GetInt32Property("ValueBase") is null)
            throw new InvalidOperationException($"Entity class '{source.ClassName}' is not an inventory item.");

        EntityObjectInfo cloned = CloneEntityObject(sourceItemIndex);
        return AttachInventoryItem(actorIndex, cloned.Index);
    }

    public EntityObjectInfo AddInventoryItemFromDefinition(
        int actorIndex,
        EntDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        EntityObjectInfo imported = ImportEntityDefinition(definition);
        return AttachInventoryItem(actorIndex, imported.Index);
    }

    private EntityObjectInfo AttachInventoryItem(int actorIndex, int clonedIndex)
    {
        EntityFileInfo entityFile = EntityFile ??
            throw new InvalidOperationException("The mission does not contain an entity file.");
        EntityObjectInfo actor = entityFile.FindObject(actorIndex) ??
            throw new ArgumentOutOfRangeException(nameof(actorIndex));
        EntityObjectInfo inventory = entityFile.ResolveReference(actor, "Inventory") ??
            throw new InvalidOperationException("This character has no inventory container.");
        entityFile = EntityFile!;
        actor = entityFile.FindObject(actorIndex)!;
        inventory = entityFile.ResolveReference(actor, "Inventory")!;
        EntityReference? freeSlot = inventory.References
            .Where(reference => reference.Name.StartsWith("ILink", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(reference => reference.TargetIndex == 0);

        if (freeSlot is not null)
        {
            EntityObjectInfo target = entityFile.FindObject(clonedIndex)!;
            entityFile.SetReference(inventory, freeSlot.Name, target);
            string suffix = freeSlot.Name["ILink".Length..];
            entityFile.SetInt32Property(inventory, $"ILinkCnt{suffix}", 1);
            return target;
        }

        int nextSlot = inventory.References
            .Where(reference => reference.Name.StartsWith("ILink", StringComparison.OrdinalIgnoreCase))
            .Select(reference => int.TryParse(
                reference.Name["ILink".Length..],
                out int value) ? value : -1)
            .DefaultIfEmpty(-1)
            .Max() + 1;
        int currentSize = inventory.GetInt32Property("IListSz") ??
            inventory.References.Count(reference =>
                reference.Name.StartsWith("ILink", StringComparison.OrdinalIgnoreCase));
        AddEntityReferenceProperty(
            inventory.Index,
            $"ILink{nextSlot}",
            entityFile.FindObject(clonedIndex)!);
        inventory = EntityFile!.FindObject(inventory.Index)!;

        if (!EntityFile.SetInt32Property(inventory, "IListSz", currentSize + 1))
            throw new InvalidOperationException("The inventory size cannot be updated safely.");

        return EntityFile.FindObject(clonedIndex)!;
    }

    private EntityObjectInfo ImportEntityDefinition(EntDefinition definition)
    {
        EntityFileInfo entityFile = EntityFile ??
            throw new InvalidOperationException("The mission does not contain an entity file.");
        int classIndex = entityFile.ClassNames
            .Select((name, index) => (name, index))
            .Where(item => item.name.Equals(
                definition.ClassName,
                StringComparison.OrdinalIgnoreCase))
            .Select(item => item.index)
            .DefaultIfEmpty(-1)
            .First();

        if (classIndex < 0)
        {
            throw new InvalidOperationException(
                $"Entity class '{definition.ClassName}' is not supported by this mission.");
        }

        EntitySlotInfo destination = TakeFreeEntitySlots(entityFile, 1)[0];
        byte[] payload = definition.CreateMissionEshPayload();
        byte[] replacement = new byte[checked(6 + payload.Length)];
        BinaryPrimitives.WriteUInt16LittleEndian(replacement, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(
            replacement.AsSpan(sizeof(ushort)),
            checked((ushort)destination.Generation));
        BinaryPrimitives.WriteUInt16LittleEndian(
            replacement.AsSpan(sizeof(ushort) * 2),
            checked((ushort)classIndex));
        payload.CopyTo(replacement.AsSpan(6));

        byte[] expanded = new byte[checked(_contents.Length + payload.Length)];
        _contents.AsSpan(0, destination.RecordOffset).CopyTo(expanded);
        replacement.CopyTo(expanded.AsSpan(destination.RecordOffset));
        _contents.AsSpan(destination.RecordOffset + 6).CopyTo(
            expanded.AsSpan(destination.RecordOffset + replacement.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(
            expanded.AsSpan(entityFile.OccupiedCountOffset, sizeof(ushort)),
            checked((ushort)(entityFile.OccupiedRecordCount + 1)));
        BinaryPrimitives.WriteUInt16LittleEndian(
            expanded.AsSpan(entityFile.FreeHeadOffset, sizeof(ushort)),
            checked((ushort)destination.NextFreeIndex));

        _contents = expanded;
        ParseStructure();
        IsModified = true;
        EntityObjectInfo imported = EntityFile!.FindObject(destination.Index) ??
            throw new MisFormatException("The imported item was not found after rebuilding the entity table.");

        if (imported.GetInt32Property("ValueBase") is null)
            throw new InvalidOperationException("The selected definition is not an inventory item.");

        return imported;
    }

    private EntityCloneResult CloneEntityGraph(int sourceEntityIndex)
    {
        EntityFileInfo entityFile = EntityFile ??
            throw new InvalidOperationException("The mission does not contain an entity file.");
        Dictionary<int, EntityRecordInfo> recordsByIndex = entityFile.Records
            .ToDictionary(record => record.Index);

        if (!recordsByIndex.ContainsKey(sourceEntityIndex))
            throw new ArgumentOutOfRangeException(nameof(sourceEntityIndex));

        HashSet<int> graph = CollectEntityGraph(sourceEntityIndex, recordsByIndex);

        if (graph.Count > 256)
        {
            throw new InvalidOperationException(
                $"The entity owns an unexpectedly large graph of {graph.Count} records.");
        }

        List<EntitySlotInfo> destinationSlots = TakeFreeEntitySlots(entityFile, graph.Count);
        int[] sourceIndices = graph.OrderBy(index => index == sourceEntityIndex ? 0 : 1).ThenBy(index => index).ToArray();
        var destinationBySource = sourceIndices
            .Select((sourceIndex, index) => (sourceIndex, slot: destinationSlots[index]))
            .ToDictionary(item => item.sourceIndex, item => item.slot);
        var replacements = new List<(EntitySlotInfo Slot, byte[] Bytes)>(sourceIndices.Length);

        foreach (int sourceIndex in sourceIndices)
        {
            EntityRecordInfo sourceRecord = recordsByIndex[sourceIndex];
            EntitySlotInfo destination = destinationBySource[sourceIndex];
            byte[] replacement = _contents.AsSpan(
                sourceRecord.RecordOffset,
                sourceRecord.RecordEndOffset - sourceRecord.RecordOffset).ToArray();

            BinaryPrimitives.WriteUInt16LittleEndian(replacement.AsSpan(0, sizeof(ushort)), 0);
            foreach (EntityReferenceInfo reference in sourceRecord.References)
            {
                if (reference.TargetIndex == 0 ||
                    !destinationBySource.TryGetValue(reference.TargetIndex, out EntitySlotInfo? target))
                {
                    continue;
                }

                int relativeOffset = reference.DataOffset - sourceRecord.RecordOffset;
                BinaryPrimitives.WriteUInt16LittleEndian(
                    replacement.AsSpan(relativeOffset, sizeof(ushort)),
                    checked((ushort)target.Index));
                BinaryPrimitives.WriteUInt16LittleEndian(
                    replacement.AsSpan(relativeOffset + sizeof(ushort), sizeof(ushort)),
                    checked((ushort)recordsByIndex[reference.TargetIndex].HeaderFlags));
            }

            replacements.Add((destination, replacement));
        }

        replacements.Sort((left, right) => left.Slot.RecordOffset.CompareTo(right.Slot.RecordOffset));
        int growth = replacements.Sum(item => item.Bytes.Length - 6);
        byte[] expanded = new byte[checked(_contents.Length + growth)];
        int oldPosition = 0;
        int newPosition = 0;

        foreach ((EntitySlotInfo slot, byte[] replacement) in replacements)
        {
            int unchangedLength = slot.RecordOffset - oldPosition;
            _contents.AsSpan(oldPosition, unchangedLength).CopyTo(expanded.AsSpan(newPosition));
            newPosition += unchangedLength;
            replacement.CopyTo(expanded.AsSpan(newPosition));
            newPosition += replacement.Length;
            oldPosition = slot.RecordOffset + 6;
        }

        _contents.AsSpan(oldPosition).CopyTo(expanded.AsSpan(newPosition));
        BinaryPrimitives.WriteUInt16LittleEndian(
            expanded.AsSpan(entityFile.OccupiedCountOffset, sizeof(ushort)),
            checked((ushort)(entityFile.OccupiedRecordCount + graph.Count)));
        BinaryPrimitives.WriteUInt16LittleEndian(
            expanded.AsSpan(entityFile.FreeHeadOffset, sizeof(ushort)),
            checked((ushort)destinationSlots[^1].NextFreeIndex));

        _contents = expanded;
        ParseStructure();
        IsModified = true;
        HashSet<int> newIndices = destinationSlots.Select(slot => slot.Index).ToHashSet();
        int rootIndex = destinationBySource[sourceEntityIndex].Index;
        return new EntityCloneResult(rootIndex, newIndices);
    }

    private void AddEntityReferenceProperty(
        int sourceEntityIndex,
        string propertyName,
        EntityObjectInfo target)
    {
        EntityFileInfo entityFile = EntityFile ??
            throw new InvalidOperationException("The mission does not contain an entity file.");
        EntityRecordInfo record = entityFile.Records.FirstOrDefault(item =>
            item.Index == sourceEntityIndex) ??
            throw new ArgumentOutOfRangeException(nameof(sourceEntityIndex));

        if (record.Properties.Any(item =>
                item.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"Entity #{sourceEntityIndex} already contains property '{propertyName}'.");
        }

        if (!entityFile.Objects.Any(item => ReferenceEquals(item, target)))
            throw new ArgumentException("The target entity does not belong to this mission.");

        byte[] name = Encoding.ASCII.GetBytes(propertyName + '\0');
        byte[] property = new byte[checked(sizeof(int) + name.Length + sizeof(int) * 2 + 4)];
        int position = 0;
        BinaryPrimitives.WriteInt32LittleEndian(property.AsSpan(position, sizeof(int)), name.Length);
        position += sizeof(int);
        name.CopyTo(property.AsSpan(position));
        position += name.Length;
        BinaryPrimitives.WriteInt32LittleEndian(property.AsSpan(position, sizeof(int)), 12);
        position += sizeof(int);
        BinaryPrimitives.WriteInt32LittleEndian(property.AsSpan(position, sizeof(int)), 4);
        position += sizeof(int);
        BinaryPrimitives.WriteUInt16LittleEndian(
            property.AsSpan(position, sizeof(ushort)),
            checked((ushort)target.Index));
        BinaryPrimitives.WriteUInt16LittleEndian(
            property.AsSpan(position + sizeof(ushort), sizeof(ushort)),
            checked((ushort)target.Generation));

        int oldCount = BinaryPrimitives.ReadInt32LittleEndian(
            _contents.AsSpan(record.PropertyCountOffset, sizeof(int)));

        if (oldCount < 0 || oldCount >= 100_000)
            throw new MisFormatException("The entity property count is invalid.");

        byte[] expanded = new byte[checked(_contents.Length + property.Length)];
        _contents.AsSpan(0, record.RecordEndOffset).CopyTo(expanded);
        property.CopyTo(expanded.AsSpan(record.RecordEndOffset));
        _contents.AsSpan(record.RecordEndOffset).CopyTo(
            expanded.AsSpan(record.RecordEndOffset + property.Length));
        BinaryPrimitives.WriteInt32LittleEndian(
            expanded.AsSpan(record.PropertyCountOffset, sizeof(int)),
            oldCount + 1);
        _contents = expanded;
        ParseStructure();
        IsModified = true;
    }

    public EntityObjectInfo SetEntityStringProperty(
        int entityIndex,
        string propertyName,
        string value)
    {
        EntityFileInfo entityFile = EntityFile ??
            throw new InvalidOperationException("The mission does not contain an entity file.");
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        ArgumentNullException.ThrowIfNull(value);
        EntityRecordInfo record = entityFile.Records.FirstOrDefault(item => item.Index == entityIndex) ??
            throw new ArgumentOutOfRangeException(nameof(entityIndex));
        EntityPropertyStorage property = record.Properties.FirstOrDefault(item =>
            item.Type is 4 or 8 or 9 &&
            item.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)) ??
            throw new InvalidOperationException(
                $"Entity #{entityIndex} has no editable text property '{propertyName}'.");

        if (!value.All(char.IsAscii))
        {
            throw new InvalidOperationException(
                "Fallout Tactics stores this field as an ASCII identifier. Use letters, numbers and basic punctuation.");
        }

        ReadOnlySpan<byte> previous = _contents.AsSpan(property.DataOffset, property.DataSize);

        if (previous.Length < sizeof(int))
            throw new MisFormatException($"Text property '{propertyName}' is truncated.");

        uint storedLength = BinaryPrimitives.ReadUInt32LittleEndian(previous);
        bool unicode = (storedLength & 0x8000_0000) != 0;
        int oldCharacterCount = checked((int)(storedLength & 0x7fff_ffff));
        int characterWidth = unicode ? 2 : 1;
        int oldByteCount = checked(oldCharacterCount * characterWidth);

        if (oldByteCount != previous.Length - sizeof(int))
            throw new MisFormatException($"Text property '{propertyName}' has an invalid length.");

        bool hadTerminator = oldCharacterCount > 0 && (unicode
            ? previous[^1] == 0 && previous[^2] == 0
            : previous[^1] == 0);
        int newCharacterCount = checked(value.Length + (hadTerminator ? 1 : 0));
        byte[] replacement = new byte[checked(sizeof(int) + newCharacterCount * characterWidth)];
        uint newStoredLength = checked((uint)newCharacterCount) | (unicode ? 0x8000_0000u : 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(replacement, newStoredLength);

        if (unicode)
            Encoding.Unicode.GetBytes(value, replacement.AsSpan(sizeof(int)));
        else
            Encoding.ASCII.GetBytes(value, replacement.AsSpan(sizeof(int)));

        if (previous.SequenceEqual(replacement))
            return entityFile.FindObject(entityIndex)!;

        int delta = replacement.Length - property.DataSize;
        byte[] changed = new byte[checked(_contents.Length + delta)];
        _contents.AsSpan(0, property.DataOffset).CopyTo(changed);
        replacement.CopyTo(changed.AsSpan(property.DataOffset));
        _contents.AsSpan(property.DataOffset + property.DataSize).CopyTo(
            changed.AsSpan(property.DataOffset + replacement.Length));
        BinaryPrimitives.WriteInt32LittleEndian(
            changed.AsSpan(property.DataOffset - sizeof(int), sizeof(int)),
            replacement.Length);
        _contents = changed;
        ParseStructure();
        IsModified = true;
        return EntityFile!.FindObject(entityIndex)!;
    }

    public void RemoveTile(int regionIndex, int indexInRegion)
    {
        MapManagerInfo map = MapManager ??
            throw new InvalidOperationException("The mission does not contain a map manager.");
        TileInstance instance = map.TileInstances.FirstOrDefault(item =>
            item.RegionIndex == regionIndex && item.IndexInRegion == indexInRegion) ??
            throw new ArgumentOutOfRangeException(nameof(indexInRegion));
        MapRegionInfo region = map.Regions[regionIndex];
        byte[] reduced = new byte[checked(_contents.Length - TileInstance.RecordSize)];

        _contents.AsSpan(0, instance.RecordOffset).CopyTo(reduced);
        _contents.AsSpan(instance.RecordOffset + TileInstance.RecordSize).CopyTo(
            reduced.AsSpan(instance.RecordOffset));
        BinaryPrimitives.WriteInt32LittleEndian(
            reduced.AsSpan(region.CountOffset, sizeof(int)),
            checked(region.InstanceCount - 1));
        _contents = reduced;
        ParseStructure();
        IsModified = true;
    }

    public void RemoveEntity(int entityIndex)
    {
        EntityFileInfo entityFile = EntityFile ??
            throw new InvalidOperationException("The mission does not contain an entity file.");
        Dictionary<int, EntityRecordInfo> recordsByIndex = entityFile.Records
            .ToDictionary(record => record.Index);

        if (!recordsByIndex.ContainsKey(entityIndex))
            throw new ArgumentOutOfRangeException(nameof(entityIndex));

        HashSet<int> graph = CollectEntityGraph(entityIndex, recordsByIndex);

        if (graph.Count > 256)
        {
            throw new InvalidOperationException(
                $"The entity owns an unexpectedly large graph of {graph.Count} records.");
        }

        int[] removedIndices = graph
            .OrderBy(index => index == entityIndex ? 0 : 1)
            .ThenBy(index => index)
            .ToArray();
        var replacements = new List<(EntityRecordInfo Record, byte[] Bytes)>(removedIndices.Length);

        for (int index = 0; index < removedIndices.Length; index++)
        {
            EntityRecordInfo record = recordsByIndex[removedIndices[index]];
            int nextFreeIndex = index + 1 < removedIndices.Length
                ? removedIndices[index + 1]
                : entityFile.FreeHeadIndex;
            byte[] replacement = new byte[6];
            BinaryPrimitives.WriteUInt16LittleEndian(
                replacement.AsSpan(0, sizeof(ushort)),
                checked((ushort)nextFreeIndex));
            BinaryPrimitives.WriteUInt16LittleEndian(
                replacement.AsSpan(sizeof(ushort), sizeof(ushort)),
                checked((ushort)record.HeaderFlags));
            BinaryPrimitives.WriteUInt16LittleEndian(
                replacement.AsSpan(sizeof(ushort) * 2, sizeof(ushort)),
                ushort.MaxValue);
            replacements.Add((record, replacement));
        }

        replacements.Sort((left, right) =>
            left.Record.RecordOffset.CompareTo(right.Record.RecordOffset));
        int shrinkage = replacements.Sum(item =>
            item.Record.RecordEndOffset - item.Record.RecordOffset - item.Bytes.Length);
        byte[] reduced = new byte[checked(_contents.Length - shrinkage)];
        int oldPosition = 0;
        int newPosition = 0;

        foreach ((EntityRecordInfo record, byte[] replacement) in replacements)
        {
            int unchangedLength = record.RecordOffset - oldPosition;
            _contents.AsSpan(oldPosition, unchangedLength).CopyTo(reduced.AsSpan(newPosition));
            newPosition += unchangedLength;
            replacement.CopyTo(reduced.AsSpan(newPosition));
            newPosition += replacement.Length;
            oldPosition = record.RecordEndOffset;
        }

        _contents.AsSpan(oldPosition).CopyTo(reduced.AsSpan(newPosition));
        BinaryPrimitives.WriteUInt16LittleEndian(
            reduced.AsSpan(entityFile.OccupiedCountOffset, sizeof(ushort)),
            checked((ushort)(entityFile.OccupiedRecordCount - graph.Count)));
        BinaryPrimitives.WriteUInt16LittleEndian(
            reduced.AsSpan(entityFile.FreeHeadOffset, sizeof(ushort)),
            checked((ushort)removedIndices[0]));
        _contents = reduced;
        ParseStructure();
        IsModified = true;
    }

    private static HashSet<int> CollectEntityGraph(
        int rootIndex,
        IReadOnlyDictionary<int, EntityRecordInfo> recordsByIndex)
    {
        var graph = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(rootIndex);

        while (pending.TryPop(out int index))
        {
            if (!graph.Add(index) || !recordsByIndex.TryGetValue(index, out EntityRecordInfo? record))
                continue;

            foreach (EntityReferenceInfo reference in record.References)
            {
                if (reference.TargetIndex != 0 &&
                    IsOwnedEntityReference(reference.Name) &&
                    recordsByIndex.ContainsKey(reference.TargetIndex))
                {
                    pending.Push(reference.TargetIndex);
                }
            }
        }

        return graph;
    }

    private static bool IsOwnedEntityReference(string name) => name switch
    {
        "Attached" or "Trap" or "Vehicle" or
        "Hand1" or "Hand2" or "Armour" or
        "Hand1_" or "Hand2_" or "Armour_" or
        "Inventory" or "unarmedSlot1" or "unarmedSlot2" or
        "Ammo" or "Controller" or "Physics" => true,
        _ => false
    };

    private static List<EntitySlotInfo> TakeFreeEntitySlots(EntityFileInfo entityFile, int count)
    {
        Dictionary<int, EntitySlotInfo> slotsByIndex = entityFile.Slots.ToDictionary(slot => slot.Index);
        var result = new List<EntitySlotInfo>(count);
        int index = entityFile.FreeHeadIndex;

        while (result.Count < count && index != 0)
        {
            if (!slotsByIndex.TryGetValue(index, out EntitySlotInfo? slot) || !slot.IsEmpty)
                throw new MisFormatException("The entity free-slot chain is invalid.");

            result.Add(slot);
            index = slot.NextFreeIndex;
        }

        if (result.Count != count)
        {
            throw new InvalidOperationException(
                $"The mission has only {result.Count} free entity slots, but {count} are required.");
        }

        return result;
    }

    private sealed record EntityCloneResult(int RootIndex, HashSet<int> NewIndices);

    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using FileStream stream = File.Create(path);
        Save(stream);
    }

    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (!stream.CanWrite)
            throw new ArgumentException("The stream must be writable.", nameof(stream));

        if (Version.Length != 2 || !Version.All(char.IsAsciiDigit))
            throw new MisFormatException($"Unsupported world version '{Version}'.");

        Span<byte> header = stackalloc byte[HeaderSize];
        WorldSignature.CopyTo(header);
        Encoding.ASCII.GetBytes(Version, header.Slice(8, 2));
        header[10] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(11, 4), _contents.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(15, 4), _contents.Length);
        stream.Write(header);

        using var zlib = new ZLibStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        zlib.Write(_contents);
        IsModified = false;
    }

    private void ParseStructure()
    {
        Sections = FindSections(_contents);

        MisSection? mapManagerSection = Sections.FirstOrDefault(
            section => section.Name == "mapManager");

        MapManager = mapManagerSection is null
            ? null
            : MapManagerReader.Read(_contents, mapManagerSection, () => IsModified = true);

        MisSection? entityFileSection = Sections.FirstOrDefault(
            section => section.Name == "entity_file");
        EntityFile = entityFileSection is null
            ? null
            : EntityFileReader.Read(_contents, entityFileSection, () => IsModified = true);
    }

    private static IReadOnlyList<MisSection> FindSections(byte[] contents)
    {
        var found = new List<(string Name, string Version, int Offset)>();
        ReadOnlySpan<byte> data = contents;

        foreach (string name in KnownSectionNames)
        {
            byte[] signature = Encoding.ASCII.GetBytes($"<{name}>\0");
            int offset = data.IndexOf(signature);

            if (offset < 0)
                continue;

            int versionStart = offset + signature.Length;
            int versionEnd = versionStart;

            while (versionEnd < data.Length &&
                   versionEnd - versionStart < 8 &&
                   data[versionEnd] != 0)
            {
                byte value = data[versionEnd];

                if (value is < (byte)'0' or > (byte)'9')
                    throw new MisFormatException($"Section <{name}> has an invalid version.");

                versionEnd++;
            }

            if (versionEnd == versionStart || versionEnd >= data.Length || data[versionEnd] != 0)
                throw new MisFormatException($"Section <{name}> has an invalid version.");

            found.Add((name, Encoding.ASCII.GetString(data[versionStart..versionEnd]), offset));
        }

        found.Sort((left, right) => left.Offset.CompareTo(right.Offset));

        var sections = new List<MisSection>(found.Count);

        for (int index = 0; index < found.Count; index++)
        {
            var item = found[index];
            int end = index + 1 < found.Count ? found[index + 1].Offset : contents.Length;
            sections.Add(new MisSection(item.Name, item.Version, item.Offset, end - item.Offset));
        }

        return sections;
    }
}
