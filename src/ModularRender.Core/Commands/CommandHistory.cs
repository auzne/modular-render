using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularRender.Core.Commands;

/// <summary>
/// Reversible editing operation supporting deterministic Undo/Redo across Scene Flow Graphs and Timelines.
/// </summary>
public interface IEditCommand
{
    string Description { get; }
    void Execute();
    void Undo();

    /// <summary>
    /// Optionally coalesces a consecutive command (which has already been executed) into this command
    /// so repeated nudges (e.g., SpinBox ticks or drags on the same node) form a single Undo step.
    /// </summary>
    bool TryMerge(IEditCommand newer) => false;
}

/// <summary>
/// Groups multiple <see cref="IEditCommand"/> instances into a single atomic Undo/Redo step.
/// </summary>
public sealed class CompositeCommand : IEditCommand
{
    private readonly IReadOnlyList<IEditCommand> _commands;

    public CompositeCommand(string description, IReadOnlyList<IEditCommand> commands)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(commands);

        Description = description;
        _commands = commands.ToArray();
    }

    public string Description { get; }

    public void Execute()
    {
        var executedCount = 0;
        try
        {
            for (var i = 0; i < _commands.Count; i++)
            {
                _commands[i].Execute();
                executedCount++;
            }
        }
        catch
        {
            for (var i = executedCount - 1; i >= 0; i--)
                _commands[i].Undo();

            throw;
        }
    }

    public void Undo()
    {
        for (var i = _commands.Count - 1; i >= 0; i--)
            _commands[i].Undo();
    }
}

/// <summary>
/// Linear Undo/Redo command history stack with optional capacity cap.
/// </summary>
public sealed class CommandHistory
{
    private readonly LinkedList<IEditCommand> _undoStack = [];
    private readonly Stack<IEditCommand> _redoStack = [];
    private int _maxHistoryDepth;

    public CommandHistory(int maxHistoryDepth = 200)
    {
        if (maxHistoryDepth < 1)
            throw new ArgumentOutOfRangeException(nameof(maxHistoryDepth), "maxHistoryDepth must be >= 1.");

        _maxHistoryDepth = maxHistoryDepth;
    }

    public event EventHandler? HistoryChanged;

    public int MaxHistoryDepth
    {
        get => _maxHistoryDepth;
        set
        {
            var clamped = Math.Max(1, value);
            if (_maxHistoryDepth == clamped)
                return;

            _maxHistoryDepth = clamped;
            var trimmed = false;
            while (_undoStack.Count > _maxHistoryDepth)
            {
                _undoStack.RemoveFirst();
                trimmed = true;
            }

            if (trimmed)
                HistoryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public int UndoCount => _undoStack.Count;
    public int RedoCount => _redoStack.Count;
    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public string? UndoDescription => _undoStack.Last?.Value.Description;
    public string? RedoDescription => _redoStack.Count > 0 ? _redoStack.Peek().Description : null;

    public void Execute(IEditCommand command, bool allowMerge = true)
    {
        ArgumentNullException.ThrowIfNull(command);

        command.Execute();
        _redoStack.Clear();

        if (!allowMerge || _undoStack.Last is null || !_undoStack.Last.Value.TryMerge(command))
        {
            _undoStack.AddLast(command);

            while (_undoStack.Count > _maxHistoryDepth)
                _undoStack.RemoveFirst();
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool Undo()
    {
        if (_undoStack.Last is null)
            return false;

        var command = _undoStack.Last.Value;
        _undoStack.RemoveLast();

        command.Undo();
        _redoStack.Push(command);

        HistoryChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Redo()
    {
        if (_redoStack.Count == 0)
            return false;

        var command = _redoStack.Pop();
        command.Execute();
        _undoStack.AddLast(command);

        HistoryChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Clear()
    {
        if (_undoStack.Count == 0 && _redoStack.Count == 0)
            return;

        _undoStack.Clear();
        _redoStack.Clear();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }
}
