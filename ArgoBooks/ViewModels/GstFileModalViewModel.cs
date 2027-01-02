using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The "File {0}" window for a GST return: when it was filed and its ARN, and for a return that pays tax the cash paid and its challan.</summary>
public partial class GstFileModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly SalesTaxRulesService _rules;
    private GstReturnEntry? _entry;
    private GstAmendmentFiling? _amendment;

    public GstFileModalViewModel() : this(() => App.CompanyManager?.CompanyData, SalesTaxRulesService.Shared)
    {
    }

    public GstFileModalViewModel(Func<CompanyData?> data, SalesTaxRulesService rules)
    {
        _data = data;
        _rules = rules;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _subtitle = "";

    /// <summary>How the cash paid is made up, for a return that pays tax.</summary>
    public ObservableCollection<SalesTaxFileLine> Lines { get; } = [];

    [ObservableProperty]
    private bool _paysTax;

    [ObservableProperty]
    private string _netText = "";

    [ObservableProperty]
    private string _dateLabel = "";

    [ObservableProperty]
    private DateTimeOffset? _filedOn;

    [ObservableProperty]
    private string _dateError = "";

    partial void OnFiledOnChanged(DateTimeOffset? value)
    {
        DateError = "";
        ShowPayment();
    }

    public ObservableCollection<string> PaidFromOptions { get; } = ["Bank transfer", "Cheque", "Credit card", "Cash"];

    [ObservableProperty]
    private string _paidFrom = "Bank transfer";

    [ObservableProperty]
    private string _challan = "";

    [ObservableProperty]
    private bool _hasArn;

    [ObservableProperty]
    private string _arn = "";

    [ObservableProperty]
    private string _confirmText = "";

    [ObservableProperty]
    private string _note = "";

    /// <summary>Opens the window for a return whose period has ended.</summary>
    public void Open(GstReturnEntry entry)
    {
        var data = _data();
        if (data == null || !entry.CanMarkFiled)
            return;

        _entry = entry;
        _amendment = null;
        var ret = entry.Return;
        var isPayment = ret.Rule.Kind == ReturnRule.KindPayment;
        Title = (isPayment ? "Pay {0}" : "File {0}").TranslateFormat($"{ret.Rule.Name} {GstReturnsPageViewModel.PeriodText(ret)}");
        Subtitle = "Due {0}".TranslateFormat(DateFormatService.Format(ret.Due));

        PaysTax = entry.Figures.AmountKind == GstAmountKind.ToPay;
        Lines.Clear();

        DateLabel = PaysTax ? "Paid on".Translate() : "Filed on".Translate();
        HasArn = !isPayment;
        ConfirmText = PaysTax ? "Record Payment".Translate() : "Mark as filed".Translate();
        Note = PaysTax
            ? "This takes the amount off what you owe. It isn't counted as a business expense, since the tax was never your money.".Translate()
            : "Argo Books keeps a copy of the figures you filed, so later changes to these records show on the GST Returns page.".Translate();
        FiledOn = DateTimeOffset.Now;
        ShowPayment();
        DateError = "";
        PaidFrom = PaidFromOptions[0];
        Challan = "";
        Arn = "";
        IsOpen = true;
    }

    /// <summary>The payment's lines for the day it is paid, with the interest a late CMP-08 adds.</summary>
    private void ShowPayment()
    {
        if (_entry is not { } entry || !PaysTax || _data() is not { } data)
            return;

        var info = CurrencyInfo.GetByCode(data.Settings.Localization.Currency);
        decimal interest = GstInterest.For(data, entry.Registration, entry.Return, (FiledOn ?? DateTimeOffset.Now).Date, _rules);
        Lines.Clear();
        foreach (var (label, amount) in PaymentLines(entry.Figures))
            Lines.Add(new SalesTaxFileLine(label, info.Format(amount)));
        if (interest > 0)
            Lines.Add(new SalesTaxFileLine("Interest for paying late".Translate(), info.Format(interest)));
        NetText = info.Format((entry.Figures.Amount ?? 0m) + interest);
        Note = interest > 0
            ? "This takes the tax off what you owe. The interest is recorded as an expense on the day you pay.".Translate()
            : "This takes the amount off what you owe. It isn't counted as a business expense, since the tax was never your money.".Translate();
    }

    /// <summary>Opens the window for a filing the GST Returns page has no row of its own for, such as GSTR-1A: a date and an ARN, recorded the way the changes window says.</summary>
    public void OpenFor(GstAmendmentFiling filing)
    {
        _entry = null;
        _amendment = filing;
        Title = filing.Title;
        Subtitle = filing.Subtitle;
        PaysTax = false;
        Lines.Clear();
        DateLabel = "Filed on".Translate();
        HasArn = true;
        ConfirmText = filing.ConfirmText;
        Note = filing.Note;
        FiledOn = DateTimeOffset.Now;
        DateError = "";
        Challan = "";
        Arn = "";
        IsOpen = true;
    }

    /// <summary>The lines of a payment: the tax owed, what credit and PMT-06 already paid.</summary>
    private static IEnumerable<(string Label, decimal Amount)> PaymentLines(GstReturnFigures figures)
    {
        decimal Sum(string prefix) => figures.Lines.Where(l => l.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(l => l.Amount);
        decimal owed = Sum("sales.igst") + Sum("sales.cgst") + Sum("sales.sgst") + Sum("sales.levy") + Sum("owed.") + Sum("reverse.");
        decimal credit = Sum("paid.credit");
        decimal paidAhead = Sum("paid.pmt06");
        if (owed == 0 && credit == 0 && paidAhead == 0)
            owed = figures.Amount ?? 0m;
        yield return ("Tax owed".Translate(), owed);
        if (credit != 0)
            yield return ("Paid with credit".Translate(), -credit);
        if (paidAhead != 0)
            yield return ("Paid by PMT-06".Translate(), -paidAhead);
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _entry = null;
        _amendment = null;
    }

    [RelayCommand]
    private void Confirm()
    {
        if (_amendment is { } amendment)
        {
            var on = (FiledOn ?? DateTimeOffset.Now).Date;
            if (on < amendment.Earliest.Date)
            {
                DateError = "The date can't be before {0}.".TranslateFormat(DateFormatService.Format(amendment.Earliest));
                return;
            }

            amendment.Record(new GstFilingDetails(on, Arn));
            Close();
            return;
        }

        var data = _data();
        if (data == null || _entry is not { } entry)
            return;

        var filedOn = (FiledOn ?? DateTimeOffset.Now).Date;
        if (filedOn <= entry.Return.PeriodEnd)
        {
            DateError = "The date has to be after the period ends, on {0}.".TranslateFormat(DateFormatService.Format(entry.Return.PeriodEnd));
            return;
        }

        var details = new GstFilingDetails(filedOn, HasArn ? Arn : null, PaysTax ? Challan : null, PaysTax ? PaidFrom : null);
        Record(data, entry, details, nil: entry.Figures.IsNil, _rules);
        Close();
    }

    /// <summary>Marks a return filed with undo, keeping a copy of its figures; a GSTR-3B or CMP-08 also records the sales tax payment.</summary>
    public static void Record(CompanyData data, GstReturnEntry entry, GstFilingDetails details, bool nil, SalesTaxRulesService? rules = null)
    {
        var (filed, payment) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures, details, nil, rules);
        var interest = GstInterest.Expense(data, entry.Registration, entry.Return, details, rules);
        filed.InterestExpenseId = interest?.Expense.Id;
        var name = $"{entry.Return.Rule.Name} {GstReturnsPageViewModel.PeriodText(entry.Return)}";

        void Add()
        {
            GstFilings.Add(data, filed, payment);
            interest?.Add(data);
            Changed(data);
        }
        void Take()
        {
            GstFilings.Remove(data, filed, payment);
            interest?.Remove(data);
            Changed(data);
        }

        Add();
        HistoryFields.NoteAdded(HistoryFields.GstReturn, filed);
        App.UndoRedoManager.RecordAction(new DelegateAction("Mark {0} as filed".TranslateFormat(name), Take, Add));
        App.CompanyManager?.MarkAsChanged();
    }

    /// <summary>Takes back a filed return, with undo; a payment matched to a bank line is unmatched with it and matched again if it comes back.</summary>
    public static void UndoFiling(GstReturnEntry entry)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || !entry.IsFiled)
            return;

        // A GSTR-3B filed on the Sales Tax page before the GST Returns page existed has only the payment, which that page takes back.
        if (entry.Filed == null && entry.Payment is { } legacy)
        {
            App.SalesTaxModalsViewModel?.RemoveFiling(legacy);
            GstReturnsPageViewModel.RaiseFilingsChanged();
            return;
        }

        var filed = entry.Filed!;
        var payment = entry.Payment;
        var interest = GstInterest.Of(data, filed);
        var lines = payment == null
            ? []
            : data.BankImportSessions.SelectMany(s => s.Lines)
                .Where(l => l.MatchedRecordType == BookRecordType.SalesTaxFiling && l.MatchedRecordId == payment.Id)
                .Select(l => (Line: l, l.MatchStatus, l.MatchedDate, l.MatchConfidence))
                .ToList();
        var name = $"{entry.Return.Rule.Name} {GstReturnsPageViewModel.PeriodText(entry.Return)}";

        void Take()
        {
            GstFilings.Remove(data, filed, payment);
            interest?.Remove(data);
            foreach (var (line, _, _, _) in lines)
                new BankMatchingService().RejectMatch(line);
            Changed(data);
        }
        void Add()
        {
            GstFilings.Add(data, filed, payment);
            interest?.Add(data);
            foreach (var (line, status, date, confidence) in lines)
            {
                line.MatchStatus = status;
                line.MatchedRecordType = BookRecordType.SalesTaxFiling;
                line.MatchedRecordId = payment!.Id;
                line.MatchedDate = date;
                line.MatchConfidence = confidence;
            }
            Changed(data);
        }

        var history = HistoryFields.GstReturn.Capture(filed);
        Take();
        HistoryFields.GstReturn.Note(history, null);
        App.UndoRedoManager.RecordAction(new DelegateAction("Undo filing of {0}".TranslateFormat(name), Add, Take));
        App.CompanyManager?.MarkAsChanged();
    }

    private static void Changed(CompanyData data)
    {
        data.MarkAsModified();
        GstReturnsPageViewModel.RaiseFilingsChanged();
    }
}

/// <summary>The window that files a nil GSTR-1, GSTR-3B or CMP-08 by SMS: the message to send to 14409, the confirmation, and the ARN the portal texts back.</summary>
public partial class NilReturnSmsModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly SalesTaxRulesService _rules;
    private GstReturnEntry? _entry;
    private string _confirmation = "";

    public NilReturnSmsModalViewModel() : this(() => App.CompanyManager?.CompanyData, SalesTaxRulesService.Shared)
    {
    }

    public NilReturnSmsModalViewModel(Func<CompanyData?> data, SalesTaxRulesService rules)
    {
        _data = data;
        _rules = rules;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _intro = "";

    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    private string _replyIntro = "";

    [ObservableProperty]
    private string _reply = "";

    [ObservableProperty]
    private string _arn = "";

    [ObservableProperty]
    private DateTimeOffset? _filedOn;

    [ObservableProperty]
    private string _dateError = "";

    [ObservableProperty]
    private string _status = "";

    partial void OnFiledOnChanged(DateTimeOffset? value) => DateError = "";

    /// <summary>Opens the window for a nil return the portal takes by SMS.</summary>
    public void Open(GstReturnEntry entry)
    {
        var ret = entry.Return;
        if (!entry.CanFileBySms || GstNilSms.Message(ret.Rule.Id, entry.Registration.Number, ret.PeriodEnd) is not { } message)
            return;

        _entry = entry;
        _confirmation = GstNilSms.Confirmation(ret.Rule.Id)! + " ";
        Title = "File a nil {0} by SMS".TranslateFormat(ret.Rule.Name);
        Intro = "There's nothing to report for {0}, so you can file by SMS. From the mobile number registered on the GST portal, send this to {1}:"
            .TranslateFormat(GstReturnsPageViewModel.PeriodText(ret), GstNilSms.Number);
        Message = message;
        // The code comes from a sender that can't take replies, so the confirmation goes to 14409 as a new message.
        ReplyIntro = "You'll get a 6-digit code back. Within 30 minutes, send this to {0} as a new message:".TranslateFormat(GstNilSms.Number);
        Reply = $"{_confirmation}<{"code".Translate()}>";
        Arn = "";
        FiledOn = DateTimeOffset.Now;
        DateError = "";
        Status = "";
        IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _entry = null;
    }

    [RelayCommand]
    private async Task CopyMessage()
    {
        if (await App.CopyToClipboardAsync(Message))
            Status = "Copied.".Translate();
    }

    [RelayCommand]
    private async Task CopyReply()
    {
        if (await App.CopyToClipboardAsync(_confirmation))
            Status = "Copied. Add the code after it.".Translate();
    }

    [RelayCommand]
    private void MarkFiled()
    {
        var data = _data();
        if (data == null || _entry is not { } entry)
            return;

        var filedOn = (FiledOn ?? DateTimeOffset.Now).Date;
        if (filedOn <= entry.Return.PeriodEnd)
        {
            DateError = "The date has to be after the period ends, on {0}.".TranslateFormat(DateFormatService.Format(entry.Return.PeriodEnd));
            return;
        }

        GstFileModalViewModel.Record(data, entry, new GstFilingDetails(filedOn, Arn, BySms: true), nil: true, _rules);
        Close();
    }
}
