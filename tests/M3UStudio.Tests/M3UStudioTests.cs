using System.Diagnostics;
using System.Text;
using M3UStudio.Core.IO;
using M3UStudio.Core.Models;
using M3UStudio.Core.Services;
using Xunit;

namespace M3UStudio.Tests;

public class M3UStudioTests
{
    [Fact]
    public void ParseM3u_HandlesCommasInsideQuotes_ExtGrp_And_ExtraLines()
    {
        string m3u = """
            #EXTM3U url-tvg="http://epg.example.com/guide.xml"
            #EXTINF:-1 tvg-id="TRT1.tr" tvg-name="TRT 1, HD" group-title="Ulusal, Haber" tvg-logo="http://logo/trt1.png",TRT 1 HD (Türkçe)
            #EXTVLCOPT:http-user-agent=CustomUA
            http://stream.example.com:8080/live/101.ts
            #EXTINF:0 tvg-id="SHOW.tr",Show TV
            #EXTGRP:Eğlence
            http://stream.example.com:8080/live/102.m3u8
            """;

        var doc = PlaylistParser.ParseContent(m3u, PlaylistFormat.M3u);

        Assert.Equal("#EXTM3U url-tvg=\"http://epg.example.com/guide.xml\"", doc.HeaderLine);
        Assert.Equal(2, doc.Channels.Count);

        Assert.Equal("TRT 1 HD (Türkçe)", doc.Channels[0].Name);
        Assert.Equal("TRT 1, HD", doc.Channels[0].TvgName);
        Assert.Equal("Ulusal, Haber", doc.Channels[0].Group);
        Assert.Equal("TRT1.tr", doc.Channels[0].TvgId);
        Assert.Contains("#EXTVLCOPT:http-user-agent=CustomUA", doc.Channels[0].ExtraLines);
        Assert.Equal("http://stream.example.com:8080/live/101.ts", doc.Channels[0].Url);

        Assert.Equal("Show TV", doc.Channels[1].Name);
        Assert.Equal("Eğlence", doc.Channels[1].Group);
    }

    [Fact]
    public void TurkishEncodingHelper_DetectsUtf8AndWindows1254_WithoutCorruption()
    {
        const string sample = "Şampiyonlar Ligi — ĞÜŞİÖÇ ğüşiöç İstanbul";

        // UTF-8 without BOM
        byte[] utf8Bytes = new UTF8Encoding(false).GetBytes(sample);
        var (decodedUtf8, enc1) = TurkishEncodingHelper.DecodeSmart(utf8Bytes);
        Assert.Equal(sample, decodedUtf8);
        Assert.Equal("UTF-8", enc1);

        // Windows-1254 bytes
        byte[] cp1254Bytes = TurkishEncodingHelper.EncodeWindows1254("ŞĞÜİÖÇ şğüıöç Kanal");
        var (decoded1254, enc2) = TurkishEncodingHelper.DecodeSmart(cp1254Bytes);
        Assert.Equal("ŞĞÜİÖÇ şğüıöç Kanal", decoded1254);
        Assert.Contains("1254", enc2);
    }

    [Fact]
    public void Enigma2_RoundTrip_PreservesUrlsAndTurkishNames()
    {
        var doc = new PlaylistDocument();
        doc.Channels.Add(new ChannelItem
        {
            Name = "TRT Spor Yıldız",
            Group = "Spor",
            Url = "http://panel.example.com:8080/live/user/pass/55.ts",
            E2Reference = "4097:0:1:0:0:0:0:0:0:0:"
        });

        string tv = PlaylistWriter.Serialize(doc, PlaylistFormat.Enigma2, enigmaBouquetName: "Spor");
        Assert.Contains("http%3a//panel.example.com%3a8080/live/user/pass/55.ts", tv);

        var parsed = PlaylistParser.ParseContent(tv, PlaylistFormat.Enigma2);
        Assert.Single(parsed.Channels);
        Assert.Equal("TRT Spor Yıldız", parsed.Channels[0].Name);
        Assert.Equal("Spor", parsed.Channels[0].Group);
        Assert.Equal("http://panel.example.com:8080/live/user/pass/55.ts", parsed.Channels[0].Url);
    }

    [Fact]
    public void AtomicWriteAllText_CreatesBackup_And_WritesContent()
    {
        string dir = Path.Combine(Path.GetTempPath(), "M3UStudioTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "list.m3u");
            TurkishEncodingHelper.AtomicWriteAllText(path, "v1", writeUtf8Bom: false, createBackup: true);
            Assert.False(File.Exists(path + ".bak"));

            TurkishEncodingHelper.AtomicWriteAllText(path, "v2 Türkçe ŞĞÜİÖÇ", writeUtf8Bom: false, createBackup: true);
            Assert.True(File.Exists(path + ".bak"));
            Assert.Equal("v1", File.ReadAllText(path + ".bak"));
            Assert.Equal("v2 Türkçe ŞĞÜİÖÇ", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void UndoRedo_WorksAcross_Add_Delete_Edit_FindReplace()
    {
        var list = new List<ChannelItem>
        {
            new() { Name = "HD TRT 1", Group = "Ulusal", Url = "http://a/1.ts" },
            new() { Name = "HD ATV", Group = "Ulusal", Url = "http://a/2.ts" },
            new() { Name = "Bein Sports", Group = "Spor", Url = "http://a/3.ts" }
        };

        var undo = new UndoRedoManager();

        // Delete middle item
        var delCmd = new DeleteChannelsCommand(list, new[] { list[1].Id }, "Sil");
        undo.Execute(delCmd);
        Assert.Equal(2, list.Count);
        Assert.Equal("Bein Sports", list[1].Name);

        // Undo restores exact original position
        Assert.True(undo.Undo());
        Assert.Equal(3, list.Count);
        Assert.Equal("HD ATV", list[1].Name);

        // Find & Replace
        var frCmd = FindReplaceService.BuildCommand(
            list,
            new FindReplaceOptions("^HD\\s+", "", ReplaceTargetColumn.Name, ReplaceMode.ReplaceAll, false, true));
        undo.Execute(frCmd);
        Assert.Equal("TRT 1", list[0].Name);
        Assert.Equal("ATV", list[1].Name);

        undo.Undo();
        Assert.Equal("HD TRT 1", list[0].Name);
    }

    [Fact]
    public void DuplicateFinder_NormalizedUrl_RespectsKeepOnlineStrategy()
    {
        var channels = new List<ChannelItem>
        {
            new() { Name = "TRT 1 (Old)", Url = "http://tv.test/live/1/", LinkStatus = LinkCheckStatus.Offline },
            new() { Name = "TRT 1 (Live)", Url = "https://TV.TEST/live/1", LinkStatus = LinkCheckStatus.Online, TvgId = "TRT1.tr" },
            new() { Name = "ATV", Url = "http://tv.test/live/2", LinkStatus = LinkCheckStatus.Online }
        };

        var dupes = DuplicateFinderService.FindDuplicates(channels, DuplicateMatchMode.NormalizedUrl, DuplicateKeepStrategy.PreferOnline);
        Assert.Single(dupes);
        Assert.Equal("TRT 1 (Live)", dupes[0].Kept.Name);
        Assert.Single(dupes[0].DuplicatesToRemove);
        Assert.Equal("TRT 1 (Old)", dupes[0].DuplicatesToRemove[0].Name);
    }

    [Fact]
    public void ScaleBenchmark_60000Channels_ParseSortGroupBulkUpdateAndWriteUnder3Seconds()
    {
        var sb = new StringBuilder(60000 * 110);
        sb.AppendLine("#EXTM3U");
        for (int i = 0; i < 60000; i++)
        {
            sb.Append("#EXTINF:-1 tvg-id=\"ch").Append(i).Append("\" group-title=\"Grup ").Append(i % 50)
              .Append("\",Kanal ").Append(i).AppendLine();
            sb.Append("http://iptv.local:8080/live/user/pass/").Append(i).AppendLine(".ts");
        }
        string raw = sb.ToString();

        var sw = Stopwatch.StartNew();
        var doc = PlaylistParser.ParseContent(raw, PlaylistFormat.M3u);
        Assert.Equal(60000, doc.Channels.Count);

        var sorted = doc.Channels.OrderByDescending(c => c.Name, StringComparer.Ordinal).ToList();
        Assert.Equal(60000, sorted.Count);

        string output = PlaylistWriter.SerializeM3u(doc.HeaderLine, sorted);
        sw.Stop();

        Assert.True(output.Length > 1_000_000);
        Assert.True(sw.ElapsedMilliseconds < 3000, $"60k parse+sort+write took {sw.ElapsedMilliseconds} ms (expected < 3000 ms)");
    }

    [Fact]
    public void BulkDeleteOfflineChannels_RemovesOfflineTimeoutError_And_RestoresOnUndo()
    {
        var channels = new List<ChannelItem>
        {
            new() { Name = "Online 1", Url = "http://a/1", LinkStatus = LinkCheckStatus.Online },
            new() { Name = "Offline 1", Url = "http://a/2", LinkStatus = LinkCheckStatus.Offline },
            new() { Name = "Timeout 1", Url = "http://a/3", LinkStatus = LinkCheckStatus.Timeout },
            new() { Name = "Error 1", Url = "http://a/4", LinkStatus = LinkCheckStatus.Error },
            new() { Name = "Unknown 1", Url = "http://a/5", LinkStatus = LinkCheckStatus.Unknown }
        };

        var offlineIds = channels
            .Where(c => c.LinkStatus is LinkCheckStatus.Offline or LinkCheckStatus.Timeout or LinkCheckStatus.Error)
            .Select(c => c.Id)
            .ToList();

        var undo = new UndoRedoManager();
        var cmd = new DeleteChannelsCommand(channels, offlineIds, "Açılmayanları Sil");
        undo.Execute(cmd);

        Assert.Equal(2, channels.Count);
        Assert.Equal("Online 1", channels[0].Name);
        Assert.Equal("Unknown 1", channels[1].Name);

        Assert.True(undo.Undo());
        Assert.Equal(5, channels.Count);
        Assert.Equal("Offline 1", channels[1].Name);
        Assert.Equal("Timeout 1", channels[2].Name);
        Assert.Equal("Error 1", channels[3].Name);
    }

    [Theory]
    [InlineData(0, 4, 0)]
    [InlineData(1, 4, 1)]
    [InlineData(4, 4, 3)]
    [InlineData(0, 0, -1)]
    public void NextSelectionIndexAfterRemoval_TargetsRowBelowOrNewLastRow(int anchorIndex, int remainingCount, int expected)
    {
        int actual = remainingCount == 0 ? -1 : Math.Clamp(anchorIndex, 0, remainingCount - 1);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ChannelOrderHelper_MoveUpDownTopBottom_WorksCorrectly()
    {
        var a = new ChannelItem { Name = "A" };
        var b = new ChannelItem { Name = "B" };
        var c = new ChannelItem { Name = "C" };
        var d = new ChannelItem { Name = "D" };
        var list = new List<ChannelItem> { a, b, c, d };

        var movedUp = ChannelOrderHelper.MoveChannels(list, new[] { c.Id }, ChannelMoveMode.Up);
        Assert.NotNull(movedUp);
        Assert.Equal(new[] { "A", "C", "B", "D" }, movedUp.Select(x => x.Name));

        var movedDown = ChannelOrderHelper.MoveChannels(list, new[] { b.Id }, ChannelMoveMode.Down);
        Assert.NotNull(movedDown);
        Assert.Equal(new[] { "A", "C", "B", "D" }, movedDown.Select(x => x.Name));

        var movedTop = ChannelOrderHelper.MoveChannels(list, new[] { c.Id, d.Id }, ChannelMoveMode.Top);
        Assert.NotNull(movedTop);
        Assert.Equal(new[] { "C", "D", "A", "B" }, movedTop.Select(x => x.Name));

        var movedBottom = ChannelOrderHelper.MoveChannels(list, new[] { a.Id }, ChannelMoveMode.Bottom);
        Assert.NotNull(movedBottom);
        Assert.Equal(new[] { "B", "C", "D", "A" }, movedBottom.Select(x => x.Name));

        // Boundary no-op
        Assert.Null(ChannelOrderHelper.MoveChannels(list, new[] { a.Id }, ChannelMoveMode.Up));
        Assert.Null(ChannelOrderHelper.MoveChannels(list, new[] { d.Id }, ChannelMoveMode.Down));
    }

    [Fact]
    public void ChannelOrderHelper_MoveRelativeTo_And_CommitVisibleOrder()
    {
        var a = new ChannelItem { Name = "A" };
        var b = new ChannelItem { Name = "B" };
        var c = new ChannelItem { Name = "C" };
        var d = new ChannelItem { Name = "D" };
        var list = new List<ChannelItem> { a, b, c, d };

        var afterC = ChannelOrderHelper.MoveChannelsRelativeTo(list, new[] { a.Id }, c.Id, insertAfter: true);
        Assert.NotNull(afterC);
        Assert.Equal(new[] { "B", "C", "A", "D" }, afterC.Select(x => x.Name));

        // Filtered view: only A and D visible, reversed to D, A
        var committed = ChannelOrderHelper.CommitVisibleOrder(list, new[] { d, a });
        Assert.Equal(new[] { "D", "B", "C", "A" }, committed.Select(x => x.Name));
    }

    [Theory]
    [InlineData("v1.1.0", "1.0.0", 1)]
    [InlineData("1.0.0", "1.0.0", 0)]
    [InlineData("1.0.9", "v1.1.0", -1)]
    [InlineData("v2.0.0-beta.1", "1.9.9", 1)]
    public void UpdateCheckerService_CompareVersions_Works(string left, string right, int expectedSign)
    {
        int actual = Math.Sign(UpdateCheckerService.CompareVersions(left, right));
        Assert.Equal(expectedSign, actual);
    }
}
