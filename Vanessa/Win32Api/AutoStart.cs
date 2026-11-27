using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Kxnrl.Vanessa.Win32Api;

internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "NCM-DiscordRpc";

    internal static string GetExePath() => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MusicRpc.exe");

    internal static void Set(bool enable)
    {
        try
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var key = enable ? hive.CreateSubKey(RunKey) : hive.OpenSubKey(RunKey, writable: true);
            if (enable)
            {
                key?.SetValue(ValueName, GetExePath());
            }
            else
            {
                key?.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    internal static bool Check() => string.Equals(ReadEntry(), GetExePath(), StringComparison.OrdinalIgnoreCase);

    internal static bool HasEntry() => !string.IsNullOrEmpty(ReadEntry());

    private static string? ReadEntry()
    {
        try
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var key = hive.OpenSubKey(RunKey, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return null;
        }
    }
}
