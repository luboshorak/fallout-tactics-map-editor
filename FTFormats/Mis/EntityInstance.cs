using System.Buffers.Binary;

namespace FTFormats.Mis;

public sealed class EntityInstance
{
    private readonly byte[] _data;
    private readonly int _frameDataOffset;
    private readonly Action _onModified;

    internal EntityInstance(
        byte[] data,
        int recordOffset,
        int recordEndOffset,
        int index,
        int classIndex,
        string className,
        int frameDataOffset,
        EntityObjectInfo objectInfo,
        Action onModified)
    {
        _data = data;
        _frameDataOffset = frameDataOffset;
        _onModified = onModified;
        RecordOffset = recordOffset;
        RecordEndOffset = recordEndOffset;
        Index = index;
        ClassIndex = classIndex;
        ClassName = className;
        ObjectInfo = objectInfo;
    }

    internal int RecordOffset { get; }

    internal int RecordEndOffset { get; }

    public int Index { get; }

    public int ClassIndex { get; }

    public string ClassName { get; }

    public EntityObjectInfo ObjectInfo { get; }

    public string DisplayName => ObjectInfo.DisplayName;

    public string EntityPath => ObjectInfo.EntityPath;

    public string SpritePath => ObjectInfo.SpritePath;

    public int Direction
    {
        get
        {
            double radians = Math.Atan2(ReadSingle(24), ReadSingle(0));
            int direction = (int)Math.Round(radians / (Math.PI / 4));
            return ((direction % 8) + 8) % 8;
        }
    }

    public float WorldX => -ReadSingle(44) * 4;

    public float WorldY => ReadSingle(40) * 4;

    public float WorldZ => -ReadSingle(36) * 4;

    public void MoveWorld(float deltaX, float deltaY, float deltaZ)
    {
        if (deltaX == 0 && deltaY == 0 && deltaZ == 0)
            return;

        WriteSingle(36, ReadSingle(36) - deltaZ / 4);
        WriteSingle(40, ReadSingle(40) + deltaY / 4);
        WriteSingle(44, ReadSingle(44) - deltaX / 4);
        _onModified();
    }

    public bool Rotate(int steps)
    {
        if (steps == 0)
            return false;

        int current = Direction;
        int direction = ((current + steps) % 8 + 8) % 8;
        float sine = (float)Math.Sin(direction * Math.PI / 4);
        float cosine = (float)Math.Cos(direction * Math.PI / 4);
        WriteSingle(0, cosine);
        WriteSingle(4, 0);
        WriteSingle(8, -sine);
        WriteSingle(12, 0);
        WriteSingle(16, 1);
        WriteSingle(20, 0);
        WriteSingle(24, sine);
        WriteSingle(28, 0);
        WriteSingle(32, cosine);
        ObjectInfo.TrySetInt32Property("animationRotation", direction);
        _onModified();
        return true;
    }

    private float ReadSingle(int relativeOffset)
    {
        int bits = BinaryPrimitives.ReadInt32LittleEndian(
            _data.AsSpan(_frameDataOffset + relativeOffset, sizeof(int)));
        return BitConverter.Int32BitsToSingle(bits);
    }

    private void WriteSingle(int relativeOffset, float value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(
            _data.AsSpan(_frameDataOffset + relativeOffset, sizeof(int)),
            BitConverter.SingleToInt32Bits(value));
    }
}
