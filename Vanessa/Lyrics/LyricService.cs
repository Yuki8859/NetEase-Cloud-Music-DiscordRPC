using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Kxnrl.Vanessa.Lyrics;

internal static class LyricService
{
    private const int CacheCapacity = 100;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(4) };
    private static readonly object CacheLock = new();
    private static readonly Dictionary<(PlayerKind, string), LyricLine[]> Cache = new();
    private static readonly Queue<(PlayerKind, string)> CacheOrder = new();
    private static readonly HashSet<(PlayerKind, string)> InFlight = new();

    private static readonly Regex Timestamp = new(@"\G\s*\[([0-9]{1,9}):([0-5][0-9])(?:[.:]([0-9]{1,3}))?\]");
    private static readonly Regex Offset = new(@"^\[offset:\s*([+-]?[0-9]+)\s*\]$",
                                                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static LyricService() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("MusicDiscordRpc");

    internal readonly record struct LyricLine(double TimeSeconds, string Text);

    internal static string? TryGetLyric(PlayerKind kind, string songId, double scheduleSeconds)
    {
        var key = (kind, songId);
        LyricLine[]? lines;
        lock (CacheLock)
        {
            if (!Cache.TryGetValue(key, out lines))
            {
                if (InFlight.Add(key))
                    _ = Task.Run(() => LoadAsync(kind, songId));
                return null;
            }
        }
        return FindLine(lines, scheduleSeconds);
    }

    private static async Task LoadAsync(PlayerKind kind, string songId)
    {
        LyricLine[] lines = [];
        try
        {
            var id = Uri.EscapeDataString(songId);
            var url = kind == PlayerKind.NetEase
                ? $"https://music.163.com/api/song/lyric?id={id}&lv=1&tv=-1"
                : $"https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?musicid={id}&format=json&nobase64=1";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (kind == PlayerKind.Tencent)
                request.Headers.Referrer = new Uri("https://y.qq.com/");

            using var response = await Client.SendAsync(request).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            var source = kind == PlayerKind.NetEase ? json.RootElement.GetProperty("lrc") : json.RootElement;
            var raw = source.GetProperty("lyric").GetString();
            if (kind == PlayerKind.Tencent)
                raw = WebUtility.HtmlDecode(raw);

            lines = ParseLrc(raw ?? string.Empty);
            if (lines.Length == 0)
                Debug.WriteLine($"No timed lyrics for {kind} song {songId}.");
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }

        var key = (kind, songId);
        lock (CacheLock)
        {
            if (Cache.Count >= CacheCapacity)
                Cache.Remove(CacheOrder.Dequeue());
            Cache.Add(key, lines);
            CacheOrder.Enqueue(key);
            InFlight.Remove(key);
        }
    }

    internal static LyricLine[] ParseLrc(string rawLrc)
    {
        var lines = new List<(long Milliseconds, string Text)>();
        var offsetMs = 0;
        foreach (var line in rawLrc.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n'))
        {
            var offset = Offset.Match(line.Trim());
            if (offset.Success)
            {
                if (int.TryParse(offset.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
                    offsetMs = value;
                continue;
            }

            var stamps = Timestamp.Matches(line);
            if (stamps.Count == 0)
                continue;
            var last = stamps[^1];
            var text = line[(last.Index + last.Length)..].Trim();
            if (text.Length == 0)
                continue;

            foreach (Match stamp in stamps)
            {
                var minutes = int.Parse(stamp.Groups[1].Value, CultureInfo.InvariantCulture);
                var seconds = int.Parse(stamp.Groups[2].Value, CultureInfo.InvariantCulture);
                var millis = int.Parse(stamp.Groups[3].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
                lines.Add((minutes * 60000L + seconds * 1000 + millis, text));
            }
        }
        // A positive LRC offset advances every line, including lines preceding the tag.
        return lines.OrderBy(line => line.Milliseconds)
                    .Select(line => new LyricLine((line.Milliseconds - offsetMs) / 1000.0, line.Text))
                    .ToArray();
    }

    internal static string? FindLine(LyricLine[] lines, double scheduleSeconds)
    {
        var low = 0;
        var high = lines.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (lines[middle].TimeSeconds <= scheduleSeconds + 0.3)
                low = middle + 1;
            else
                high = middle;
        }
        return low == 0 ? null : lines[low - 1].Text;
    }
}
