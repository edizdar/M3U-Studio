using System.Text.RegularExpressions;
using M3UStudio.Core.Models;

namespace M3UStudio.Core.Services;

public enum ReplaceTargetColumn
{
    Name,
    Group,
    Url,
    TvgId,
    TvgName,
    TvgLogo,
    All
}

public enum ReplaceMode
{
    ReplaceAll,
    ReplaceFirst,
    Prefix,
    Suffix,
    Trim
}

public sealed record FindReplaceOptions(
    string FindText,
    string ReplaceText,
    ReplaceTargetColumn Column,
    ReplaceMode Mode,
    bool CaseSensitive,
    bool UseRegex);

public static class FindReplaceService
{
    private static readonly string[] AllColumns = { "Name", "Group", "Url", "TvgId", "TvgName", "TvgLogo" };

    public static (int MatchCount, List<(string ChannelName, string Field, string Before, string After)> Samples) Preview(
        IEnumerable<ChannelItem> items,
        FindReplaceOptions options,
        int maxSamples = 25)
    {
        var deltas = ComputeDeltas(items, options);
        var samples = deltas.Take(maxSamples)
            .Select(d => (d.Item.Name, d.Field, d.OldValue, d.NewValue))
            .ToList();
        return (deltas.Count, samples);
    }

    public static ReplaceTextCommand BuildCommand(IEnumerable<ChannelItem> items, FindReplaceOptions options)
    {
        var deltas = ComputeDeltas(items, options);
        return new ReplaceTextCommand(deltas, $"Bul ve Değiştir ({deltas.Count} değişiklik)");
    }

    private static List<ReplaceTextCommand.Delta> ComputeDeltas(IEnumerable<ChannelItem> items, FindReplaceOptions options)
    {
        var deltas = new List<ReplaceTextCommand.Delta>();
        string[] fields = options.Column == ReplaceTargetColumn.All
            ? AllColumns
            : new[] { options.Column.ToString() };

        Regex? regex = null;
        if (options.UseRegex && options.Mode is ReplaceMode.ReplaceAll or ReplaceMode.ReplaceFirst)
        {
            if (string.IsNullOrEmpty(options.FindText))
            {
                return deltas;
            }
            var regexOpts = options.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
            regex = new Regex(options.FindText, regexOpts);
        }

        foreach (var item in items)
        {
            foreach (string field in fields)
            {
                string current = ReplaceTextCommand.GetField(item, field);
                string updated = Apply(current, options, regex);
                if (!string.Equals(current, updated, StringComparison.Ordinal))
                {
                    deltas.Add(new ReplaceTextCommand.Delta(item, field, current, updated));
                }
            }
        }

        return deltas;
    }

    private static string Apply(string input, FindReplaceOptions opts, Regex? regex)
    {
        switch (opts.Mode)
        {
            case ReplaceMode.Prefix:
                return opts.ReplaceText + input;

            case ReplaceMode.Suffix:
                return input + opts.ReplaceText;

            case ReplaceMode.Trim:
                return input.Trim();

            case ReplaceMode.ReplaceFirst:
                if (string.IsNullOrEmpty(opts.FindText)) return input;
                if (regex != null)
                {
                    return regex.Replace(input, opts.ReplaceText, 1);
                }
                var comp = opts.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                int idx = input.IndexOf(opts.FindText, comp);
                if (idx < 0) return input;
                return string.Concat(input.AsSpan(0, idx), opts.ReplaceText, input.AsSpan(idx + opts.FindText.Length));

            case ReplaceMode.ReplaceAll:
            default:
                if (string.IsNullOrEmpty(opts.FindText)) return input;
                if (regex != null)
                {
                    return regex.Replace(input, opts.ReplaceText);
                }
                return input.Replace(
                    opts.FindText,
                    opts.ReplaceText,
                    opts.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        }
    }
}
