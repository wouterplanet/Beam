namespace Beam.Core.Annotations;

/// <summary>Bounded undo/redo over immutable snapshots.</summary>
public sealed class UndoRedoStack<T>
{
    private readonly LinkedList<T> _undo = new();
    private readonly Stack<T> _redo = new();
    private readonly int _capacity;

    public UndoRedoStack(T initial, int capacity = 200)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
        Current = initial;
    }

    public T Current { get; private set; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public int UndoCount => _undo.Count;

    public void Push(T next)
    {
        _undo.AddLast(Current);
        if (_undo.Count > _capacity)
        {
            _undo.RemoveFirst();
        }

        _redo.Clear();
        Current = next;
    }

    /// <summary>Replace the current state without recording history (used for transient live edits).</summary>
    public void ReplaceCurrent(T value) => Current = value;

    public bool Undo()
    {
        if (_undo.Last is not { } last)
        {
            return false;
        }

        _undo.RemoveLast();
        _redo.Push(Current);
        Current = last.Value;
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0)
        {
            return false;
        }

        _undo.AddLast(Current);
        Current = _redo.Pop();
        return true;
    }

    public void Reset(T value)
    {
        _undo.Clear();
        _redo.Clear();
        Current = value;
    }
}
