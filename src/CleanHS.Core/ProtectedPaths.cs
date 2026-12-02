using System.Diagnostics;

namespace CleanHS.Core;

public interface ISystemEnvironment
{
    string SystemDrive { get; }
    string WindowsDir { get; }
    string ProgramFiles { get; }
    string ProgramFilesX86 { get; }
    string ProgramData { get; }
    string UsersRoot { get; }
    string? OneDrive { get; }
    IReadOnlyList<string> PathDirectories();
    IReadOnlyList<string> RunningProcessDirectories();
}

public sealed class RealSystemEnvironment : ISystemEnvironment
{
    public string SystemDrive { get; } = PathUtil.Normalize(Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\");
    public string WindowsDir { get; } = PathUtil.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    public string ProgramFiles { get; } = PathUtil.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
    public string ProgramFilesX86 { get; } = PathUtil.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
    public string ProgramData { get; } = PathUtil.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
    public string UsersRoot { get; } = PathUtil.Normalize(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? @"C:\Users");
    public string? OneDrive { get; } = Environment.GetEnvironmentVariable("OneDrive");

    public IReadOnlyList<string> PathDirectories()
    {
        // Solo el PATH persistente: el del proceso puede traer entradas temporales del programa que nos lanzó.
        var raw = new List<string?>
        {
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
        };
        return raw.Where(s => !string.IsNullOrWhiteSpace(s))
            .SelectMany(s => s!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(Environment.ExpandEnvironmentVariables)
            .Where(p => Path.IsPathRooted(p) && !p.StartsWith(@"\\", StringComparison.Ordinal))
            .Select(SafeNormalize).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public IReadOnlyList<string> RunningProcessDirectories()
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var file = p.MainModule?.FileName;
                var dir = file is null ? null : Path.GetDirectoryName(file);
                if (dir is not null) dirs.Add(PathUtil.Normalize(dir));
            }
            catch { /* procesos protegidos o de otra arquitectura: se ignoran */ }
            finally { p.Dispose(); }
        }
        return dirs.ToList();
    }

    private static string? SafeNormalize(string p)
    {
        try { return PathUtil.Normalize(p); } catch { return null; }
    }
}

/// <summary>
/// Lo que la app nunca toca. Está en código, no en el catálogo: ninguna regla puede saltárselo.
/// </summary>
public sealed class ProtectedPaths
{
    private sealed record TreeNode(string Root, string[] Exceptions, LocalizedText Reason);
    private sealed record Node(string Root, LocalizedText Reason, bool AllowEmptying = false, bool ProtectInside = true);

    private static readonly LocalizedText SystemReason = new("Carpeta del sistema", "System folder");
    private static readonly LocalizedText UserDataReason = new("Datos personales del usuario", "User's personal data");
    private static readonly LocalizedText BrowserReason = new("Perfil de navegador (contraseñas, historial)", "Browser profile (passwords, history)");
    private static readonly LocalizedText StructuralReason = new("Carpeta raíz que no se puede borrar", "Root folder that cannot be deleted");
    private static readonly LocalizedText PathReason = new("Contiene programas en la variable PATH", "Contains programs on the PATH variable");
    private static readonly LocalizedText ProcessReason = new("Hay un programa ejecutándose desde aquí", "A program is running from here");
    private static readonly LocalizedText InstallReason = new("Carpeta de un programa instalado", "Folder of an installed program");

    private readonly List<TreeNode> _trees = [];
    private readonly List<Node> _structural = [];
    private readonly List<Node> _soft = [];

    public static ProtectedPaths Build(UserContext user, IInstalledApps apps, ISystemEnvironment env)
    {
        var p = new ProtectedPaths();
        string J(params string[] parts) => PathUtil.Normalize(Path.Combine(parts));

        // Sistema
        p.Tree(env.WindowsDir, SystemReason, J(env.WindowsDir, "Temp"), J(env.WindowsDir, "SoftwareDistribution", "Download"));
        foreach (var s in new[] { "System Volume Information", "Recovery", "$SysReset", "$Recycle.Bin", "Boot", "Config.Msi", "$WINDOWS.~BT", "$WinREAgent", "Windows.old" })
            p.Tree(J(env.SystemDrive, s), SystemReason);
        p.Tree(J(env.ProgramFiles, "WindowsApps"), SystemReason);
        p.Tree(J(env.ProgramFiles, "Common Files"), SystemReason);
        p.Tree(J(env.ProgramFilesX86, "Common Files"), SystemReason);
        p.Tree(J(env.ProgramData, "Microsoft"), SystemReason);
        p.Tree(J(env.ProgramData, "Package Cache"), SystemReason);
        p.Tree(J(env.ProgramData, "Packages"), SystemReason);

        // Datos del usuario
        foreach (var f in new[]
        {
            Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.Favorites,
        })
        {
            var path = Environment.GetFolderPath(f);
            if (!string.IsNullOrEmpty(path) && PathUtil.IsInsideOrEqual(path, user.UserProfile)) p.Tree(PathUtil.Normalize(path), UserDataReason);
        }
        foreach (var s in new[] { "Desktop", "Documents", "Pictures", "Videos", "Music", "Downloads", "Favorites", "Contacts", "Saved Games", "Searches", "Links", "OneDrive",
                                  ".ssh", ".gnupg", ".aws", ".azure", ".kube", ".docker", "source", "repos" })
            p.Tree(J(user.UserProfile, s), UserDataReason);
        if (!string.IsNullOrWhiteSpace(env.OneDrive)) p.Tree(PathUtil.Normalize(env.OneDrive), UserDataReason);
        p.Tree(J(user.LocalAppData, "Packages"), SystemReason);
        p.Tree(J(user.LocalAppData, "Microsoft"), SystemReason, J(user.LocalAppData, "Microsoft", "Edge", "User Data", "Crashpad"));
        p.Tree(J(user.RoamingAppData, "Microsoft"), SystemReason);
        p.Tree(J(user.LocalAppData, "Google", "Chrome", "User Data"), BrowserReason, J(user.LocalAppData, "Google", "Chrome", "User Data", "Crashpad"));
        p.Tree(J(user.LocalAppData, "BraveSoftware", "Brave-Browser", "User Data"), BrowserReason);
        p.Tree(J(user.RoamingAppData, "Mozilla", "Firefox", "Profiles"), BrowserReason);
        p.Tree(J(user.RoamingAppData, "Opera Software"), BrowserReason);

        // Raíces estructurales: no se borran ellas ni nada que las contenga
        foreach (var s in new[]
        {
            env.SystemDrive, env.ProgramFiles, env.ProgramFilesX86, env.ProgramData, env.UsersRoot, J(env.UsersRoot, "Public"),
            J(env.UsersRoot, "Default"), user.UserProfile, J(user.UserProfile, "AppData"), user.LocalAppData, user.RoamingAppData,
            user.LocalLow, J(user.LocalAppData, "Programs"),
        })
            p._structural.Add(new Node(PathUtil.Normalize(s), StructuralReason));

        // Carpetas que se vacían pero nunca se borran
        foreach (var s in new[] { user.Temp, J(env.WindowsDir, "Temp"), J(env.WindowsDir, "SoftwareDistribution", "Download") })
            p._structural.Add(new Node(PathUtil.Normalize(s), StructuralReason, AllowEmptying: true));

        // Blandas: PATH, procesos en marcha y carpetas de programas instalados.
        // Del PATH se protege la carpeta y lo que la contiene (borrarlas rompería comandos);
        // lo que hay DENTRO, como el store de pnpm bajo PNPM_HOME, sí se puede limpiar con una regla.
        foreach (var d in env.PathDirectories()) p.Soft(d, PathReason, protectInside: false);
        foreach (var d in env.RunningProcessDirectories()) p.Soft(d, ProcessReason, protectInside: true);
        foreach (var a in apps.Apps.Where(a => !a.IsBroken && a.InstallLocation is not null && Path.IsPathRooted(a.InstallLocation)))
        {
            try { p.Soft(PathUtil.Normalize(a.InstallLocation!), InstallReason, protectInside: true); } catch { }
        }

        return p;
    }

    private void Tree(string root, LocalizedText reason, params string[] exceptions) =>
        _trees.Add(new TreeNode(root, exceptions, reason));

    private void Soft(string root, LocalizedText reason, bool protectInside)
    {
        // Una entrada demasiado amplia (por ejemplo PATH=C:\) bloquearía todo: esas ya las cubren las estructurales.
        if (_structural.Any(s => PathUtil.AreSame(s.Root, root))) return;
        // Lo que ya está dentro de un árbol de sistema (C:\Windows por el PATH) lo gobierna ese árbol y sus excepciones.
        if (_trees.Any(t => PathUtil.IsInsideOrEqual(root, t.Root))) return;
        _soft.Add(new Node(root, reason, ProtectInside: protectInside));
    }

    /// <summary>
    /// Devuelve el motivo de protección, o null si se puede tocar.
    /// Con <paramref name="forEmptying"/> se permite vaciar una carpeta que contiene algo protegido:
    /// el ejecutor vuelve a comprobar cada hijo antes de borrarlo.
    /// </summary>
    public LocalizedText? Check(string path, bool forEmptying = false)
    {
        string target;
        try { target = PathUtil.Normalize(path); } catch { return SystemReason; }

        foreach (var s in _structural)
        {
            if (PathUtil.AreSame(target, s.Root) && !(forEmptying && s.AllowEmptying)) return s.Reason;
            if (!forEmptying && PathUtil.IsStrictAncestor(target, s.Root)) return s.Reason;
        }
        foreach (var t in _trees)
        {
            if (PathUtil.IsInsideOrEqual(target, t.Root) && !t.Exceptions.Any(e => PathUtil.IsInsideOrEqual(target, e))) return t.Reason;
            if (!forEmptying && PathUtil.IsStrictAncestor(target, t.Root)) return t.Reason;
        }
        foreach (var s in _soft)
        {
            if (s.ProtectInside ? PathUtil.IsInsideOrEqual(target, s.Root) : PathUtil.AreSame(target, s.Root)) return s.Reason;
            if (!forEmptying && PathUtil.IsStrictAncestor(target, s.Root)) return s.Reason;
        }
        return null;
    }

    /// <summary>Nombres de carpeta que la heurística nunca propone: son de Windows, de fabricantes o de la propia app.</summary>
    public static bool IsKnownSystemFolderName(string name) =>
        KnownNames.Contains(name)
        || name.StartsWith('{') || name.StartsWith("regid.", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith('.') || Guid.TryParse(name, out _)
        || name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Windows", StringComparison.OrdinalIgnoreCase);

    private static readonly HashSet<string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows y Microsoft
        "Temp", "Packages", "Programs", "Comms", "ConnectedDevicesPlatform", "D3DSCache", "Publishers", "PlaceholderTileLogoFolder",
        "VirtualStore", "IsolatedStorage", "CrashDumps", "History", "Application Data", "Temporary Internet Files", "Diagnostics",
        "ElevatedDiagnostics", "ToastNotificationManagerCompat", "speech", "Package Cache", "SoftwareDistribution", "USOPrivate",
        "USOShared", "ssh", "Start Menu", "Templates", "Desktop", "Documents", "Whesvc", "INetCache", "INetCookies", "Low",
        "Identities", "Media Center Programs", "OneDrive", "TaskManClient", "INetHistory", "IdentityNexusIntegration", "ServiceHub",
        "PeerDistRepub", "DBG", "GameDVR", "WinGet", "PackageManagement", "NuGet", "Downloaded Installations", "CEF",
        // Fabricantes de hardware y runtimes habituales
        "Intel", "NVIDIA", "NVIDIA Corporation", "AMD", "Realtek", "Sun", "Oracle", "Adobe", "Google", "Mozilla", "Apple",
        "Apple Computer", "Dell", "HP", "Lenovo", "Acer", "ASUS", "MSI", "OEM", "Thunderbird",
        // La propia app y lo que la rodea
        "Claude", "AnthropicClaude", "Claude-3p", "CleanHS", "SquirrelTemp", "fontconfig", "cache",
    };
}
