using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One numbered step of what to do next.</summary>
public sealed record IeStep(string Number, string Text);

/// <summary>What the Irish filing windows lean on: the rates, the plan check, the file dialogs and the clock, each of which a test or the screens tool can replace.</summary>
internal sealed class IeFilingServices
{
    private readonly Func<bool> _hasPayroll;
    private readonly Func<DateTime>? _now;

    public IeFilingServices(IePayrollRateService? rates, Func<bool>? hasPayroll, IIeFileDialogs? files, Func<DateTime>? now)
    {
        Rates = rates ?? IePayrollRateService.Shared;
        _hasPayroll = hasPayroll ?? (() => App.HasPayrollFeatures);
        Files = files ?? IePayrollDialogs.Shared;
        _now = now;
    }

    public IePayrollRateService Rates { get; }

    public IIeFileDialogs Files { get; }

    public static string Version => AppInfo.VersionNumber;

    /// <summary>Now in Irish time: the clock given, else 09:00 on the window's day when it has one, else the computer's clock.</summary>
    public DateTime Now(DateTime? asOf) =>
        _now?.Invoke() ?? (asOf is { } day ? day.Date.AddHours(9) : IeMyFutureFundFile.IrishTime(DateTime.UtcNow));

    /// <summary>Whether the payroll plan allows the action; without it the upgrade window opens instead.</summary>
    public bool Allowed()
    {
        if (_hasPayroll())
            return true;
        App.OpenPayrollUpgrade();
        return false;
    }

    public IePayrollRateTable? RatesFor(DateTime day) => Rates.GetForDate(day);
}

/// <summary>How the Irish filing windows write dates, amounts and the engine's sentences.</summary>
internal static class IeFilingText
{
    /// <summary>An engine sentence translated, its dates as 29/01/2027 and its amounts as 1,234.56.</summary>
    public static string Sentence(string english, IEnumerable<object> args) => english.TranslateFormat([.. args.Select(Arg)]);

    public static object Arg(object arg) => arg switch
    {
        DateTime date => IeEmployeeText.CardDate(date),
        decimal amount => IeEmployeeText.Amount(amount),
        _ => arg,
    };

    /// <summary>The run's place in its year as a sentence uses it: "week 5", "period 3" or "January".</summary>
    public static string ShortRun(PayFrequency frequency, int period, DateTime payDate, int sequence = 1)
    {
        string text = frequency switch
        {
            PayFrequency.Weekly => "week {0}".TranslateFormat(period),
            PayFrequency.Biweekly or PayFrequency.FourWeekly => "period {0}".TranslateFormat(period),
            _ => PayrollDateText.MonthName(period is >= 1 and <= 12 ? new DateTime(payDate.Year, period, 1) : payDate),
        };
        return sequence > 1 ? "{0}, run {1}".TranslateFormat(text, sequence) : text;
    }

    public static string ShortRun(PayRun run)
    {
        IePayLineInfo info = IePayLineInfo.Of(run);
        return ShortRun(info.Frequency, info.Period, run.PayDate, info.Sequence);
    }

    /// <summary>"Friday 5 February".</summary>
    public static string DayDate(DateTime date) => PayrollDateText.WithDay(date, PayrollDateText.DayFullMonth(date));
}

/// <summary>The frequency, period and run number an Irish run's lines carry.</summary>
internal readonly record struct IePayLineInfo(PayFrequency Frequency, int Period, int Sequence)
{
    public static IePayLineInfo Of(PayRun run) =>
        run.Lines.Select(l => l.Ie).FirstOrDefault(i => i != null) is { } ie
            ? new IePayLineInfo(ie.Frequency, ie.PeriodNumber, Math.Max(1, ie.RunSequence))
            : new IePayLineInfo(PayFrequency.Monthly, run.PayDate.Month, 1);
}

/// <summary>One payment's card: what Revenue, NAERSA or a pension provider is owed for a period or was paid, and the boxes to record it.</summary>
public sealed partial class IePaymentCard : ObservableObject
{
    private readonly Action<IePaymentCard> _record;
    private readonly Action<IePaymentCard> _paidOnChanged;

    internal IePaymentCard(IeDue due, DateTime today, Action<IePaymentCard> record, Action<IePaymentCard> paidOnChanged)
    {
        Due = due;
        _record = record;
        _paidOnChanged = paidOnChanged;
        _paidOn = new DateTimeOffset(today.Date);
    }

    public IeDue Due { get; }

    public required string Title { get; init; }

    public required string AmountText { get; init; }

    public required string StatusText { get; init; }

    public bool IsOverdue { get; init; }

    /// <summary>Revenue's four parts, such as "Income tax 2,252.53 · USC 482.12 · PRSI 2,240.48 · LPT 45.00".</summary>
    public string Breakdown { get; init; } = string.Empty;

    public bool HasBreakdown => Breakdown.Length > 0;

    public bool IsRecorded => Due.IsPaid;

    public bool CanRecord => !Due.IsPaid;

    [ObservableProperty]
    private DateTimeOffset? _paidOn;

    [ObservableProperty]
    private string _reference = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsInterest))]
    private string _interestLine = string.Empty;

    public bool ShowsInterest => InterestLine.Length > 0;

    /// <summary>The late payment interest to record, which can be changed to match Revenue's figure.</summary>
    [ObservableProperty]
    private string _interest = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => !string.IsNullOrEmpty(Error);

    partial void OnPaidOnChanged(DateTimeOffset? value) => _paidOnChanged(this);

    [RelayCommand]
    private void Record() => _record(this);
}

/// <summary>Builds and records the payment cards for Revenue, NAERSA and the pension providers, which the Monthly statement tab and the MyFutureFund window share.</summary>
internal sealed class IePaymentCards
{
    private readonly IeFilingServices _services;
    private readonly Func<DateTime> _today;
    private readonly Action _changed;

    public IePaymentCards(IeFilingServices services, Func<DateTime> today, Action changed)
    {
        _services = services;
        _today = today;
        _changed = changed;
    }

    public IePaymentCard Card(IeDue due)
    {
        DateTime today = _today();
        string status = due.Paid is { } paid
            ? string.IsNullOrWhiteSpace(paid.Reference)
                ? "Paid {0}".TranslateFormat(IeEmployeeText.CardDate(paid.PaidOn))
                : "Paid {0} · Reference {1}".TranslateFormat(IeEmployeeText.CardDate(paid.PaidOn), paid.Reference.Trim())
            : due.DueOn.Date < today
                ? "Overdue since {0}".TranslateFormat(IeEmployeeText.CardDate(due.DueOn))
                : "Due {0}".TranslateFormat(IeEmployeeText.CardDate(due.DueOn));

        var card = new IePaymentCard(due, today, Record, InterestFor)
        {
            Title = Title(due),
            AmountText = IeEmployeeText.Euros(due.Paid?.Amount ?? due.Amount),
            StatusText = status,
            IsOverdue = !due.IsPaid && due.DueOn.Date < today,
            Breakdown = Breakdown(due),
        };
        InterestFor(card);
        return card;
    }

    /// <summary>"Revenue, January 2027", "NAERSA, pay date 29/01/2027" or "Galway Bay PRSA, January 2027".</summary>
    public static string Title(IeDue due) => due.Payee switch
    {
        IePayee.Naersa => "{0}, pay date {1}".TranslateFormat(due.Name, IeEmployeeText.CardDate(due.PeriodStart)),
        IePayee.Revenue when due.IsQuarter => "{0}, {1} to {2}".TranslateFormat(due.Name, PayrollDateText.MonthYear(due.PeriodStart), PayrollDateText.MonthYear(due.PeriodEnd)),
        _ => "{0}, {1}".TranslateFormat(due.Name, PayrollDateText.MonthYear(due.PeriodStart)),
    };

    private static string Breakdown(IeDue due)
    {
        if (due.Payee != IePayee.Revenue || due.IsPaid)
            return string.Empty;
        (string Code, string Name)[] parts =
        [
            (IeStatutoryCodes.IncomeTax, "Income tax"), (IeStatutoryCodes.Usc, "USC"), (IeStatutoryCodes.Prsi, "PRSI"), (IeStatutoryCodes.Lpt, "LPT"),
        ];
        return string.Join(" · ", parts.Where(p => due.ByCode.ContainsKey(p.Code))
            .Select(p => "{0} {1}".TranslateFormat(p.Name.Translate(), IeEmployeeText.Amount(due.ByCode[p.Code]))));
    }

    private void InterestFor(IePaymentCard card)
    {
        card.Error = null;
        if (card.Due.IsPaid || card.Due.Payee != IePayee.Revenue || card.PaidOn is not { } paidOn)
        {
            card.InterestLine = string.Empty;
            card.Interest = string.Empty;
            return;
        }

        IeLateInterest interest = IeRemittances.LateInterest(card.Due, paidOn.Date, _services.Rates);
        if (interest.Amount <= 0m)
        {
            card.InterestLine = string.Empty;
            card.Interest = string.Empty;
            return;
        }

        card.InterestLine = IeRemittances.LateInterestSentence.TranslateFormat(IeEmployeeText.CardDate(card.Due.DueOn),
            interest.DailyPercent.ToString("0.####", CultureInfo.InvariantCulture), IeEmployeeText.CardDate(interest.From),
            IeEmployeeText.Amount(interest.Amount), interest.Days);
        card.Interest = IeEmployeeText.Amount(interest.Amount);
    }

    /// <summary>Records the card's payment as one undo step: the expense, any interest as an expense of its own, and each run it clears.</summary>
    private void Record(IePaymentCard card)
    {
        if (!_services.Allowed())
            return;
        card.Error = Check(card, out decimal interest);
        if (card.Error != null || card.PaidOn is not { } paidOn || App.CompanyManager?.CompanyData is not { } data)
            return;

        IeRemittanceRecorded? recorded = IeRemittances.RecordPayment(data, card.Due, paidOn.Date, card.Reference, interest);
        if (recorded == null)
        {
            _changed();
            return;
        }

        HistoryFields.Note(Changes(card.Due, recorded.Payment));
        App.UndoRedoManager.RecordAction(new DelegateAction("Record payment to {0}".TranslateFormat(card.Due.Name),
            () =>
            {
                IeRemittances.Undo(data, recorded);
                _changed();
            },
            () =>
            {
                IeRemittances.Redo(data, recorded);
                _changed();
            }));
        _changed();
    }

    private string? Check(IePaymentCard card, out decimal interest)
    {
        interest = 0m;
        if (card.PaidOn is not { } paidOn)
            return "Choose the day you paid.".Translate();
        if (paidOn.Date > _today())
            return "The day you paid can't be after today.".Translate();
        if (card.ShowsInterest && !string.IsNullOrWhiteSpace(card.Interest) && (!IeEmployeeText.TryAmount(card.Interest, out interest) || interest < 0m))
            return "Enter the interest as a number of zero or more.".Translate();
        return null;
    }

    private static Dictionary<string, FieldChange> Changes(IeDue due, PayrollPayment payment)
    {
        var changes = new Dictionary<string, FieldChange>
        {
            ["Paid to"] = new() { NewValue = due.Name },
            ["Period"] = new() { NewValue = Title(due) },
            ["Amount"] = new() { NewValue = HistoryFields.Money(payment.Amount, "EUR") },
            ["Paid on"] = new() { NewValue = DateFormatService.Format(payment.PaidOn) },
        };
        if (!string.IsNullOrWhiteSpace(payment.Reference))
            changes["Reference"] = new() { NewValue = payment.Reference.Trim() };
        if (payment.Interest != 0m)
            changes["Interest"] = new() { NewValue = HistoryFields.Money(payment.Interest, "EUR") };
        return changes;
    }
}
