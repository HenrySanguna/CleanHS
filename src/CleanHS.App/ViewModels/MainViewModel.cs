using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CleanHS.App.Localization;
using CleanHS.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Velopack;
using Velopack.Sources;

namespace CleanHS.App.ViewModels;

public enum AppState { Home, Scanning, Results, Running, Done }

public sealed partial class MainViewModel : ObservableObject
{
    public const string RepoUrl = "https://github.com/HenrySanguna/CleanHS";

    private static readonly RuleCategory[] GroupOrder = [RuleCategory.Residue, RuleCategory.Cache, RuleCategory.Large, RuleCategory.Orphan];

    private readonly Settings _settings = Settings.Load();
    private readonly List<FindingItemViewModel> _allItems = [];
    private readonly UpdateManager? _updates;
    private UpdateInfo? _pendingUpdate;
    private Scanner? _scanner;
    private CancellationTokenSource? _cts;
    private string? _lastLog;
    private bool _bulkSelecting;
    private readonly DispatcherTimer _openAppsTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _refreshingOpenApps;

    private static Loc L => Loc.Instance;

    public ObservableCollection<GroupViewModel> Groups { get; } = [];
    public ObservableCollection<ResultRow> Issues { get; } = [];

    [ObservableProperty] private AppState _state = AppState.Home;
    [ObservableProperty] private bool _isAdvanced;
    [ObservableProperty] private int _languageIndex;
    [ObservableProperty] private string _diskText = "";
    [ObservableProperty] private double _diskUsedPercent;
    [ObservableProperty] private string _modeHint = "";
    [ObservableProperty] private string _progressTitle = "";
    [ObservableProperty] private string _progressStage = "";
    [ObservableProperty] private string _progressDetail = "";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private string _foundText = "";
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private string _selectedText = "";
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private string _doneTitle = "";
    [ObservableProperty] private string _doneSummary = "";
    [ObservableProperty] private string _updateText = "";
    [ObservableProperty] private bool _updateReady;

    public bool CanUpdate { get; }
    public string VersionText => L.Format("version", typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "?");

    public MainViewModel()
    {
        if (_settings.Language is Language lang) L.Language = lang;
        _languageIndex = L.Language == Language.Es ? 0 : 1;
        _isAdvanced = _settings.Advanced;
        RefreshDisk();
        RefreshModeHint();
        _openAppsTimer.Tick += async (_, _) => await RefreshOpenAppsAsync();

        try
        {
            _updates = new UpdateManager(new GithubSource(RepoUrl, null, false));
            CanUpdate = _updates.IsInstalled;
        }
        catch { CanUpdate = false; }
    }

    // ───────────── Preferencias ─────────────

    partial void OnIsAdvancedChanged(bool value)
    {
        _settings.Advanced = value;
        _settings.Save();
        RefreshModeHint();
        if (State == AppState.Results) RebuildGroups();
    }

    partial void OnLanguageIndexChanged(int value)
    {
        L.Language = value == 0 ? Language.Es : Language.En;
        _settings.Language = L.Language;
        _settings.Save();
        RefreshDisk();
        RefreshModeHint();
        foreach (var g in Groups) g.RefreshTexts();
        UpdateTotals();
        OnPropertyChanged(nameof(VersionText));
    }

    private void RefreshModeHint() => ModeHint = L[IsAdvanced ? "mode_advanced_hint" : "mode_basic_hint"];

    private void RefreshDisk()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            var d = new DriveInfo(root);
            DiskText = L.Format("disk_free", Loc.Bytes(d.AvailableFreeSpace), Loc.Bytes(d.TotalSize), root.TrimEnd('\\'));
            DiskUsedPercent = 100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize;
        }
        catch { DiskText = ""; }
    }

    // ───────────── Escaneo ─────────────

    [RelayCommand]
    private async Task ScanAsync()
    {
        State = AppState.Scanning;
        ProgressTitle = L["scanning"];
        ProgressValue = 0;
        ProgressStage = Texts.StageRules.Get(L.Language);
        ProgressDetail = "";
        _cts = new CancellationTokenSource();
        var progress = new Progress<ScanProgress>(p =>
        {
            ProgressStage = p.Stage.Get(L.Language);
            ProgressDetail = p.Current ?? "";
            ProgressValue = p.Fraction * 100;
        });

        try
        {
            var token = _cts.Token;
            _scanner = await Task.Run(Scanner.CreateDefault, token);
            var result = await Task.Run(() => _scanner.ScanAsync(progress, token), token);
            _allItems.Clear();
            foreach (var f in result.Findings)
            {
                FindingItemViewModel? item = null;
                item = new FindingItemViewModel(f, false, OnSelectionChanged);
                _allItems.Add(item);
            }
            await RefreshOpenAppsAsync();
            _bulkSelecting = true;
            foreach (var i in _allItems) i.IsSelected = i.DefaultSelected;
            _bulkSelecting = false;
            RebuildGroups();
            State = AppState.Results;
        }
        catch (OperationCanceledException)
        {
            State = AppState.Home;
        }
        catch (Exception ex)
        {
            State = AppState.Home;
            await Dialogs.InfoAsync(L["error_title"], ex.Message);
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    private IEnumerable<FindingItemViewModel> VisibleItems => Groups.SelectMany(g => g.Items);

    private bool IsVisible(Finding f) => IsAdvanced || (f.Mode == RuleMode.Basic && f.Risk == Risk.Safe);

    private void RebuildGroups()
    {
        Groups.Clear();
        foreach (var cat in GroupOrder)
        {
            var items = _allItems
                .Where(i => i.Finding.Category == cat && IsVisible(i.Finding))
                .OrderByDescending(i => i.Finding.SizeBytes ?? -1)
                .ToList();
            if (items.Count > 0) Groups.Add(new GroupViewModel(cat, items));
        }
        UpdateTotals();
    }

    private void OnSelectionChanged()
    {
        if (!_bulkSelecting) UpdateTotals();
    }

    private void UpdateTotals()
    {
        var visible = VisibleItems.ToList();
        var selected = visible.Where(i => i.IsSelected).ToList();
        HasItems = visible.Count > 0;
        HasSelection = selected.Count > 0;
        FoundText = L.Format("results_found", Loc.Bytes(visible.Sum(i => i.Finding.SizeBytes ?? 0)));
        CountText = L.Format("results_count", visible.Count);
        SelectedText = L.Format("results_selected", Loc.Bytes(selected.Sum(i => i.Finding.SizeBytes ?? 0)), selected.Count);
    }

    partial void OnStateChanged(AppState value)
    {
        if (value == AppState.Results) _openAppsTimer.Start();
        else _openAppsTimer.Stop();
    }

    private async Task RefreshOpenAppsAsync()
    {
        if (_refreshingOpenApps || _allItems.Count == 0) return;
        _refreshingOpenApps = true;
        try
        {
            var findings = _allItems.Select(i => i.Finding).ToList();
            var blocked = await Task.Run(() =>
                RunningApps.Blocking(findings, ProcessRunner.RunningAmong(findings.SelectMany(f => f.BlockingProcesses))));
            var appOf = new Dictionary<Finding, AppToClose>();
            foreach (var b in blocked)
                foreach (var f in b.Findings) appOf.TryAdd(f, b.App);
            foreach (var i in _allItems) i.OpenApp = appOf.GetValueOrDefault(i.Finding);
        }
        finally
        {
            _refreshingOpenApps = false;
        }
    }

    [RelayCommand]
    private void SelectSafe()
    {
        _bulkSelecting = true;
        foreach (var i in VisibleItems) i.IsSelected = i.DefaultSelected;
        _bulkSelecting = false;
        UpdateTotals();
    }

    [RelayCommand]
    private void SelectNone()
    {
        _bulkSelecting = true;
        foreach (var i in VisibleItems) i.IsSelected = false;
        _bulkSelecting = false;
        UpdateTotals();
    }

    [RelayCommand]
    private void Back() => State = AppState.Home;

    // ───────────── Limpieza ─────────────

    [RelayCommand]
    private Task SimulateAsync() => RunAsync(simulate: true);

    [RelayCommand]
    private Task CleanAsync() => RunAsync(simulate: false);

    private async Task RunAsync(bool simulate)
    {
        if (_scanner is null) return;
        var selected = VisibleItems.Where(i => i.IsSelected).Select(i => i.Finding).ToList();
        if (selected.Count == 0) return;

        if (!simulate)
        {
            // Nunca cerramos programas por nuestra cuenta: se pide al usuario.
            while (true)
            {
                var running = ProcessRunner.RunningAmong(selected.SelectMany(f => f.BlockingProcesses));
                var blocked = RunningApps.Blocking(selected, running);
                if (blocked.Count == 0) break;

                var blockedFindings = blocked.SelectMany(b => b.Findings).ToHashSet();
                var ready = selected.Where(f => !blockedFindings.Contains(f)).ToList();
                var lang = L.Language;
                var entries = blocked.Select(b => new Dialogs.BlockingEntry(
                    b.App.Name.Get(lang),
                    b.App.HowToClose.Get(lang),
                    L.Format("blocking_affects", string.Join(", ", b.Findings.Select(f => f.Title.Get(lang)))))).ToList();
                var watched = blocked.SelectMany(b => b.Findings).ToList();
                var choice = await Dialogs.BlockingAsync(
                    L["blocking_title"],
                    L[ready.Count > 0 ? "blocking_text" : "blocking_text_all"],
                    L["blocking_waiting"],
                    L["blocking_closed"],
                    entries,
                    () => RunningApps.Blocking(watched, ProcessRunner.RunningAmong(watched.SelectMany(f => f.BlockingProcesses)))
                        .Select(b => b.App.Name.Get(lang)).ToList(),
                    ready.Count > 0 ? L.Format("blocking_skip", ready.Count) : null,
                    L["cancel"]);

                if (choice == Dialogs.BlockingChoice.Cancel) return;
                if (choice == Dialogs.BlockingChoice.SkipBlocked)
                {
                    selected = ready;
                    break;
                }
            }

            var text = L.Format("confirm_text", Loc.Bytes(selected.Sum(f => f.SizeBytes ?? 0)), selected.Count);
            if (selected.Any(f => f.RequiresAdmin)) text += Environment.NewLine + Environment.NewLine + L["confirm_admin"];
            if (!await Dialogs.ConfirmAsync(L["confirm_title"], text, L["confirm_ok"], L["cancel"])) return;
        }

        State = AppState.Running;
        ProgressTitle = L[simulate ? "simulating" : "running"];
        ProgressStage = "";
        ProgressDetail = "";
        ProgressValue = 0;

        var runner = new CleanupRunner(_scanner, L.Language);
        var progress = new Progress<RunProgress>(p =>
        {
            ProgressStage = p.Title;
            ProgressDetail = $"{p.Index + 1} / {p.Total}";
            ProgressValue = 100.0 * p.Index / Math.Max(1, p.Total);
        });

        try
        {
            var results = await runner.RunAsync(selected, simulate, progress);
            _lastLog = runner.LastLogPath;
            ShowDone(results, simulate);
        }
        catch (Exception ex)
        {
            State = AppState.Results;
            await Dialogs.InfoAsync(L["error_title"], ex.Message);
        }
    }

    private void ShowDone(IReadOnlyList<ExecutionResult> results, bool simulate)
    {
        var bytes = results.Sum(r => r.BytesFreed);
        DoneTitle = L.Format(simulate ? "done_simulated" : "done_freed", Loc.Bytes(bytes));
        var ok = results.Count(r => r.Status is ResultStatus.Done or ResultStatus.Simulated);
        var warn = results.Count(r => r.Status is ResultStatus.Partial or ResultStatus.Failed);
        var skipped = results.Count(r => r.Status == ResultStatus.Skipped);
        DoneSummary = L.Format("done_summary", ok, warn, skipped);

        Issues.Clear();
        foreach (var r in results.Where(r => r.Status is not (ResultStatus.Done or ResultStatus.Simulated) || !string.IsNullOrEmpty(r.Message) && r.Status != ResultStatus.Simulated))
        {
            var status = L[r.Status switch
            {
                ResultStatus.Partial => "status_partial",
                ResultStatus.Failed => "status_failed",
                ResultStatus.Skipped => "status_skipped",
                ResultStatus.Simulated => "status_simulated",
                _ => "status_done",
            }];
            Issues.Add(new ResultRow(r.Title, status, r.Message, r.Status == ResultStatus.Failed));
        }
        RefreshDisk();
        State = AppState.Done;
    }

    [RelayCommand]
    private void OpenLog()
    {
        if (_lastLog is null || !File.Exists(_lastLog)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_lastLog}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private Task NewScanAsync() => ScanAsync();

    // ───────────── Actualizaciones (solo instalada con el instalador) ─────────────

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        if (_updates is null) return;
        try
        {
            _pendingUpdate = await _updates.CheckForUpdatesAsync();
            UpdateReady = _pendingUpdate is not null;
            UpdateText = _pendingUpdate is null
                ? L["update_none"]
                : L.Format("update_available", _pendingUpdate.TargetFullRelease.Version.ToString());
        }
        catch (Exception ex)
        {
            UpdateText = L.Format("update_error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (_updates is null || _pendingUpdate is null) return;
        await _updates.DownloadUpdatesAsync(_pendingUpdate);
        _updates.ApplyUpdatesAndRestart(_pendingUpdate.TargetFullRelease);
    }
}
