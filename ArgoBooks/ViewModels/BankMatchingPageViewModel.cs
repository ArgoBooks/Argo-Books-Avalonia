using System.Collections.ObjectModel;
using ArgoBooks.Controls;
using ArgoBooks.Core;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Bank Matching page. Imports a bank statement (via the smart importer) and
/// matches each line against recorded expenses and revenue.
/// </summary>
public partial class BankMatchingPageViewModel : SortablePageViewModelBase
{
    private readonly BankMatchingService _matcher = new();
    private readonly BankMatchingOptions _options = new();
    private BankMatchingResult? _result;

    /// <summary>All bank line rows from the last match (unfiltered, unpaged).</summary>
    private readonly List<BankLineRow> _allRows = [];

    /// <summary>All unmatched book records from the last match (unfiltered).</summary>
    private List<BookRecordRef> _allMissing = [];

    public BankMatchingPageViewModel()
    {
        SortColumn = "Date";
        SortDirection = SortDirection.Descending;

        Reload();

        if (App.NavigationService != null)
            App.NavigationService.Navigated += OnNavigated;

        if (App.BankMatchingModalsViewModel != null)
        {
            App.BankMatchingModalsViewModel.CandidateChosen += OnCandidateChosen;
            App.BankMatchingModalsViewModel.FiltersApplied += OnFiltersApplied;
            App.BankMatchingModalsViewModel.FiltersCleared += OnFiltersCleared;
            App.BankMatchingModalsViewModel.MissingFiltersApplied += OnMissingFiltersApplied;
            App.BankMatchingModalsViewModel.MissingFiltersCleared += OnMissingFiltersCleared;
        }
    }

    /// <summary>
    /// Unsubscribes from the events wired up in the constructor so the VM isn't kept alive (and
    /// reacting) after a company switch.
    /// </summary>
    public override void Cleanup()
    {
        base.Cleanup();
        if (App.NavigationService != null)
            App.NavigationService.Navigated -= OnNavigated;
        if (App.BankMatchingModalsViewModel != null)
        {
            App.BankMatchingModalsViewModel.CandidateChosen -= OnCandidateChosen;
            App.BankMatchingModalsViewModel.FiltersApplied -= OnFiltersApplied;
            App.BankMatchingModalsViewModel.FiltersCleared -= OnFiltersCleared;
            App.BankMatchingModalsViewModel.MissingFiltersApplied -= OnMissingFiltersApplied;
            App.BankMatchingModalsViewModel.MissingFiltersCleared -= OnMissingFiltersCleared;
        }
    }

    protected override void OnLanguageChanged(object? sender, LanguageChangedEventArgs e)
    {
        OnPropertyChanged(nameof(LinesIntroText));
        ShowCoverage();
        foreach (var row in _allRows)
            row.Refresh(null);
        base.OnLanguageChanged(sender, e);
    }

    private void OnNavigated(object? sender, NavigationEventArgs e)
    {
        if (e.PageName == PageNames.BankMatching)
        {
            Reload();
            _ = QontoFeedSchedule.SyncOnOpenAsync();
        }
    }

    private void OnCandidateChosen(object? sender, BankMatchChosenEventArgs e)
    {
        var row = _allRows.FirstOrDefault(r => r.Line.Id == e.LineId);
        if (row != null)
            ConfirmCandidate(row, e.Candidate);
    }

    #region State

    /// <summary>Bank line rows for the current page.</summary>
    public ObservableCollection<BankLineRow> Lines { get; } = [];

    /// <summary>Book records that no bank line matched (possibly missing from the statement).</summary>
    public ObservableCollection<BookRecordRef> UnmatchedBookRecords { get; } = [];

    /// <summary>Resizable column widths for the bank lines table.</summary>
    public Controls.ColumnWidths.BankLinesTableColumnWidths BankLineColumns { get; } = new();

    /// <summary>Resizable column widths for the missing-records table.</summary>
    public Controls.ColumnWidths.MissingRecordsTableColumnWidths MissingColumns { get; } = new();

    [ObservableProperty]
    private bool _hasSession;

    /// <summary>"Statements imported up to Oct 31", so the month still to import is plain at a glance.</summary>
    [ObservableProperty]
    private string _importedUpToText = string.Empty;

    [ObservableProperty]
    private int _matchedCount;

    /// <summary>Total absolute difference between matched bank lines and the records they match.</summary>
    [ObservableProperty]
    private string _matchedDifferenceDisplay = CurrencyService.Format(0m);

    [ObservableProperty]
    private int _unmatchedLineCount;

    [ObservableProperty]
    private int _unmatchedBookCount;

    /// <summary>All accounts, each connected bank account, and the statement files, when there is more than one to choose from.</summary>
    public ObservableCollection<BankAccountOption> Accounts { get; } = [];

    [ObservableProperty]
    private BankAccountOption? _selectedAccount;

    public bool HasAccounts => Accounts.Count > 2;

    /// <summary>The line above the bank lines, naming the connected account when one is chosen.</summary>
    public string LinesIntroText => SelectedAccount switch
    {
        { Provider: { } provider, LastSync: null, StatementUpTo: not null } account =>
            "Lines from {0}, imported from your {1} statements. Match each one to a recorded transaction, or ignore lines you do not need to track.".TranslateFormat(account.Name, provider),
        { Provider: { } provider } account =>
            "Lines from {0}, synced from {1}. Match each one to a recorded transaction, or ignore lines you do not need to track.".TranslateFormat(account.Name, provider),
        _ => "Lines from your imported bank statement(s). Match each one to a recorded transaction, or ignore lines you do not need to track.".Translate()
    };

    private bool _loadingAccounts;

    partial void OnSelectedAccountChanged(BankAccountOption? value)
    {
        OnPropertyChanged(nameof(LinesIntroText));
        if (_loadingAccounts)
            return;
        ShowCoverage();
        RunMatchingAndRebuild();
    }

    #endregion

    #region Search, filter, tabs

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value)
        => DebounceSearch(() =>
        {
            CurrentPage = 1;
            ApplyFiltersAndPaginate();
        });

    // Bank-lines filter state (set from the filter modal).
    [ObservableProperty]
    private DateTime? _filterStartDate;

    [ObservableProperty]
    private DateTime? _filterEndDate;

    [ObservableProperty]
    private string _filterStatus = "All";

    // Missing-records search/filter/sort/pagination state (independent of the bank lines table).
    [ObservableProperty]
    private string? _missingSearchQuery;

    partial void OnMissingSearchQueryChanged(string? value)
    {
        MissingCurrentPage = 1;
        RefreshMissing();
    }

    [ObservableProperty]
    private DateTime? _missingFilterStartDate;

    [ObservableProperty]
    private DateTime? _missingFilterEndDate;

    [ObservableProperty]
    private string _missingFilterType = "All";

    [ObservableProperty]
    private int _missingFilterCount;

    [ObservableProperty]
    private string _missingSortColumn = "Date";

    [ObservableProperty]
    private SortDirection _missingSortDirection = SortDirection.Descending;

    [ObservableProperty]
    private int _missingCurrentPage = 1;

    [ObservableProperty]
    private int _missingTotalPages = 1;

    [ObservableProperty]
    private int _missingPageSize = 10;

    [ObservableProperty]
    private string _missingPaginationText = "0 records";

    partial void OnMissingCurrentPageChanged(int value) => RefreshMissing();

    partial void OnMissingPageSizeChanged(int value)
    {
        MissingCurrentPage = 1;
        RefreshMissing();
    }

    /// <summary>0 = Bank lines, 1 = Missing from statement.</summary>
    [ObservableProperty]
    private int _selectedTabIndex;

    public bool IsLinesTab => SelectedTabIndex == 0;
    public bool IsMissingTab => SelectedTabIndex == 1;

    partial void OnSelectedTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsLinesTab));
        OnPropertyChanged(nameof(IsMissingTab));
    }

    #endregion

    #region Calendar (by-month overview)

    /// <summary>Month overview of the bank statement lines (matched/resolved vs total per month).</summary>
    public MonthlyMatchCalendar LinesCalendar { get; } = new("No bank lines".Translate());

    /// <summary>Month overview of the recorded books (matched to a bank line vs total per month).</summary>
    public MonthlyMatchCalendar MissingCalendar { get; } = new("No records".Translate());

    /// <summary>When true, the Bank lines tab shows the month calendar instead of the table.</summary>
    [ObservableProperty]
    private bool _linesShowCalendar;

    /// <summary>When true, the Missing tab shows the month calendar instead of the table.</summary>
    [ObservableProperty]
    private bool _missingShowCalendar;

    [RelayCommand]
    private void ShowLinesList() => LinesShowCalendar = false;

    [RelayCommand]
    private void ShowLinesCalendar() => LinesShowCalendar = true;

    [RelayCommand]
    private void ShowMissingList() => MissingShowCalendar = false;

    [RelayCommand]
    private void ShowMissingCalendar() => MissingShowCalendar = true;

    /// <summary>Rebuilds both month calendars from the current lines and live book-record match flags.</summary>
    private void RefreshCalendars()
    {
        LinesCalendar.SetItems(_allRows
            .Select(r => new MonthMatchItem(
                r.Line.Date,
                r.Line.MatchStatus is BankLineMatchStatus.Matched or BankLineMatchStatus.Ignored))
            .ToList());

        var data = App.CompanyManager?.CompanyData;
        var bookItems = data == null
            ? new List<MonthMatchItem>()
            : _matcher.GetBookRecordsWithStatus(data, _options)
                .Select(x => new MonthMatchItem(x.Record.Date, x.IsMatched))
                .ToList();
        MissingCalendar.SetItems(bookItems);
    }

    #endregion

    #region Loading and matching

    /// <summary>Reloads from all imported sessions (lines accumulate across imports) and matches.</summary>
    public void Reload()
    {
        var data = App.CompanyManager?.CompanyData;
        OnPropertyChanged(nameof(HasLoans));
        if (data == null || data.BankImportSessions.Count == 0)
        {
            _result = null;
            HasSession = false;
            _allRows.Clear();
            _allMissing = [];
            Lines.Clear();
            UnmatchedBookRecords.Clear();
            LinesCalendar.SetItems([]);
            MissingCalendar.SetItems([]);
            ResetCounts();
            return;
        }

        HasSession = true;
        LoadAccounts(data);
        ShowCoverage();
        RunMatchingAndRebuild();
    }

    /// <summary>Lists the connected bank accounts, keeping the one chosen before when it is still there.</summary>
    private void LoadAccounts(CompanyData data)
    {
        _loadingAccounts = true;
        var chosen = SelectedAccount?.Id;
        Accounts.Clear();
        Accounts.Add(new BankAccountOption(null, "All accounts".Translate(), null, null, null));
        var feeds = FeedsRelease.Ready
            ? new[] { ("Wise", "wise", data.Settings.Integrations.Wise), ("Qonto", "qonto", data.Settings.Integrations.Qonto) }
            : [];
        foreach (var (provider, prefix, feed) in feeds)
        {
            foreach (var account in feed.Accounts.Where(a => a.Included))
            {
                var id = prefix + ":" + account.Id;
                if (data.BankImportSessions.Any(s => s.FeedAccountId == id))
                    Accounts.Add(new BankAccountOption(id, account.Name, account.Currency, provider, account.LastSyncTime ?? feed.LastSyncTime,
                        account.StatementUpTo));
            }
        }
        if (data.BankImportSessions.Any(s => s.FeedAccountId == null))
            Accounts.Add(new BankAccountOption(BankAccountOption.FilesId, "Imported statements".Translate(), null, null, null));
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == chosen) ?? Accounts[0];
        OnPropertyChanged(nameof(HasAccounts));
        _loadingAccounts = false;
    }

    /// <summary>"Statements imported up to Oct 31", or when the chosen connected account last synced.</summary>
    private void ShowCoverage()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null)
            return;
        if (SelectedAccount is { Provider: { } provider, LastSync: { } synced })
        {
            ImportedUpToText = "Synced from {0} on {1} at {2}".TranslateFormat(provider, DateFormatService.Format(synced),
                synced.ToString(TimeZoneService.Is24HourFormat ? "HH:mm" : "h:mm tt"));
            return;
        }
        if (SelectedAccount is { Provider: { } fileProvider, StatementUpTo: { } upTo })
        {
            ImportedUpToText = "{0} statement imported up to {1}".TranslateFormat(fileProvider, DateFormatService.Format(upTo));
            return;
        }
        ImportedUpToText = BankImportReminder.Coverage(data) is { } coverage
            ? "Statements imported up to {0}".TranslateFormat(DateFormatService.Format(coverage.UpTo))
            : string.Empty;
    }

    private bool InSelectedAccount(BankImportSession session) => SelectedAccount?.Id switch
    {
        null => true,
        BankAccountOption.FilesId => session.FeedAccountId == null,
        var id => session.FeedAccountId == id
    };

    /// <summary>The currency a book record is kept in, so an account in euros looks only at records in euros.</summary>
    private static string RecordCurrency(CompanyData data, BookRecordRef record) => record.Currency ?? data.Settings.Localization.Currency;

    private void RunMatchingAndRebuild()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        var allLines = data.BankImportSessions.Where(InSelectedAccount).SelectMany(s => s.Lines).ToList();
        _result = _matcher.MatchDeterministic(allLines, data, _options);
        _candidatesByLineId = _result.CandidatesByLineId;

        var feedAccountOf = data.BankImportSessions.Where(s => s.FeedAccountId != null)
            .SelectMany(s => s.Lines.Select(l => (Line: l, s.FeedAccountId)))
            .DistinctBy(p => p.Line)
            .ToDictionary(p => p.Line, p => p.FeedAccountId);
        _allRows.Clear();
        foreach (var line in _result.Lines)
        {
            var top = ResolveTopCandidate(line)
                      ?? (line.MatchStatus == BankLineMatchStatus.Matched ? BuildMatchedCandidate(line) : null);
            _allRows.Add(new BankLineRow(line, top) { FeedAccountId = feedAccountOf.GetValueOrDefault(line) });
        }

        _allMissing = SelectedAccount?.Currency is { } currency
            ? _result.UnmatchedBookRecords.Where(r => RecordCurrency(data, r) == currency).ToList()
            : _result.UnmatchedBookRecords;
        UnmatchedBookCount = _allMissing.Count;
        RefreshMissing();

        RecomputeCounts();
        RefreshCalendars();
        ApplyFiltersAndPaginate();
    }

    /// <summary>Applies the missing-tab search/filter/sort and pagination to produce the visible records.</summary>
    private void RefreshMissing()
    {
        IEnumerable<BookRecordRef> query = _allMissing;

        if (MissingFilterType != "All")
            query = query.Where(r => BankMatchCandidate.TypeName(r.Type) == MissingFilterType);

        if (MissingFilterStartDate.HasValue)
            query = query.Where(r => r.Date == DateTime.MinValue || r.Date.Date >= MissingFilterStartDate.Value.Date);
        if (MissingFilterEndDate.HasValue)
            query = query.Where(r => r.Date == DateTime.MinValue || r.Date.Date <= MissingFilterEndDate.Value.Date);

        if (!string.IsNullOrWhiteSpace(MissingSearchQuery))
        {
            var q = MissingSearchQuery.Trim();
            query = query.Where(r =>
                r.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                CurrencyService.Format(r.Amount).Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Type.ToString().Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = query.ToList().ApplySort(
            MissingSortColumn,
            MissingSortDirection,
            new Dictionary<string, Func<BookRecordRef, object?>>
            {
                ["Date"] = r => r.Date,
                ["Description"] = r => r.Description,
                ["Amount"] = r => r.Amount
            },
            r => r.Date);

        var totalCount = filtered.Count;
        MissingTotalPages = PaginationMath.TotalPages(totalCount, MissingPageSize);
        MissingCurrentPage = PaginationMath.ClampPage(MissingCurrentPage, MissingTotalPages);
        MissingPaginationText = PaginationTextHelper.FormatPaginationText(totalCount, MissingCurrentPage, MissingPageSize, MissingTotalPages, "record");

        UnmatchedBookRecords.Clear();
        foreach (var r in PaginationMath.Slice(filtered, MissingCurrentPage, MissingPageSize))
            UnmatchedBookRecords.Add(r);
    }

    /// <inheritdoc />
    protected override void OnSortOrPageChanged() => ApplyFiltersAndPaginate();

    /// <summary>Applies search/filter, sorting and pagination to produce the visible page of rows.</summary>
    private void ApplyFiltersAndPaginate()
    {
        IEnumerable<BankLineRow> query = _allRows;

        if (FilterStatus != "All")
            query = query.Where(r => StatusName(r.Line.MatchStatus) == FilterStatus);

        if (FilterStartDate.HasValue)
            query = query.Where(r => r.Line.Date == DateTime.MinValue || r.Line.Date.Date >= FilterStartDate.Value.Date);
        if (FilterEndDate.HasValue)
            query = query.Where(r => r.Line.Date == DateTime.MinValue || r.Line.Date.Date <= FilterEndDate.Value.Date);

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            var q = SearchQuery.Trim();
            query = query.Where(r =>
                r.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.MatchedDisplay.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.AmountDisplay.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Line.RawReference.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = query.ToList().ApplySort(
            SortColumn,
            SortDirection,
            new Dictionary<string, Func<BankLineRow, object?>>
            {
                ["Date"] = r => r.Line.Date,
                ["Description"] = r => r.Description,
                ["Amount"] = r => r.Line.Amount,
                ["Status"] = r => StatusName(r.Line.MatchStatus)
            },
            r => r.Line.Date);

        var pageRows = Paginate(filtered, "line");

        Lines.Clear();
        foreach (var row in pageRows)
            Lines.Add(row);
    }

    private Dictionary<string, List<BankMatchCandidate>> _candidatesByLineId = [];

    private BankMatchCandidate? ResolveTopCandidate(BankStatementLine line) =>
        _candidatesByLineId.TryGetValue(line.Id, out var list) ? list.FirstOrDefault() : null;

    private static string StatusName(BankLineMatchStatus status) => status switch
    {
        BankLineMatchStatus.Matched => "Matched",
        BankLineMatchStatus.Suggested => "Suggested",
        BankLineMatchStatus.Ignored => "Ignored",
        _ => "Unmatched"
    };

    /// <summary>
    /// Builds a display candidate for an already-matched line by looking up its record in the
    /// company data (used for auto-matches, which aren't in the candidate map).
    /// </summary>
    private BankMatchCandidate? BuildMatchedCandidate(BankStatementLine line)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || line.MatchedRecordType is not { } type || line.MatchedRecordId is not { } id)
            return null;

        var desc = type switch
        {
            BookRecordType.Expense => data.Expenses.FirstOrDefault(e => e.Id == id)?.Description,
            BookRecordType.Revenue => data.Revenues.FirstOrDefault(r => r.Id == id)?.Description,
            BookRecordType.Invoice => data.Invoices.FirstOrDefault(i => i.Id == id)?.InvoiceNumber,
            BookRecordType.Payment => PaymentGroups.Parts(data, id) is { Count: > 0 } parts ? DescribePayment(data, parts) : null,
            BookRecordType.SalesTaxFiling => data.SalesTaxFilings.FirstOrDefault(f => f.Id == id) is { } filing
                ? SalesTaxPeriods.Describe(filing)
                : null,
            BookRecordType.OwnerMoney => data.OwnerMoney.FirstOrDefault(o => o.Id == id)?.Description,
            BookRecordType.Loan => data.LoanEntries.FirstOrDefault(l => l.Id == id) is { } loanEntry
                ? (string.IsNullOrWhiteSpace(loanEntry.Description)
                    ? data.Loans.FirstOrDefault(l => l.Id == loanEntry.LoanId)?.Name ?? string.Empty
                    : loanEntry.Description)
                : null,
            _ => null
        };
        if (desc == null) return null;

        return new BankMatchCandidate
        {
            LineId = line.Id,
            RecordType = type,
            RecordId = id,
            RecordDescription = string.IsNullOrWhiteSpace(desc) ? id : desc,
            RecordAmount = line.Amount,
            Confidence = line.MatchConfidence
        };
    }

    // Core's group description is English, so the several-invoices form is built here to be translated.
    private static string? DescribePayment(CompanyData data, List<Payment> parts)
    {
        if (parts.Count == 1)
            return string.IsNullOrWhiteSpace(parts[0].Notes) ? parts[0].ReferenceNumber : parts[0].Notes;

        var numbers = parts.Select(p => data.Invoices.FirstOrDefault(i => i.Id == p.InvoiceId)?.InvoiceNumber is { Length: > 0 } n ? n : p.InvoiceId);
        return "Payment for {0}".TranslateFormat(string.Join(", ", numbers));
    }

    private void ResetCounts()
    {
        MatchedCount = UnmatchedLineCount = UnmatchedBookCount = 0;
        MatchedDifferenceDisplay = CurrencyService.Format(0m);
        PaginationText = PaginationTextHelper.FormatPaginationText(0, 1, PageSize, 1, "line");
    }

    private void RecomputeCounts()
    {
        MatchedCount = _allRows.Count(r => r.Line.MatchStatus == BankLineMatchStatus.Matched);
        UnmatchedLineCount = _allRows.Count(r => r.Line.MatchStatus == BankLineMatchStatus.Unmatched);

        // Total absolute gap between matched bank lines and the records they're matched to.
        // Exact (auto) matches contribute 0; manual matches to a different amount show up here.
        decimal difference = 0m;
        foreach (var row in _allRows.Where(r => r.Line.MatchStatus == BankLineMatchStatus.Matched))
        {
            var recordAmount = MatchedRecordAmount(row.Line);
            if (recordAmount.HasValue)
                difference += Math.Abs(row.Line.Amount - recordAmount.Value);
        }
        MatchedDifferenceDisplay = SelectedAccount?.Currency is { } currency
            ? Core.Models.Common.CurrencyInfo.GetByCode(currency).Format(difference)
            : CurrencyService.Format(difference);
    }

    /// <summary>Returns the matched record's amount aligned to bank sign convention, or null.</summary>
    private decimal? MatchedRecordAmount(BankStatementLine line)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || line.MatchedRecordType is not { } type || line.MatchedRecordId is not { } id)
            return null;

        return type switch
        {
            BookRecordType.Expense => data.Expenses.FirstOrDefault(e => e.Id == id) is { } e ? -e.Total : null,
            BookRecordType.Revenue => data.Revenues.FirstOrDefault(r => r.Id == id) is { } r ? r.Total : null,
            BookRecordType.Invoice => data.Invoices.FirstOrDefault(i => i.Id == id) is { } inv ? inv.Total : null,
            BookRecordType.Payment => PaymentGroups.Parts(data, id) is { Count: > 0 } parts ? parts.Sum(p => p.Amount) : null,
            BookRecordType.SalesTaxFiling => data.SalesTaxFilings.FirstOrDefault(f => f.Id == id) is { } f ? -f.Amount : null,
            BookRecordType.OwnerMoney => data.OwnerMoney.FirstOrDefault(o => o.Id == id) is { } o ? o.SignedAmount : null,
            BookRecordType.Loan => data.LoanEntries.FirstOrDefault(l => l.Id == id) is { } le
                ? le.Kind == LoanEntryKind.Borrowed ? le.Amount : -le.Amount
                : null,
            _ => null
        };
    }

    #endregion

    #region Commands

    [RelayCommand]
    private void ImportStatement() => ImportRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenFilterModal() =>
        App.BankMatchingModalsViewModel?.OpenFilterModal(FilterStartDate, FilterEndDate, FilterStatus);

    private void OnFiltersApplied(object? sender, BankFilterAppliedEventArgs e)
    {
        FilterStartDate = e.StartDate?.DateTime;
        FilterEndDate = e.EndDate?.DateTime;
        FilterStatus = e.Status;
        ActiveFilterCount = App.BankMatchingModalsViewModel?.ActiveFilterCount ?? 0;
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    protected override void ClearTableFilters() => App.BankMatchingModalsViewModel?.ClearFiltersCommand.Execute(null);

    private void OnFiltersCleared(object? sender, EventArgs e)
    {
        ActiveFilterCount = 0;
        FilterStartDate = null;
        FilterEndDate = null;
        FilterStatus = "All";
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    [RelayCommand]
    private void OpenMissingFilterModal() =>
        App.BankMatchingModalsViewModel?.OpenMissingFilterModal(MissingFilterStartDate, MissingFilterEndDate, MissingFilterType);

    private void OnMissingFiltersApplied(object? sender, MissingFilterAppliedEventArgs e)
    {
        MissingFilterStartDate = e.StartDate?.DateTime;
        MissingFilterEndDate = e.EndDate?.DateTime;
        MissingFilterType = e.Type;
        MissingFilterCount = App.BankMatchingModalsViewModel?.MissingActiveFilterCount ?? 0;
        MissingCurrentPage = 1;
        RefreshMissing();
    }

    [RelayCommand]
    private void ClearMissingTableFilters() => App.BankMatchingModalsViewModel?.ClearMissingFiltersCommand.Execute(null);

    private void OnMissingFiltersCleared(object? sender, EventArgs e)
    {
        MissingFilterCount = 0;
        MissingFilterStartDate = null;
        MissingFilterEndDate = null;
        MissingFilterType = "All";
        MissingCurrentPage = 1;
        RefreshMissing();
    }

    /// <summary>Sorts the missing-records table by a column (toggles direction on repeat clicks).</summary>
    [RelayCommand]
    private void MissingSortBy(string? column)
    {
        if (string.IsNullOrEmpty(column)) return;

        if (MissingSortColumn == column)
        {
            MissingSortDirection = MissingSortDirection switch
            {
                SortDirection.None => SortDirection.Ascending,
                SortDirection.Ascending => SortDirection.Descending,
                SortDirection.Descending => SortDirection.None,
                _ => SortDirection.Ascending
            };
        }
        else
        {
            MissingSortColumn = column;
            MissingSortDirection = SortDirection.Ascending;
        }

        MissingCurrentPage = 1;
        RefreshMissing();
    }

    [RelayCommand]
    private void MissingGoToPreviousPage()
    {
        if (MissingCurrentPage > 1) MissingCurrentPage--;
    }

    [RelayCommand]
    private void MissingGoToNextPage()
    {
        if (MissingCurrentPage < MissingTotalPages) MissingCurrentPage++;
    }

    [RelayCommand]
    private void MissingGoToPage(int page)
    {
        if (page >= 1 && page <= MissingTotalPages && page != MissingCurrentPage)
            MissingCurrentPage = page;
    }

    [RelayCommand]
    private void AcceptSuggestion(BankLineRow? row)
    {
        if (row?.TopCandidate == null) return;
        ConfirmCandidate(row, row.TopCandidate);
    }

    /// <summary>Marks a line as ignored (e.g., internal transfer). Tracked in undo/redo.</summary>
    [RelayCommand]
    private void IgnoreLine(BankLineRow? row)
    {
        if (row == null) return;
        var line = row.Line;
        var status = line.MatchStatus;
        SetLineIgnored(line);
        NoteLineStatus(line, status);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Ignore bank line".Translate(),
            () => SetLineRestored(line),
            () => SetLineIgnored(line)));
        App.CompanyManager?.MarkAsChanged();

        var session = App.CompanyManager?.CompanyData?.BankImportSessions.FirstOrDefault(s => s.Lines.Contains(line));
        if (session != null)
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportedLineIgnored, ImportTracking.ForStatementFile(session.SourceFileName));
    }

    /// <summary>Restores a previously ignored line, recomputing its candidate matches. Tracked in undo/redo.</summary>
    [RelayCommand]
    private void RestoreLine(BankLineRow? row)
    {
        if (row == null) return;
        var line = row.Line;
        var status = line.MatchStatus;
        SetLineRestored(line);
        NoteLineStatus(line, status);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Restore bank line".Translate(),
            () => SetLineIgnored(line),
            () => SetLineRestored(line)));
        App.CompanyManager?.MarkAsChanged();
    }

    private static void NoteLineStatus(BankStatementLine line, BankLineMatchStatus before) =>
        HistoryFields.Note(HistoryFields.ForEach([(line.Description.Trim() is { Length: > 0 } name ? name : "Bank line", HistoryFields.OneChange("Status", HistoryFields.Words(before), HistoryFields.Words(line.MatchStatus)))]));

    /// <summary>Unlinks a confirmed match, clearing the flag on the book record. Tracked in undo/redo.</summary>
    [RelayCommand]
    private void UnlinkMatch(BankLineRow? row)
    {
        var data = App.CompanyManager?.CompanyData;
        if (row == null || data == null) return;
        var line = row.Line;

        var before = CaptureMatchState(line);
        var bills = CaptureBills(data, (line.MatchedRecordType, line.MatchedRecordId));
        _matcher.UnlinkMatch(line, data);
        var after = CaptureMatchState(line);

        NoteBills(bills);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Unlink bank match".Translate(),
            () => { RestoreMatchState(line, before, data); RefreshAfterMatchChange(line); },
            () => { RestoreMatchState(line, after, data); RefreshAfterMatchChange(line); }));

        RefreshAfterMatchChange(line);
    }

    /// <summary>Records an unmatched line as owner money and matches the line to it, as one undo step.</summary>
    [RelayCommand]
    private void RecordAsOwnerMoney(BankLineRow? row)
    {
        var data = App.CompanyManager?.CompanyData;
        if (row == null || data == null || !row.IsActionable || row.Line.Amount == 0) return;
        var line = row.Line;

        var entry = new OwnerMoneyEntry
        {
            Id = new IdGenerator(data).NextOwnerMoneyId(),
            Date = line.Date.Date,
            Direction = line.Amount > 0 ? OwnerMoneyDirection.In : OwnerMoneyDirection.Out,
            Amount = Math.Abs(line.Amount),
            Currency = data.Settings.Localization.Currency,
            Description = line.Description.Trim(),
            ImportSource = "Bank matching",
            CreatedAt = DateTime.UtcNow
        };
        var before = CaptureMatchState(line);
        data.OwnerMoney.Add(entry);
        _matcher.ConfirmMatch(line, new BankMatchCandidate
        {
            LineId = line.Id,
            RecordType = BookRecordType.OwnerMoney,
            RecordId = entry.Id,
            Confidence = 1.0
        }, data);
        _candidatesByLineId.Remove(line.Id);
        var after = CaptureMatchState(line);

        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Add owner money '{entry.Id}'",
            () =>
            {
                RestoreMatchState(line, before, data);
                data.OwnerMoney.RemoveRecord(entry);
                RefreshAfterMatchChange(line);
            },
            () =>
            {
                data.OwnerMoney.RestoreRecord(entry);
                RestoreMatchState(line, after, data);
                RefreshAfterMatchChange(line);
            }));

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.OwnerMoneyCreated, entry.Direction.ToString().ToLowerInvariant());
        RefreshAfterMatchChange(line);
    }

    /// <summary>Records money out of a connected account or a Wise statement as an expense matched to the line, with the bank's fees, VAT and receipts, as one undo step.</summary>
    [RelayCommand]
    private void RecordAsExpense(BankLineRow? row)
    {
        var data = App.CompanyManager?.CompanyData;
        if (row is not { CanRecordAsExpense: true, FeedAccountId: { } feedAccountId } || data == null) return;
        var line = row.Line;

        var feeItem = FeedLineExpense.BankOf(feedAccountId) == "Qonto" ? "Qonto fees".Translate() : "Wise fees".Translate();
        var before = CaptureMatchState(line);
        var creation = new BankLineImportService().CreateFromLines(data, [FeedLineExpense.Resolution(data, line, feedAccountId, feeItem)]);
        _candidatesByLineId.Remove(line.Id);
        var after = CaptureMatchState(line);
        var receipts = new AttachedReceipts();

        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Record as expense".Translate(),
            () =>
            {
                receipts.TakeOut(data);
                creation.Undo(data);
                RestoreMatchState(line, before, data);
                RefreshAfterMatchChange(line);
            },
            () =>
            {
                creation.Redo(data);
                receipts.PutBack(data);
                RestoreMatchState(line, after, data);
                RefreshAfterMatchChange(line);
                _ = QontoFeedSchedule.AttachReceiptsAsync(line, receipts);
            }));

        RefreshAfterMatchChange(line);
        _ = QontoFeedSchedule.AttachReceiptsAsync(line, receipts);
    }

    /// <summary>The loan forms, which a test can replace since the app's own exist only inside the running shell.</summary>
    internal LoanModalsViewModel? LoanModals { get; set; }

    /// <summary>Whether there is a loan to record a line against, which is what shows the "Record as loan" action.</summary>
    public bool HasLoans => App.CompanyManager?.CompanyData?.Loans.Count > 0;

    /// <summary>Opens the loan form filled in from an unmatched line, and matches the line when the entry is saved, as one undo step.</summary>
    [RelayCommand]
    private void RecordAsLoan(BankLineRow? row)
    {
        var data = App.CompanyManager?.CompanyData;
        var modals = LoanModals ?? App.LoanModalsViewModel;
        if (row == null || data == null || modals == null || !row.IsActionable || row.Line.Amount == 0 || !HasLoans) return;
        var line = row.Line;

        modals.OpenEntryForBankLine(
            line.Amount > 0 ? LoanEntryKind.Borrowed : LoanEntryKind.Payment,
            line.Date.Date,
            Math.Abs(line.Amount),
            line.Description.Trim(),
            entry =>
            {
                var before = CaptureMatchState(line);
                _matcher.ConfirmMatch(line, new BankMatchCandidate
                {
                    LineId = line.Id,
                    RecordType = BookRecordType.Loan,
                    RecordId = entry.Id,
                    Confidence = 1.0
                }, data);
                _candidatesByLineId.Remove(line.Id);
                var after = CaptureMatchState(line);
                RefreshAfterMatchChange(line);

                return (
                    () =>
                    {
                        RestoreMatchState(line, before, data);
                        RefreshAfterMatchChange(line);
                    },
                    () =>
                    {
                        RestoreMatchState(line, after, data);
                        RefreshAfterMatchChange(line);
                    });
            });
    }

    /// <summary>Opens the AppShell-hosted picker: suggestions plus a full manual list to pick from.</summary>
    [RelayCommand]
    private void OpenCandidatePicker(BankLineRow? row)
    {
        if (row == null) return;
        var data = App.CompanyManager?.CompanyData;
        var candidates = _candidatesByLineId.TryGetValue(row.Line.Id, out var list) ? list : [];
        var manual = data != null ? _matcher.GetManualMatchOptions(row.Line, data, _options) : [];
        var context = $"{row.Description}  ·  {row.AmountDisplay}  ·  {row.DateDisplay}";
        App.BankMatchingModalsViewModel?.OpenCandidatePicker(row.Line.Id, context, candidates, manual);
    }

    private void SetLineIgnored(BankStatementLine line)
    {
        line.MatchStatus = BankLineMatchStatus.Ignored;
        _candidatesByLineId.Remove(line.Id);
        RefreshRow(line, null);
        App.CompanyManager?.CompanyData?.MarkAsModified();
        RecomputeCounts();
        RefreshCalendars();
        ApplyFiltersAndPaginate();
    }

    private void SetLineRestored(BankStatementLine line)
    {
        var data = App.CompanyManager?.CompanyData;
        var candidates = data != null ? _matcher.FindCandidates(line, data, _options) : [];
        if (candidates.Count > 0)
        {
            _candidatesByLineId[line.Id] = candidates;
            line.MatchStatus = BankLineMatchStatus.Suggested;
            RefreshRow(line, null, candidates[0]);
        }
        else
        {
            _candidatesByLineId.Remove(line.Id);
            line.MatchStatus = BankLineMatchStatus.Unmatched;
            RefreshRow(line, null);
        }
        data?.MarkAsModified();
        RecomputeCounts();
        RefreshCalendars();
        ApplyFiltersAndPaginate();
    }

    private void RefreshRow(BankStatementLine line, BankMatchCandidate? confirmed, BankMatchCandidate? suggested = null)
    {
        var row = _allRows.FirstOrDefault(r => r.Line.Id == line.Id);
        row?.Refresh(confirmed, suggested);
    }

    private void ConfirmCandidate(BankLineRow row, BankMatchCandidate candidate)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;
        var line = row.Line;

        var before = CaptureMatchState(line);
        var bills = CaptureBills(data, (candidate.RecordType, candidate.RecordId), (line.MatchedRecordType, line.MatchedRecordId));
        if (!_matcher.ConfirmMatch(line, candidate, data))
        {
            DropRecordFromCandidates(candidate.RecordType, candidate.RecordId);
            RefreshAfterMatchChange(line);
            _ = App.ShowInfoDialogAsync(
                "Bank Matching".Translate(),
                "That record is already matched to another bank line.".Translate());
            return;
        }

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.BankMatchConfirmed,
            candidate.RecordType == BookRecordType.Payment && PaymentGroups.Parts(data, candidate.RecordId).Count > 1
                ? "paymentgroup"
                : candidate.RecordType.ToString().ToLowerInvariant());
        _candidatesByLineId.Remove(line.Id);
        var othersBefore = CaptureLinesOffering(candidate.RecordType, candidate.RecordId);
        DropRecordFromCandidates(candidate.RecordType, candidate.RecordId);
        var after = CaptureMatchState(line);

        NoteBills(bills);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Match bank line".Translate(),
            () =>
            {
                RestoreMatchState(line, before, data);
                RestoreLinesOffering(othersBefore);
                RefreshAfterMatchChange(line);
            },
            () =>
            {
                RestoreMatchState(line, after, data);
                DropRecordFromCandidates(candidate.RecordType, candidate.RecordId);
                RefreshAfterMatchChange(line);
            }));

        RefreshAfterMatchChange(line);
        if (candidate.RecordType == BookRecordType.Expense)
            _ = QontoFeedSchedule.AttachReceiptsAsync(line);
    }

    /// <summary>The bills among the records, taken before a match or unlink that can pay them or owe them again.</summary>
    private static List<(Expense Bill, HistoryValues Before)> CaptureBills(CompanyData data, params (BookRecordType? Type, string? Id)[] records) =>
    [
        .. records
            .Where(r => r.Type == BookRecordType.Expense && r.Id != null)
            .Select(r => data.Expenses.FirstOrDefault(e => e.Id == r.Id))
            .OfType<Expense>()
            .Distinct()
            .Select(bill => (bill, HistoryFields.Expense.Capture(bill)))
    ];

    private static void NoteBills(List<(Expense Bill, HistoryValues Before)> bills) =>
        HistoryFields.Note(HistoryFields.ForEach(bills.Select(b => (b.Bill.Id, HistoryFields.Expense.Changes(b.Before, b.Bill)))));

    /// <summary>The unmatched lines suggesting a record, captured so undoing its match can give it back to them.</summary>
    private List<OfferingLine> CaptureLinesOffering(BookRecordType type, string id)
    {
        var captured = new List<OfferingLine>();
        foreach (var (lineId, list) in _candidatesByLineId)
        {
            if (!list.Any(c => c.RecordType == type && c.RecordId == id)) continue;
            var row = _allRows.FirstOrDefault(r => r.Line.Id == lineId);
            if (row != null && row.Line.MatchStatus != BankLineMatchStatus.Matched)
                captured.Add(new OfferingLine(row, row.Line.MatchStatus, new List<BankMatchCandidate>(list)));
        }
        return captured;
    }

    private void RestoreLinesOffering(List<OfferingLine> captured)
    {
        foreach (var (row, status, candidates) in captured)
        {
            if (row.Line.MatchStatus == BankLineMatchStatus.Matched) continue;
            _candidatesByLineId[row.Line.Id] = candidates;
            row.Line.MatchStatus = status;
            row.TopCandidate = candidates.FirstOrDefault();
            row.Refresh(null);
        }
    }

    private sealed record OfferingLine(BankLineRow Row, BankLineMatchStatus Status, List<BankMatchCandidate> Candidates);

    /// <summary>
    /// Takes a record out of every line's suggestions once it is matched, so no other line can offer
    /// it. A line left with no suggestions drops back to Unmatched.
    /// </summary>
    private void DropRecordFromCandidates(BookRecordType type, string id)
    {
        foreach (var (lineId, list) in _candidatesByLineId.ToList())
        {
            if (!list.Any(c => c.RecordType == type && c.RecordId == id)) continue;

            // Replaced rather than edited in place: a restored undo snapshot's list is the live one.
            var kept = list.Where(c => c.RecordType != type || c.RecordId != id).ToList();
            var row = _allRows.FirstOrDefault(r => r.Line.Id == lineId);
            if (kept.Count > 0)
            {
                _candidatesByLineId[lineId] = kept;
            }
            else
            {
                _candidatesByLineId.Remove(lineId);
                if (row?.Line.MatchStatus == BankLineMatchStatus.Suggested)
                    row.Line.MatchStatus = BankLineMatchStatus.Unmatched;
            }

            if (row != null && row.Line.MatchStatus != BankLineMatchStatus.Matched)
            {
                row.TopCandidate = kept.FirstOrDefault();
                row.Refresh(null);
            }
        }
    }

    /// <summary>Captures a line's match state (and any suggestions) so it can be restored by undo/redo.</summary>
    private MatchStateSnapshot CaptureMatchState(BankStatementLine line) => new(
        line.MatchStatus,
        line.MatchedRecordType,
        line.MatchedRecordId,
        line.MatchedDate,
        line.MatchConfidence,
        _candidatesByLineId.TryGetValue(line.Id, out var c) ? new List<BankMatchCandidate>(c) : null,
        line.MatchedRecordType == BookRecordType.Expense
            ? App.CompanyManager?.CompanyData?.Expenses.FirstOrDefault(e => e.Id == line.MatchedRecordId)?.Gst
            : null);

    /// <summary>
    /// Restores a line to a captured match state. Reuses the matcher's confirm/unlink so the book
    /// records' persisted flags are released and re-set correctly (including re-match cases).
    /// </summary>
    private void RestoreMatchState(BankStatementLine line, MatchStateSnapshot s, CompanyData data)
    {
        // Release whatever the line currently points to (clears the current record's flag, if any).
        _matcher.UnlinkMatch(line, data);

        // Re-establish the previously matched record's flag and the line's match fields.
        if (s.MatchedType is { } type && s.MatchedId is { } id)
        {
            var relinked = _matcher.ConfirmMatch(line, new BankMatchCandidate
            {
                LineId = line.Id,
                RecordType = type,
                RecordId = id,
                Confidence = s.Confidence
            }, data);

            // Another line took the record in the meantime, so this one stays unmatched.
            if (!relinked)
            {
                _candidatesByLineId.Remove(line.Id);
                return;
            }

            line.MatchedDate = s.MatchedDate; // keep the original timestamp, not "now"
            // Paying a reverse-charge bill again would number a new payment voucher, so it gets back the one it had.
            if (type == BookRecordType.Expense && data.Expenses.FirstOrDefault(e => e.Id == id) is { } bill)
                Core.Services.India.ReverseChargePurchases.PutBack(data, bill, s.Gst);
        }

        line.MatchStatus = s.Status;
        line.MatchConfidence = s.Confidence;
        if (s.Candidates != null) _candidatesByLineId[line.Id] = s.Candidates;
        else _candidatesByLineId.Remove(line.Id);
    }

    /// <summary>Refreshes the row display, counts and paging after a match is confirmed/unlinked or undone.</summary>
    private void RefreshAfterMatchChange(BankStatementLine line)
    {
        var row = _allRows.FirstOrDefault(r => r.Line.Id == line.Id);
        if (row != null)
        {
            BankMatchCandidate? top = line.MatchStatus == BankLineMatchStatus.Matched
                ? BuildMatchedCandidate(line)
                : (_candidatesByLineId.TryGetValue(line.Id, out var c) ? c.FirstOrDefault() : null);
            row.Refresh(top);
        }

        App.CompanyManager?.MarkAsChanged();
        RecomputeCounts();
        RefreshCalendars();
        ApplyFiltersAndPaginate();
    }

    #endregion

    #region Events

    public event EventHandler? ImportRequested;

    #endregion

    /// <summary>Immutable capture of a bank line's match state, used to undo/redo confirm and unlink.</summary>
    private sealed record MatchStateSnapshot(
        BankLineMatchStatus Status,
        BookRecordType? MatchedType,
        string? MatchedId,
        DateTime? MatchedDate,
        double Confidence,
        List<BankMatchCandidate>? Candidates,
        Core.Models.India.ExpenseGst? Gst);
}

/// <summary>Display wrapper for a bank statement line in the table.</summary>
public partial class BankLineRow : ObservableObject
{
    public BankStatementLine Line { get; }

    public BankLineRow(BankStatementLine line, BankMatchCandidate? topCandidate)
    {
        Line = line;
        TopCandidate = topCandidate;
        Refresh(topCandidate);
    }

    [ObservableProperty]
    private BankMatchCandidate? _topCandidate;

    [ObservableProperty]
    private string _matchedDisplay = string.Empty;

    public string DateDisplay => Line.Date == DateTime.MinValue ? "-" : Line.Date.ToString(Core.Data.DateFormats.Short);
    public string Description => string.IsNullOrWhiteSpace(Line.Description) ? "-" : Line.Description;
    public string AmountDisplay => Line.Currency is { } currency
        ? Core.Models.Common.CurrencyInfo.GetByCode(currency).Format(Line.Amount)
        : CurrencyService.Format(Line.Amount);

    /// <summary>The connected account or Wise statement the line came from, or null for a statement file.</summary>
    public string? FeedAccountId { get; init; }

    /// <summary>Whether the row offers to record the line as an expense: money out of a connected account or a Wise statement, not matched yet.</summary>
    public bool CanRecordAsExpense => FeedsRelease.Ready && FeedLineExpense.CanRecord(FeedAccountId, Line);

    /// <summary>True when the bank holds a receipt for the line, such as one added to a card payment in Qonto.</summary>
    public bool HasReceipt => Line.Attachments is { Count: > 0 };

    public string? ReceiptTip => Line.Attachments is { Count: > 0 } files ? string.Join(", ", files.Select(f => f.FileName)) : null;
    public string AmountColor => Line.Amount < 0 ? AppColors.ExpenseRed : AppColors.Success;

    public string StatusDisplay => Line.MatchStatus switch
    {
        BankLineMatchStatus.Matched => "Matched",
        BankLineMatchStatus.Suggested => "Suggested",
        BankLineMatchStatus.Ignored => "Ignored",
        _ => "Unmatched"
    };

    public string StatusColor => Line.MatchStatus switch
    {
        BankLineMatchStatus.Matched => AppColors.Success,
        BankLineMatchStatus.Suggested => AppColors.Warning,
        BankLineMatchStatus.Ignored => AppColors.GrayMedium,
        _ => AppColors.ExpenseRed
    };

    public bool IsMatched => Line.MatchStatus == BankLineMatchStatus.Matched;
    public bool IsSuggested => Line.MatchStatus == BankLineMatchStatus.Suggested;
    public bool IsUnmatched => Line.MatchStatus == BankLineMatchStatus.Unmatched;
    public bool IsIgnored => Line.MatchStatus == BankLineMatchStatus.Ignored;

    /// <summary>True when the line can still be matched or ignored (not matched, not ignored).</summary>
    public bool IsActionable => IsUnmatched || IsSuggested;

    /// <summary>Why a line was set aside by itself, from what the line records rather than stored text, so it shows in the chosen language.</summary>
    private static string IgnoredBecause(BankStatementLine line)
    {
        if (line.TransferAccountId is { } other)
            return line.Amount < 0 ? "Moved to {0}".TranslateFormat(AccountName(other)) : "Moved from {0}".TranslateFormat(AccountName(other));
        if (line.SquarePayoutId != null)
            return "Square payout (already imported)".Translate();
        if (line.ShopifyPayoutId != null)
            return "Shopify payout (already imported)".Translate();
        if (line.StripePayoutId != null)
            return "Stripe payout (already imported)".Translate();
        return "-";
    }

    /// <summary>The name Bank Matching gives an account such as "wise:GBP", as the business named it in Settings.</summary>
    private static string AccountName(string accountId)
    {
        var parts = accountId.Split(':', 2);
        var integrations = App.CompanyManager?.CompanyData?.Settings.Integrations;
        var feed = parts[0] switch
        {
            "wise" => integrations?.WiseIfUsed,
            "qonto" => integrations?.QontoIfUsed,
            _ => null
        };
        var id = parts.Length > 1 ? parts[1] : accountId;
        return feed?.Accounts.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase))?.Name is { Length: > 0 } name
            ? name
            : parts[0] == "wise" ? "Wise " + id : id;
    }

    /// <summary>Recomputes display properties after the line's status changes.</summary>
    public void Refresh(BankMatchCandidate? confirmed, BankMatchCandidate? suggested = null)
    {
        if (confirmed != null) TopCandidate = confirmed;
        else if (suggested != null) TopCandidate = suggested;

        MatchedDisplay = Line.MatchStatus switch
        {
            BankLineMatchStatus.Matched => TopCandidate?.RecordDescription is { Length: > 0 } d ? d : "Matched record",
            BankLineMatchStatus.Suggested => TopCandidate != null
                ? $"{TopCandidate.RecordDescription} ({TopCandidate.Confidence:P0})"
                : "-",
            BankLineMatchStatus.Ignored => FeedsRelease.Ready ? IgnoredBecause(Line) : "-",
            _ => "-"
        };

        OnPropertyChanged(nameof(StatusDisplay));
        OnPropertyChanged(nameof(StatusColor));
        OnPropertyChanged(nameof(IsMatched));
        OnPropertyChanged(nameof(IsSuggested));
        OnPropertyChanged(nameof(IsUnmatched));
        OnPropertyChanged(nameof(IsIgnored));
        OnPropertyChanged(nameof(IsActionable));
        OnPropertyChanged(nameof(CanRecordAsExpense));
    }
}

/// <summary>An account Bank Matching can show on its own: a connected bank account, the statement files, or all of them.</summary>
/// <param name="StatementUpTo">For a Wise balance whose lines came from statement files, the last day those files cover.</param>
public sealed record BankAccountOption(string? Id, string Name, string? Currency, string? Provider, DateTime? LastSync, DateTime? StatementUpTo = null)
{
    /// <summary>The lines imported from statement files rather than a connected bank.</summary>
    public const string FilesId = "files";

    public override string ToString() => Name;
}
