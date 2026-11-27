using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Kxnrl.Vanessa;

internal class Configurations
{
    public bool IsFirstLoad { get; }

    public bool ExperimentalLyrics { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path;

    public Configurations() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                "Vanessa", "config.json"))
    {
    }

    internal Configurations(string path)
    {
        _path = Path.GetFullPath(path);
        IsFirstLoad = !File.Exists(_path);
        if (IsFirstLoad)
        {
            Save();
            return;
        }

        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_path));
            ExperimentalLyrics = settings?.ExperimentalLyrics ?? false;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Debug.WriteLine(ex);
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var settings = new Settings(ExperimentalLyrics);
            var tempPath = _path + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(ex);
        }
    }

    private sealed record Settings(bool ExperimentalLyrics);
}
