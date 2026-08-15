namespace FTFormats.Mis;

internal sealed record MapRegionInfo(
    int Index,
    int InstanceCount,
    int CountOffset,
    int RecordsEndOffset);
