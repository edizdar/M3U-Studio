using M3UStudio.Core.Models;

namespace M3UStudio.Core.Services;

public enum DuplicateMatchMode
{
    ExactUrl,
    NormalizedUrl,
    ExactName,
    NameAndGroup
}

public enum DuplicateKeepStrategy
{
    KeepFirst,
    KeepLast,
    PreferOnline,
    PreferWithMetadata
}

public sealed record DuplicateGroup(string Key, ChannelItem Kept, List<ChannelItem> DuplicatesToRemove);

public static class DuplicateFinderService
{
    public static List<DuplicateGroup> FindDuplicates(
        IReadOnlyList<ChannelItem> channels,
        DuplicateMatchMode mode,
        DuplicateKeepStrategy strategy)
    {
        var buckets = new Dictionary<string, List<ChannelItem>>(StringComparer.Ordinal);

        foreach (var ch in channels)
        {
            string key = BuildKey(ch, mode);
            if (string.IsNullOrEmpty(key)) continue;

            if (!buckets.TryGetValue(key, out var list))
            {
                list = new List<ChannelItem>();
                buckets[key] = list;
            }
            list.Add(ch);
        }

        var result = new List<DuplicateGroup>();
        foreach (var kvp in buckets)
        {
            if (kvp.Value.Count <= 1) continue;

            ChannelItem keeper = SelectKeeper(kvp.Value, strategy);
            var toRemove = kvp.Value.Where(c => c.Id != keeper.Id).ToList();
            result.Add(new DuplicateGroup(kvp.Key, keeper, toRemove));
        }

        return result;
    }

    private static string BuildKey(ChannelItem ch, DuplicateMatchMode mode)
    {
        return mode switch
        {
            DuplicateMatchMode.ExactUrl => ch.Url.Trim(),
            DuplicateMatchMode.NormalizedUrl => NormalizeUrl(ch.Url),
            DuplicateMatchMode.ExactName => ch.Name.Trim().ToLowerInvariant(),
            DuplicateMatchMode.NameAndGroup => $"{ch.Group.Trim().ToLowerInvariant()}||{ch.Name.Trim().ToLowerInvariant()}",
            _ => ch.Url.Trim()
        };
    }

    public static string NormalizeUrl(string url)
    {
        string trimmed = url.Trim();
        if (string.IsNullOrEmpty(trimmed)) return string.Empty;

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            string host = uri.Host.ToLowerInvariant();
            string portPart = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
            string path = uri.AbsolutePath.TrimEnd('/');
            return $"{host}{portPart}{path}{uri.Query}";
        }

        return trimmed.TrimEnd('/').ToLowerInvariant();
    }

    private static ChannelItem SelectKeeper(List<ChannelItem> group, DuplicateKeepStrategy strategy)
    {
        return strategy switch
        {
            DuplicateKeepStrategy.KeepLast => group[^1],
            DuplicateKeepStrategy.PreferOnline => group
                .OrderByDescending(c => c.LinkStatus == LinkCheckStatus.Online ? 2 : c.LinkStatus == LinkCheckStatus.Unknown ? 1 : 0)
                .ThenByDescending(ScoreMetadata)
                .First(),
            DuplicateKeepStrategy.PreferWithMetadata => group
                .OrderByDescending(ScoreMetadata)
                .First(),
            _ => group[0]
        };
    }

    private static int ScoreMetadata(ChannelItem c)
    {
        int score = 0;
        if (!string.IsNullOrWhiteSpace(c.Group)) score += 2;
        if (!string.IsNullOrWhiteSpace(c.TvgLogo)) score += 2;
        if (!string.IsNullOrWhiteSpace(c.TvgId)) score += 2;
        if (!string.IsNullOrWhiteSpace(c.TvgName)) score += 1;
        return score;
    }
}
