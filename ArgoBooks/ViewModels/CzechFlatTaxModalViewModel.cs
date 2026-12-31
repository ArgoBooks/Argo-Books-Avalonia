using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A flat tax band in the band picker.</summary>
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

/// <summary>One month in the payments list.</summary>
public sealed partial class CzechMonthRow(CzechFlatTaxMonth month, string name, string due, string amount, string status, bool isNext, Action<CzechMonthRow> markPaid) : ObservableObject
{
    public CzechFlatTaxMonth Month { get; } = month;
    public string Name { get; } = name;
    public string Due { get; } = due;
    public string Amount { get; } = amount;
    public string Status { get; } = status;
    public bool IsPaid => Month.PaidOn != null;
    public bool IsNext { get; } = isNext;

    [RelayCommand]
    private void MarkPaid() => markPaid(this);
}

/// <summary>The flat tax tracker: a Czech sole trader's band, the year's income against its limit, and the monthly payments.</summary>
public partial class CzechFlatTaxModalViewModel : ViewModelBase
{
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

    [ObservableProperty]
    private bool _hasYear;

    public ObservableCollection<CzechBandOption> Bands { get; } = [];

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

    [ObservableProperty]
    private bool _isBandOne;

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

    public ObservableCollection<CzechBandRow> BandRows { get; } = [];

    public ObservableCollection<CzechMonthRow> Months { get; } = [];

    public void Open()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;

        var year = _today().Year;
        _loading = true;
        Title = "Flat tax {0}".TranslateFormat(year);
        IsVatPayer = CzechIds.IsVatPayer(data);
        Bands.Clear();
        foreach (var band in CzechFlatTax.BandsFor(year))
            Bands.Add(new CzechBandOption(band.Number, "Band {0}".TranslateFormat(band.Number)));
        var setup = data.Settings.Company.Czech?.FlatTax;
        var chosen = setup?.Years.FirstOrDefault(y => y.Year == year);
        SelectedBand = Bands.FirstOrDefault(b => b.Number == chosen?.Band);
        SelectedActivity = Activities.First(a => a.Activity == (setup?.Activity ?? CzechFlatTaxActivity.Any));
        EetOff = chosen?.EetOff == true;
        _loading = false;
        Load(data);
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    partial void OnSelectedBandChanged(CzechBandOption? value) => Save(year => year.Band = value?.Number ?? year.Band);

    partial void OnSelectedActivityChanged(CzechActivityOption? value)
    {
        if (_loading || value == null || Setup() is not { } setup)
            return;
        setup.Activity = value.Activity;
        App.CompanyManager?.MarkAsChanged();
        Reload();
    }

    partial void OnEetOffChanged(bool value) => Save(year => year.EetOff = value);

    private void Save(Action<CzechFlatTaxYearSetup> change)
    {
        if (_loading || SelectedBand == null || Setup() is not { } setup)
            return;
        var year = _today().Year;
        var entry = setup.Years.FirstOrDefault(y => y.Year == year);
        if (entry == null)
            setup.Years.Add(entry = new CzechFlatTaxYearSetup { Year = year, Band = SelectedBand.Number });
        change(entry);
        App.CompanyManager?.MarkAsChanged();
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
        var picture = CzechFlatTax.For(data, today.Year, today);
        HasYear = picture != null && !IsVatPayer;
        IsBandOne = picture?.Band.Number == 1;
        BandRows.Clear();
        Months.Clear();
        NoticeText = "To change band or leave the flat tax for {0}, tell the tax office by {1}."
            .TranslateFormat(today.Year + 1, CzechFlatTax.NoticeBy(today.Year + 1).ToString(DateFormats.Short));
        if (picture == null)
            return;

        var band = picture.Band;
        MonthlyText = Money(band.Monthly);
        MonthlyDetail = "Income tax {0}, social {1}, health {2}".TranslateFormat(Money(band.Tax), Money(band.Social), Money(band.Health));
        if (picture.Next is { } next)
        {
            NextText = Money(next.Amount);
            NextDetail = "{0} payment, due {1}".TranslateFormat(MonthName(next.Month), next.Due.ToString(DateFormats.Short));
        }
        else
        {
            NextText = "Paid in full".Translate();
            NextDetail = "Every payment for {0} is in".TranslateFormat(picture.Year);
        }
        PaidText = Money(picture.Paid);
        PaidDetail = "{0} of 12 months".TranslateFormat(picture.PaidCount);
        IncomeText = Money(picture.Income);
        IncomeDetail = "Band {0} allows up to {1}".TranslateFormat(band.Number, Money(picture.Limit));
        IncomePercent = picture.Limit == 0 ? 0 : (double)Math.Min(100m, picture.Income / picture.Limit * 100m);
        IsOverLimit = picture.Income > picture.Limit;
        LimitText = IsOverLimit
            ? "Your income is {0} over band {1}'s limit. Tell the tax office by {2} which band your {3} income fits, or the flat tax ends with this year."
                .TranslateFormat(Money(picture.Income - picture.Limit), band.Number, CzechFlatTax.NoticeBy(picture.Year + 1).ToString(DateFormats.Short), picture.Year)
            : "{0} left before band {1}'s limit of {2}.".TranslateFormat(Money(picture.Limit - picture.Income), band.Number, Money(picture.Limit));
        LimitReason = picture.Activity switch
        {
            CzechFlatTaxActivity.MostlyEighty => "The limit is higher because at least 75% of your income is from crafts or farming.".Translate(),
            CzechFlatTaxActivity.MostlySixtyOrEighty => "The limit is higher because at least 75% of your income is from trades.".Translate(),
            _ => "With income from a mix of activities, each band has its lowest limit.".Translate()
        };

        foreach (var option in CzechFlatTax.BandsFor(picture.Year))
            BandRows.Add(new CzechBandRow("Band {0}".TranslateFormat(option.Number), Money(option.Monthly), Money(option.Tax), Money(option.Social),
                Money(option.Health), Money(CzechFlatTax.Limit(option.Number, picture.Activity)), option.Number == band.Number));

        var nextMonth = picture.Next?.Month;
        foreach (var month in picture.Months)
        {
            var status = month.PaidOn is { } paid
                ? "Paid {0}".TranslateFormat(paid.ToString(DateFormats.Short))
                : month.Due.Date < today.Date ? "Overdue".Translate() : month.Month == nextMonth ? "Due next".Translate() : "Coming up".Translate();
            Months.Add(new CzechMonthRow(month, MonthName(month.Month), month.Due.ToString(DateFormats.Short), Money(month.Amount), status,
                month.Month == nextMonth, MarkPaid));
        }
    }

    private void MarkPaid(CzechMonthRow row)
    {
        if (Setup() is not { } setup || row.IsPaid)
            return;
        setup.Payments.Add(new CzechFlatTaxPayment { Year = _today().Year, Month = row.Month.Month, PaidOn = _today(), Amount = row.Month.Amount });
        App.CompanyManager?.MarkAsChanged();
        Reload();
    }

    private static string Money(decimal amount) => CurrencyService.Format(amount);

    private static string MonthName(int month) =>
        System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(month);
}
