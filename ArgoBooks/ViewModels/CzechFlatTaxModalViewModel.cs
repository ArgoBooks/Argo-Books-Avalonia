using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A year in the year picker.</summary>
public sealed record CzechYearOption(int Year)
{
    public override string ToString() => Year.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A flat tax band in the band picker; band 0 is a year outside the flat tax.</summary>
public sealed record CzechBandOption(int Number, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Where most of the income comes from, in the activity picker.</summary>
public sealed record CzechActivityOption(CzechFlatTaxActivity Activity, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One band in the bands table: what it costs each month and the income it allows.</summary>
public sealed record CzechBandRow(string Name, string Monthly, string Tax, string Social, string Health, string Limit, bool IsCurrent);

/// <summary>One month in the payments list, which marks it paid, changes the day it was paid or takes the payment back.</summary>
public sealed partial class CzechMonthRow : ObservableObject
{
    private readonly CzechFlatTaxModalViewModel _owner;

    public CzechMonthRow(CzechFlatTaxMonth month, string name, string due, string amount, string status, bool isNext, CzechFlatTaxModalViewModel owner)
    {
        Month = month;
        Name = name;
        Due = due;
        Amount = amount;
        Status = status;
        IsNext = isNext;
        _owner = owner;
        _paidDate = month.PaidOn is { } paid ? new DateTimeOffset(paid.Date) : null;
    }

    public CzechFlatTaxMonth Month { get; }
    public string Name { get; }
    public string Due { get; }
    public string Amount { get; }
    public string Status { get; }
    public bool IsPaid => Month.Payment != null;
    public bool IsNext { get; }

    /// <summary>True while the row shows its paid date for changing.</summary>
    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private DateTimeOffset? _paidDate;

    partial void OnPaidDateChanged(DateTimeOffset? value)
    {
        if (value is { } date)
            _owner.ChangeDate(this, date.Date);
    }

    [RelayCommand]
    private void MarkPaid() => _owner.MarkPaid(this);

    [RelayCommand]
    private void Edit() => IsEditing = !IsEditing;

    [RelayCommand]
    private void MarkNotPaid() => _owner.MarkNotPaid(this);
}

/// <summary>The flat tax tracker: a Czech sole trader's band, the year's income against its limit, and the monthly payments.</summary>
public partial class CzechFlatTaxModalViewModel : ViewModelBase
{
    private static readonly string[] MonthNames =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    private readonly Func<DateTime> _today;
    private bool _loading;

    public CzechFlatTaxModalViewModel() : this(null)
    {
    }

    public CzechFlatTaxModalViewModel(Func<DateTime>? today)
    {
        _today = today ?? (() => DateTime.Today);
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>True for a VAT payer, whom the flat tax is closed to (§ 2a(1)(a)(3)).</summary>
    [ObservableProperty]
    private bool _isVatPayer;

    /// <summary>True when the year is past the one the owner became a VAT payer in, so the window only says the flat tax is closed.</summary>
    [ObservableProperty]
    private bool _isClosed;

    /// <summary>True for the year the owner became a VAT payer in, which the flat tax ends with.</summary>
    [ObservableProperty]
    private bool _endsWithVat;

    [ObservableProperty]
    private string _vatEndText = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _vatPayerDate;

    [ObservableProperty]
    private bool _showYearPicker;

    [ObservableProperty]
    private bool _hasYear;

    /// <summary>True once the year's official amounts are known.</summary>
    [ObservableProperty]
    private bool _hasAmounts;

    [ObservableProperty]
    private string _noAmountsText = string.Empty;

    [ObservableProperty]
    private string _setupHint = string.Empty;

    public ObservableCollection<CzechYearOption> Years { get; } = [];

    [ObservableProperty]
    private CzechYearOption? _selectedYear;

    public IReadOnlyList<CzechBandOption> Bands { get; } =
    [
        new(1, "Band {0}".TranslateFormat(1)),
        new(2, "Band {0}".TranslateFormat(2)),
        new(3, "Band {0}".TranslateFormat(3)),
        new(0, "Not in the flat tax".Translate())
    ];

    [ObservableProperty]
    private CzechBandOption? _selectedBand;

    public IReadOnlyList<CzechActivityOption> Activities { get; } =
    [
        new(CzechFlatTaxActivity.MostlySixtyOrEighty, "Mostly trades (60% or 80% flat-rate expenses)".Translate()),
        new(CzechFlatTaxActivity.MostlyEighty, "Mostly crafts or farming (80% flat-rate expenses)".Translate()),
        new(CzechFlatTaxActivity.Any, "Any other mix".Translate())
    ];

    [ObservableProperty]
    private CzechActivityOption? _selectedActivity;

    [ObservableProperty]
    private bool _eetOff;

    /// <summary>True for band 1 from 2027, when the EET OFF surcharge exists.</summary>
    [ObservableProperty]
    private bool _showEetOff;

    [ObservableProperty]
    private string _monthlyText = string.Empty;

    [ObservableProperty]
    private string _monthlyDetail = string.Empty;

    [ObservableProperty]
    private string _nextText = string.Empty;

    [ObservableProperty]
    private string _nextDetail = string.Empty;

    [ObservableProperty]
    private string _paidText = string.Empty;

    [ObservableProperty]
    private string _paidDetail = string.Empty;

    [ObservableProperty]
    private string _incomeText = string.Empty;

    [ObservableProperty]
    private string _incomeDetail = string.Empty;

    [ObservableProperty]
    private double _incomePercent;

    [ObservableProperty]
    private string _limitText = string.Empty;

    [ObservableProperty]
    private string _limitReason = string.Empty;

    [ObservableProperty]
    private bool _isOverLimit;

    [ObservableProperty]
    private string _noticeText = string.Empty;

    [ObservableProperty]
    private bool _showNotice;

    public ObservableCollection<CzechBandRow> BandRows { get; } = [];

    public ObservableCollection<CzechMonthRow> Months { get; } = [];

    /// <summary>Opens the window at <paramref name="year"/>, or at this year.</summary>
    public void Open(int? year = null)
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;

        var today = _today();
        _loading = true;
        Years.Clear();
        var last = Math.Max(today.Year, CzechFlatTax.FirstYear);
        while (CzechFlatTax.BandsFor(last + 1).Count > 0)
            last++;
        for (var y = CzechFlatTax.FirstYear; y <= last; y++)
            Years.Add(new CzechYearOption(y));
        SelectedYear = Years.FirstOrDefault(y => y.Year == (year ?? today.Year)) ?? Years.Last();
        SelectedActivity = Activities.First(a => a.Activity == (data.Settings.Company.Czech?.FlatTax?.Activity ?? CzechFlatTaxActivity.Any));
        _loading = false;
        Load(data);
        IsOpen = true;
    }

    /// <summary>Opens the window at the year a Due dates row is about.</summary>
    public void OpenFor(DueDateRow row) => Open(CzechFlatTaxDueDates.YearOf(row.Id));

    [RelayCommand]
    private void Close() => IsOpen = false;

    private int Year => SelectedYear?.Year ?? _today().Year;

    partial void OnSelectedYearChanged(CzechYearOption? value)
    {
        if (!_loading)
            Reload();
    }

    partial void OnSelectedBandChanged(CzechBandOption? value)
    {
        if (value != null)
            Save(entry =>
            {
                entry.Band = value.Number;
                entry.EetOff = entry.EetOff && value.Number == 1;
            });
    }

    partial void OnSelectedActivityChanged(CzechActivityOption? value)
    {
        if (_loading || value == null || Setup() is not { } setup)
            return;
        setup.Activity = value.Activity;
        App.CompanyManager?.MarkChangedWithoutUndo();
        Reload();
    }

    partial void OnEetOffChanged(bool value) => Save(entry => entry.EetOff = value && entry.Band == 1);

    partial void OnVatPayerDateChanged(DateTimeOffset? value)
    {
        if (_loading || Setup() is not { } setup || setup.VatPayerFrom?.Date == value?.Date)
            return;
        setup.VatPayerFrom = value?.Date;
        App.CompanyManager?.MarkChangedWithoutUndo();
        Reload();
    }

    /// <summary>Writes a choice for the year shown, starting from what it carries on from the year before.</summary>
    private void Save(Action<CzechFlatTaxYearSetup> change)
    {
        if (_loading || Setup() is not { } setup || App.CompanyManager?.CompanyData is not { } data)
            return;
        var year = Year;
        var entry = setup.Years.FirstOrDefault(y => y.Year == year);
        if (entry == null)
        {
            var carried = CzechFlatTax.ChoiceFor(data, year, _today());
            setup.Years.Add(entry = new CzechFlatTaxYearSetup { Year = year, Band = carried?.Band ?? 1, EetOff = carried?.EetOff == true });
        }
        change(entry);
        App.CompanyManager?.MarkChangedWithoutUndo();
        Reload();
    }

    private static CzechFlatTaxSetup? Setup()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return null;
        var company = data.Settings.Company;
        company.Czech ??= new CompanyCzech();
        return company.Czech.FlatTax ??= new CzechFlatTaxSetup();
    }

    private void Reload()
    {
        if (App.CompanyManager?.CompanyData is { } data)
            Load(data);
    }

    private void Load(CompanyData data)
    {
        var today = _today();
        var year = Year;
        var setup = data.Settings.Company.Czech?.FlatTax;
        var picture = CzechFlatTax.For(data, year, today);
        var lastYear = CzechFlatTax.LastYear(data, today);
        var own = setup?.Years.FirstOrDefault(y => y.Year == year);

        _loading = true;
        Title = "Flat tax {0}".TranslateFormat(year);
        IsVatPayer = CzechIds.IsVatPayer(data);
        IsClosed = IsVatPayer && picture == null && year >= lastYear;
        EndsWithVat = IsVatPayer && picture != null && year == lastYear;
        ShowYearPicker = !IsClosed || setup?.Years.Count > 0;
        SelectedBand = Bands.FirstOrDefault(b => b.Number == (picture?.BandNumber ?? own?.Band ?? -1));
        EetOff = picture?.EetOff == true;
        ShowEetOff = picture?.BandNumber == 1 && year >= CzechFlatTax.EetOffFrom;
        VatPayerDate = CzechFlatTax.VatPayerFrom(data) is { } from ? new DateTimeOffset(from) : null;
        _loading = false;

        HasYear = picture != null && !IsClosed;
        HasAmounts = HasYear && picture!.Band != null;
        SetupHint = own?.Band == 0
            ? "You're not in the flat tax in {0}, so there's nothing to pay.".TranslateFormat(year)
            : "Pick the band you chose when you told the tax office you were joining the flat tax.".Translate();
        NoAmountsText = "The official monthly payments for {0} aren't in Argo Books yet. They show here once an update adds them.".TranslateFormat(year);
        VatEndText = CzechFlatTax.VatPayerFrom(data) is { } vatFrom
            ? "You're a VAT payer, so your flat tax ends on {0}. Tell the tax office by {1}, and keep paying each month until then."
                .TranslateFormat(new DateTime(year, 12, 31).ToString(DateFormats.Short), CzechFlatTax.VatNoticeBy(vatFrom).ToString(DateFormats.Short))
            : "You're a VAT payer, so your flat tax ends with the year you became one. Tell the tax office within 15 days of that day, and keep paying each month until December. When did you become a VAT payer?".Translate();
        BandRows.Clear();
        Months.Clear();
        if (picture == null || IsClosed)
            return;

        ShowNotice = !EndsWithVat && !picture.IsOverEveryBand && !picture.IsOverLimit;
        NoticeText = "To change band or leave the flat tax for {0}, tell the tax office by {1}."
            .TranslateFormat(year + 1, CzechFlatTax.NoticeBy(year + 1).ToString(DateFormats.Short));
        IncomeText = Money(picture.Income);
        IncomeDetail = "Band {0} allows up to {1}".TranslateFormat(picture.BandNumber, Money(picture.Limit));
        IncomePercent = picture.Limit == 0 ? 0 : (double)Math.Min(100m, picture.Income / picture.Limit * 100m);
        IsOverLimit = picture.IsOverLimit;
        LimitText = picture.IsOverEveryBand
            ? "Your income is past {0}, the most any band allows, so the flat tax ends with {1} and you file a usual tax return for that year."
                .TranslateFormat(Money(CzechFlatTax.TopLimit), year)
            : picture.IsOverLimit
                ? "Your income is {0} over band {1}'s limit. Tell the tax office by {2} which band your {3} income fits, or the flat tax ends with this year."
                    .TranslateFormat(Money(picture.Income - picture.Limit), picture.BandNumber, CzechFlatTax.NoticeBy(year + 1).ToString(DateFormats.Short), year)
                : "{0} left before band {1}'s limit of {2}.".TranslateFormat(Money(picture.Limit - picture.Income), picture.BandNumber, Money(picture.Limit));
        LimitReason = picture.Activity switch
        {
            CzechFlatTaxActivity.MostlyEighty => "The limit is higher because at least 75% of your income is from crafts or farming.".Translate(),
            CzechFlatTaxActivity.MostlySixtyOrEighty => "The limit is higher because at least 75% of your income is from trades.".Translate(),
            _ => "With income from a mix of activities, each band has its lowest limit.".Translate()
        };

        if (picture.Band is { } band)
        {
            MonthlyText = Money(band.Monthly);
            MonthlyDetail = "Income tax {0}, social {1}, health {2}".TranslateFormat(Money(band.Tax), Money(band.Social), Money(band.Health));
            if (picture.Next is { } nextMonth)
            {
                NextText = Money(nextMonth.Amount ?? 0m);
                NextDetail = "{0} payment, due {1}".TranslateFormat(MonthName(nextMonth.Month), nextMonth.Due.ToString(DateFormats.Short));
            }
            else
            {
                NextText = "Paid in full".Translate();
                NextDetail = "Every payment for {0} is in".TranslateFormat(picture.Year);
            }
            PaidText = Money(picture.Paid);
            PaidDetail = "{0} of 12 months".TranslateFormat(picture.PaidCount);
            foreach (var option in CzechFlatTax.BandsFor(year))
                BandRows.Add(new CzechBandRow("Band {0}".TranslateFormat(option.Number), Money(option.Monthly), Money(option.Tax), Money(option.Social),
                    Money(option.Health), Money(CzechFlatTax.Limit(option.Number, picture.Activity)), option.Number == band.Number));
        }

        var next = picture.Next?.Month;
        foreach (var month in picture.Months)
        {
            var status = month.PaidOn is { } paid
                ? "Paid {0}".TranslateFormat(paid.ToString(DateFormats.Short))
                : month.Due.Date < today.Date ? "Overdue".Translate() : month.Month == next ? "Due next".Translate() : "Coming up".Translate();
            var amount = month.Payment is { Amount: > 0m } payment ? Money(payment.Amount) : month.Amount is { } due ? Money(due) : "";
            Months.Add(new CzechMonthRow(month, MonthName(month.Month), month.Due.ToString(DateFormats.Short), amount, status, month.Month == next, this));
        }
    }

    internal void MarkPaid(CzechMonthRow row)
    {
        if (App.CompanyManager?.CompanyData is not { } data || row.IsPaid)
            return;
        var year = Year;
        var month = row.Month.Month;
        var payment = CzechFlatTaxPayments.MarkPaid(data, year, month, row.Month.Amount, _today(),
            "Flat tax for {0} {1}".TranslateFormat(MonthName(month), year));
        CzechFlatTaxRemoval? removal = null;
        Record($"Add flat tax payment '{Label(year, month)}'",
            () => removal = CzechFlatTaxPayments.Remove(data, payment),
            () =>
            {
                if (removal != null)
                    CzechFlatTaxPayments.Restore(data, removal);
            });
    }

    internal void ChangeDate(CzechMonthRow row, DateTime date)
    {
        if (App.CompanyManager?.CompanyData is not { } data || row.Month.Payment is not { } payment || payment.PaidOn.Date == date.Date)
            return;
        var before = payment.PaidOn.Date;
        App.EventLogService?.SetPendingChanges(new Dictionary<string, FieldChange>
        {
            ["Paid on"] = new() { OldValue = before.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), NewValue = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
        });
        CzechFlatTaxPayments.SetDate(data, payment, date);
        Record($"Edit flat tax payment '{Label(payment.Year, payment.Month)}'",
            () => CzechFlatTaxPayments.SetDate(data, payment, before),
            () => CzechFlatTaxPayments.SetDate(data, payment, date));
    }

    internal void MarkNotPaid(CzechMonthRow row)
    {
        if (App.CompanyManager?.CompanyData is not { } data || row.Month.Payment is not { } payment)
            return;
        var removal = CzechFlatTaxPayments.Remove(data, payment);
        Record($"Delete flat tax payment '{Label(payment.Year, payment.Month)}'",
            () => CzechFlatTaxPayments.Restore(data, removal),
            () => removal = CzechFlatTaxPayments.Remove(data, payment));
    }

    private void Record(string description, Action undo, Action redo)
    {
        var data = App.CompanyManager?.CompanyData;
        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () =>
            {
                undo();
                data?.MarkAsModified();
                Reload();
            },
            () =>
            {
                redo();
                data?.MarkAsModified();
                Reload();
            }));
        data?.MarkAsModified();
        Reload();
    }

    /// <summary>The month and year as the undo list and history name the payment, such as November 2027.</summary>
    private static string Label(int year, int month) => $"{MonthNames[month - 1]} {year.ToString(CultureInfo.InvariantCulture)}";

    private static string Money(decimal amount) => CurrencyService.Format(amount);

    private static string MonthName(int month) => MonthNames[month - 1].Translate();
}
