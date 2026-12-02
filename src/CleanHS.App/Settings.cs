using System.Text.Json;
using CleanHS.Core;

namespace CleanHS.App;

/// <summary>Preferencias del usuario en %LOCALAPPDATA%\CleanHS\settings.json.</summary>
public sealed class Settings
{
    public Language? Language { get; set; }
    public bool Advanced { get; set; }

    private static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CleanHS", "settings.json");

    public static Settings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json.Options) ?? new Settings()
                : new Settings();
        }
        catch { return new Settings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json.Options));
        }
        catch { /* las preferencias no son críticas */ }
    }
}
