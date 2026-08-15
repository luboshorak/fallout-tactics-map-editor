using FTFormats.Mis;

namespace Skynet_Tactics_Editor;

public sealed class TilePlacementRequestedEventArgs : EventArgs
{
    public TilePlacementRequestedEventArgs(
        TilePrototype prototype,
        int worldX,
        int worldY,
        int worldZ,
        int? regionIndex)
    {
        Prototype = prototype;
        WorldX = worldX;
        WorldY = worldY;
        WorldZ = worldZ;
        RegionIndex = regionIndex;
    }

    public TilePrototype Prototype { get; }

    public int WorldX { get; }

    public int WorldY { get; }

    public int WorldZ { get; }

    public int? RegionIndex { get; }
}
