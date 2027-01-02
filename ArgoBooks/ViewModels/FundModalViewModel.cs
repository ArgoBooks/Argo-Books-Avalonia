using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The fund window: what a fund is for, the restriction a donor put on it, and what came in and went out of it this year.</summary>
public partial class FundModalViewModel(NonprofitChanges changes) : ViewModelBase
{
    private Fund? _editing;
    private string _snapshot = string.Empty;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _nameError = string.Empty;

    public IReadOnlyList<string> Kinds { get; } = ["Unrestricted".Translate(), "Restricted".Translate(), "Endowment".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRestricted), nameof(IsEndowment), nameof(KindHelp))]
    private int _kindIndex;

    public bool IsRestricted => KindIndex == (int)FundKind.Restricted;

    public bool IsEndowment => KindIndex == (int)FundKind.Endowment;

    public string KindHelp => (FundKind)KindIndex switch
    {
        FundKind.Restricted => "Money a donor or funder gave for one purpose. It can only be spent on that purpose.".Translate(),
        FundKind.Endowment => "Money a donor gave to be kept. Only the income it earns can be spent.".Translate(),
        _ => "Money the board can spend on anything the organization does.".Translate()
    };

    [ObservableProperty]
    private string _purpose = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _restrictedUntil;

    [ObservableProperty]
    private string _goalText = string.Empty;

    [ObservableProperty]
    private List<NamedOption> _incomeFunds = [];

    [ObservableProperty]
    private NamedOption? _incomeFund;

    [ObservableProperty]
    private string _openingText = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _openingDate;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private bool _hasActivity;

    [ObservableProperty]
    private string _activityTitle = string.Empty;

    [ObservableProperty]
    private string _activityOpening = string.Empty;

    [ObservableProperty]
    private string _activityOpeningLabel = string.Empty;

    [ObservableProperty]
    private string _activityIncome = string.Empty;

    [ObservableProperty]
    private string _activitySpent = string.Empty;

    [ObservableProperty]
    private string _activityClosing = string.Empty;

    /// <summary>Money moved in or out by transfers between funds, shown only in a year that has any.</summary>
    [ObservableProperty]
    private string _activityTransfers = string.Empty;

    [ObservableProperty]
    private bool _hasTransfers;

    [ObservableProperty]
    private string _grantsLine = string.Empty;

    [ObservableProperty]
    private string _goalLine = string.Empty;

    [ObservableProperty]
    private double _goalProgress;

    public void OpenNew()
    {
        _editing = null;
        Title = "Add fund".Translate();
        Fill(new Fund { Kind = FundKind.Restricted, OpeningDate = new DateTime(NonprofitPack.Today.Year, 1, 1) }, null);
        IsOpen = true;
    }

    public void OpenEdit(Fund fund, int year)
    {
        _editing = fund;
        Title = fund.Name;
        Fill(fund, year);
        IsOpen = true;
    }

    private void Fill(Fund fund, int? year)
    {
        var data = Data;
        Name = fund.Name;
        NameError = string.Empty;
        KindIndex = (int)fund.Kind;
        Purpose = fund.Purpose ?? string.Empty;
        RestrictedUntil = fund.RestrictedUntil is { } until ? new DateTimeOffset(until) : null;
        GoalText = fund.Goal?.ToString("0.00", CultureInfo.CurrentCulture) ?? string.Empty;
        OpeningText = fund.OpeningBalance.ToString("0.00", CultureInfo.CurrentCulture);
        OpeningDate = new DateTimeOffset(fund.OpeningDate);
        Notes = fund.Notes ?? string.Empty;

        IncomeFunds = data == null ? [] : NonprofitHubViewModel.BooksOf(data).Funds
            .Where(f => f.Id != fund.Id && f.Kind != FundKind.Endowment && !f.IsClosed)
            .Select(f => new NamedOption { Id = f.Id, Name = f.Name }).ToList();
        IncomeFund = IncomeFunds.FirstOrDefault(o => o.Id == fund.IncomeFundId) ?? IncomeFunds.FirstOrDefault();

        HasActivity = year.HasValue && data != null;
        if (year is { } y && data != null)
        {
            var ledger = new NonprofitLedger(data);
            var activity = ledger.Activity(fund, new DateTime(y, 1, 1), new DateTime(y, 12, 31));
            ActivityTitle = "{0} in this fund".TranslateFormat(y);
            ActivityOpeningLabel = "Start of {0}".TranslateFormat(y);
            ActivityOpening = CurrencyService.Format(activity.Opening);
            ActivityIncome = CurrencyService.Format(activity.Income);
            ActivitySpent = CurrencyService.Format(activity.Spent);
            ActivityClosing = CurrencyService.Format(activity.Closing);
            HasTransfers = activity.TransfersIn != 0 || activity.TransfersOut != 0;
            ActivityTransfers = CurrencyService.Format(activity.TransfersIn - activity.TransfersOut);
            var grants = ledger.Books.Grants.Where(g => g.FundId == fund.Id && g.Stage != GrantStage.Declined).Select(g => g.Name).ToList();
            GrantsLine = grants.Count == 0 ? string.Empty : "Grants for this fund: {0}".TranslateFormat(string.Join(", ", grants));
            GoalLine = fund.Goal is { } goal ? "{0} raised of the {1} goal".TranslateFormat(CurrencyService.Format(activity.Closing), CurrencyService.Format(goal)) : string.Empty;
            GoalProgress = fund.Goal is { } g2 && g2 > 0 ? (double)Math.Min(1m, activity.Closing / g2) * 100 : 0;
        }
        _snapshot = Snapshot();
    }

    private string Snapshot() => string.Join("|", Name, KindIndex, Purpose, RestrictedUntil, GoalText, IncomeFund?.Id, OpeningText, OpeningDate, Notes);

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (Snapshot() != _snapshot && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    [RelayCommand]
    private void Save()
    {
        if (Data is not { } data)
            return;
        NameError = string.IsNullOrWhiteSpace(Name) ? "Give the fund a name.".Translate() : string.Empty;
        if (NameError.Length > 0)
            return;

        var editingId = _editing?.Id;
        var name = Name.Trim();
        changes.Record(editingId == null ? $"Add fund '{name}'" : $"Edit fund '{name}'", NonprofitPart.Funds, () =>
        {
            var books = NonprofitHubViewModel.BooksOf(data);
            var fund = books.Funds.FirstOrDefault(f => f.Id == editingId) ?? new Fund { Id = NextId("FND-", books.Funds.Select(f => f.Id)) };
            fund.Name = name;
            fund.Kind = (FundKind)KindIndex;
            fund.Purpose = string.IsNullOrWhiteSpace(Purpose) ? null : Purpose.Trim();
            fund.RestrictedUntil = IsRestricted ? RestrictedUntil?.Date : null;
            fund.Goal = decimal.TryParse(GoalText, NumberStyles.Number, CultureInfo.CurrentCulture, out var goal) && goal > 0 ? goal : null;
            fund.IncomeFundId = IsEndowment ? IncomeFund?.Id : null;
            fund.OpeningBalance = decimal.TryParse(OpeningText, NumberStyles.Number, CultureInfo.CurrentCulture, out var opening) ? opening : 0;
            fund.OpeningDate = OpeningDate?.Date ?? new DateTime(NonprofitPack.Today.Year, 1, 1);
            fund.Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
            if (!books.Funds.Contains(fund))
                books.Funds.Add(fund);
        });
        IsOpen = false;
    }

    /// <summary>The next id in a series such as FND-001, past the highest one used.</summary>
    public static string NextId(string prefix, IEnumerable<string> used)
    {
        var highest = used.Select(id => id.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(id[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return prefix + (highest + 1).ToString("000", CultureInfo.InvariantCulture);
    }
}
