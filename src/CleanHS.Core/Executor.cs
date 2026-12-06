using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CleanHS.Core;

public interface IServiceControl
{
    bool IsRunning(string name);
    void Stop(string name);
    void Start(string name);
}

public sealed partial class WindowsServiceControl : IServiceControl
{
    [GeneratedRegex(@"^[\w.-]+$")]
    private static partial Regex SafeName();

    /// <summary>Si no se puede saber, se responde que no está en marcha: nunca se arranca lo que no se sabe que estaba corriendo.</summary>
    public bool IsRunning(string name)
    {
        if (!SafeName().IsMatch(name)) return false;
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT State FROM Win32_Service WHERE Name='{name}'");
            foreach (var o in searcher.Get())
            {
                using var mo = (ManagementObject)o;
                return string.Equals(mo["State"] as string, "Running", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch { }
        return false;
    }

    public void Stop(string name)
    {
        if (SafeName().IsMatch(name)) ProcessRunner.Run("net.exe", ["stop", name, "/y"], TimeSpan.FromMinutes(2));
    }

    public void Start(string name)
    {
        if (SafeName().IsMatch(name)) ProcessRunner.Run("net.exe", ["start", name], TimeSpan.FromMinutes(2));
    }
}

/// <summary>Ejecuta un hallazgo ya validado. Antes de tocar el sistema guarda una copia de lo que borra.</summary>
public sealed class Executor
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(30);

    private readonly ProtectedPaths _protection;
    private readonly string _backupDir;
    private readonly Language _lang;
    private readonly IServiceControl _services;

    public Executor(ProtectedPaths protection, string backupDir, Language lang, IServiceControl? services = null)
    {
        _protection = protection;
        _backupDir = backupDir;
        _lang = lang;
        _services = services ?? new WindowsServiceControl();
    }

    public ExecutionResult Execute(Finding f, bool simulate, CancellationToken ct = default)
    {
        try
        {
            return f.Action.Type switch
            {
                ActionType.DeleteFolder => DeletePaths(f, simulate, emptying: false, ct),
                ActionType.EmptyFolder => WithStoppedServices(f, simulate, () => DeletePaths(f, simulate, emptying: true, ct)),
                ActionType.RunCommand => RunCommands(f, simulate, ct),
                ActionType.RecycleBin => EmptyRecycleBin(f, simulate),
                ActionType.DeleteService => DeleteService(f, simulate),
                ActionType.DeleteScheduledTask => DeleteScheduledTask(f, simulate),
                ActionType.DeleteRunEntry => DeleteRunEntry(f, simulate),
                ActionType.DeleteUninstallEntry => DeleteUninstallEntry(f, simulate),
                ActionType.DeleteSecurityCenterEntry => DeleteSecurityCenterEntry(f, simulate),
                _ => Result(f, ResultStatus.Skipped, 0, "?"),
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return Result(f, ResultStatus.Failed, 0, ex.Message); }
    }

    private ExecutionResult Result(Finding f, ResultStatus status, long bytes, string message) => new()
    {
        FindingId = f.Id,
        RuleId = f.RuleId,
        Kind = f.Kind,
        Title = f.Title.Get(_lang),
        Paths = string.Join(" | ", f.Paths),
        Status = status,
        BytesFreed = bytes,
        Message = message,
    };

    private ExecutionResult DeletePaths(Finding f, bool simulate, bool emptying, CancellationToken ct)
    {
        long bytes = 0, errors = 0, skipped = 0;
        string? firstError = null;
        DateTime? olderThan = f.Action.MinAgeHours is int h ? DateTime.UtcNow.AddHours(-h) : null;

        foreach (var path in f.Paths)
        {
            var reason = _protection.Check(path, emptying);
            if (reason is not null)
            {
                skipped++;
                firstError ??= $"{path}: {reason.Get(_lang)}";
                continue;
            }
            Func<string, bool>? guard = emptying ? child => _protection.Check(child) is null : null;
            var stats = SafeDelete.Run(path, deleteRoot: !emptying, simulate, guard, olderThan, ct);
            bytes += stats.Bytes;
            errors += stats.Errors;
            skipped += stats.Redirected;
            if (stats.Redirected > 0) firstError ??= $"{path}: {Texts.Redirected.Get(_lang)}";
            firstError ??= stats.FirstError;
        }

        if (simulate) return Result(f, ResultStatus.Simulated, bytes, Texts.Simulated.Get(_lang));
        if (errors == 0 && skipped == 0) return Result(f, ResultStatus.Done, bytes, "");
        if (errors == 0) return Result(f, bytes > 0 ? ResultStatus.Done : ResultStatus.Skipped, bytes, firstError ?? "");
        var msg = $"{Texts.InUse.Get(_lang)} ({errors}). {firstError}";
        return Result(f, bytes > 0 ? ResultStatus.Partial : ResultStatus.Failed, bytes, msg);
    }

    private ExecutionResult WithStoppedServices(Finding f, bool simulate, Func<ExecutionResult> action)
    {
        var services = f.Action.StopServices ?? [];
        if (simulate || services.Length == 0) return action();
        var running = services.Where(_services.IsRunning).ToList();
        foreach (var s in running) _services.Stop(s);
        try { return action(); }
        finally
        {
            foreach (var s in Enumerable.Reverse(running)) _services.Start(s);
        }
    }

    private ExecutionResult RunCommands(Finding f, bool simulate, CancellationToken ct)
    {
        var commands = f.Action.Commands ?? [];
        if (simulate)
        {
            var preview = string.Join("; ", commands.Select(c => $"{c.File} {string.Join(' ', c.Args)}"));
            return Result(f, ResultStatus.Simulated, f.SizeBytes ?? 0, $"{Texts.Simulated.Get(_lang)} → {preview}");
        }
        foreach (var c in commands)
        {
            ct.ThrowIfCancellationRequested();
            var r = ProcessRunner.Run(c.File, c.Args, CommandTimeout);
            if (r.ExitCode != 0 && !c.IgnoreExitCode)
                return Result(f, ResultStatus.Failed, 0, $"{c.File} → {r.ExitCode}: {r.Output}");
        }
        if (f.Action.ThenDelete && f.Paths.Count > 0) return DeletePaths(f, simulate: false, emptying: false, ct);
        return Result(f, ResultStatus.Done, 0, "");
    }

    private ExecutionResult EmptyRecycleBin(Finding f, bool simulate)
    {
        var (bytes, _) = Native.QueryRecycleBin();
        if (simulate) return Result(f, ResultStatus.Simulated, bytes, Texts.Simulated.Get(_lang));
        var hr = Native.EmptyRecycleBin();
        return hr == 0 || bytes == 0
            ? Result(f, ResultStatus.Done, bytes, "")
            : Result(f, ResultStatus.Failed, 0, $"HRESULT 0x{hr:X8}");
    }

    // ───────────── Sistema: siempre con copia previa ─────────────

    private string BackupFile(string prefix, string name, string ext)
    {
        Directory.CreateDirectory(_backupDir);
        var safe = Regex.Replace(name, @"[^\w\-.]+", "_");
        if (safe.Length > 80) safe = safe[..80];
        return Path.Combine(_backupDir, $"{prefix}-{safe}.{ext}");
    }

    private void ExportRegistry(string key, string prefix, string name)
    {
        var file = BackupFile(prefix, name, "reg");
        var r = ProcessRunner.Run("reg.exe", ["export", key, file, "/y"], TimeSpan.FromMinutes(1));
        if (r.ExitCode != 0) throw new IOException($"No se pudo copiar {key}: {r.Output}");
    }

    private ExecutionResult DeleteService(Finding f, bool simulate)
    {
        var name = f.Target!;
        if (simulate) return Result(f, ResultStatus.Simulated, 0, Texts.Simulated.Get(_lang));
        ExportRegistry($@"HKLM\SYSTEM\CurrentControlSet\Services\{name}", "service", name);
        var r = ProcessRunner.Run("sc.exe", ["delete", name], TimeSpan.FromMinutes(1));
        return r.ExitCode == 0 ? Result(f, ResultStatus.Done, 0, "") : Result(f, ResultStatus.Failed, 0, r.Output);
    }

    private ExecutionResult DeleteScheduledTask(Finding f, bool simulate)
    {
        var taskPath = f.Target!;
        if (simulate) return Result(f, ResultStatus.Simulated, 0, Texts.Simulated.Get(_lang));
        var idx = taskPath.LastIndexOf('\\');
        var folderPath = idx <= 0 ? "\\" : taskPath[..idx];
        var name = taskPath[(idx + 1)..];

        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Task Scheduler no disponible");
        dynamic svc = Activator.CreateInstance(type)!;
        svc.Connect();
        dynamic folder = svc.GetFolder(folderPath);
        dynamic task = folder.GetTask(name);
        File.WriteAllText(BackupFile("task", taskPath, "xml"), (string)task.Xml);
        folder.DeleteTask(name, 0);
        return Result(f, ResultStatus.Done, 0, "");
    }

    private ExecutionResult DeleteRunEntry(Finding f, bool simulate)
    {
        var keyPath = f.Target!;
        var value = f.TargetValue!;
        if (simulate) return Result(f, ResultStatus.Simulated, 0, Texts.Simulated.Get(_lang));
        ExportRegistry(keyPath, "run", value);
        var (hive, sub) = RegistryPath.Split(keyPath);
        using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(sub, writable: true) ?? throw new IOException(keyPath);
        key.DeleteValue(value, throwOnMissingValue: false);
        return Result(f, ResultStatus.Done, 0, "");
    }

    private ExecutionResult DeleteUninstallEntry(Finding f, bool simulate)
    {
        var keyPath = f.Target!;
        if (simulate) return Result(f, ResultStatus.Simulated, 0, Texts.Simulated.Get(_lang));
        var name = keyPath[(keyPath.LastIndexOf('\\') + 1)..];
        ExportRegistry(keyPath, "uninstall", name);
        var (hive, sub) = RegistryPath.Split(keyPath);
        var parentSub = sub[..sub.LastIndexOf('\\')];
        using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var parent = baseKey.OpenSubKey(parentSub, writable: true) ?? throw new IOException(parentSub);
        parent.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
        return Result(f, ResultStatus.Done, 0, "");
    }

    private ExecutionResult DeleteSecurityCenterEntry(Finding f, bool simulate)
    {
        var guid = f.Target!;
        if (!Regex.IsMatch(guid, @"^\{?[0-9A-Fa-f\-]{36}\}?$")) return Result(f, ResultStatus.Failed, 0, "GUID no válido");
        if (simulate) return Result(f, ResultStatus.Simulated, 0, Texts.Simulated.Get(_lang));
        using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", $"SELECT * FROM AntiVirusProduct WHERE instanceGuid='{guid}'");
        var deleted = 0;
        foreach (var o in searcher.Get())
        {
            using var mo = (ManagementObject)o;
            var dump = string.Join(Environment.NewLine, mo.Properties.Cast<PropertyData>().Select(p => $"{p.Name}={p.Value}"));
            File.WriteAllText(BackupFile("securitycenter", guid, "txt"), dump);
            mo.Delete();
            deleted++;
        }
        return deleted > 0 ? Result(f, ResultStatus.Done, 0, "") : Result(f, ResultStatus.Skipped, 0, "No encontrado");
    }
}

public static class RestorePoint
{
    /// <summary>Crea un punto de restauración. Windows solo permite uno cada 24 h: si falla, se sigue.</summary>
    public static bool TryCreate(string description)
    {
        try
        {
            using var cls = new ManagementClass(@"\\.\root\default", "SystemRestore", null);
            var result = cls.InvokeMethod("CreateRestorePoint", [description, 12, 100]);
            return result is uint code && code == 0;
        }
        catch { return false; }
    }
}
