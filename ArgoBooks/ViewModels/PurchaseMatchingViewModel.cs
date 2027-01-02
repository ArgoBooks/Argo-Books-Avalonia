using System.Globalization;
using System.Windows.Input;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A link-style action on a purchase matching line.</summary>
public sealed record Gstr2bActionItem(string Text, ICommand Command);

/// <summary>One set of figures on a purchase matching line: GSTR-2B's, or the books' where they differ.</summary>
public sealed class Gstr2bFiguresItem
{
    /// <summary>"GSTR-2B" or "Books" on a partly matched document; empty otherwise.</summary>
    public string Source { get; init; } = "";

    public bool HasSource => Source.Length > 0;

    public required string Taxable { get; init; }

    public string Igst { get; init; } = "";

    public string Cgst { get; init; } = "";

    public string Sgst { get; init; } = "";

    public string InBooks { get; init; } = "";

    public bool IsInBooks { get; init; }

    public IReadOnlyList<Gstr2bActionItem> Actions { get; init; } = [];
}

/// <summary>A supplier document in GSTR-2B, or a purchase in the books that GSTR-2B doesn't have yet.</summary>
public sealed class Gstr2bRowItem
{
    public required Gstr2bItem Item { get; init; }

    public required string Supplier { get; init; }

    public required string Gstin { get; init; }

    public required string Document { get; init; }

    public required string Date { get; init; }

    /// <summary>Why GSTR-2B gives no credit on the document, for its grey pill.</summary>
    public string NoCredit { get; init; } = "";

    public bool HasNoCredit => NoCredit.Length > 0;

    public IndiaTone NoCreditTone => IndiaTone.Neutral;

    public required IReadOnlyList<Gstr2bFiguresItem> Figures { get; init; }
}

/// <summary>A note under the purchase matching table's rows.</summary>
public sealed record Gstr2bNoteItem(string Text);

/// <summary>The Purchase matching tab of the GST Returns page (S19): a period's GSTR-2B against the purchases in the books, with what is still to check and the actions that settle it.</summary>
public partial class PurchaseMatchingViewModel : ViewModelBase
{
    private const string PickerPrefix = "gstr2b:";

    private readonly Func<CompanyData?> _data;
    private readonly Func<DateTime> _today;
    private readonly Func<TaxRegistration?> _registration;
    private readonly Func<string, string, Task<bool>> _confirm;
    private readonly Action<string> _openUrl;
    private List<(DateTime Start, DateTime End)> _periods = [];
    private (DateTime Start, DateTime End)? _wanted;
    private TaxRegistration? _reg;
    private Gstr2bMatchResult? _match;
    private Gstr2bItem? _linking;
    private bool _loading;

    public PurchaseMatchingViewModel(Func<TaxRegistration?> registration)
        : this(() => App.CompanyManager?.CompanyData, () => DateTime.Today, registration, ConfirmAsync, url => UrlHelper.SafeOpenUrl(url))
    {
    }

    /// <param name="registration">The GST registration the page shows.</param>
    /// <param name="confirm">Asks a yes or no question, with a title and a message.</param>
    /// <param name="openUrl">Opens a mailto: link in the email app.</param>
    public PurchaseMatchingViewModel(Func<CompanyData?> data, Func<DateTime> today, Func<TaxRegistration?> registration,
        Func<string, string, Task<bool>> confirm, Action<string> openUrl)
    {
        _data = data;
        _today = today;
        _registration = registration;
        _confirm = confirm;
        _openUrl = openUrl;
    }

    #region Bound state

    [ObservableProperty]
    private IReadOnlyList<string> _months = [];

    [ObservableProperty]
    private int _monthIndex = -1;

    partial void OnMonthIndexChanged(int value)
    {
        if (_loading || value < 0)
            return;
        _wanted = null;
        Fill(chooseTab: true);
    }

    [ObservableProperty]
    private bool _hasStatement;

    [ObservableProperty]
    private string _inGstr2bCount = "";

    [ObservableProperty]
    private string _inGstr2bDetail = "";

    [ObservableProperty]
    private string _matchedCount = "";

    [ObservableProperty]
    private string _matchedDetail = "";

    [ObservableProperty]
    private string _toCheckCount = "";

    [ObservableProperty]
    private string _toCheckDetail = "";

    [ObservableProperty]
    private string _claimableNow = "";

    [ObservableProperty]
    private string _claimableDetail = "";

    /// <summary>How many documents are marked to reject in IMS, for the grey card.</summary>
    [ObservableProperty]
    private string _toRejectCount = "0";

    [ObservableProperty]
    private string _matchedTabText = "";

    [ObservableProperty]
    private string _partlyMatchedTabText = "";

    [ObservableProperty]
    private string _missingInBooksTabText = "";

    [ObservableProperty]
    private string _missingInGstr2bTabText = "";

    [ObservableProperty]
    private int _matchTab = 1;

    partial void OnMatchTabChanged(int value)
    {
        if (!_loading)
            FillRows();
    }

    /// <summary>The open tab's lines, then its note when it has one.</summary>
    [ObservableProperty]
    private IReadOnlyList<object> _matchRows = [];

    [ObservableProperty]
    private string _emptyTitle = "";

    [ObservableProperty]
    private string _emptyMessage = "";

    /// <summary>The last month of the period shown, which the import window's steps name.</summary>
    public DateTime? SelectedMonth => MonthIndex >= 0 && MonthIndex < _periods.Count ? _periods[MonthIndex].End : null;

    #endregion

    /// <summary>Shows the period starting on <paramref name="start"/>, imported or not.</summary>
    public void ShowPeriod(DateTime start)
    {
        if (_registration() is { } reg)
        {
            var period = Gstr2bMatching.PeriodFor(reg, start);
            _wanted = (period.Start, period.End);
        }

        Reload(chooseTab: true);
    }

    /// <summary>Reads the imports and the books again, keeping the period and tab shown.</summary>
    public void Reload() => Reload(chooseTab: false);

    private void Reload(bool chooseTab)
    {
        var data = _data();
        _reg = data == null ? null : _registration();
        var shown = MonthIndex >= 0 && MonthIndex < _periods.Count ? _periods[MonthIndex] : ((DateTime, DateTime)?)null;
        var periods = new List<(DateTime Start, DateTime End)>();
        if (data != null && _reg != null)
        {
            periods.AddRange(Gstr2bMatching.Of(data, _reg).Select(s => (s.PeriodStart.Date, s.PeriodEnd.Date)));
            if (_wanted is { } wanted)
                periods.Add(wanted);
            if (periods.Count == 0)
            {
                var latest = Gstr2bMatching.PeriodFor(_reg, ImportGstr2bModalViewModel.LatestMonth(_today()));
                periods.Add((latest.Start, latest.End));
            }
        }

        _periods = periods.Distinct().OrderByDescending(p => p.Start).ToList();
        var choose = _wanted ?? shown;
        _loading = true;
        var names = _periods.Select(p => PeriodName(p.Start, p.End)).ToList();
        if (!names.SequenceEqual(Months))
            Months = names;
        MonthIndex = choose is { } chosen && _periods.Contains(chosen) ? _periods.IndexOf(chosen) : _periods.Count > 0 ? 0 : -1;
        _loading = false;
        Fill(chooseTab || shown == null || (_periods.Count > 0 && shown != _periods[MonthIndex]));
    }

    private void Fill(bool chooseTab)
    {
        var data = _data();
        _match = null;
        if (data != null && _reg != null && MonthIndex >= 0 && MonthIndex < _periods.Count
            && Gstr2bMatching.Find(data, _reg, _periods[MonthIndex].Start, _periods[MonthIndex].End) is { } statement)
        {
            _match = Gstr2bMatching.Match(data, _reg, statement);
        }

        HasStatement = _match != null;
        var currency = data?.Settings.Localization.Currency ?? "INR";
        if (_match is { } match)
        {
            InGstr2bCount = match.DocumentCount.ToString(CultureInfo.CurrentCulture);
            InGstr2bDetail = "{0} GST".TranslateFormat(GstReturnsPageViewModel.Whole(match.DocumentTax, currency));
            MatchedCount = match.Of(Gstr2bMatchKind.Matched).Count.ToString(CultureInfo.CurrentCulture);
            MatchedDetail = "{0} GST".TranslateFormat(GstReturnsPageViewModel.Whole(match.MatchedTax, currency));
            ToCheckCount = match.ToCheck.ToString(CultureInfo.CurrentCulture);
            ToCheckDetail = "{0} in GSTR-2B, {1} only in books".TranslateFormat(match.ToCheckInGstr2b, match.ToCheckInBooks);
            ClaimableNow = GstReturnsPageViewModel.Whole(match.ClaimTotal, currency);
            ClaimableDetail = "Matched, at the lower figure".Translate();
            ToRejectCount = match.ToReject.Count.ToString(CultureInfo.CurrentCulture);
        }
        else
        {
            InGstr2bCount = MatchedCount = ToCheckCount = "—";
            InGstr2bDetail = "Not imported yet".Translate();
            MatchedDetail = ToCheckDetail = ClaimableDetail = "";
            ClaimableNow = GstReturnsPageViewModel.Whole(0m, currency);
            ToRejectCount = "0";
        }

        int Count(Gstr2bMatchKind kind) => _match?.Of(kind).Count ?? 0;
        MatchedTabText = "Matched ({0})".TranslateFormat(Count(Gstr2bMatchKind.Matched));
        PartlyMatchedTabText = "Partly matched ({0})".TranslateFormat(Count(Gstr2bMatchKind.PartlyMatched));
        MissingInBooksTabText = "Missing in books ({0})".TranslateFormat(Count(Gstr2bMatchKind.MissingInBooks));
        MissingInGstr2bTabText = "Missing in GSTR-2B ({0})".TranslateFormat(Count(Gstr2bMatchKind.MissingInGstr2b));

        if (chooseTab)
        {
            // The first tab with something to check opens, as that is where the work is.
            var open = _match?.Items.Where(i => !i.Settled).Select(i => (int)i.Kind).DefaultIfEmpty(0).Min() ?? 0;
            _loading = true;
            MatchTab = open;
            _loading = false;
        }

        FillRows();
    }

    private void FillRows()
    {
        var data = _data();
        var shownPeriod = MonthIndex >= 0 && MonthIndex < _periods.Count ? _periods[MonthIndex] : ((DateTime Start, DateTime End)?)null;
        if (_match is not { } match || data == null || _reg == null)
        {
            MatchRows = [];
            EmptyTitle = "No GSTR-2B imported".Translate();
            EmptyMessage = shownPeriod is { } period
                ? "Import {0}'s GSTR-2B from the GST portal to match it with your purchases.".TranslateFormat(ShortPeriodName(period.Start, period.End))
                : "";
            return;
        }

        EmptyTitle = "Nothing here".Translate();
        EmptyMessage = "Every document in this list is settled.".Translate();
        var kind = (Gstr2bMatchKind)Math.Clamp(MatchTab, 0, 3);
        var currency = data.Settings.Localization.Currency;
        var rows = new List<object>();
        rows.AddRange(match.Of(kind).Select(i => RowFor(data, i, currency)));

        if (kind == Gstr2bMatchKind.PartlyMatched && match.Of(kind).Where(i => !i.Settled).ToList() is { Count: > 0 } open)
        {
            rows.Add(new Gstr2bNoteItem("Until this is settled, Argo Books claims the lower figure: {0}."
                .TranslateFormat(CurrencyInfo.FormatAmount(open.Sum(i => i.ClaimTotal), currency))));
        }
        else if (kind == Gstr2bMatchKind.MissingInGstr2b && rows.Count > 0)
        {
            var next = Gstr2bMatching.PeriodFor(_reg, match.Statement.PeriodEnd.AddDays(1));
            rows.Add(new Gstr2bNoteItem("You can't claim this credit until the supplier reports it. Argo Books checks again when you import {0}'s GSTR-2B."
                .TranslateFormat(ShortPeriodName(next.Start, next.End))));
        }

        MatchRows = rows;
    }

    #region Lines

    private Gstr2bRowItem RowFor(CompanyData data, Gstr2bItem item, string currency)
    {
        string Money(decimal amount) => MoneyFormat.Number(amount, currency);
        string Head(decimal amount) => amount == 0 ? "" : Money(amount);
        Gstr2bActionItem Act(string text, Action<Gstr2bItem> act) => new(text, new RelayCommand(() => act(item)));
        Gstr2bActionItem ActAsync(string text, Func<Gstr2bItem, Task> act) => new(text, new AsyncRelayCommand(() => act(item)));
        string InBooks(Gstr2bPurchase purchase) => "Expense, {0}".TranslateFormat(DateFormatService.Format(purchase.Date));

        if (item.Document is not { } document)
        {
            var purchase = item.Purchase!;
            return new Gstr2bRowItem
            {
                Item = item,
                Supplier = purchase.SupplierName,
                Gstin = purchase.SupplierGstin,
                Document = purchase.Number ?? "No invoice number".Translate(),
                Date = DateFormatService.Format(purchase.Date),
                Figures =
                [
                    new Gstr2bFiguresItem
                    {
                        Taxable = Money(purchase.Taxable), Igst = Head(purchase.Igst), Cgst = Head(purchase.Cgst), Sgst = Head(purchase.Sgst),
                        InBooks = InBooks(purchase), IsInBooks = true,
                        Actions = [Act("Ask supplier".Translate(), AskSupplier), item.Choice == Gstr2bChoiceKind.Wait ? Act("Don't wait".Translate(), StopWaiting) : Act("Wait".Translate(), Wait)],
                    }
                ],
            };
        }

        var sign = document.Sign;
        var amended = item.AmendedIn is { } later ? "Amended in {0}'s GSTR-2B".TranslateFormat(ShortPeriodName(later.PeriodStart, later.PeriodEnd)) : null;
        var gstr2b = new Gstr2bFiguresItem
        {
            Source = item.Kind == Gstr2bMatchKind.PartlyMatched ? "GSTR-2B" : "",
            Taxable = Money(sign * document.Taxable), Igst = Head(sign * document.Igst), Cgst = Head(sign * document.Cgst), Sgst = Head(sign * document.Sgst),
            InBooks = item.Purchase is { } paired ? InBooks(paired) : amended ?? "Not in your books".Translate(),
            IsInBooks = item.Purchase != null,
            // A document a later GSTR-2B amends has figures that no longer stand, so they are not offered for the books.
            Actions = item.Kind switch
            {
                Gstr2bMatchKind.Matched when item.Purchase != null => [Act("Unmatch".Translate(), Unmatch)],
                Gstr2bMatchKind.PartlyMatched when item.AmendedIn == null && CanUseFigures(data, item) => [ActAsync("Use GSTR-2B figures".Translate(), UseFiguresAsync)],
                Gstr2bMatchKind.MissingInBooks when item.AmendedIn == null => MissingActions(),
                _ => []
            },
        };

        List<Gstr2bActionItem> MissingActions()
        {
            var actions = new List<Gstr2bActionItem>();
            if (!document.IsCreditNote)
            {
                actions.Add(Act("Add to books".Translate(), AddToBooks));
                actions.Add(Act("Link to an expense".Translate(), PickExpense));
            }

            actions.Add(item.Choice == Gstr2bChoiceKind.RejectInIms ? Act("Don't reject".Translate(), StopRejecting) : Act("Reject in IMS".Translate(), Reject));
            return actions;
        }

        var figures = new List<Gstr2bFiguresItem> { gstr2b };
        if (item.Kind == Gstr2bMatchKind.PartlyMatched && item.Purchase is { } books)
        {
            List<Gstr2bActionItem> actions = item.AmendedIn != null ? [] :
            [
                item.Choice == Gstr2bChoiceKind.KeepMine ? Act("Check again".Translate(), CheckAgain) : Act("Keep mine".Translate(), KeepMine),
                Act("Ask supplier".Translate(), AskSupplier),
            ];
            if (item.NumberDiffers || item.Linked)
                actions.Add(Act("Unmatch".Translate(), Unmatch));
            figures.Add(new Gstr2bFiguresItem
            {
                Source = "Books".Translate(),
                Taxable = Money(books.Taxable), Igst = Head(books.Igst), Cgst = Head(books.Cgst), Sgst = Head(books.Sgst),
                InBooks = amended ?? (item.Choice == Gstr2bChoiceKind.KeepMine ? "Keeping yours".Translate()
                    : item.NumberDiffers ? "Your number: {0}".TranslateFormat(books.Number ?? "") : ""),
                IsInBooks = item.Choice == Gstr2bChoiceKind.KeepMine || amended != null,
                Actions = actions,
            });
        }

        var supplier = document.SupplierName.Length > 0 ? document.SupplierName
            : item.Purchase?.SupplierName ?? SupplierFor(data, document.SupplierGstin)?.Name ?? "";
        return new Gstr2bRowItem
        {
            Item = item,
            Supplier = supplier,
            Gstin = document.SupplierGstin,
            Document = document.Number,
            Date = DateFormatService.Format(document.Date),
            NoCredit = document.CreditAvailable ? "" : document.NoCreditReason switch
            {
                "P" => "No credit: place of supply is the supplier's state".Translate(),
                "C" => "No credit: filed after the time limit".Translate(),
                _ => "No credit".Translate()
            },
            Figures = figures,
        };
    }

    private bool CanUseFigures(CompanyData data, Gstr2bItem item) =>
        _reg != null && item is { Document: { } document, Purchase: { } purchase }
        && Gstr2bMatching.CanUseFigures(document, purchase, _reg) && !FiledPeriodLock.IsLocked(data, purchase.Expense);

    private static Supplier? SupplierFor(CompanyData data, string gstin) =>
        gstin.Length == 0 ? null : data.Suppliers.FirstOrDefault(s => IndianIds.Clean(s.India?.Gstin) == gstin);

    #endregion

    #region Actions

    public void KeepMine(Gstr2bItem item) => Choose(item, Gstr2bChoiceKind.KeepMine, "Keep mine on {0}".TranslateFormat(NameOf(item)));

    public void CheckAgain(Gstr2bItem item) => Unchoose(item, Gstr2bChoiceKind.KeepMine, "Check {0} again".TranslateFormat(NameOf(item)));

    public void Reject(Gstr2bItem item) => Choose(item, Gstr2bChoiceKind.RejectInIms, "Reject {0} in IMS".TranslateFormat(NameOf(item)));

    public void StopRejecting(Gstr2bItem item) => Unchoose(item, Gstr2bChoiceKind.RejectInIms, "Don't reject {0}".TranslateFormat(NameOf(item)));

    public void Wait(Gstr2bItem item) => Choose(item, Gstr2bChoiceKind.Wait, "Wait for {0}".TranslateFormat(NameOf(item)));

    public void StopWaiting(Gstr2bItem item) => Unchoose(item, Gstr2bChoiceKind.Wait, "Don't wait for {0}".TranslateFormat(NameOf(item)));

    public void Unmatch(Gstr2bItem item) => Choose(item, Gstr2bChoiceKind.Unmatch, "Unmatch {0}".TranslateFormat(NameOf(item)), item.Purchase?.Expense.Id);

    private void Choose(Gstr2bItem item, Gstr2bChoiceKind kind, string undoName, string? expenseId = null)
    {
        if (_match?.Statement is { } statement)
            ChangeChoices(statement, Gstr2bMatching.WithChoice(statement, Gstr2bMatching.ChoiceOn(item, kind, _today(), expenseId)), undoName);
    }

    private void Unchoose(Gstr2bItem item, Gstr2bChoiceKind kind, string undoName)
    {
        if (_match?.Statement is { } statement)
            ChangeChoices(statement, Gstr2bMatching.WithoutChoice(statement, item.Key, kind), undoName);
    }

    private void ChangeChoices(Gstr2bStatement statement, List<Gstr2bChoice> after, string undoName, Action? alsoDo = null, Action? alsoUndo = null,
        Dictionary<string, FieldChange>? alsoChanged = null)
    {
        var before = statement.Choices;
        var items = _match?.Items ?? [];
        var changes = HistoryFields.Gstr2bChoices(before, after, key => items.FirstOrDefault(i => i.Key == key) is { } item ? NameOf(item) : key);
        void Set(List<Gstr2bChoice> choices, Action? with)
        {
            statement.Choices = choices;
            with?.Invoke();
            Changed();
        }

        Set(after, alsoDo);
        if (alsoChanged != null)
        {
            foreach (var (label, change) in alsoChanged)
                changes[label] = change;
        }
        HistoryFields.Note(changes);
        App.UndoRedoManager.RecordAction(new DelegateAction(undoName, () => Set(before, alsoUndo), () => Set(after, alsoDo)));
        App.CompanyManager?.MarkAsChanged();
    }

    private void Changed()
    {
        _data()?.MarkAsModified();
        Reload();
        GstReturnsPageViewModel.RaiseFilingsChanged();
    }

    private static string NameOf(Gstr2bItem item) => item.Document?.Number ?? item.Purchase?.Number ?? item.Purchase?.Expense.Id ?? "";

    /// <summary>Links a document to the expense chosen for it, filling in the expense's supplier invoice number when it has none.</summary>
    public void Link(Gstr2bItem item, string expenseId)
    {
        if (_match?.Statement is not { } statement || item.Document is not { } document || _data() is not { } data
            || data.Expenses.FirstOrDefault(e => e.Id == expenseId) is not { } expense)
            return;

        var oldGst = expense.Gst;
        var number = document.Number.Trim();
        var newGst = string.IsNullOrWhiteSpace(oldGst?.SupplierInvoiceNumber) && number.Length > 0
            ? (oldGst ?? new ExpenseGst()) with { SupplierInvoiceNumber = number.Length > 16 ? number[..16] : number }
            : oldGst;
        ChangeChoices(statement, Gstr2bMatching.WithChoice(statement, Gstr2bMatching.ChoiceOn(item, Gstr2bChoiceKind.Link, _today(), expenseId)),
            "Link {0} to an expense".TranslateFormat(NameOf(item)), () => expense.Gst = newGst, () => expense.Gst = oldGst,
            HistoryFields.ForEach([(expense.Id, HistoryFields.OneChange("Supplier's invoice no.", oldGst?.SupplierInvoiceNumber, newGst?.SupplierInvoiceNumber))]));
    }

    /// <summary>Opens the "Choose matching book entry" picker with the purchases GSTR-2B hasn't matched, the supplier's first.</summary>
    private void PickExpense(Gstr2bItem item)
    {
        if (App.BankMatchingModalsViewModel is not { } picker || _data() is not { } data || _reg == null || _match == null || item.Document is not { } document)
            return;

        var paired = _match.Items.Where(i => i.Document != null && i.Purchase != null).Select(i => i.Purchase!.Expense.Id).ToHashSet();
        var free = Gstr2bMatching.Purchases(data, _reg).Where(p => !paired.Contains(p.Expense.Id)).OrderByDescending(p => p.Date).ToList();
        BankMatchCandidate Candidate(Gstr2bPurchase p) => new()
        {
            LineId = PickerPrefix + item.Key,
            RecordType = BookRecordType.Expense,
            RecordId = p.Expense.Id,
            RecordDescription = $"{p.SupplierName} · {p.Number ?? p.Expense.Id}",
            RecordDate = p.Date,
            RecordAmount = p.Expense.Total,
            Confidence = p.Taxable == 0 ? 0 : Math.Max(0, 1 - (double)(Math.Abs(p.Taxable - document.Taxable) / p.Taxable)),
        };

        _linking = item;
        picker.CandidateChosen -= OnCandidateChosen;
        picker.CandidateChosen += OnCandidateChosen;
        picker.OpenCandidatePicker(PickerPrefix + item.Key, $"{document.SupplierName} · {document.Number}",
            free.Where(p => p.SupplierGstin == document.SupplierGstin).Select(Candidate),
            free.Select(Candidate));
    }

    private void OnCandidateChosen(object? sender, BankMatchChosenEventArgs e)
    {
        if (_linking is { } item && e.LineId == PickerPrefix + item.Key)
        {
            _linking = null;
            Link(item, e.Candidate.RecordId);
        }
    }

    /// <summary>Changes the expense to GSTR-2B's figures once the change is confirmed.</summary>
    public async Task UseFiguresAsync(Gstr2bItem item)
    {
        if (item is not { Document: { } document, Purchase: { } purchase } || _data() is not { } data || _reg is not { } reg)
            return;

        var currency = data.Settings.Localization.Currency;
        var message = "Expense {0} changes to a taxable value of {1} with {2} of GST, as GSTR-2B shows it.".TranslateFormat(
            purchase.Expense.Id, CurrencyInfo.FormatAmount(document.Taxable, currency), CurrencyInfo.FormatAmount(document.Tax, currency));
        if (!await _confirm("Switch to the GSTR-2B figures?".Translate(), message))
            return;

        var expense = purchase.Expense;
        var before = TransactionState.Capture(expense, expense.SupplierId);
        var history = HistoryFields.Expense.Capture(expense);
        Gstr2bMatching.UseFigures(data, reg, purchase, document);
        var after = TransactionState.Capture(expense, expense.SupplierId);
        void Restore(TransactionState state)
        {
            state.RestoreTo(expense);
            expense.UpdatedAt = DateTime.UtcNow;
            UsdConversion.Requeue(data, expense);
            Changed();
        }

        Changed();
        HistoryFields.Expense.Note(history, expense);
        App.UndoRedoManager.RecordAction(new DelegateAction("Use GSTR-2B figures on {0}".TranslateFormat(NameOf(item)), () => Restore(before), () => Restore(after)));
        App.CompanyManager?.MarkAsChanged();
    }

    /// <summary>Opens an email to the supplier about a document that doesn't match, or a purchase GSTR-2B doesn't have.</summary>
    public void AskSupplier(Gstr2bItem item)
    {
        if (_data() is not { } data || _reg == null || _match == null)
            return;

        var currency = data.Settings.Localization.Currency;
        string Money(decimal amount) => CurrencyInfo.FormatAmount(amount, currency);
        string subject, body;
        if (item is { Document: { } document, Purchase: { } books })
        {
            subject = "GST invoice {0} doesn't match".TranslateFormat(document.Number);
            body = Math.Abs(document.Taxable - books.Taxable) > Gstr2bMatching.Tolerance
                ? "GSTR-2B shows a taxable value of {0}; your invoice shows {1}. Please correct it in your GSTR-1.".TranslateFormat(Money(document.Taxable), Money(books.Taxable))
                : Gstr2bMatching.Agrees(document, books)
                    ? "GSTR-2B shows the invoice number as {0}; your invoice shows {1}. Please correct it in your GSTR-1.".TranslateFormat(document.Number, books.Number ?? "")
                    : "GSTR-2B shows GST of {0}; your invoice shows {1}. Please correct it in your GSTR-1.".TranslateFormat(Money(document.Tax), Money(books.Tax));
        }
        else if (item.Purchase is { } purchase)
        {
            var number = purchase.Number ?? purchase.Expense.Id;
            subject = "GST invoice {0} isn't in GSTR-2B".TranslateFormat(number);
            body = "Your invoice {0} of {1}, for {2} with {3} of GST, isn't in our GSTR-2B for {4}. Please report it in your GSTR-1.".TranslateFormat(
                number, DateFormatService.Format(purchase.Date), Money(purchase.Taxable), Money(purchase.Tax),
                PeriodName(_match.Statement.PeriodStart, _match.Statement.PeriodEnd));
        }
        else
        {
            return;
        }

        var supplier = item.Purchase?.Expense.SupplierId is { } id ? data.Suppliers.FirstOrDefault(s => s.Id == id) : SupplierFor(data, item.Document!.SupplierGstin);
        _openUrl($"mailto:{Uri.EscapeDataString(supplier?.Email.Trim() ?? "")}?subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(body)}");
    }

    /// <summary>Opens the expense window filled from the document, adding the supplier from its GSTIN and trade name when the books don't have them.</summary>
    public void AddToBooks(Gstr2bItem item)
    {
        if (item.Document is not { } document || _data() is not { } data)
            return;

        var supplier = SupplierFor(data, document.SupplierGstin);
        if (supplier == null && document.SupplierGstin.Length == 15)
        {
            var state = GstStates.ForGstin(document.SupplierGstin);
            var gstin = document.SupplierGstin;
            supplier = new Supplier
            {
                Id = new IdGenerator(data).NextSupplierId(),
                Name = document.SupplierName.Length > 0 ? document.SupplierName : gstin,
                Address = new Address { Country = "India", State = state?.Name ?? "" },
                India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = gstin, Pan = gstin.Substring(2, 10) },
            };
            var added = supplier;
            void Add()
            {
                data.Suppliers.Add(added);
                data.MarkAsModified();
            }
            void Take()
            {
                data.Suppliers.Remove(added);
                data.MarkAsModified();
            }

            Add();
            App.UndoRedoManager.RecordAction(new DelegateAction("Add supplier {0}".TranslateFormat(added.Name), Take, Add));
            App.CompanyManager?.MarkAsChanged();
        }

        App.ExpenseModalsViewModel?.OpenFromGstr2b(document, supplier?.Id);
    }

    #endregion

    #region Text

    /// <summary>A GSTR-2B period as the month list names it: December 2026, or October–December 2026 for a quarterly filer.</summary>
    public static string PeriodName(DateTime start, DateTime end)
    {
        var culture = CultureInfo.CurrentCulture;
        return start.Month == end.Month && start.Year == end.Year
            ? start.ToString("MMMM yyyy", culture)
            : $"{start.ToString("MMMM", culture)}–{end.ToString("MMMM yyyy", culture)}";
    }

    /// <summary>A period without its year: December, or Oct–Dec.</summary>
    public static string ShortPeriodName(DateTime start, DateTime end)
    {
        var culture = CultureInfo.CurrentCulture;
        return start.Month == end.Month && start.Year == end.Year
            ? start.ToString("MMMM", culture)
            : $"{start.ToString("MMM", culture)}–{end.ToString("MMM", culture)}";
    }

    private static async Task<bool> ConfirmAsync(string title, string message) =>
        App.ConfirmationDialog is { } dialog && await dialog.ShowAsync(new ConfirmationDialogOptions
        {
            Title = title,
            Message = message,
            PrimaryButtonText = "Use GSTR-2B figures".Translate(),
            CancelButtonText = "Cancel".Translate(),
        }) == ConfirmationResult.Primary;

    #endregion
}
