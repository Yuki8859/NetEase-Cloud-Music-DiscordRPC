using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DiscordRPC;
using DiscordRPC.Helper;
using Kxnrl.Vanessa.Lyrics;
using Kxnrl.Vanessa.Models;
using Kxnrl.Vanessa.Players;

namespace Kxnrl.Vanessa;

internal class Program
{
    private const string AppTitle = "Music Discord RPC";
    private const string NetEaseAppId = "481562643958595594";
    private const string TencentAppId = "903485504899665990";

    // Discord RPC limits: Details/State/LargeImageText max 128 UTF-8 bytes, image keys max 256 (see DiscordRPC.RichPresence)
    private const int MaxRpcTextBytes     = 128;
    private const int MaxRpcImageKeyBytes = 256;

    // Playback changes are immediate. Lyric-only updates and periodic resyncs have separate intervals.
    private const int    ClearDebounceLoops   = 6;    // ~1.4s at 233ms/loop: absorbs transient nulls while the player rewrites playingList on song switch
    private const double SeekThresholdSeconds = 3.0;  // playback position drift beyond this means the user sought / track wrapped / long rebuffer
    private const int    ResyncIntervalMs     = 5000; // periodic resync while nothing changed: self-heals dropped updates and accumulated drift
    private const int LyricsMinUpdateIntervalMs = 2500;
    private const int LyricsResyncIntervalMs    = 15000;
    private const string LyricsMenuLabel = "Lyrics (Experimental)    ";
    private static int _lyricsRevision;

    private static string GetVersion()
    {
        var assembly = typeof(Program).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(version))
        {
            version = assembly.GetName().Version?.ToString();
        }

        return version ?? string.Empty;
    }

    private static string FormatLargeImageText(PlayerInfo info, bool showingLyric)
    {
        if (showingLyric)
        {
            var hasArtists = !string.IsNullOrWhiteSpace(info.Artists);
            if (string.IsNullOrWhiteSpace(info.Album) ||
                string.Equals(info.Album.Trim(), info.Title.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return hasArtists ? $"🎤 {info.Artists}".TruncateByUtf8Bytes(MaxRpcTextBytes) : string.Empty;
            }

            if (hasArtists)
            {
                return $"🎤 {info.Artists} · {info.Album}".TruncateByUtf8Bytes(MaxRpcTextBytes);
            }
        }

        return $"💿 {info.Album}".TruncateByUtf8Bytes(MaxRpcTextBytes);
    }

    [STAThread]
    private static int Main()
    {
        var version = GetVersion();
        using var mutex = SingleInstance.TryAcquire(version, out var tookOver, out var error);
        if (mutex is null)
        {
            MessageBox.Show(error, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return -1;
        }

        var config = Constants.GlobalConfig;
        // Even revisions mean off, odd revisions mean on. The worker reads both in one snapshot.
        _lyricsRevision = config.ExperimentalLyrics ? 1 : 0;
        if (tookOver ? Win32Api.AutoStart.HasEntry() && !Win32Api.AutoStart.Check() : config.IsFirstLoad)
        {
            Win32Api.AutoStart.Set(true);
        }

        RpcStatusDisplay.Install();
        using var netEase = new DiscordRpcClient(NetEaseAppId);
        using var tencent = new DiscordRpcClient(TencentAppId);
        netEase.Initialize();
        tencent.Initialize();
        // The library's equality check cannot see the display type added during serialization.
        netEase.SkipIdenticalPresence = false;
        tencent.SkipIdenticalPresence = false;

        if (!netEase.IsInitialized || !tencent.IsInitialized)
        {
            MessageBox.Show("Failed to init rpc client.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return -1;
        }

        var trayTitle = version.Length == 0 ? AppTitle : $"{AppTitle} v{version}";
        using var notifyMenu = new ContextMenuStrip();

        var exitButton = new ToolStripMenuItem("Exit");
        var autoButton = new ToolStripMenuItem("AutoStart" + "    " + (Win32Api.AutoStart.Check() ? "√" : "✘"));
        var lyricsButton = new ToolStripMenuItem(LyricsMenuLabel + (config.ExperimentalLyrics ? "√" : "✘"));
        notifyMenu.Items.Add(new ToolStripMenuItem(trayTitle) { Enabled = false });
        notifyMenu.Items.Add(new ToolStripSeparator());
        notifyMenu.Items.Add(autoButton);
        notifyMenu.Items.Add(lyricsButton);
        notifyMenu.Items.Add(exitButton);

        using var notifyIcon = new NotifyIcon()
        {
            BalloonTipIcon   = ToolTipIcon.Info,
            ContextMenuStrip = notifyMenu,
            Text             = trayTitle[..Math.Min(trayTitle.Length, 127)],
            Icon             = AppResource.icon,
            Visible          = true,
        };

        notifyIcon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                // Give the menu foreground focus so a click outside dismisses it.
                Win32Api.User32.SetForegroundWindow(notifyMenu.Handle);
                notifyMenu.Show(Cursor.Position);
            }
        };

        exitButton.Click += (_, _) => Application.ExitThread();

        autoButton.Click += (_, _) =>
        {
            var x = Win32Api.AutoStart.Check();

            Win32Api.AutoStart.Set(!x);

            autoButton.Text = "AutoStart" + "    " + (Win32Api.AutoStart.Check() ? "√" : "✘");
        };

        lyricsButton.Click += (_, _) =>
        {
            config.ExperimentalLyrics = !config.ExperimentalLyrics;
            config.Save();
            lyricsButton.Text = LyricsMenuLabel + (config.ExperimentalLyrics ? "√" : "✘");
            Interlocked.Increment(ref _lyricsRevision);
        };

        using var stopping = new CancellationTokenSource();
        // BeginInvoke needs a handle on the UI thread even before the menu is first opened.
        _ = notifyMenu.Handle;
        var worker = Task.Run(() => UpdateThread(netEase, tencent, ShowError, stopping.Token));
        try
        {
            Application.Run();
        }
        finally
        {
            stopping.Cancel();
            worker.GetAwaiter().GetResult();
        }

        return 0;

        void ShowError(string message)
        {
            try
            {
                notifyMenu.BeginInvoke(() =>
                {
                    if (!stopping.IsCancellationRequested)
                    {
                        try
                        {
                            notifyIcon.ShowBalloonTip(5000, AppTitle, message, ToolTipIcon.Warning);
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                        {
                            Debug.WriteLine(ex);
                        }
                    }
                });
            }
            catch (InvalidOperationException ex)
            {
                // The UI handle can disappear while the message loop is shutting down.
                Debug.WriteLine(ex);
            }
        }
    }

    private static async Task UpdateThread(DiscordRpcClient netEase, DiscordRpcClient tencent,
                                           Action<string> showError, CancellationToken stopping)
    {
        IMusicPlayer?     lastInstance  = null;
        DiscordRpcClient? lastRpcClient = null;

        // Snapshot of the presence Discord is currently displaying.
        // sentIdentity == null means nothing is displayed (cleared or never set).
        string? sentIdentity = null;
        string? sentStateText = null;
        var     sentStatusDisplayType = StatusDisplayType.Name;
        var     sentLyricsRevision = 0;
        double  sentSchedule = 0;
        double  sentDuration = 0;
        long    lastSendTick = Environment.TickCount64 - ResyncIntervalMs;
        var     nullStreak   = 0;

        var reportedErrors = new HashSet<(int ProcessId, Type Error, string Message)>();
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                var processId = 0;
                var delayMs = 233;
                var readingPlayer = false;
                try
                {
                    DiscordRpcClient? rpcClient = null;
                    var reusePlayer = false;
                    if (Win32Api.User32.GetWindowTitle("OrpheusBrowserHost", out _, out processId))
                    {
                        rpcClient = netEase;
                        reusePlayer = lastInstance is NetEase && lastInstance.Validate(processId);
                    }
                    else if (Win32Api.User32.GetWindowTitle("QQMusic_Daemon_Wnd", out _, out processId))
                    {
                        rpcClient = tencent;
                        reusePlayer = lastInstance is Tencent && lastInstance.Validate(processId);
                    }

                    if (!reusePlayer)
                    {
                        lastInstance?.Dispose();
                        lastInstance = null;
                    }

                    if (rpcClient is not null && lastRpcClient is not null && !ReferenceEquals(rpcClient, lastRpcClient))
                    {
                        // Clear the old app even if constructing the replacement fails.
                        lastRpcClient.ClearPresence();
                        sentIdentity = null;
                        sentStateText = null;
                        lastRpcClient = null;
                    }

                    readingPlayer = true;
                    if (rpcClient is not null && lastInstance is null)
                    {
                        lastInstance = ReferenceEquals(rpcClient, netEase) ? new NetEase(processId) : new Tencent(processId);
                    }

                    var pi = lastInstance?.GetPlayerInfo();
                    readingPlayer = false;
                    UpdatePresence(lastInstance, rpcClient, pi);
                    reportedErrors.Clear();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                    delayMs = 2000;
                    var transient = readingPlayer && ex is (ArgumentException or InvalidOperationException);
                    if (!transient && reportedErrors.Add((processId, ex.GetType(), ex.Message)))
                    {
                        showError($"PID {processId}: {ex.Message}");
                    }
                }

                await Task.Delay(delayMs, stopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The UI requested shutdown during the polling or backoff delay.
        }
        finally
        {
            lastInstance?.Dispose();
        }

        void UpdatePresence(IMusicPlayer? player, DiscordRpcClient? rpcClient, PlayerInfo? pi)
        {
            Debug.Print(pi is not null ? JsonSerializer.Serialize(pi) : "null");

            if (pi is not { } info || player is null || rpcClient is null)
            {
                // Song switches produce transient nulls while the player rewrites
                // playingList asynchronously; only clear after the signal has been
                // gone for several consecutive loops (player exited / stopped),
                // never on a single glitch.
                nullStreak = Math.Min(nullStreak + 1, ClearDebounceLoops);

                if (nullStreak >= ClearDebounceLoops && sentIdentity is not null)
                {
                    lastRpcClient?.ClearPresence();

                    sentIdentity  = null;
                    sentStateText = null;
                    lastRpcClient = null;
                }

                return;
            }

            nullStreak = 0;

            var now = Environment.TickCount64;

            if (info.Pause)
            {
                // Pause means "show nothing": clear immediately (a state change
                // flushes right away); repeated paused loops are no-ops.
                if (sentIdentity is not null)
                {
                    rpcClient.ClearPresence();

                    sentIdentity = null;
                    sentStateText = null;
                    lastSendTick = now;
                }
            }
            else
            {
                // Transmit immediately when the presence no longer matches reality;
                // otherwise resync every few seconds as a safety net so a dropped
                // update or accumulated drift heals itself.
                var songChanged     = !string.Equals(sentIdentity, info.Identity, StringComparison.Ordinal);
                var durationChanged = info.Duration != sentDuration;

                // Seek detection: playback advances linearly, so predict the position
                // from the last send; drift beyond the threshold means the user sought,
                // the same song restarted (single-track repeat), or a long rebuffer.
                var predicted = sentSchedule + ((now - lastSendTick) / 1000.0);
                var seeked    = !songChanged && Math.Abs(info.Schedule - predicted) > SeekThresholdSeconds;

                var revision = Volatile.Read(ref _lyricsRevision);
                var lyricsEnabled = (revision & 1) != 0;
                var lyricLine = lyricsEnabled ? LyricService.TryGetLyric(player.Kind, info.Identity, info.Schedule) : null;
                var targetDisplayType = lyricLine is not null ? StatusDisplayType.State : StatusDisplayType.Details;
                var stateText = (lyricLine is null ? $"🎤 {info.Artists}" : lyricLine).TruncateByUtf8Bytes(MaxRpcTextBytes);
                var elapsed = now - lastSendTick;
                var lyricsChanged = lyricsEnabled && stateText != sentStateText && elapsed >= LyricsMinUpdateIntervalMs;
                var displayTypeChanged = targetDisplayType != sentStatusDisplayType;
                var resyncDue = elapsed >= (lyricsEnabled ? LyricsResyncIntervalMs : ResyncIntervalMs);

                if (!songChanged && !durationChanged && !seeked && revision == sentLyricsRevision &&
                    !displayTypeChanged && !lyricsChanged && !resyncDue)
                {
                    return;
                }
                RpcStatusDisplay.Set(targetDisplayType);
                rpcClient.Update(rpc =>
                {
                    rpc.Details = $"🎵 {info.Title}".TruncateByUtf8Bytes(MaxRpcTextBytes);
                    rpc.State   = stateText;
                    rpc.Type    = ActivityType.Listening;

                    // single UtcNow sample so end - start == Duration exactly
                    var start = DateTime.UtcNow.Subtract(TimeSpan.FromSeconds(info.Schedule));

                    rpc.Timestamps = new Timestamps(start, start.Add(TimeSpan.FromSeconds(info.Duration)));

                    var cover = info.Cover.NormalizeCoverUrl();
                    rpc.Assets = new Assets
                    {
                        // fall back to Discord's default artwork when the cover url exceeds the limit
                        LargeImageKey  = cover.WithinLength(MaxRpcImageKeyBytes) ? cover : string.Empty,
                        LargeImageText = FormatLargeImageText(info, lyricLine is not null),
                        SmallImageKey  = "timg",
                        SmallImageText = player.Name,
                    };
                });

                sentIdentity  = info.Identity;
                sentStateText = stateText;
                sentStatusDisplayType = targetDisplayType;
                sentLyricsRevision = revision;
                sentSchedule  = info.Schedule;
                sentDuration  = info.Duration;
                lastSendTick  = now;
                lastRpcClient = rpcClient;
            }
        }
    }
}
