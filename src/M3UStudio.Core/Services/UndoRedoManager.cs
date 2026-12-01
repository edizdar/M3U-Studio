using M3UStudio.Core.Models;

namespace M3UStudio.Core.Services;

public interface IPlaylistCommand
{
    string Description { get; }
    void Execute();
    void Undo();
}

public sealed class UndoRedoManager
{
    private readonly List<IPlaylistCommand> _undoStack = new();
    private readonly List<IPlaylistCommand> _redoStack = new();
    private readonly int _maxHistory;

    public UndoRedoManager(int maxHistory = 100)
    {
        _maxHistory = Math.Max(10, maxHistory);
    }

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public string? UndoDescription => _undoStack.Count > 0 ? _undoStack[^1].Description : null;
    public string? RedoDescription => _redoStack.Count > 0 ? _redoStack[^1].Description : null;

    public event EventHandler? StateChanged;

    public void Execute(IPlaylistCommand command)
    {
        command.Execute();
        _undoStack.Add(command);
        if (_undoStack.Count > _maxHistory)
        {
            _undoStack.RemoveAt(0);
        }
        _redoStack.Clear();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool Undo()
    {
        if (_undoStack.Count == 0) return false;
        var cmd = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        cmd.Undo();
        _redoStack.Add(cmd);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Redo()
    {
        if (_redoStack.Count == 0) return false;
        var cmd = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        cmd.Execute();
        _undoStack.Add(cmd);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}

public sealed class InsertChannelsCommand : IPlaylistCommand
{
    private readonly List<ChannelItem> _target;
    private readonly List<ChannelItem> _items;
    private readonly int _insertIndex;

    public string Description { get; }

    public InsertChannelsCommand(List<ChannelItem> target, IEnumerable<ChannelItem> items, int insertIndex, string description)
    {
        _target = target;
        _items = items.ToList();
        _insertIndex = Math.Clamp(insertIndex, 0, target.Count);
        Description = description;
    }

    public void Execute()
    {
        int idx = Math.Clamp(_insertIndex, 0, _target.Count);
        _target.InsertRange(idx, _items);
    }

    public void Undo()
    {
        if (_items.Count == 0) return;
        var idSet = _items.Select(x => x.Id).ToHashSet();
        _target.RemoveAll(c => idSet.Contains(c.Id));
    }
}

public sealed class DeleteChannelsCommand : IPlaylistCommand
{
    private readonly List<ChannelItem> _target;
    private readonly List<(int Index, ChannelItem Item)> _removed;

    public string Description { get; }

    public DeleteChannelsCommand(List<ChannelItem> target, IReadOnlyCollection<Guid> idsToDelete, string description)
    {
        _target = target;
        var idSet = idsToDelete as HashSet<Guid> ?? idsToDelete.ToHashSet();
        _removed = new List<(int, ChannelItem)>(idSet.Count);
        for (int i = 0; i < target.Count; i++)
        {
            if (idSet.Contains(target[i].Id))
            {
                _removed.Add((i, target[i]));
            }
        }
        Description = description;
    }

    public bool HasItems => _removed.Count > 0;

    public void Execute()
    {
        for (int i = _removed.Count - 1; i >= 0; i--)
        {
            int idx = _removed[i].Index;
            if (idx >= 0 && idx < _target.Count && _target[idx].Id == _removed[i].Item.Id)
            {
                _target.RemoveAt(idx);
            }
            else
            {
                int found = _target.FindIndex(c => c.Id == _removed[i].Item.Id);
                if (found >= 0) _target.RemoveAt(found);
            }
        }
    }

    public void Undo()
    {
        // _removed is sorted ascending by original index
        foreach (var (index, item) in _removed)
        {
            int insertAt = Math.Clamp(index, 0, _target.Count);
            _target.Insert(insertAt, item);
        }
    }
}

public sealed record ChannelSnapshot(
    bool IsIncluded,
    string Name,
    string Group,
    string Url,
    string TvgId,
    string TvgName,
    string TvgLogo,
    string TvgLogoSmall,
    string ParentCode,
    string AudioTrack,
    string TvgRec,
    string Duration,
    string E2Reference)
{
    public static ChannelSnapshot From(ChannelItem c) => new(
        c.IsIncluded, c.Name, c.Group, c.Url,
        c.TvgId, c.TvgName, c.TvgLogo, c.TvgLogoSmall,
        c.ParentCode, c.AudioTrack, c.TvgRec, c.Duration, c.E2Reference);

    public void ApplyTo(ChannelItem c)
    {
        c.IsIncluded = IsIncluded;
        c.Name = Name;
        c.Group = Group;
        c.Url = Url;
        c.TvgId = TvgId;
        c.TvgName = TvgName;
        c.TvgLogo = TvgLogo;
        c.TvgLogoSmall = TvgLogoSmall;
        c.ParentCode = ParentCode;
        c.AudioTrack = AudioTrack;
        c.TvgRec = TvgRec;
        c.Duration = Duration;
        c.E2Reference = E2Reference;
    }
}

public sealed class EditChannelsCommand : IPlaylistCommand
{
    private readonly List<(ChannelItem Item, ChannelSnapshot Before, ChannelSnapshot After)> _changes;

    public string Description { get; }

    public EditChannelsCommand(
        IEnumerable<(ChannelItem Item, ChannelSnapshot Before, ChannelSnapshot After)> changes,
        string description)
    {
        _changes = changes.ToList();
        Description = description;
    }

    public void Execute()
    {
        foreach (var (item, _, after) in _changes)
        {
            after.ApplyTo(item);
        }
    }

    public void Undo()
    {
        foreach (var (item, before, _) in _changes)
        {
            before.ApplyTo(item);
        }
    }
}

public sealed class ReorderChannelsCommand : IPlaylistCommand
{
    private readonly List<ChannelItem> _target;
    private readonly List<ChannelItem> _beforeOrder;
    private readonly List<ChannelItem> _afterOrder;

    public string Description { get; }

    public ReorderChannelsCommand(List<ChannelItem> target, List<ChannelItem> newOrder, string description)
    {
        _target = target;
        _beforeOrder = new List<ChannelItem>(target);
        _afterOrder = newOrder;
        Description = description;
    }

    public void Execute()
    {
        _target.Clear();
        _target.AddRange(_afterOrder);
    }

    public void Undo()
    {
        _target.Clear();
        _target.AddRange(_beforeOrder);
    }
}

public sealed class ReplaceTextCommand : IPlaylistCommand
{
    public sealed record Delta(ChannelItem Item, string Field, string OldValue, string NewValue);

    private readonly List<Delta> _deltas;
    public string Description { get; }

    public ReplaceTextCommand(List<Delta> deltas, string description)
    {
        _deltas = deltas;
        Description = description;
    }

    public int ChangeCount => _deltas.Count;

    public void Execute()
    {
        foreach (var d in _deltas)
        {
            SetField(d.Item, d.Field, d.NewValue);
        }
    }

    public void Undo()
    {
        foreach (var d in _deltas)
        {
            SetField(d.Item, d.Field, d.OldValue);
        }
    }

    internal static string GetField(ChannelItem item, string field) => field switch
    {
        "Name" => item.Name,
        "Group" => item.Group,
        "Url" => item.Url,
        "TvgId" => item.TvgId,
        "TvgName" => item.TvgName,
        "TvgLogo" => item.TvgLogo,
        _ => string.Empty
    };

    internal static void SetField(ChannelItem item, string field, string value)
    {
        switch (field)
        {
            case "Name": item.Name = value; break;
            case "Group": item.Group = value; break;
            case "Url": item.Url = value; break;
            case "TvgId": item.TvgId = value; break;
            case "TvgName": item.TvgName = value; break;
            case "TvgLogo": item.TvgLogo = value; break;
        }
    }
}
