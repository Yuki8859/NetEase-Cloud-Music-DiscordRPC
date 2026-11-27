using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Kxnrl.Vanessa;

internal static class SingleInstance
{
    // Versions 3.0 and 3.1 also keep this object alive without owning the mutex.
    private const string MutexName = "MusicDiscordRpc";

    internal static Mutex? TryAcquire(string currentVersion, out bool tookOver, out string error)
    {
        tookOver = false;
        error = "MusicDiscordRpc is already running.";
        var candidates = new List<Process>();
        try
        {
            var mutex = new Mutex(false, MutexName, out var allow);
            if (allow)
            {
                return mutex;
            }

            // Keep the name alive during inspection, then drop our handle before closing any peers.
            using (mutex)
            {
                using var current = Process.GetCurrentProcess();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { current.ProcessName, "MusicRpc" };
                var seen = new HashSet<int> { current.Id };
                foreach (var name in names)
                {
                    foreach (var process in Process.GetProcessesByName(name))
                    {
                        if (seen.Add(process.Id))
                            candidates.Add(process);
                        else
                            process.Dispose();
                    }
                }

                var version = AppVersion.Parse(currentVersion);
                var inspected = false;
                foreach (var process in candidates)
                {
                    try
                    {
                        if (process.HasExited)
                            continue;

                        var info = process.MainModule?.FileVersionInfo;
                        if (AppVersion.Parse(info?.ProductVersion, info?.FileVersion).CompareTo(version) >= 0)
                            return null;

                        inspected = true;
                    }
                    catch (Exception ex) when (AlreadyExited(process, ex))
                    {
                        // It exited between enumeration and inspection.
                    }
                }

                if (!inspected)
                    return null;
            }

            foreach (var process in candidates)
            {
                try
                {
                    if (process.HasExited || (process.CloseMainWindow() && process.WaitForExit(500)))
                        continue;

                    process.Kill(entireProcessTree: false);
                    if (!process.WaitForExit(3000))
                    {
                        error += " The older instance did not exit in time.";
                        return null;
                    }
                }
                catch (Exception ex) when (AlreadyExited(process, ex))
                {
                    // It exited before we could close it.
                }
            }

            for (var attempt = 0; attempt < 15; attempt++)
            {
                if (attempt > 0)
                    Thread.Sleep(150);

                mutex = new Mutex(false, MutexName, out allow);
                if (allow)
                {
                    tookOver = true;
                    return mutex;
                }
                mutex.Dispose();
            }
            error += " Could not acquire the instance lock after closing the older version.";
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException or IOException)
        {
            Debug.WriteLine(ex);
            error += $" Could not inspect or close the existing instance. {ex.Message}";
        }
        finally
        {
            foreach (var process in candidates)
                process.Dispose();
        }
        return null;
    }

    private static bool AlreadyExited(Process process, Exception error) =>
        error is (InvalidOperationException or Win32Exception or IOException) && process.HasExited;
}

internal readonly record struct AppVersion(Version Number, string? Prerelease) : IComparable<AppVersion>
{
    private static readonly Regex Format = new(
        @"\A(?<core>[0-9]+(?:\.[0-9]+){0,3})(?:-(?<pre>[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*))?(?:\+[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*)?\z");

    internal static AppVersion Parse(string? productVersion, string? fileVersion = null) =>
        TryParse(productVersion) ?? TryParse(fileVersion) ?? new AppVersion(new Version(0, 0, 0, 0), null);

    private static AppVersion? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var match = Format.Match(text.Trim());
        if (!match.Success)
            return null;

        var core = match.Groups["core"].Value;
        if (!Version.TryParse(core.Contains('.') ? core : core + ".0", out var number))
            return null;

        return new AppVersion(new Version(number.Major, number.Minor, Math.Max(0, number.Build), Math.Max(0, number.Revision)),
                              match.Groups["pre"].Success ? match.Groups["pre"].Value : null);
    }

    public int CompareTo(AppVersion other)
    {
        var order = Number.CompareTo(other.Number);
        if (order != 0)
            return order;
        if (Prerelease is null || other.Prerelease is null)
            return (Prerelease is null).CompareTo(other.Prerelease is null);

        var left = Prerelease.Split('.');
        var right = other.Prerelease.Split('.');
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            order = CompareIdentifier(left[i], right[i]);
            if (order != 0)
                return order;
        }
        return left.Length.CompareTo(right.Length);
    }

    private static int CompareIdentifier(string left, string right)
    {
        var leftNumeric = left.All(char.IsAsciiDigit);
        var rightNumeric = right.All(char.IsAsciiDigit);
        if (leftNumeric != rightNumeric)
            return leftNumeric ? -1 : 1;
        if (leftNumeric)
        {
            left = left.TrimStart('0');
            right = right.TrimStart('0');
            if (left.Length != right.Length)
                return left.Length.CompareTo(right.Length);
        }
        return string.CompareOrdinal(left, right);
    }
}
