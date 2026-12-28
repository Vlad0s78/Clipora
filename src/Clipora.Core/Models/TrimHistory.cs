namespace Clipora.Core.Models;

public readonly record struct TrimSelection(double Start, double End)
{
    public double Length => End - Start;
}

/// <summary>
/// Undo and redo of finished selection changes.
/// </summary>
public sealed class TrimHistory
{
    private const int MaximumEntries = 200;

    private readonly LinkedList<TrimSelection> _undo = new();
    private readonly Stack<TrimSelection> _redo = new();

    public void Record(TrimSelection previous, TrimSelection current)
    {
        if (previous == current)
        {
            return;
        }

        _undo.AddLast(previous);
        if (_undo.Count > MaximumEntries)
        {
            _undo.RemoveFirst();
        }

        _redo.Clear();
    }

    public TrimSelection? Undo(TrimSelection current)
    {
        if (_undo.Last is not { } entry)
        {
            return null;
        }

        _undo.RemoveLast();
        _redo.Push(current);
        return entry.Value;
    }

    public TrimSelection? Redo(TrimSelection current)
    {
        if (!_redo.TryPop(out TrimSelection next))
        {
            return null;
        }

        _undo.AddLast(current);
        return next;
    }
}
