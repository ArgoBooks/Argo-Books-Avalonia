using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>A row of the search list; the list is flat so long groups virtualize, and each row knows its place in its card.</summary>
public abstract record SearchRow
{
    public bool IsFirst { get; init; }

    public bool IsLast { get; init; }

    public bool ShowDivider => !IsFirst;

    public CornerRadius Corners => new(IsFirst ? 16 : 0, IsFirst ? 16 : 0, IsLast ? 16 : 0, IsLast ? 16 : 0);
}

public sealed record SearchHeaderRow(string Title, bool CanClear) : SearchRow;

public sealed record SearchResultRow(SearchHit Hit) : SearchRow;

public sealed record SearchMoreRow(SearchKind Kind, string Text) : SearchRow;

public sealed record RecentSearchRow(string Text) : SearchRow;

/// <summary>Global search: one box across the books on this phone, results grouped by kind with the top three of each, and recent searches.</summary>
public sealed partial class SearchViewModel : BooksViewModel
{
    internal const string RecentPreference = "home.recent_searches";
    public const int RecentMax = 6;

    private readonly HashSet<SearchKind> _expanded = [];

    public SearchViewModel(string? query = null, IBooksHub? hub = null) : base(hub)
    {
        Query = query?.Trim() ?? string.Empty;
        Run();
    }

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>Headers, results and "See all" rows, or recent searches while the box is empty.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SearchRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<SearchGroup> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial bool ShowNothingFound { get; private set; }

    [ObservableProperty]
    public partial string NothingFoundTitle { get; private set; } = string.Empty;

    /// <summary>The words under the box before anything is typed and nothing was searched before.</summary>
    [ObservableProperty]
    public partial bool ShowHint { get; private set; }

    public IReadOnlyList<string> RecentSearches => LoadRecent();

    private static IPreferences? Preferences => MobileApp.HasPlatform ? MobileApp.Preferences : null;

    partial void OnQueryChanged(string value)
    {
        _expanded.Clear();
        Run();
    }

    protected override void OnBooksChanged() => Run();

    /// <summary>Keeps the query for next time, newest first, without repeats.</summary>
    public void Remember(string? query)
    {
        var text = query?.Trim();
        if (string.IsNullOrEmpty(text))
            return;
        var recent = LoadRecent().Where(r => !string.Equals(r, text, StringComparison.OrdinalIgnoreCase)).Prepend(text).Take(RecentMax);
        Preferences?.SetString(RecentPreference, string.Join('\n', recent));
        OnPropertyChanged(nameof(RecentSearches));
    }

    [RelayCommand]
    private void Open(SearchResultRow? row)
    {
        if (row is null)
            return;
        Remember(Query);
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Open(row.Hit.Route);
    }

    [RelayCommand]
    private void SeeAll(SearchMoreRow? row)
    {
        if (row is null)
            return;
        _expanded.Add(row.Kind);
        Build();
    }

    [RelayCommand]
    private void UseRecent(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            Query = text;
    }

    [RelayCommand]
    private void ClearRecent()
    {
        Preferences?.Remove(RecentPreference);
        OnPropertyChanged(nameof(RecentSearches));
        Run();
    }

    [RelayCommand]
    private void Submit() => Remember(Query);

    [RelayCommand]
    private void Cancel()
    {
        if (MobileApp.HasRoot)
            MobileApp.Navigator.CloseModal();
    }

    private void Run()
    {
        Groups = HomeSearch.Find(Snapshot, Pending, Query, DateOnly.FromDateTime(MobileApp.Clock.Now.LocalDateTime));
        Build();
    }

    private void Build()
    {
        var rows = new List<SearchRow>();
        var typed = !string.IsNullOrWhiteSpace(Query);
        if (!typed)
        {
            var recent = LoadRecent();
            if (recent.Count > 0)
            {
                rows.Add(new SearchHeaderRow("Recent searches".Translate(), CanClear: true));
                rows.AddRange(recent.Select((text, i) => new RecentSearchRow(text) { IsFirst = i == 0, IsLast = i == recent.Count - 1 }));
            }
            ShowHint = recent.Count == 0;
            ShowNothingFound = false;
            Rows = rows;
            return;
        }

        foreach (var group in Groups)
        {
            var shown = _expanded.Contains(group.Kind) ? group.Hits : group.Hits.Take(HomeSearch.TopCount).ToList();
            var more = group.Hits.Count > shown.Count;
            rows.Add(new SearchHeaderRow(group.Title, CanClear: false));
            rows.AddRange(shown.Select((hit, i) => new SearchResultRow(hit) { IsFirst = i == 0, IsLast = !more && i == shown.Count - 1 }));
            if (more)
                rows.Add(new SearchMoreRow(group.Kind, HomeSearch.SeeAllText(group.Kind, group.Hits.Count)) { IsLast = true });
        }
        ShowHint = false;
        ShowNothingFound = Groups.Count == 0;
        NothingFoundTitle = ShowNothingFound ? "Nothing matches \u201C{0}\u201D".TranslateFormat(Query.Trim()) : string.Empty;
        Rows = rows;
    }

    private static IReadOnlyList<string> LoadRecent() =>
        (Preferences?.GetString(RecentPreference) ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(RecentMax)
            .ToList();
}
