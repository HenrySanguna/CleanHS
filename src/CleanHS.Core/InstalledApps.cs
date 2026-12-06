using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CleanHS.Core;

public interface IInstalledApps
{
    IReadOnlyList<InstalledApp> Apps { get; }

    /// <summary>¿Hay algún programa instalado (no roto) cuyo nombre contenga esta palabra o frase?</summary>
    bool IsInstalled(string needle);

    /// <summary>¿El nombre de una carpeta parece pertenecer a algún programa instalado?</summary>
    bool LooksRelated(string folderName);
}

public sealed class InstalledAppsInventory : IInstalledApps
{
    public const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    public const string UninstallPath32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "inc", "ltd", "llc", "gmbh", "corp", "corporation", "company", "the", "for", "and", "software",
        "technologies", "technology", "x64", "x86", "bit", "update", "version", "edition", "runtime",
        "microsoft", "windows", "redistributable", "net", "app", "apps", "driver", "drivers", "tools",
        "service", "services", "components", "component", "sdk", "host", "studio", "pro", "free",
    };

    private readonly List<HashSet<string>> _tokens;

    public IReadOnlyList<InstalledApp> Apps { get; }

    public InstalledAppsInventory(IEnumerable<InstalledApp> apps)
    {
        Apps = apps.ToList();
        _tokens = Apps.Where(a => !a.IsBroken)
            .Select(a => Tokens($"{a.DisplayName} {a.Publisher}").ToHashSet(StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    public bool IsInstalled(string needle) =>
        Apps.Any(a => !a.IsBroken && NameMatcher.Matches(a.DisplayName, needle));

    public bool LooksRelated(string folderName)
    {
        var folderTokens = Tokens(folderName).ToList();
        if (folderTokens.Count == 0) return false;
        // Igualdad de palabra, o una contenida en otra si ambas tienen 4+ letras ("conda" ↔ "miniconda3").
        return _tokens.Any(set => folderTokens.Any(ft =>
            set.Contains(ft) ||
            (ft.Length >= 4 && set.Any(at => at.Length >= 4 && (at.Contains(ft, StringComparison.OrdinalIgnoreCase) || ft.Contains(at, StringComparison.OrdinalIgnoreCase))))));
    }

    internal static IEnumerable<string> Tokens(string text) =>
        Regex.Split(text.ToLowerInvariant(), @"[^\p{L}\p{N}]+")
            .Where(t => t.Length >= 3 && !StopWords.Contains(t) && !t.All(char.IsDigit));

    public static InstalledAppsInventory Load()
    {
        var apps = new List<InstalledApp>();
        Read(RegistryHive.LocalMachine, UninstallPath, @"HKLM\" + UninstallPath, apps);
        Read(RegistryHive.LocalMachine, UninstallPath32, @"HKLM\" + UninstallPath32, apps);
        Read(RegistryHive.CurrentUser, UninstallPath, @"HKCU\" + UninstallPath, apps);
        return new InstalledAppsInventory(apps);
    }

    private static void Read(RegistryHive hive, string subPath, string label, List<InstalledApp> into)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subPath);
            if (key is null) return;
            foreach (var name in key.GetSubKeyNames())
            {
                try
                {
                    using var sk = key.OpenSubKey(name);
                    if (sk?.GetValue("DisplayName") is not string dn || string.IsNullOrWhiteSpace(dn)) continue;
                    var publisher = sk.GetValue("Publisher") as string;
                    var location = (sk.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                    if (string.IsNullOrWhiteSpace(location)) location = null;
                    var uninstall = sk.GetValue("UninstallString") as string;
                    into.Add(new InstalledApp(dn.Trim(), publisher?.Trim(), location, $@"{label}\{name}",
                        IsBroken(location, uninstall)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    /// <summary>
    /// Instalación rota: su carpeta ya no existe y su desinstalador tampoco
    /// (o es un MSI, del que no se puede saber más). Es lo que pasó con Razer Cortex.
    /// </summary>
    internal static bool IsBroken(string? installLocation, string? uninstallString)
    {
        if (installLocation is null || !Path.IsPathRooted(installLocation)) return false;
        if (!PathUtil.HasPresentDrive(installLocation)) return false;
        if (Directory.Exists(installLocation) || File.Exists(installLocation)) return false;
        var exe = PathUtil.ExtractExecutable(uninstallString);
        if (exe is null) return true;
        if (Path.GetFileName(exe).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase)) return true;
        return PathUtil.IsDefinitelyMissing(exe);
    }
}

public static class NameMatcher
{
    /// <summary>Coincidencia sin distinguir mayúsculas y por palabra completa ("Nox" no casa con "Equinox").</summary>
    public static bool Matches(string haystack, string needle)
    {
        if (string.IsNullOrWhiteSpace(needle)) return false;
        var pattern = @"(?<![\p{L}\p{N}])" + Regex.Escape(needle.Trim()) + @"(?![\p{L}\p{N}])";
        return Regex.IsMatch(haystack, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
