using System.IO;
using System.Text.Json;

namespace GddStudio.Services;

/// <summary>
/// This computer's preferences (settings.json): never part of the library, which teammates may share.
/// Versions before 1.2 kept them in the library file; they are read from there once.
/// </summary>
public sealed class Settings
{
    private static readonly string[] OldKeys = ["author", "port", "autoupdate", "theme", "project", "sharing"];
    private readonly string _path;
    private readonly Dictionary<string, string> _values;

    /// <param name="oldLibrary">The library file of versions before 1.2, if any, read when settings.json does not exist yet.</param>
    public Settings(string path, Func<Library?> oldLibrary)
    {
        _path = path;
        if (File.Exists(path))
        {
            try { _values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? []; }
            catch (JsonException) { _values = []; } // damaged: start from the defaults
            return;
        }
        _values = [];
        if (oldLibrary() is { } old)
            foreach (var key in OldKeys)
                if (old.GetSetting(key) is { } value) _values[key] = value;
        Write();
    }

    public string? Get(string key) => _values.GetValueOrDefault(key);

    public void Set(string key, string value)
    {
        if (_values.GetValueOrDefault(key) == value) return;
        _values[key] = value;
        Write();
    }

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_values, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, _path, overwrite: true);
    }
}
