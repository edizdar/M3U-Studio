using M3UStudio.Core.Models;

namespace M3UStudio.Core.Services;

public enum ChannelMoveMode
{
    Up,
    Down,
    Top,
    Bottom
}

public static class ChannelOrderHelper
{
    /// <summary>
    /// Returns a new list with the selected channel IDs moved according to <paramref name="mode"/>.
    /// Returns null when no movement occurs (e.g., empty selection or already at boundary).
    /// </summary>
    public static List<ChannelItem>? MoveChannels(
        IReadOnlyList<ChannelItem> source,
        IReadOnlyCollection<Guid> selectedIds,
        ChannelMoveMode mode)
    {
        if (source.Count <= 1 || selectedIds.Count == 0) return null;

        var idSet = selectedIds as HashSet<Guid> ?? selectedIds.ToHashSet();
        var list = new List<ChannelItem>(source);
        bool moved = false;

        switch (mode)
        {
            case ChannelMoveMode.Up:
                for (int i = 1; i < list.Count; i++)
                {
                    if (idSet.Contains(list[i].Id) && !idSet.Contains(list[i - 1].Id))
                    {
                        (list[i], list[i - 1]) = (list[i - 1], list[i]);
                        moved = true;
                    }
                }
                break;

            case ChannelMoveMode.Down:
                for (int i = list.Count - 2; i >= 0; i--)
                {
                    if (idSet.Contains(list[i].Id) && !idSet.Contains(list[i + 1].Id))
                    {
                        (list[i], list[i + 1]) = (list[i + 1], list[i]);
                        moved = true;
                    }
                }
                break;

            case ChannelMoveMode.Top:
            {
                var sel = list.Where(c => idSet.Contains(c.Id)).ToList();
                var rest = list.Where(c => !idSet.Contains(c.Id)).ToList();
                if (sel.Count == 0 || rest.Count == 0) return null;
                list = sel.Concat(rest).ToList();
                moved = HasOrderChanged(source, list);
                break;
            }

            case ChannelMoveMode.Bottom:
            {
                var sel = list.Where(c => idSet.Contains(c.Id)).ToList();
                var rest = list.Where(c => !idSet.Contains(c.Id)).ToList();
                if (sel.Count == 0 || rest.Count == 0) return null;
                list = rest.Concat(sel).ToList();
                moved = HasOrderChanged(source, list);
                break;
            }
        }

        return moved ? list : null;
    }

    /// <summary>
    /// Moves selected channels so they appear before or after the target channel ID.
    /// Returns null if the operation is a no-op or invalid.
    /// </summary>
    public static List<ChannelItem>? MoveChannelsRelativeTo(
        IReadOnlyList<ChannelItem> source,
        IReadOnlyCollection<Guid> selectedIds,
        Guid targetId,
        bool insertAfter)
    {
        if (source.Count <= 1 || selectedIds.Count == 0) return null;
        var idSet = selectedIds as HashSet<Guid> ?? selectedIds.ToHashSet();
        if (idSet.Contains(targetId)) return null;

        var selected = source.Where(c => idSet.Contains(c.Id)).ToList();
        if (selected.Count == 0) return null;

        var remaining = source.Where(c => !idSet.Contains(c.Id)).ToList();
        int targetIndex = remaining.FindIndex(c => c.Id == targetId);
        if (targetIndex < 0) return null;

        int insertIndex = insertAfter ? targetIndex + 1 : targetIndex;
        remaining.InsertRange(insertIndex, selected);

        return HasOrderChanged(source, remaining) ? remaining : null;
    }

    /// <summary>
    /// Commits a visible ordering into the full channel list. If the view is filtered,
    /// visible items are reordered in-place across their existing slots.
    /// </summary>
    public static List<ChannelItem> CommitVisibleOrder(
        IReadOnlyList<ChannelItem> fullList,
        IReadOnlyList<ChannelItem> visibleOrdered)
    {
        if (visibleOrdered.Count == fullList.Count)
        {
            return new List<ChannelItem>(visibleOrdered);
        }

        var visibleSet = visibleOrdered.Select(c => c.Id).ToHashSet();
        var result = new List<ChannelItem>(fullList);
        int visIdx = 0;

        for (int i = 0; i < result.Count; i++)
        {
            if (visibleSet.Contains(result[i].Id) && visIdx < visibleOrdered.Count)
            {
                result[i] = visibleOrdered[visIdx++];
            }
        }

        return result;
    }

    private static bool HasOrderChanged(IReadOnlyList<ChannelItem> before, IReadOnlyList<ChannelItem> after)
    {
        if (before.Count != after.Count) return true;
        for (int i = 0; i < before.Count; i++)
        {
            if (before[i].Id != after[i].Id) return true;
        }
        return false;
    }
}
