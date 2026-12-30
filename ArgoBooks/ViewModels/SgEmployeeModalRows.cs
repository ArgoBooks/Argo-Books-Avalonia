using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>A choice in one of the Singapore employee window's lists: the value saved and the words shown.</summary>
public sealed record SgEmployeeChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>How the Singapore employee window writes amounts, dates and percents, and reads typed amounts.</summary>
internal static class SgEmployeeText
{
    private const string Currency = "SGD";

    public static string Amount(decimal amount) => MoneyFormat.Number(amount, Currency);

    public static string Dollars(decimal amount) => MoneyFormat.Format(amount, Currency, "S$", 2);

    public static string WholeDollars(decimal amount) => MoneyFormat.Format(amount, Currency, "S$", 0);

    /// <summary>CPF is worked out in whole dollars, so its amounts show without cents unless some were typed.</summary>
    public static string Cpf(decimal amount) => MoneyFormat.Number(amount, Currency, amount == decimal.Truncate(amount) ? 0 : 2);

    public static string Date(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    public static string LongDate(DateTime date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    public static string MonthYear(DateTime month) => $"{month.ToString("MMMM", CultureInfo.InvariantCulture).Translate()} {month.Year}";

    public static string ShortMonth(DateTime date) => date.ToString("MMM", CultureInfo.InvariantCulture).Translate();

    public static string DayMonth(DateTime date) => $"{date.Day} {ShortMonth(date)}";

    public static string DayFullMonth(DateTime date) => $"{date.Day} {date.ToString("MMMM", CultureInfo.InvariantCulture).Translate()}";

    /// <summary>A rate the edition gives as a percent, such as 12.5 for 12.5%.</summary>
    public static string Percent(decimal percent) => percent.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    public static string Count(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>An amount as typed: blank is zero, and anything that isn't a number gives false.</summary>
    public static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        string typed = text.Trim().Replace("S$", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return decimal.TryParse(typed, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    }

    public static bool IsAmount(string? text) => TryAmount(text, out decimal amount) && amount >= 0m;

    public static decimal AmountOf(string? text) => TryAmount(text, out decimal amount) ? amount : 0m;

    public static string Typed(decimal amount) => amount == 0m ? string.Empty : Amount(amount);

    public static string TypedCpf(decimal amount) => amount == 0m ? string.Empty : Cpf(amount);

    /// <summary>"1st", "2nd" and so on, for the year of service the leave entitlement follows.</summary>
    public static string Ordinal(int number) => number switch
    {
        1 => "1st".Translate(),
        2 => "2nd".Translate(),
        3 => "3rd".Translate(),
        4 => "4th".Translate(),
        5 => "5th".Translate(),
        6 => "6th".Translate(),
        7 => "7th".Translate(),
        _ => "8th".Translate(),
    };
}

/// <summary>One monthly pay item on the Pay tab, such as the basic salary or a fixed allowance, with its amount as typed.</summary>
public sealed partial class SgEmployeeSalaryRow : ObservableObject
{
    private readonly Action _changed;

    public SgEmployeeSalaryRow(IReadOnlyList<SgEmployeeChoice<string>> choices, string itemId, decimal amount, bool isPicked, Action changed)
    {
        _changed = changed;
        Choices = choices;
        _choiceIndex = Math.Max(0, choices.ToList().FindIndex(c => string.Equals(c.Value, itemId, StringComparison.OrdinalIgnoreCase)));
        _monthly = SgEmployeeText.Typed(amount);
        IsPickable = !isPicked;
    }

    public IReadOnlyList<SgEmployeeChoice<string>> Choices { get; }

    /// <summary>A row added with "Add item" picks its pay item from a list; the rest show the item's name.</summary>
    public bool IsPickable { get; }

    public bool IsNamed => !IsPickable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ItemId), nameof(Name))]
    private int _choiceIndex;

    public string ItemId => ChoiceIndex >= 0 && ChoiceIndex < Choices.Count ? Choices[ChoiceIndex].Value : string.Empty;

    public string Name => ChoiceIndex >= 0 && ChoiceIndex < Choices.Count ? Choices[ChoiceIndex].Label : string.Empty;

    [ObservableProperty]
    private string _monthly;

    public decimal Amount => SgEmployeeText.AmountOf(Monthly);

    public bool IsValid => SgEmployeeText.IsAmount(Monthly);

    partial void OnChoiceIndexChanged(int value) => _changed();

    partial void OnMonthlyChanged(string value) => _changed();
}

/// <summary>A worked-out line on the Pay tab, such as the hourly basic rate or the cost a month.</summary>
public sealed record SgEmployeeFigureRow(string Name, string Amount, bool IsTotal = false);

/// <summary>One self-help group fund on the CPF and funds tab: from the table, opted out or a fixed amount, and what it comes to this month.</summary>
public sealed partial class SgEmployeeFundRow : ObservableObject
{
    private readonly Action _changed;

    public SgEmployeeFundRow(SgFund fund, SgFundChoice? saved, Action changed)
    {
        _changed = changed;
        Fund = fund;
        Label = fund switch
        {
            SgFund.Cdac => "CDAC (Chinese)".Translate(),
            SgFund.Ecf => "ECF (Eurasian)".Translate(),
            SgFund.Mbmf => "MBMF (Muslim)".Translate(),
            _ => "SINDA (Indian)".Translate(),
        };
        _modeIndex = (int)(saved?.Mode ?? SgFundMode.Table);
        _fixedAmount = SgEmployeeText.Typed(saved?.FixedAmount ?? 0m);
        _mosqueBuilding = SgEmployeeText.Typed(saved?.MbmfParts?.MosqueBuilding ?? 0m);
        _religiousEducation = SgEmployeeText.Typed(saved?.MbmfParts?.ReligiousEducation ?? 0m);
        _mendaki = SgEmployeeText.Typed(saved?.MbmfParts?.Mendaki ?? 0m);
    }

    public SgFund Fund { get; }

    public string Label { get; }

    /// <summary>The choices in the order of <see cref="SgFundMode"/>, so the index is the mode.</summary>
    public IReadOnlyList<string> Modes { get; } = ["From the table".Translate(), "Opted out".Translate(), "Fixed amount".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOptedOut), nameof(ShowsAmount), nameof(ShowsParts), nameof(ShowsEcfFloor))]
    private int _modeIndex;

    public SgFundMode Mode => ModeIndex is >= 0 and <= 2 ? (SgFundMode)ModeIndex : SgFundMode.Table;

    public bool IsMbmf => Fund == SgFund.Mbmf;

    public bool IsOptedOut => Mode == SgFundMode.OptedOut;

    /// <summary>MUIS certificates give a fixed MBMF in three parts, so MBMF takes three amounts and the other funds one.</summary>
    public bool ShowsAmount => Mode == SgFundMode.Fixed && !IsMbmf;

    public bool ShowsParts => Mode == SgFundMode.Fixed && IsMbmf;

    public bool ShowsEcfFloor => ShowsAmount && Fund == SgFund.Ecf;

    [ObservableProperty]
    private string _fixedAmount;

    [ObservableProperty]
    private string _mosqueBuilding;

    [ObservableProperty]
    private string _religiousEducation;

    [ObservableProperty]
    private string _mendaki;

    [ObservableProperty]
    private string _thisMonth = string.Empty;

    public bool IsValid => Mode != SgFundMode.Fixed
                           || (IsMbmf
                               ? SgEmployeeText.IsAmount(MosqueBuilding) && SgEmployeeText.IsAmount(ReligiousEducation) && SgEmployeeText.IsAmount(Mendaki)
                               : SgEmployeeText.IsAmount(FixedAmount));

    /// <summary>The choice as saved; null for "From the table", which is what a fund with no entry means.</summary>
    public SgFundChoice? ToSaved() => Mode switch
    {
        SgFundMode.OptedOut => new SgFundChoice { Fund = Fund, Mode = SgFundMode.OptedOut },
        SgFundMode.Fixed when IsMbmf => new SgFundChoice
        {
            Fund = Fund,
            Mode = SgFundMode.Fixed,
            MbmfParts = new SgMbmfParts
            {
                MosqueBuilding = SgEmployeeText.AmountOf(MosqueBuilding),
                ReligiousEducation = SgEmployeeText.AmountOf(ReligiousEducation),
                Mendaki = SgEmployeeText.AmountOf(Mendaki),
            },
        },
        SgFundMode.Fixed => new SgFundChoice { Fund = Fund, Mode = SgFundMode.Fixed, FixedAmount = SgEmployeeText.AmountOf(FixedAmount) },
        _ => null,
    };

    public string Snapshot() => string.Join('|', ModeIndex, FixedAmount, MosqueBuilding, ReligiousEducation, Mendaki);

    partial void OnModeIndexChanged(int value) => _changed();

    partial void OnFixedAmountChanged(string value) => _changed();

    partial void OnMosqueBuildingChanged(string value) => _changed();

    partial void OnReligiousEducationChanged(string value) => _changed();

    partial void OnMendakiChanged(string value) => _changed();
}

/// <summary>A month this year the employer paid the employee before running payroll in Argo Books.</summary>
public sealed partial class SgEmployeeEarlierMonthRow : ObservableObject
{
    private readonly Action _changed;

    public SgEmployeeEarlierMonthRow(DateTime month, SgEarlierMonth? saved, Action changed)
    {
        _changed = changed;
        Month = new DateTime(month.Year, month.Month, 1);
        _ow = SgEmployeeText.Typed(saved?.Ow ?? 0m);
        _aw = SgEmployeeText.Typed(saved?.Aw ?? 0m);
        _cpfEmployee = SgEmployeeText.TypedCpf(saved?.CpfEmployee ?? 0m);
        _cpfEmployer = SgEmployeeText.TypedCpf(saved?.CpfEmployer ?? 0m);
        _fund = SgEmployeeText.Typed(saved?.FundAmount ?? 0m);
    }

    public DateTime Month { get; }

    public string MonthLabel => $"{SgEmployeeText.ShortMonth(Month)} {Month.Year}";

    [ObservableProperty]
    private string _ow;

    [ObservableProperty]
    private string _aw;

    [ObservableProperty]
    private string _cpfEmployee;

    [ObservableProperty]
    private string _cpfEmployer;

    [ObservableProperty]
    private string _fund;

    private IEnumerable<string> Texts => [Ow, Aw, CpfEmployee, CpfEmployer, Fund];

    public bool IsValid => Texts.All(SgEmployeeText.IsAmount);

    public bool IsEmpty => Texts.All(t => SgEmployeeText.AmountOf(t) == 0m);

    public decimal OwAmount => SgEmployeeText.AmountOf(Ow);

    public decimal AwAmount => SgEmployeeText.AmountOf(Aw);

    public decimal CpfEmployeeAmount => SgEmployeeText.AmountOf(CpfEmployee);

    public decimal CpfEmployerAmount => SgEmployeeText.AmountOf(CpfEmployer);

    public decimal FundAmount => SgEmployeeText.AmountOf(Fund);

    public SgEarlierMonth ToSaved(decimal mendaki) => new()
    {
        Month = Month,
        Ow = OwAmount,
        Aw = AwAmount,
        CpfEmployee = CpfEmployeeAmount,
        CpfEmployer = CpfEmployerAmount,
        FundAmount = FundAmount,
        MbmfMendaki = mendaki,
    };

    public string Snapshot() => string.Join('|', Texts);

    partial void OnOwChanged(string value) => _changed();

    partial void OnAwChanged(string value) => _changed();

    partial void OnCpfEmployeeChanged(string value) => _changed();

    partial void OnCpfEmployerChanged(string value) => _changed();

    partial void OnFundChanged(string value) => _changed();
}

/// <summary>One IR8A box's amount for the months paid before Argo Books, such as a) Salary.</summary>
public sealed partial class SgEmployeeIr8aRow(string key, string label, decimal amount, Action changed) : ObservableObject
{
    public string Key { get; } = key;

    public string Label { get; } = label;

    [ObservableProperty]
    private string _amount = SgEmployeeText.Typed(amount);

    public bool IsValid => SgEmployeeText.IsAmount(Amount);

    public decimal Value => SgEmployeeText.AmountOf(Amount);

    partial void OnAmountChanged(string value) => changed();
}
