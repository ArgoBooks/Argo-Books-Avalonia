using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>A label and its value on the RPN card.</summary>
public sealed record IeRpnField(string Label, string Value);

/// <summary>A line of the final pay in the leaving window.</summary>
public sealed record IeLeavingLine(string Name, string Amount, bool IsTotal = false);

/// <summary>How the Irish employee and leaving windows write amounts, dates and percents, and read typed amounts.</summary>
internal static class IeEmployeeText
{
    private const string Currency = "EUR";

    public static string Amount(decimal amount) => MoneyFormat.Number(amount, Currency);

    public static string Euros(decimal amount) => MoneyFormat.Format(amount, Currency, "€", 2);

    /// <summary>A whole amount without cents, such as €42,000, and any other amount with them.</summary>
    public static string ShortEuros(decimal amount) => MoneyFormat.Format(amount, Currency, "€", amount == decimal.Truncate(amount) ? 0 : 2);

    public static string Percent(decimal percent) => percent.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    public static string Count(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string CardDate(DateTime date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static string CardTime(DateTime time) => time.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>An amount as typed: blank is zero, and anything that isn't a number gives false.</summary>
    public static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        string typed = text.Trim().Replace("€", string.Empty, StringComparison.Ordinal).Trim();
        return decimal.TryParse(typed, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    }

    public static bool IsAmount(string? text) => TryAmount(text, out decimal amount) && amount >= 0m;

    public static decimal AmountOf(string? text) => TryAmount(text, out decimal amount) ? amount : 0m;

    public static string Typed(decimal amount) => amount == 0m ? string.Empty : Amount(amount);

    public static string TypedCount(decimal? value) => value is { } number ? Count(number) : string.Empty;

    public static DateTimeOffset? Offset(DateTime? date) => date is { } day ? new DateTimeOffset(day.Date) : null;
}

/// <summary>One pension taken through payroll on the Pension and benefits tab.</summary>
public sealed partial class IePensionRow : ObservableObject
{
    private readonly Action _changed;
    private readonly IePension _saved;

    public IePensionRow(IePension saved, Action changed)
    {
        _saved = saved.Copy();
        _changed = changed;
        _typeIndex = (int)saved.Type;
        _provider = saved.Provider;
        _tracingNumber = saved.TracingNumber;
        _employeeAmount = IeEmployeeText.Typed(saved.EmployeeAmount);
        _employeeKindIndex = (int)saved.EmployeeKind;
        _employerAmount = IeEmployeeText.Typed(saved.EmployerAmount);
        _employerKindIndex = (int)saved.EmployerKind;
    }

    /// <summary>The kinds in the order of <see cref="IePensionType"/>, so the index is the kind.</summary>
    public static IReadOnlyList<string> Types { get; } =
    [
        "Occupational scheme".Translate(), "AVC".Translate(), "PRSA".Translate(), "Retirement annuity contract (RAC)".Translate(), "PEPP".Translate(),
        "Income continuance".Translate(),
    ];

    /// <summary>The ways an amount is given, in the order of <see cref="IeAmountKind"/>.</summary>
    public static IReadOnlyList<string> Kinds { get; } = ["% of pay".Translate(), "€ each pay".Translate()];

    [ObservableProperty]
    private int _typeIndex;

    [ObservableProperty]
    private string _provider;

    [ObservableProperty]
    private string _tracingNumber;

    [ObservableProperty]
    private string _employeeAmount;

    [ObservableProperty]
    private int _employeeKindIndex;

    [ObservableProperty]
    private string _employerAmount;

    [ObservableProperty]
    private int _employerKindIndex;

    public bool IsValid => IeEmployeeText.IsAmount(EmployeeAmount) && IeEmployeeText.IsAmount(EmployerAmount);

    public IePension ToSaved()
    {
        IePension pension = _saved.Copy();
        pension.Type = (IePensionType)Math.Clamp(TypeIndex, 0, Types.Count - 1);
        pension.Provider = Provider.Trim();
        pension.TracingNumber = TracingNumber.Trim().ToUpperInvariant();
        pension.EmployeeKind = (IeAmountKind)Math.Clamp(EmployeeKindIndex, 0, 1);
        pension.EmployeeAmount = IeEmployeeText.AmountOf(EmployeeAmount);
        pension.EmployerKind = (IeAmountKind)Math.Clamp(EmployerKindIndex, 0, 1);
        pension.EmployerAmount = IeEmployeeText.AmountOf(EmployerAmount);
        return pension;
    }

    public string Snapshot() => string.Join('|', TypeIndex, Provider, TracingNumber, EmployeeAmount, EmployeeKindIndex, EmployerAmount, EmployerKindIndex);

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        _changed();
    }
}

/// <summary>A van, accommodation, preferential loan or other benefit on the Pension and benefits tab.</summary>
public sealed partial class IeOtherBenefitRow : ObservableObject
{
    private readonly Action _changed;
    private readonly IeOtherBenefit _saved;

    public IeOtherBenefitRow(IeOtherBenefit saved, Action changed)
    {
        _saved = saved.Copy();
        _changed = changed;
        _kindIndex = (int)saved.Kind;
        _description = saved.Description;
        _yearlyValue = IeEmployeeText.Typed(saved.YearlyValue);
        _spreadOverYear = saved.SpreadOverYear;
        _loanKindIndex = saved.LoanKind == IeLoanKind.QualifyingHomeLoan ? 0 : 1;
        _loanBalance = IeEmployeeText.Typed(saved.LoanBalance);
        _interestPaid = IeEmployeeText.Typed(saved.InterestPaid);
    }

    /// <summary>The kinds in the order of <see cref="IeOtherBenefitKind"/>, so the index is the kind.</summary>
    public static IReadOnlyList<string> Kinds { get; } = ["Van".Translate(), "Accommodation".Translate(), "Preferential loan".Translate(), "Other".Translate()];

    /// <summary>The loan kinds in the order of <see cref="IeLoanKind"/>.</summary>
    public static IReadOnlyList<string> LoanKinds { get; } = ["Qualifying home loan".Translate(), "Other loan".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoan), nameof(HasValue))]
    private int _kindIndex;

    [ObservableProperty]
    private string _description;

    [ObservableProperty]
    private string _yearlyValue;

    [ObservableProperty]
    private bool _spreadOverYear;

    [ObservableProperty]
    private int _loanKindIndex;

    [ObservableProperty]
    private string _loanBalance;

    [ObservableProperty]
    private string _interestPaid;

    private IeOtherBenefitKind Kind => (IeOtherBenefitKind)Math.Clamp(KindIndex, 0, Kinds.Count - 1);

    /// <summary>A preferential loan's value comes from its balance and the interest paid, so it shows those instead of a yearly value.</summary>
    public bool IsLoan => Kind == IeOtherBenefitKind.PreferentialLoan;

    public bool HasValue => !IsLoan;

    public bool IsValid => IeEmployeeText.IsAmount(YearlyValue) && IeEmployeeText.IsAmount(LoanBalance) && IeEmployeeText.IsAmount(InterestPaid);

    partial void OnKindIndexChanged(int value)
    {
        // Vans, accommodation and loans are spread over the year unless the user says otherwise.
        SpreadOverYear = (IeOtherBenefitKind)Math.Clamp(value, 0, Kinds.Count - 1) != IeOtherBenefitKind.Other;
    }

    public IeOtherBenefit ToSaved()
    {
        IeOtherBenefit benefit = _saved.Copy();
        benefit.Kind = Kind;
        benefit.Description = Description.Trim();
        benefit.YearlyValue = IsLoan ? 0m : IeEmployeeText.AmountOf(YearlyValue);
        benefit.SpreadOverYear = SpreadOverYear;
        benefit.LoanKind = IsLoan ? (LoanKindIndex == 0 ? IeLoanKind.QualifyingHomeLoan : IeLoanKind.Other) : null;
        benefit.LoanBalance = IsLoan ? IeEmployeeText.AmountOf(LoanBalance) : 0m;
        benefit.InterestPaid = IsLoan ? IeEmployeeText.AmountOf(InterestPaid) : 0m;
        return benefit;
    }

    public string Snapshot() => string.Join('|', KindIndex, Description, YearlyValue, SpreadOverYear, LoanKindIndex, LoanBalance, InterestPaid);

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        _changed();
    }
}

/// <summary>A voucher or gift given this year, which may be a tax-free small benefit.</summary>
public sealed partial class IeSmallBenefitRow : ObservableObject
{
    private readonly Action _changed;

    public IeSmallBenefitRow(IeSmallBenefit saved, Action changed)
    {
        _changed = changed;
        _date = IeEmployeeText.Offset(saved.Date == default ? null : saved.Date);
        _description = saved.Description;
        _amount = IeEmployeeText.Typed(saved.Amount);
        _isCash = saved.IsCash;
    }

    [ObservableProperty]
    private DateTimeOffset? _date;

    [ObservableProperty]
    private string _description;

    [ObservableProperty]
    private string _amount;

    [ObservableProperty]
    private bool _isCash;

    public bool IsValid => Date != null && IeEmployeeText.IsAmount(Amount) && IeEmployeeText.AmountOf(Amount) > 0m;

    public IeSmallBenefit ToSaved() => new()
    {
        Date = Date?.Date ?? default,
        Description = Description.Trim(),
        Amount = IeEmployeeText.AmountOf(Amount),
        IsCash = IsCash,
    };

    public string Snapshot() => string.Join('|', Date, Description, Amount, IsCash);

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        _changed();
    }
}
