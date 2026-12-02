using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace CleanHS.Core;

public sealed class PlanItem
{
    public string FindingId { get; init; } = "";
    public string? RuleId { get; init; }
    public FindingKind Kind { get; init; }
    public List<string> Paths { get; init; } = [];
    public string? Target { get; init; }
    public string? TargetValue { get; init; }

    public static PlanItem From(Finding f) => new()
    {
        FindingId = f.Id, RuleId = f.RuleId, Kind = f.Kind, Paths = f.Paths.ToList(), Target = f.Target, TargetValue = f.TargetValue,
    };
}

/// <summary>Lo que el proceso elevado recibe. Solo identifica qué limpiar; el cómo lo decide él con su propio catálogo.</summary>
public sealed class CleanupPlan
{
    public int Version { get; init; } = 1;
    public required UserContext User { get; init; }
    public bool Simulate { get; init; }
    public Language Language { get; init; }
    public string PipeName { get; init; } = "";
    public string BackupDir { get; init; } = "";
    public List<PlanItem> Items { get; init; } = [];
}

public sealed class PipeMessage
{
    public string Type { get; set; } = "";
    public int Index { get; set; }
    public int Total { get; set; }
    public string? Title { get; set; }
    public ExecutionResult? Result { get; set; }
    public string? Message { get; set; }
}

/// <summary>
/// Revalida cada elemento del plan como si nunca se hubiera escaneado:
/// la regla se vuelve a resolver con el catálogo interno y las rutas protegidas se comprueban otra vez.
/// </summary>
public sealed class PlanValidator
{
    private readonly Scanner _scanner;
    private readonly OrphanDetector _orphans = new();

    public PlanValidator(Scanner scanner) => _scanner = scanner;

    public (Finding? Finding, LocalizedText? Error) Validate(PlanItem item)
    {
        switch (item.Kind)
        {
            case FindingKind.Path or FindingKind.Command when item.RuleId is not null:
            {
                var rule = _scanner.Catalog.Find(item.RuleId);
                if (rule is null) return (null, Texts.UnknownRule);
                if (!Scanner.ConditionHolds(rule.Condition, _scanner.Apps)) return (null, Texts.ConditionChanged);
                if (rule.Paths.Length == 0) return (_scanner.BuildRuleFinding(rule, []), null);

                var allowed = _scanner.AllowedPaths(rule);
                var requested = item.Paths.Select(PathUtil.Normalize).ToList();
                if (requested.Count == 0 || requested.Any(p => !allowed.Contains(p, StringComparer.OrdinalIgnoreCase)))
                    return (null, Texts.NotInRule);
                return (_scanner.BuildRuleFinding(rule, requested), null);
            }
            case FindingKind.Path:
            {
                if (item.Paths.Count != 1) return (null, Texts.NotHeuristic);
                var dir = PathUtil.Normalize(item.Paths[0]);
                if (!Directory.Exists(dir) || !_scanner.IsHeuristicCandidate(dir)) return (null, Texts.NotHeuristic);
                var size = FolderSizer.Measure(dir);
                if (size.HasGitDirectory || (size.NewestWriteUtc ?? DateTime.MaxValue) > DateTime.UtcNow.AddDays(-365))
                    return (null, Texts.NotHeuristic);
                return (_scanner.BuildHeuristicFinding(dir), null);
            }
            case FindingKind.RecycleBin:
                return (new Finding
                {
                    Id = item.FindingId, Kind = FindingKind.RecycleBin, Title = Texts.RecycleBinTitle, Explain = Texts.RecycleBinTitle,
                    Action = new RuleAction { Type = ActionType.RecycleBin },
                }, null);
            default:
            {
                var f = _orphans.Reverify(item.Kind, item.Target, item.TargetValue, _scanner.Apps);
                return f is null ? (null, Texts.NotOrphanAnymore) : (f, null);
            }
        }
    }
}

public sealed record RunProgress(int Index, int Total, string Title);

/// <summary>Orquesta una limpieza: lo del usuario aquí mismo, lo de sistema en una copia elevada de la app.</summary>
public sealed class CleanupRunner
{
    private readonly Scanner _scanner;
    private readonly Language _lang;

    public string? LastLogPath { get; private set; }

    public CleanupRunner(Scanner scanner, Language lang)
    {
        _scanner = scanner;
        _lang = lang;
    }

    public static string AppDataDir(UserContext user) => Path.Combine(user.LocalAppData, "CleanHS");

    public async Task<IReadOnlyList<ExecutionResult>> RunAsync(IReadOnlyList<Finding> selected, bool simulate,
        IProgress<RunProgress>? progress = null, CancellationToken ct = default)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var baseDir = AppDataDir(_scanner.User);
        var backupDir = Path.Combine(baseDir, "backups", stamp);
        var results = new List<ExecutionResult>();
        var executor = new Executor(_scanner.Protection, backupDir, _lang);

        var userItems = selected.Where(f => !f.RequiresAdmin).ToList();
        var adminItems = selected.Where(f => f.RequiresAdmin).ToList();
        var total = selected.Count;
        var index = 0;

        foreach (var f in userItems)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new RunProgress(index++, total, f.Title.Get(_lang)));
            results.Add(await Task.Run(() => executor.Execute(f, simulate, ct), ct));
        }

        if (adminItems.Count > 0)
        {
            var plan = new CleanupPlan
            {
                User = _scanner.User, Simulate = simulate, Language = _lang, BackupDir = backupDir,
                PipeName = "CleanHS-" + Guid.NewGuid().ToString("N"),
                Items = adminItems.Select(PlanItem.From).ToList(),
            };

            if (simulate)
            {
                // La simulación pasa por la misma revalidación que el proceso elevado, sin pedir permisos.
                var validator = new PlanValidator(_scanner);
                foreach (var item in plan.Items)
                {
                    var original = adminItems.First(a => a.Id == item.FindingId);
                    progress?.Report(new RunProgress(index++, total, original.Title.Get(_lang)));
                    var (finding, error) = validator.Validate(item);
                    results.Add(finding is null
                        ? Skipped(original, error!.Get(_lang))
                        : await Task.Run(() => executor.Execute(finding, true, ct), ct));
                }
            }
            else
            {
                results.AddRange(await RunElevatedAsync(plan, adminItems, progress, index, total, ct));
            }
        }

        var logPath = Path.Combine(baseDir, "logs", $"cleanup-{stamp}{(simulate ? "-simulation" : "")}.csv");
        CleanupLog.Write(logPath, results, simulate);
        LastLogPath = logPath;
        return results;
    }

    private ExecutionResult Skipped(Finding f, string message) => new()
    {
        FindingId = f.Id, RuleId = f.RuleId, Kind = f.Kind, Title = f.Title.Get(_lang),
        Paths = string.Join(" | ", f.Paths), Status = ResultStatus.Skipped, Message = message,
    };

    private async Task<IReadOnlyList<ExecutionResult>> RunElevatedAsync(CleanupPlan plan, List<Finding> items,
        IProgress<RunProgress>? progress, int offset, int total, CancellationToken ct)
    {
        var results = new List<ExecutionResult>();
        var planDir = Path.Combine(AppDataDir(_scanner.User), "plans");
        Directory.CreateDirectory(planDir);
        var planPath = Path.Combine(planDir, $"plan-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(planPath, JsonSerializer.Serialize(plan, Json.Options), ct);

        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));

        try
        {
            await using var server = NamedPipeServerStreamAcl.Create(plan.PipeName, PipeDirection.In, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);

            Process? proc;
            try
            {
                proc = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    Arguments = $"--elevated \"{planPath}\"",
                });
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return items.Select(i => Skipped(i, Texts.CancelledUac.Get(_lang))).ToList();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            await server.WaitForConnectionAsync(timeout.Token);

            using var reader = new StreamReader(server, Encoding.UTF8);
            string? line;
            while ((line = await reader.ReadLineAsync(ct)) is not null)
            {
                var msg = JsonSerializer.Deserialize<PipeMessage>(line, Json.Options);
                if (msg is null) continue;
                if (msg.Type == "progress") progress?.Report(new RunProgress(offset + msg.Index, total, msg.Title ?? ""));
                else if (msg.Type == "result" && msg.Result is not null) results.Add(msg.Result);
                else if (msg.Type == "error") results.Add(new ExecutionResult { FindingId = "elevated", Status = ResultStatus.Failed, Message = msg.Message ?? "" });
                else if (msg.Type == "done") break;
            }
            if (proc is not null) await proc.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(10), ct).ContinueWith(_ => { });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            results.Add(new ExecutionResult { FindingId = "elevated", Status = ResultStatus.Failed, Message = "Timeout" });
        }
        finally
        {
            try { File.Delete(planPath); } catch { }
        }

        foreach (var i in items.Where(i => results.All(r => r.FindingId != i.Id)))
            results.Add(new ExecutionResult
            {
                FindingId = i.Id, RuleId = i.RuleId, Kind = i.Kind, Title = i.Title.Get(_lang), Paths = string.Join(" | ", i.Paths),
                Status = ResultStatus.Failed, Message = _lang == Language.Es ? "El proceso de administrador no informó" : "The administrator process did not report",
            });
        return results.Where(r => r.FindingId != "elevated" || r.Status == ResultStatus.Failed).ToList();
    }
}

/// <summary>Punto de entrada del proceso elevado (CleanHS.exe --elevated plan.json).</summary>
public static class ElevatedHost
{
    private static readonly JsonSerializerOptions Compact = new(Json.Options) { WriteIndented = false };

    public static int Run(string planPath)
    {
        CleanupPlan? plan;
        try { plan = JsonSerializer.Deserialize<CleanupPlan>(File.ReadAllText(planPath), Json.Options); }
        catch { return 3; }
        if (plan is null || string.IsNullOrWhiteSpace(plan.PipeName)) return 3;

        using var pipe = new NamedPipeClientStream(".", plan.PipeName, PipeDirection.Out);
        try { pipe.Connect(15000); } catch { return 4; }
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
        void Send(PipeMessage m) => writer.WriteLine(JsonSerializer.Serialize(m, Compact));

        try
        {
            var env = new RealSystemEnvironment();
            var expectedBackupRoot = Path.Combine(CleanupRunner.AppDataDir(plan.User), "backups");
            if (!plan.User.IsConsistent(env.UsersRoot) || !PathUtil.IsInsideOrEqual(plan.BackupDir, expectedBackupRoot))
            {
                Send(new PipeMessage { Type = "error", Message = "Plan rechazado: el contexto de usuario no es válido" });
                Send(new PipeMessage { Type = "done" });
                return 2;
            }

            var apps = InstalledAppsInventory.Load();
            var protection = ProtectedPaths.Build(plan.User, apps, env);
            var scanner = new Scanner(RuleCatalog.LoadEmbedded(), apps, protection, plan.User, env, new OrphanDetector());
            var validator = new PlanValidator(scanner);
            var executor = new Executor(protection, plan.BackupDir, plan.Language);
            var restorePointDone = false;

            for (var i = 0; i < plan.Items.Count; i++)
            {
                var item = plan.Items[i];
                var (finding, error) = validator.Validate(item);
                Send(new PipeMessage { Type = "progress", Index = i, Total = plan.Items.Count, Title = finding?.Title.Get(plan.Language) ?? item.FindingId });

                ExecutionResult result;
                if (finding is null)
                {
                    result = new ExecutionResult
                    {
                        FindingId = item.FindingId, RuleId = item.RuleId, Kind = item.Kind, Title = item.FindingId,
                        Paths = string.Join(" | ", item.Paths), Status = ResultStatus.Skipped, Message = error!.Get(plan.Language),
                    };
                }
                else
                {
                    var touchesSystem = finding.Kind is FindingKind.Service or FindingKind.ScheduledTask or FindingKind.RunEntry
                        or FindingKind.UninstallEntry or FindingKind.SecurityCenter;
                    if (touchesSystem && !plan.Simulate && !restorePointDone)
                    {
                        RestorePoint.TryCreate("CleanHS");
                        restorePointDone = true;
                    }
                    result = executor.Execute(finding, plan.Simulate);
                    // El id del resultado debe coincidir con el que conoce la interfaz
                    result = new ExecutionResult
                    {
                        FindingId = item.FindingId, RuleId = result.RuleId, Kind = result.Kind, Title = result.Title, Paths = result.Paths,
                        Status = result.Status, BytesFreed = result.BytesFreed, Message = result.Message,
                    };
                }
                Send(new PipeMessage { Type = "result", Result = result });
            }
            Send(new PipeMessage { Type = "done" });
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Send(new PipeMessage { Type = "error", Message = ex.Message });
                Send(new PipeMessage { Type = "done" });
            }
            catch { }
            return 1;
        }
    }
}

public static class CleanupLog
{
    public static void Write(string path, IEnumerable<ExecutionResult> results, bool simulate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var sb = new StringBuilder();
        sb.AppendLine("timestamp,simulation,status,bytes,rule,kind,title,paths,message");
        var ts = DateTime.Now.ToString("s");
        foreach (var r in results)
            sb.AppendLine(string.Join(',', ts, simulate, r.Status, r.BytesFreed, Csv(r.RuleId), r.Kind, Csv(r.Title), Csv(r.Paths), Csv(r.Message)));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    private static string Csv(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
}
