namespace FTFormats.Mis;

public sealed class MapManagerInfo
{
    internal MapManagerInfo(
        IReadOnlyList<TilePrototype> tilePrototypes,
        IReadOnlyList<TileInstance> tileInstances,
        IReadOnlyList<MapRegionInfo> regions,
        int unresolvedTileInstanceCount)
    {
        TilePrototypes = tilePrototypes;
        TileInstances = tileInstances;
        Regions = regions;
        UnresolvedTileInstanceCount = unresolvedTileInstanceCount;
    }

    internal IReadOnlyList<MapRegionInfo> Regions { get; }

    public IReadOnlyList<TilePrototype> TilePrototypes { get; }

    public IReadOnlyList<TileInstance> TileInstances { get; }

    public IReadOnlyList<string> TilePrototypePaths =>
        TilePrototypes.Select(prototype => prototype.Path).ToArray();

    public int TileInstanceCount => TileInstances.Count;

    public int RegionCount => Regions.Count;

    public int UnresolvedTileInstanceCount { get; }
}
