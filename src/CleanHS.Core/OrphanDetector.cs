using System.Management;
using Microsoft.Win32;

namespace CleanHS.Core;

/// <summary>
/// Restos sin peso en disco: servicios, tareas, entradas de arranque y de desinstalación,
/// y antivirus fantasma en el Centro de seguridad. Todos apuntan a un ejecutable que ya no existe.
/// </summary>
public sealed class OrphanDetector
{
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";
    private static readonly string[] RunKeys =
    [
        @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
        @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
    ];

    public IReadOnlyList<Finding> DetectAll(IInstalledApps apps)
    {
        var all = new List<Finding>();
        Try(() => all.AddRange(Services()));
        Try(() => all.AddRange(ScheduledTasks()));
        Try(() => all.AddRange(RunEntries()));
        Try(() => all.AddRange(UninstallEntries(apps)));
        Try(() => all.AddRange(SecurityCenter()));
        return all;
    }

    /// <summary>Vuelve a detectar y confirma que el elemento sigue siendo huérfano. Lo usa el proceso elevado.</summary>
    public Finding? Reverify(FindingKind kind, string? target, string? value, IInstalledApps apps)
    {
        IEnumerable<Finding> current = kind switch
        {
            FindingKind.Service => Services(),
            FindingKind.ScheduledTask => ScheduledTasks(),
            FindingKind.RunEntry => RunEntries(),
            FindingKind.UninstallEntry => UninstallEntries(apps),
            FindingKind.SecurityCenter => SecurityCenter(),
            _ => [],
        };
        return current.FirstOrDefault(f =>
            string.Equals(f.Target, target, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(f.TargetValue ?? "", value ?? "", StringComparison.OrdinalIgnoreCase));
    }

    private static void Try(Action a)
    {
        try { a(); } catch { /* una fuente que falla no debe tumbar el escaneo */ }
    }

    /// <summary>Un servicio es huérfano si su ejecutable falta con certeza. Los de Windows y svchost nunca lo son.</summary>
    internal static bool IsOrphanServiceImage(string exe, string windowsDir) =>
        !exe.Contains("svchost.exe", StringComparison.OrdinalIgnoreCase)
        && !PathUtil.IsInsideOrEqual(exe, windowsDir)
        && Missing(exe);

    private static bool Missing(string? exe) =>
        exe is not null && PathUtil.IsDefinitelyMissing(exe);

    public static IEnumerable<Finding> Services()
    {
        var list = new List<Finding>();
        using var root = Registry.LocalMachine.OpenSubKey(ServicesKey);
        if (root is null) return list;
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var name in root.GetSubKeyNames())
        {
            try
            {
                using var sk = root.OpenSubKey(name);
                if (sk is null) continue;
                if (sk.GetValue("Type") is not int type || (type & 0x30) == 0) continue; // solo servicios Win32, no drivers
                var image = sk.GetValue("ImagePath") as string;
                var exe = PathUtil.ExtractExecutable(image);
                if (exe is null || !IsOrphanServiceImage(exe, windowsDir)) continue;
                var display = sk.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(display) || display.StartsWith('@')) display = name;
                list.Add(new Finding
                {
                    Id = "svc:" + name,
                    Kind = FindingKind.Service,
                    Title = new($"Servicio huérfano: {display}", $"Orphan service: {display}"),
                    Explain = new($"Apunta a {exe}, que ya no existe.", $"Points to {exe}, which no longer exists."),
                    Category = RuleCategory.Orphan, Mode = RuleMode.Advanced, Risk = Risk.Safe,
                    RequiresAdmin = true, Paths = [exe], Target = name,
                    Action = new RuleAction { Type = ActionType.DeleteService },
                });
            }
            catch { }
        }
        return list;
    }

    public static IEnumerable<Finding> ScheduledTasks()
    {
        var list = new List<Finding>();
        var type = Type.GetTypeFromProgID("Schedule.Service");
        if (type is null) return list;
        dynamic svc = Activator.CreateInstance(type)!;
        svc.Connect();
        Walk(svc.GetFolder("\\"), list);
        return list;
    }

    private static void Walk(dynamic folder, List<Finding> list)
    {
        string path = folder.Path;
        if (path.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) return;

        dynamic tasks = folder.GetTasks(1); // incluye ocultas
        int count = tasks.Count;
        for (var i = 1; i <= count; i++)
        {
            try
            {
                dynamic task = tasks.Item(i);
                dynamic actions = task.Definition.Actions;
                int n = actions.Count;
                for (var j = 1; j <= n; j++)
                {
                    dynamic action = actions.Item(j);
                    if ((int)action.Type != 0) continue; // 0 = ejecutar programa
                    string exe = Environment.ExpandEnvironmentVariables(((string)action.Path).Trim().Trim('"'));
                    if (!Missing(exe)) continue;
                    string taskPath = task.Path;
                    string name = task.Name;
                    list.Add(new Finding
                    {
                        Id = "task:" + taskPath,
                        Kind = FindingKind.ScheduledTask,
                        Title = new($"Tarea programada rota: {name}", $"Broken scheduled task: {name}"),
                        Explain = new($"Intenta ejecutar {exe}, que ya no existe.", $"Tries to run {exe}, which no longer exists."),
                        Category = RuleCategory.Orphan, Mode = RuleMode.Advanced, Risk = Risk.Safe,
                        RequiresAdmin = true, Paths = [exe], Target = taskPath,
                        Action = new RuleAction { Type = ActionType.DeleteScheduledTask },
                    });
                    break;
                }
            }
            catch { }
        }

        dynamic subs = folder.GetFolders(0);
        int sc = subs.Count;
        for (var i = 1; i <= sc; i++)
        {
            try { Walk(subs.Item(i), list); } catch { }
        }
    }

    public static IEnumerable<Finding> RunEntries()
    {
        var list = new List<Finding>();
        foreach (var full in RunKeys)
        {
            var (hive, sub) = RegistryPath.Split(full);
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(sub);
            if (key is null) continue;
            foreach (var valueName in key.GetValueNames())
            {
                var exe = PathUtil.ExtractExecutable(key.GetValue(valueName) as string);
                if (!Missing(exe)) continue;
                list.Add(new Finding
                {
                    Id = $"run:{full}|{valueName}",
                    Kind = FindingKind.RunEntry,
                    Title = new($"Inicio con Windows roto: {valueName}", $"Broken startup entry: {valueName}"),
                    Explain = new($"Windows intenta abrir {exe} al iniciar sesión, pero ya no existe.", $"Windows tries to open {exe} at sign-in, but it no longer exists."),
                    Category = RuleCategory.Orphan, Mode = RuleMode.Advanced, Risk = Risk.Safe,
                    RequiresAdmin = hive == RegistryHive.LocalMachine, Paths = [exe!], Target = full, TargetValue = valueName,
                    Action = new RuleAction { Type = ActionType.DeleteRunEntry },
                });
            }
        }
        return list;
    }

    public static IEnumerable<Finding> UninstallEntries(IInstalledApps apps) =>
        apps.Apps.Where(a => a.IsBroken).Select(a => new Finding
        {
            Id = "uninst:" + a.RegistryKey,
            Kind = FindingKind.UninstallEntry,
            Title = new($"Entrada de desinstalación rota: {a.DisplayName}", $"Broken uninstall entry: {a.DisplayName}"),
            Explain = new($"Aparece en Programas instalados, pero su carpeta {a.InstallLocation} ya no existe.",
                $"It shows in Installed apps, but its folder {a.InstallLocation} no longer exists."),
            Category = RuleCategory.Orphan, Mode = RuleMode.Advanced, Risk = Risk.Review,
            RequiresAdmin = a.RegistryKey.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase),
            Paths = a.InstallLocation is null ? [] : [a.InstallLocation], Target = a.RegistryKey,
            Action = new RuleAction { Type = ActionType.DeleteUninstallEntry },
        }).ToList();

    public static IEnumerable<Finding> SecurityCenter()
    {
        var list = new List<Finding>();
        using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT * FROM AntiVirusProduct");
        foreach (var o in searcher.Get())
        {
            using var mo = (ManagementObject)o;
            var name = mo["displayName"] as string ?? "?";
            if (name.Contains("Defender", StringComparison.OrdinalIgnoreCase)) continue;
            var exe1 = Expand(mo["pathToSignedProductExe"] as string);
            var exe2 = Expand(mo["pathToSignedReportingExe"] as string);
            var exes = new[] { exe1, exe2 }.OfType<string>().ToList();
            if (exes.Count == 0 || !exes.All(PathUtil.IsDefinitelyMissing)) continue;
            var guid = mo["instanceGuid"] as string;
            if (guid is null) continue;
            list.Add(new Finding
            {
                Id = "wsc:" + guid,
                Kind = FindingKind.SecurityCenter,
                Title = new($"Antivirus fantasma: {name}", $"Ghost antivirus: {name}"),
                Explain = new("Windows lo sigue listando como antivirus, pero su programa ya no existe.", "Windows still lists it as an antivirus, but its program no longer exists."),
                Category = RuleCategory.Orphan, Mode = RuleMode.Advanced, Risk = Risk.Safe,
                RequiresAdmin = true, Paths = [exe1 ?? exe2!], Target = guid,
                Action = new RuleAction { Type = ActionType.DeleteSecurityCenterEntry },
            });
        }
        return list;
    }

    private static string? Expand(string? p) =>
        string.IsNullOrWhiteSpace(p) ? null : Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
}

public static class RegistryPath
{
    public static (RegistryHive Hive, string SubKey) Split(string full)
    {
        var idx = full.IndexOf('\\');
        var head = full[..idx].ToUpperInvariant();
        var hive = head switch
        {
            "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
            "HKCU" or "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            _ => throw new ArgumentException($"Colmena no admitida: {head}"),
        };
        return (hive, full[(idx + 1)..]);
    }
}
