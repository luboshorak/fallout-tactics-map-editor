namespace FTFormats.Mis;

internal sealed record EntityRecordInfo(
    int Index,
    int ClassIndex,
    int HeaderFlags,
    int RecordOffset,
    int RecordEndOffset,
    int PropertyCountOffset,
    IReadOnlyList<EntityReferenceInfo> References,
    IReadOnlyList<EntityPropertyStorage> Properties);

internal sealed record EntityReferenceInfo(
    string Name,
    int DataOffset,
    int TargetIndex,
    int TargetGeneration);

internal sealed record EntityPropertyStorage(
    string Name,
    int Type,
    int DataOffset,
    int DataSize);

internal sealed record EntitySlotInfo(
    int Index,
    int RecordOffset,
    int NextFreeIndex,
    int Generation,
    bool IsEmpty);
