using FTFormats.Mis;

namespace Skynet_Tactics_Editor;

public sealed class EntityPlacementRequestedEventArgs : EventArgs
{
    public EntityPlacementRequestedEventArgs(
        EntityInstance sourceEntity,
        float worldX,
        float worldY,
        float worldZ)
    {
        SourceEntity = sourceEntity;
        WorldX = worldX;
        WorldY = worldY;
        WorldZ = worldZ;
    }

    public EntityInstance SourceEntity { get; }

    public float WorldX { get; }

    public float WorldY { get; }

    public float WorldZ { get; }
}
