using System.Text.RegularExpressions;

namespace CleanHS.Core;

/// <summary>
/// Carpetas del usuario que lanzó la app. El proceso elevado las recibe en el plan,
/// porque si el administrador es otra cuenta, sus propias variables apuntarían a otro perfil.
/// </summary>
public sealed record UserContext(string UserProfile, string LocalAppData, string RoamingAppData, string Temp)
{
    public string LocalLow => Path.Combine(UserProfile, "AppData", "LocalLow");

    public static UserContext Current() => new(
        PathUtil.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
        PathUtil.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
        PathUtil.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)),
        PathUtil.Normalize(Path.GetTempPath()));

    /// <summary>Comprueba que el contexto describe un perfil real bajo la carpeta Users.</summary>
    public bool IsConsistent(string usersRoot)
    {
        var profileParent = Path.GetDirectoryName(UserProfile);
        return profileParent is not null
            && PathUtil.AreSame(profileParent, usersRoot)
            && PathUtil.AreSame(LocalAppData, Path.Combine(UserProfile, "AppData", "Local"))
            && PathUtil.AreSame(RoamingAppData, Path.Combine(UserProfile, "AppData", "Roaming"))
            && PathUtil.IsInsideOrEqual(Temp, UserProfile);
    }
}

public static class PathUtil
{
    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path.Trim().Trim('"'));
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd('\\', '/') : full;
    }

    public static bool AreSame(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>¿<paramref name="child"/> es <paramref name="parent"/> o está dentro?</summary>
    public static bool IsInsideOrEqual(string child, string parent)
    {
        var c = Normalize(child);
        var p = Normalize(parent);
        if (string.Equals(c, p, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = p.EndsWith('\\') ? p : p + "\\";
        return c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>¿La ruta es absoluta, de una unidad local que ahora mismo está disponible?</summary>
    public static bool HasPresentDrive(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            return root is { Length: >= 3 } && root[1] == ':' && Directory.Exists(root);
        }
        catch { return false; }
    }

    /// <summary>
    /// Solo es verdad si se puede afirmar que el archivo no existe: su unidad está presente y el archivo no está.
    /// Una unidad desconectada, cifrada, un recurso de red o una ruta relativa son "no se sabe", nunca "falta".
    /// </summary>
    public static bool IsDefinitelyMissing(string path)
    {
        if (!HasPresentDrive(path)) return false;
        try { return !File.Exists(path); }
        catch { return false; }
    }

    public static bool IsStrictAncestor(string ancestor, string path) =>
        !AreSame(ancestor, path) && IsInsideOrEqual(path, ancestor);

    /// <summary>Extrae el ejecutable de una línea de comandos ("C:\a b\x.exe" -arg o C:\a\x.exe arg).</summary>
    public static string? ExtractExecutable(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var s = Environment.ExpandEnvironmentVariables(commandLine.Trim());
        if (s.StartsWith(@"\??\", StringComparison.Ordinal)) s = s[4..];
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            return end > 1 ? s[1..end] : null;
        }
        var m = Regex.Match(s, @"^(.+?\.(exe|com|bat|cmd))(\s|$)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }
}

public static class PathResolver
{
    private static readonly Regex Var = new(@"%(USERPROFILE|LOCALAPPDATA|APPDATA|TEMP|LOCALLOW)%", RegexOptions.IgnoreCase);

    /// <summary>Sustituye variables usando el contexto del usuario y luego las de sistema.</summary>
    public static string Expand(string pattern, UserContext user)
    {
        var s = Var.Replace(pattern, m => m.Groups[1].Value.ToUpperInvariant() switch
        {
            "USERPROFILE" => user.UserProfile,
            "LOCALAPPDATA" => user.LocalAppData,
            "APPDATA" => user.RoamingAppData,
            "TEMP" => user.Temp,
            "LOCALLOW" => user.LocalLow,
            _ => m.Value,
        });
        return Environment.ExpandEnvironmentVariables(s);
    }

    /// <summary>Devuelve las rutas existentes. Admite * y ? solo en el último segmento.</summary>
    public static IReadOnlyList<string> Resolve(IEnumerable<string> patterns, UserContext user)
    {
        var result = new List<string>();
        foreach (var pattern in patterns)
        {
            var expanded = Expand(pattern, user);
            if (expanded.Contains('%') || !Path.IsPathRooted(expanded)) continue;

            var name = Path.GetFileName(expanded);
            if (name.IndexOfAny(['*', '?']) >= 0)
            {
                var parent = Path.GetDirectoryName(expanded);
                if (parent is null || !Directory.Exists(parent)) continue;
                try
                {
                    foreach (var d in Directory.EnumerateDirectories(parent, name))
                        result.Add(PathUtil.Normalize(d));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            else if (Directory.Exists(expanded) || File.Exists(expanded))
            {
                result.Add(PathUtil.Normalize(expanded));
            }
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
