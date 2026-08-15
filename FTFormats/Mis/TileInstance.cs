using System.Buffers.Binary;

namespace FTFormats.Mis;

public sealed class TileInstance
{
    internal const int RecordSize = 56;

    private readonly byte[] _data;
    private readonly int _offset;
    private readonly Action _onModified;

    internal TileInstance(
        byte[] data,
        int offset,
        int regionIndex,
        int indexInRegion,
        Action onModified)
    {
        _data = data;
        _offset = offset;
        _onModified = onModified;
        RegionIndex = regionIndex;
        IndexInRegion = indexInRegion;
    }

    public int TileId => ReadInt16(0) - 1;

    public int RegionIndex { get; }

    public int IndexInRegion { get; }

    internal int RecordOffset => _offset;

    public int RawMinX => ReadInt32(4);
    public int RawMinY => ReadInt32(8);
    public int RawMinZ => ReadInt32(12);
    public int RawMaxX => ReadInt32(16);
    public int RawMaxY => ReadInt32(20);
    public int RawMaxZ => ReadInt32(24);

    // Coordinate conversion used by the original map loader.
    public int WorldX => -RawMaxZ;
    public int WorldY => RawMinY;
    public int WorldZ => -RawMaxX;
    public int SizeX => RawMaxZ - RawMinZ;
    public int SizeY => RawMaxY - RawMinY;
    public int SizeZ => RawMaxX - RawMinX;

    /// <summary>
    /// The original editor's Exit flag. The game activates these floor tiles through triggers.
    /// </summary>
    public bool IsExit => (ReadInt16(2) & 0x0100) != 0;

    public void SetExit(bool value)
    {
        short flags = ReadInt16(2);
        short changed = value
            ? (short)(flags | 0x0100)
            : (short)(flags & ~0x0100);

        if (changed == flags)
            return;

        WriteInt16(2, changed);
        _onModified();
    }

    public void MoveWorld(int deltaX, int deltaY, int deltaZ)
    {
        if (deltaX == 0 && deltaY == 0 && deltaZ == 0)
            return;

        int rawDeltaX = checked(-deltaZ);
        int rawDeltaY = deltaY;
        int rawDeltaZ = checked(-deltaX);

        WriteInt32(4, checked(RawMinX + rawDeltaX));
        WriteInt32(8, checked(RawMinY + rawDeltaY));
        WriteInt32(12, checked(RawMinZ + rawDeltaZ));
        WriteInt32(16, checked(RawMaxX + rawDeltaX));
        WriteInt32(20, checked(RawMaxY + rawDeltaY));
        WriteInt32(24, checked(RawMaxZ + rawDeltaZ));
        _onModified();
    }

    public void ChangePrototype(TilePrototype prototype)
    {
        ArgumentNullException.ThrowIfNull(prototype);

        if (prototype.Id == TileId)
            return;

        int worldX = WorldX;
        int worldY = WorldY;
        int worldZ = WorldZ;
        WriteInt16(0, checked((short)(prototype.Id + 1)));
        WriteInt32(4, checked(-worldZ - prototype.SizeZ));
        WriteInt32(8, worldY);
        WriteInt32(12, checked(-worldX - prototype.SizeX));
        WriteInt32(16, -worldZ);
        WriteInt32(20, checked(worldY + prototype.SizeY));
        WriteInt32(24, -worldX);
        _onModified();
    }

    internal byte[] CopyRecord()
    {
        return _data.AsSpan(_offset, RecordSize).ToArray();
    }

    private short ReadInt16(int relativeOffset)
    {
        return BinaryPrimitives.ReadInt16LittleEndian(_data.AsSpan(_offset + relativeOffset, 2));
    }

    private int ReadInt32(int relativeOffset)
    {
        return BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(_offset + relativeOffset, 4));
    }

    private void WriteInt16(int relativeOffset, short value)
    {
        BinaryPrimitives.WriteInt16LittleEndian(_data.AsSpan(_offset + relativeOffset, 2), value);
    }

    private void WriteInt32(int relativeOffset, int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_data.AsSpan(_offset + relativeOffset, 4), value);
    }
}
