using FTFormats.Mis;

namespace Skynet_Tactics_Editor;

public sealed class UndoHistory
{
    private const int MaximumEntries = 30;

    private readonly List<MisSnapshot> _undo = [];
    private readonly List<MisSnapshot> _redo = [];
    private MisSnapshot? _pending;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public void Begin(MisFile mission)
    {
        _pending ??= mission.CreateSnapshot();
    }

    public void Commit(MisFile mission)
    {
        if (_pending is null)
            return;

        if (!_pending.Contents.AsSpan().SequenceEqual(mission.Contents.Span))
        {
            _undo.Add(_pending);
            _redo.Clear();

            if (_undo.Count > MaximumEntries)
                _undo.RemoveAt(0);
        }

        _pending = null;
    }

    public bool Undo(MisFile mission)
    {
        _pending = null;

        if (!CanUndo)
            return false;

        _redo.Add(mission.CreateSnapshot());
        MisSnapshot snapshot = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        mission.RestoreSnapshot(snapshot);
        return true;
    }

    public bool Redo(MisFile mission)
    {
        _pending = null;

        if (!CanRedo)
            return false;

        _undo.Add(mission.CreateSnapshot());
        MisSnapshot snapshot = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        mission.RestoreSnapshot(snapshot);
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _pending = null;
    }

    public void Cancel()
    {
        _pending = null;
    }
}
