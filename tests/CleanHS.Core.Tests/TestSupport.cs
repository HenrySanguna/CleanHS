using CleanHS.Core;

namespace CleanHS.Core.Tests;

internal sealed class FakeEnvironment : ISystemEnvironment
{
    public string SystemDrive { get; init; } = @"C:\";
    public string WindowsDir { get; init; } = @"C:\Windows";
    public string ProgramFiles { get; init; } = @"C:\Program Files";
    public string ProgramFilesX86 { get; init; } = @"C:\Program Files (x86)";
    public string ProgramData { get; init; } = @"C:\ProgramData";
    public string UsersRoot { get; init; } = @"C:\Users";
    public string? OneDrive { get; init; }
    public List<string> PathDirs { get; init; } = [];
    public List<string> ProcessDirs { get; init; } = [];

    public IReadOnlyList<string> PathDirectories() => PathDirs;
    public IReadOnlyList<string> RunningProcessDirectories() => ProcessDirs;
}

internal static class Fixtures
{
    public static UserContext User(string root = @"C:\Users\test") => new(
        root, Path.Combine(root, "AppData", "Local"), Path.Combine(root, "AppData", "Roaming"),
        Path.Combine(root, "AppData", "Local", "Temp"));

    public static InstalledAppsInventory Apps(params InstalledApp[] apps) => new(apps);

    public static InstalledApp App(string name, string? location = null, bool broken = false, string? publisher = null) =>
        new(name, publisher, location, @"HKLM\SOFTWARE\Test\" + name, broken);
}

/// <summary>Carpeta temporal que se borra sola al terminar la prueba.</summary>
internal sealed class TempDir : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "cleanhs-tests-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Root);

    public string Dir(params string[] parts)
    {
        var p = Path.Combine([Root, .. parts]);
        Directory.CreateDirectory(p);
        return p;
    }

    public string File(string content, params string[] parts)
    {
        var p = Path.Combine([Root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, content);
        return p;
    }

    public void Dispose()
    {
        try { SafeDelete.Run(Root, deleteRoot: true, simulate: false); } catch { }
    }
}
