namespace CleanHS.Core;

public sealed class Scanner
{
    private static readonly TimeSpan HeuristicMinAge = TimeSpan.FromDays(365);

    private readonly RuleCatalog _catalog;
    private readonly IInstalledApps _apps;
    private readonly ProtectedPaths _protection;
    private readonly UserContext _user;
    private readonly ISystemEnvironment _env;
    private readonly OrphanDetector? _orphans;

    public Scanner(RuleCatalog catalog, IInstalledApps apps, ProtectedPaths protection, UserContext user,
        ISystemEnvironment env, OrphanDetector? orphans)
    {
        _catalog = catalog;
        _apps = apps;
        _protection = protection;
        _user = user;
        _env = env;
        _orphans = orphans;
    }

    /// <summary>Crea un escáner con todo lo real de este equipo.</summary>
    public static Scanner CreateDefault()
    {
        var env = new RealSystemEnvironment();
        var user = UserContext.Current();
        var apps = InstalledAppsInventory.Load();
        var protection = ProtectedPaths.Build(user, apps, env);
        return new Scanner(RuleCatalog.LoadEmbedded(), apps, protection, user, env, new OrphanDetector());
    }

    public IInstalledApps Apps => _apps;
    public ProtectedPaths Protection => _protection;
    public UserContext User => _user;
    public RuleCatalog Catalog => _catalog;
    public ISystemEnvironment SystemEnv => _env;

    public static bool ConditionHolds(RuleCondition? c, IInstalledApps apps)
    {
        if (c is null) return true;
        if (c.AppNotInstalled is { Length: > 0 } notInstalled && notInstalled.Any(apps.IsInstalled)) return false;
        if (c.AppInstalled is { Length: > 0 } installed && !installed.Any(apps.IsInstalled)) return false;
        return true;
    }

    public bool RequiresAdmin(Rule rule, string path)
    {
        if (rule.RequiresAdmin is bool forced) return forced;
        return RequiresAdminFor(path);
    }

    public bool RequiresAdminFor(string path) =>
        !PathUtil.IsInsideOrEqual(path, _user.UserProfile);

    /// <summary>Construye el hallazgo de una regla para unas rutas ya resueltas (sin medir).</summary>
    public Finding BuildRuleFinding(Rule rule, IReadOnlyList<string> paths) => new()
    {
        Id = "rule:" + rule.Id,
        RuleId = rule.Id,
        Kind = paths.Count == 0 ? FindingKind.Command : FindingKind.Path,
        Title = rule.Name,
        Explain = rule.Explain,
        Category = rule.Category,
        Mode = rule.Mode,
        Risk = rule.Risk,
        RequiresAdmin = paths.Count == 0 ? rule.RequiresAdmin ?? true : paths.Any(p => RequiresAdmin(rule, p)),
        Paths = paths,
        BlockingProcesses = rule.BlockingProcesses ?? [],
        Action = rule.Action,
    };

    /// <summary>Rutas de una regla que existen y no están protegidas.</summary>
    public IReadOnlyList<string> AllowedPaths(Rule rule, List<string>? skipped = null)
    {
        var forEmptying = rule.Action.Type == ActionType.EmptyFolder;
        var allowed = new List<string>();
        foreach (var p in PathResolver.Resolve(rule.Paths, _user))
        {
            var reason = _protection.Check(p, forEmptying);
            if (reason is null) allowed.Add(p);
            else skipped?.Add($"{rule.Id}: {p} → {reason.Es}");
        }
        return allowed;
    }

    public async Task<ScanResult> ScanAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        var skipped = new List<string>();
        var findings = new List<Finding>();
        var rulePaths = new List<string>();

        // 1. Reglas del catálogo
        progress?.Report(new ScanProgress(Texts.StageRules, 0.05));
        foreach (var rule in _catalog.Rules)
        {
            ct.ThrowIfCancellationRequested();
            rulePaths.AddRange(PathResolver.Resolve(rule.Paths, _user));
            if (!ConditionHolds(rule.Condition, _apps)) continue;

            if (rule.Paths.Length == 0)
            {
                findings.Add(BuildRuleFinding(rule, []));
                continue;
            }
            var allowed = AllowedPaths(rule, skipped);
            if (allowed.Count > 0) findings.Add(BuildRuleFinding(rule, allowed));
        }

        // 2. Heurística: carpetas viejas que no son de nadie
        progress?.Report(new ScanProgress(Texts.StageHeuristic, 0.15));
        var heuristic = HeuristicCandidates(rulePaths);

        // 3. Medir todo en paralelo
        var toMeasure = findings.Where(f => f.Kind == FindingKind.Path).Concat(heuristic).ToList();
        var done = 0;
        await Parallel.ForEachAsync(toMeasure, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, (f, token) =>
        {
            long total = 0;
            bool incomplete = false, git = false;
            DateTime? newest = null;
            foreach (var p in f.Paths)
            {
                var s = FolderSizer.Measure(p, token);
                total += s.Bytes;
                incomplete |= s.Incomplete;
                git |= s.HasGitDirectory;
                if (s.NewestWriteUtc is { } w && (newest is null || w > newest)) newest = w;
            }
            f.SizeBytes = total;
            f.SizeIncomplete = incomplete;
            // Si no se pudo leer todo, no sabemos qué contiene: nunca se marca sola.
            if (incomplete) f.Risk = Risk.Review;
            f.NewestWriteUtc = newest;
            if (git) lock (skipped) skipped.Add($"{f.Id}: contiene un repositorio .git");
            var n = Interlocked.Increment(ref done);
            progress?.Report(new ScanProgress(Texts.StageMeasuring, 0.15 + 0.7 * n / Math.Max(1, toMeasure.Count), f.Paths.FirstOrDefault()));
            return ValueTask.CompletedTask;
        });

        // Un .git dentro = proyecto de alguien: fuera. La heurística además exige antigüedad.
        findings.RemoveAll(f => skipped.Contains($"{f.Id}: contiene un repositorio .git"));
        // Una caché vacía no aporta nada; un residuo vacío sí (es la carpeta con nombre que molesta ver).
        findings.RemoveAll(f => f.Category == RuleCategory.Cache && f.Kind == FindingKind.Path && f.SizeBytes == 0 && !f.SizeIncomplete);
        var cutoff = DateTime.UtcNow - HeuristicMinAge;
        findings.AddRange(heuristic.Where(h =>
            !skipped.Contains($"{h.Id}: contiene un repositorio .git") &&
            (h.NewestWriteUtc ?? DateTime.MaxValue) < cutoff));

        // 4. Papelera
        var (binBytes, binItems) = Native.QueryRecycleBin();
        if (binItems > 0)
        {
            findings.Add(new Finding
            {
                Id = "recycle-bin",
                Kind = FindingKind.RecycleBin,
                Title = Texts.RecycleBinTitle,
                Explain = new($"{binItems} elementos en la papelera.", $"{binItems} items in the Recycle Bin."),
                Category = RuleCategory.Cache, Mode = RuleMode.Basic, Risk = Risk.Safe,
                SizeBytes = binBytes,
                Action = new RuleAction { Type = ActionType.RecycleBin },
            });
        }

        // 5. Huérfanos de sistema
        if (_orphans is not null)
        {
            progress?.Report(new ScanProgress(Texts.StageOrphans, 0.9));
            findings.AddRange(await Task.Run(() => _orphans.DetectAll(_apps), ct));
        }

        progress?.Report(new ScanProgress(Texts.StageDone, 1));
        return new ScanResult { Findings = findings, InstalledApps = _apps.Apps, Skipped = skipped };
    }

    public IReadOnlyList<string> HeuristicRoots() =>
        [_env.ProgramData, _user.LocalAppData, _user.RoamingAppData, _user.LocalLow];

    private List<Finding> HeuristicCandidates(List<string> rulePaths)
    {
        var list = new List<Finding>();
        foreach (var root in HeuristicRoots())
        {
            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(root).ToList(); }
            catch { continue; }

            foreach (var dir in dirs)
            {
                if (IsHeuristicCandidate(dir, rulePaths)) list.Add(BuildHeuristicFinding(dir));
            }
        }
        return list;
    }

    public Finding BuildHeuristicFinding(string dir)
    {
        var normalized = PathUtil.Normalize(dir);
        var name = Path.GetFileName(normalized);
        return new Finding
        {
            Id = "heur:" + normalized,
            Kind = FindingKind.Path,
            Title = new($"Carpeta sin programa: {name}", $"Folder without a program: {name}"),
            Explain = Texts.HeuristicExplain,
            Category = RuleCategory.Residue, Mode = RuleMode.Advanced, Risk = Risk.Review,
            RequiresAdmin = RequiresAdminFor(normalized),
            Paths = [normalized],
            Action = new RuleAction { Type = ActionType.DeleteFolder },
        };
    }

    /// <summary>Criterios de la heurística, compartidos con la revalidación del proceso elevado.</summary>
    public bool IsHeuristicCandidate(string dir, IReadOnlyList<string>? rulePaths = null)
    {
        var name = Path.GetFileName(dir);
        if (string.IsNullOrEmpty(name)) return false;
        var parent = Path.GetDirectoryName(PathUtil.Normalize(dir));
        if (parent is null || !HeuristicRoots().Any(r => PathUtil.AreSame(r, parent))) return false;
        if (ProtectedPaths.IsKnownSystemFolderName(name)) return false;
        if (_apps.LooksRelated(name)) return false;
        if (_protection.Check(dir) is not null) return false;
        try
        {
            if (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        }
        catch { return false; }

        rulePaths ??= _catalog.Rules.SelectMany(r => PathResolver.Resolve(r.Paths, _user)).ToList();
        return !rulePaths.Any(rp => PathUtil.IsInsideOrEqual(rp, dir) || PathUtil.IsInsideOrEqual(dir, rp));
    }
}
