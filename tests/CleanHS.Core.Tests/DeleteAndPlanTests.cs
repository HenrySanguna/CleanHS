using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using CleanHS.Core;

namespace CleanHS.Core.Tests;

public class DeleteAndPlanTests
{
    private static void CreateJunction(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false };
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "no se pudo crear el junction de prueba");
    }

    [Fact]
    public void Delete_never_follows_a_junction()
    {
        using var t = new TempDir();
        var keep = t.File("importante", "fuera", "keep.txt");
        var victim = t.Dir("victima");
        t.File("basura", "victima", "basura.txt");
        CreateJunction(Path.Combine(victim, "enlace"), Path.GetDirectoryName(keep)!);

        var stats = SafeDelete.Run(victim, deleteRoot: true, simulate: false);

        Assert.Equal(0, stats.Errors);
        Assert.False(Directory.Exists(victim));
        Assert.True(File.Exists(keep), "el archivo al otro lado del junction no debe borrarse");
    }

    [Fact]
    public void Delete_refuses_a_path_reached_through_a_junction_in_the_middle()
    {
        using var t = new TempDir();
        var keep = t.File("important", "outside", "sub", "keep.txt");
        var via = Path.Combine(t.Root, "via");
        CreateJunction(via, Path.Combine(t.Root, "outside"));

        var stats = SafeDelete.Run(Path.Combine(via, "sub"), deleteRoot: true, simulate: false);

        Assert.True(File.Exists(keep), "the file behind the junction must survive");
        Assert.Equal(1, stats.Redirected);
        Assert.Equal(0, stats.Files);
    }

    [Fact]
    public void Delete_does_not_follow_a_folder_swapped_for_a_junction_mid_run()
    {
        using var t = new TempDir();
        var keep = t.File("important", "outside", "keep.txt");
        var outside = Path.GetDirectoryName(keep)!;
        var victim = t.Dir("victim");
        var sub = t.Dir("victim", "sub");
        t.File("x", "victim", "sub", "x.txt");

        void SwapForJunction(string p)
        {
            if (!PathUtil.AreSame(p, sub)) return;
            Directory.Delete(sub, recursive: true);
            CreateJunction(sub, outside);
        }

        var stats = SafeDelete.RunCore(victim, deleteRoot: true, simulate: false, null, null, default, SwapForJunction);

        Assert.True(File.Exists(keep), "the file behind the swapped junction must survive");
        Assert.Equal(0, stats.Errors);
    }

    [Fact]
    public void Delete_removes_read_only_files_and_folders()
    {
        using var t = new TempDir();
        var dir = t.Dir("ro");
        File.SetAttributes(t.File("x", "ro", "locked.txt"), FileAttributes.ReadOnly);
        File.SetAttributes(t.File("x", "ro", "sub", "locked.txt"), FileAttributes.ReadOnly);
        new DirectoryInfo(Path.Combine(dir, "sub")).Attributes |= FileAttributes.ReadOnly;

        var stats = SafeDelete.Run(dir, deleteRoot: true, simulate: false);

        Assert.Equal(0, stats.Errors);
        Assert.Equal(2, stats.Files);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public void Simulation_counts_but_deletes_nothing()
    {
        using var t = new TempDir();
        var dir = t.Dir("cache");
        t.File(new string('x', 1000), "cache", "a.bin");
        t.File(new string('x', 500), "cache", "sub", "b.bin");

        var stats = SafeDelete.Run(dir, deleteRoot: true, simulate: true);

        Assert.Equal(1500, stats.Bytes);
        Assert.Equal(2, stats.Files);
        Assert.True(File.Exists(Path.Combine(dir, "a.bin")));
    }

    [Fact]
    public void Emptying_respects_the_minimum_age()
    {
        using var t = new TempDir();
        var dir = t.Dir("temp");
        var old = t.File("viejo", "temp", "viejo.tmp");
        var recent = t.File("nuevo", "temp", "nuevo.tmp");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3));

        SafeDelete.Run(dir, deleteRoot: false, simulate: false, olderThanUtc: DateTime.UtcNow.AddHours(-24));

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(Directory.Exists(dir));
    }

    [Fact]
    public void Emptying_keeps_an_old_folder_that_holds_recent_files_deep_inside()
    {
        using var t = new TempDir();
        var dir = t.Dir("temp");
        var recent = t.File("nuevo", "temp", "a", "b", "nuevo.tmp");
        var cutoff = DateTime.UtcNow.AddHours(-24);
        Directory.SetLastWriteTimeUtc(Path.Combine(dir, "a", "b"), DateTime.UtcNow.AddDays(-3));
        Directory.SetLastWriteTimeUtc(Path.Combine(dir, "a"), DateTime.UtcNow.AddDays(-3));

        var stats = SafeDelete.Run(dir, deleteRoot: false, simulate: false, olderThanUtc: cutoff);

        Assert.True(File.Exists(recent));
        Assert.Equal(1, stats.Skipped);
        Assert.Equal(0, stats.Files);
    }

    [Fact]
    public void Emptying_deletes_an_old_folder_whose_whole_content_is_old()
    {
        using var t = new TempDir();
        var dir = t.Dir("temp");
        var old = DateTime.UtcNow.AddDays(-3);
        var file = t.File("viejo", "temp", "a", "b", "viejo.tmp");
        File.SetLastWriteTimeUtc(file, old);
        Directory.SetLastWriteTimeUtc(Path.Combine(dir, "a", "b"), old);
        Directory.SetLastWriteTimeUtc(Path.Combine(dir, "a"), old);

        var stats = SafeDelete.Run(dir, deleteRoot: false, simulate: false, olderThanUtc: DateTime.UtcNow.AddHours(-24));

        Assert.False(Directory.Exists(Path.Combine(dir, "a")));
        Assert.Equal(1, stats.Files);
        Assert.Equal(0, stats.Skipped);
    }

    [Fact]
    public void Emptying_keeps_an_old_folder_that_has_a_recently_created_subfolder()
    {
        using var t = new TempDir();
        var dir = t.Dir("temp");
        var file = t.File("viejo", "temp", "a", "viejo.tmp");
        t.Dir("temp", "a", "fresh");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));
        Directory.SetLastWriteTimeUtc(Path.Combine(dir, "a"), DateTime.UtcNow.AddDays(-3));

        var stats = SafeDelete.Run(dir, deleteRoot: false, simulate: false, olderThanUtc: DateTime.UtcNow.AddHours(-24));

        Assert.True(Directory.Exists(Path.Combine(dir, "a", "fresh")));
        Assert.Equal(1, stats.Skipped);
    }

    [Fact]
    public void Sizer_detects_git_repositories_and_skips_links()
    {
        using var t = new TempDir();
        var outside = t.Dir("grande");
        t.File(new string('x', 10_000), "grande", "big.bin");
        var dir = t.Dir("proyecto");
        t.Dir("proyecto", ".git");
        t.File("hola", "proyecto", "readme.txt");
        CreateJunction(Path.Combine(dir, "enlace"), outside);

        var size = FolderSizer.Measure(dir);

        Assert.True(size.HasGitDirectory);
        Assert.Equal(4, size.Bytes);
    }

    private static (Scanner Scanner, string NetBeans, string Windows) BuildSandbox(TempDir t)
    {
        var usersRoot = t.Dir("Users");
        var profile = t.Dir("Users", "test");
        var user = new UserContext(profile, t.Dir("Users", "test", "AppData", "Local"), t.Dir("Users", "test", "AppData", "Roaming"),
            t.Dir("Users", "test", "AppData", "Local", "Temp"));
        t.Dir("Users", "test", "AppData", "LocalLow");
        var netbeans = t.Dir("Users", "test", "AppData", "Local", "NetBeans");
        t.File("x", "Users", "test", "AppData", "Local", "NetBeans", "index.dat");
        var windows = t.Dir("Windows", "System32");
        var env = new FakeEnvironment
        {
            SystemDrive = t.Root, WindowsDir = Path.Combine(t.Root, "Windows"), UsersRoot = usersRoot,
            ProgramData = t.Dir("ProgramData"), ProgramFiles = t.Dir("Program Files"), ProgramFilesX86 = t.Dir("Program Files (x86)"),
        };
        var catalog = RuleCatalog.Parse("""
        { "version": 1, "rules": [
          { "id": "netbeans", "name": { "es": "NetBeans", "en": "NetBeans" }, "explain": { "es": "x", "en": "x" },
            "paths": ["%LOCALAPPDATA%\\NetBeans"], "category": "residue", "mode": "basic", "risk": "safe",
            "condition": { "appNotInstalled": ["NetBeans"] } } ] }
        """);
        var apps = Fixtures.Apps();
        var protection = ProtectedPaths.Build(user, apps, env);
        return (new Scanner(catalog, apps, protection, user, env, null), netbeans, windows);
    }

    [Fact]
    public async Task Unreadable_safe_finding_is_downgraded_to_review()
    {
        using var t = new TempDir();
        var (scanner, netbeans, _) = BuildSandbox(t);
        var locked = new DirectoryInfo(t.Dir("Users", "test", "AppData", "Local", "NetBeans", "locked"));
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var acl = locked.GetAccessControl();
        acl.AddAccessRule(deny);
        locked.SetAccessControl(acl);
        try
        {
            var result = await scanner.ScanAsync();

            var finding = Assert.Single(result.Findings, f => f.RuleId == "netbeans");
            Assert.True(finding.SizeIncomplete);
            Assert.Equal(Risk.Review, finding.Risk);
        }
        finally
        {
            acl.RemoveAccessRule(deny);
            locked.SetAccessControl(acl);
        }
    }

    [Fact]
    public async Task Readable_safe_finding_keeps_its_risk()
    {
        using var t = new TempDir();
        var (scanner, _, _) = BuildSandbox(t);

        var result = await scanner.ScanAsync();

        var finding = Assert.Single(result.Findings, f => f.RuleId == "netbeans");
        Assert.False(finding.SizeIncomplete);
        Assert.Equal(Risk.Safe, finding.Risk);
    }

    [Fact]
    public void Plan_validator_accepts_a_legit_item()
    {
        using var t = new TempDir();
        var (scanner, netbeans, _) = BuildSandbox(t);
        var (finding, error) = new PlanValidator(scanner).Validate(new PlanItem { RuleId = "netbeans", Kind = FindingKind.Path, Paths = [netbeans] });
        Assert.Null(error);
        Assert.NotNull(finding);
    }

    [Fact]
    public void Plan_validator_rejects_a_tampered_path()
    {
        using var t = new TempDir();
        var (scanner, _, windows) = BuildSandbox(t);
        var validator = new PlanValidator(scanner);

        var (f1, e1) = validator.Validate(new PlanItem { RuleId = "netbeans", Kind = FindingKind.Path, Paths = [windows] });
        Assert.Null(f1);
        Assert.Equal(Texts.NotInRule, e1);

        var (f2, e2) = validator.Validate(new PlanItem { RuleId = "no-existe", Kind = FindingKind.Path, Paths = [windows] });
        Assert.Null(f2);
        Assert.Equal(Texts.UnknownRule, e2);

        var (f3, e3) = validator.Validate(new PlanItem { RuleId = null, Kind = FindingKind.Path, Paths = [windows] });
        Assert.Null(f3);
        Assert.Equal(Texts.NotHeuristic, e3);
    }

    [Fact]
    public void Executor_reports_a_path_that_goes_through_a_link_and_deletes_nothing()
    {
        using var t = new TempDir();
        var (scanner, _, _) = BuildSandbox(t);
        var keep = t.File("important", "outside", "sub", "keep.txt");
        var via = Path.Combine(t.Root, "Users", "test", "AppData", "Local", "via");
        CreateJunction(via, Path.Combine(t.Root, "outside"));
        var finding = new Finding
        {
            Id = "linked", Kind = FindingKind.Path, Title = new("x", "x"), Explain = new("x", "x"), Paths = [Path.Combine(via, "sub")],
            Action = new RuleAction { Type = ActionType.DeleteFolder },
        };

        var result = new Executor(scanner.Protection, t.Dir("backup"), Language.Es).Execute(finding, simulate: false);

        Assert.True(File.Exists(keep));
        Assert.Equal(ResultStatus.Skipped, result.Status);
        Assert.Equal(0, result.BytesFreed);
        Assert.Contains(Texts.Redirected.Es, result.Message);
    }

    private sealed class FakeServices(params string[] running) : IServiceControl
    {
        public List<string> Calls { get; } = [];
        public bool IsRunning(string name) => running.Contains(name);
        public void Stop(string name) => Calls.Add("stop " + name);
        public void Start(string name) => Calls.Add("start " + name);
    }

    private static Finding EmptyWithServices(string path, params string[] services) => new()
    {
        Id = "svc-empty", Kind = FindingKind.Path, Title = new("x", "x"), Explain = new("x", "x"), Paths = [path],
        Action = new RuleAction { Type = ActionType.EmptyFolder, StopServices = services },
    };

    [Fact]
    public void Emptying_stops_and_restarts_only_the_services_that_were_running()
    {
        using var t = new TempDir();
        var (scanner, _, _) = BuildSandbox(t);
        var cache = t.Dir("Users", "test", "AppData", "Local", "Downloads2");
        var file = t.File("x", "Users", "test", "AppData", "Local", "Downloads2", "a.bin");
        var services = new FakeServices("bits");

        var result = new Executor(scanner.Protection, t.Dir("backup"), Language.Es, services)
            .Execute(EmptyWithServices(cache, "wuauserv", "bits"), simulate: false);

        Assert.Equal(["stop bits", "start bits"], services.Calls);
        Assert.False(File.Exists(file));
        Assert.Equal(ResultStatus.Done, result.Status);
    }

    [Fact]
    public void Emptying_touches_no_service_when_none_was_running_or_when_simulating()
    {
        using var t = new TempDir();
        var (scanner, _, _) = BuildSandbox(t);
        var cache = t.Dir("Users", "test", "AppData", "Local", "Downloads2");
        t.File("x", "Users", "test", "AppData", "Local", "Downloads2", "a.bin");

        var idle = new FakeServices();
        new Executor(scanner.Protection, t.Dir("backup"), Language.Es, idle)
            .Execute(EmptyWithServices(cache, "wuauserv", "bits"), simulate: false);
        var busy = new FakeServices("wuauserv", "bits");
        new Executor(scanner.Protection, t.Dir("backup"), Language.Es, busy)
            .Execute(EmptyWithServices(cache, "wuauserv", "bits"), simulate: true);

        Assert.Empty(idle.Calls);
        Assert.Empty(busy.Calls);
    }

    [Fact]
    public void Emptying_restarts_the_stopped_services_even_when_the_cleanup_fails()
    {
        using var t = new TempDir();
        var (scanner, _, _) = BuildSandbox(t);
        var cache = t.Dir("Users", "test", "AppData", "Local", "Downloads2");
        var locked = t.File("x", "Users", "test", "AppData", "Local", "Downloads2", "locked.bin");
        var services = new FakeServices("wuauserv", "bits");

        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = new Executor(scanner.Protection, t.Dir("backup"), Language.Es, services)
                .Execute(EmptyWithServices(cache, "wuauserv", "bits"), simulate: false);
            Assert.NotEqual(ResultStatus.Done, result.Status);
        }

        Assert.Equal(["stop wuauserv", "stop bits", "start bits", "start wuauserv"], services.Calls);
    }

    [Fact]
    public void Windows_service_control_reads_the_real_state_and_rejects_unsafe_names()
    {
        var control = new WindowsServiceControl();

        Assert.True(control.IsRunning("RpcSs"));
        Assert.False(control.IsRunning("CleanHS-no-such-service"));
        Assert.False(control.IsRunning("RpcSs' OR Name LIKE '%"));
    }

    [Fact]
    public void Executor_refuses_protected_paths_even_if_asked_directly()
    {
        using var t = new TempDir();
        var (scanner, _, windows) = BuildSandbox(t);
        var file = Path.Combine(windows, "kernel.dll");
        File.WriteAllText(file, "no tocar");
        var evil = new Finding
        {
            Id = "evil", Kind = FindingKind.Path, Title = new("x", "x"), Explain = new("x", "x"), Paths = [windows],
            Action = new RuleAction { Type = ActionType.DeleteFolder },
        };

        var result = new Executor(scanner.Protection, t.Dir("backup"), Language.Es).Execute(evil, simulate: false);

        Assert.True(File.Exists(file));
        Assert.Equal(0, result.BytesFreed);
    }
}
