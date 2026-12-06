using System.Collections.ObjectModel;
using CleanHS.App.Localization;
using CleanHS.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CleanHS.App.ViewModels;

public sealed partial class FindingItemViewModel : ObservableObject
{
    private readonly Action _onSelectionChanged;

    public Finding Finding { get; }

    [ObservableProperty]
    private bool _isSelected;

    public FindingItemViewModel(Finding finding, bool selected, Action onSelectionChanged)
    {
        Finding = finding;
        _isSelected = selected;
        _onSelectionChanged = onSelectionChanged;
    }

    partial void OnIsSelectedChanged(bool value) => _onSelectionChanged();

    private static Loc L => Loc.Instance;

    public string Title => Finding.Title.Get(L.Language);
    public string Explain => Finding.Explain.Get(L.Language);
    public string PathsText => Finding.Paths.Count switch
    {
        0 => "",
        1 => Finding.Paths[0],
        _ => $"{Finding.Paths[0]}  ·  {L.Format("paths_more", Finding.Paths.Count - 1)}",
    };
    public string PathsTooltip => Finding.Paths.Count == 0 ? Title : string.Join(Environment.NewLine, Finding.Paths);
    public bool HasPaths => Finding.Paths.Count > 0;
    public string SizeText => Finding.SizeIncomplete && Finding.SizeBytes is null or 0
        ? L["size_unknown"]
        : Loc.Bytes(Finding.SizeBytes) + (Finding.SizeIncomplete ? " *" : "");
    public bool IsSafe => Finding.Risk == Risk.Safe;
    public bool IsReview => !IsSafe;
    public string RiskText => L[IsSafe ? "risk_safe" : "risk_review"];
    public bool IsAdmin => Finding.RequiresAdmin;
    public string AdminText => L["admin"];
    public bool DefaultSelected => Finding.Risk == Risk.Safe && Finding.Category != RuleCategory.Large && OpenApp is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlocked), nameof(OpenText), nameof(OpenHint))]
    private AppToClose? _openApp;

    public bool IsBlocked => OpenApp is not null;
    public string OpenText => OpenApp is null ? "" : L.Format("open_badge", OpenApp.Name.Get(L.Language));
    public string OpenHint => OpenApp?.HowToClose.Get(L.Language) ?? "";

    public void RefreshTexts() => OnPropertyChanged(string.Empty);
}

public sealed partial class GroupViewModel : ObservableObject
{
    public RuleCategory Category { get; }
    public ObservableCollection<FindingItemViewModel> Items { get; }

    public GroupViewModel(RuleCategory category, IEnumerable<FindingItemViewModel> items)
    {
        Category = category;
        Items = new ObservableCollection<FindingItemViewModel>(items);
    }

    public string Title => Loc.Instance[Category switch
    {
        RuleCategory.Residue => "group_residue",
        RuleCategory.Cache => "group_cache",
        RuleCategory.Large => "group_large",
        _ => "group_orphan",
    }];

    public string TotalText => Loc.Bytes(Items.Sum(i => i.Finding.SizeBytes ?? 0));

    public void RefreshTexts()
    {
        OnPropertyChanged(string.Empty);
        foreach (var i in Items) i.RefreshTexts();
    }
}

public sealed record ResultRow(string Title, string Status, string Message, bool IsError);
