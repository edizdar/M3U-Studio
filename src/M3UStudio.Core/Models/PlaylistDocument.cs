namespace M3UStudio.Core.Models;

public enum PlaylistFormat
{
    M3u,
    Enigma2,
    Text
}

public enum IssueSeverity
{
    Info,
    Warning,
    Error
}

public sealed record ParseIssue(int LineNumber, IssueSeverity Severity, string Message, string? RawSnippet = null);

public sealed class PlaylistDocument
{
    public string? FilePath { get; set; }
    public PlaylistFormat Format { get; set; } = PlaylistFormat.M3u;
    public string DetectedEncoding { get; set; } = "UTF-8";
    public string HeaderLine { get; set; } = "#EXTM3U";
    public List<ChannelItem> Channels { get; set; } = new();
    public List<ParseIssue> Issues { get; set; } = new();
    public bool IsDirty { get; set; }

    public void Reindex()
    {
        for (int i = 0; i < Channels.Count; i++)
        {
            Channels[i].OrderIndex = i + 1;
        }
    }
}
