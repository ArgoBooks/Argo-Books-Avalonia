using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Pay tab: how often and how much, hours, the minimum wage, earlier pay, allowances, a company car, staff loans and annual leave.</summary>
public partial class ZaEmployeeModalViewModel
{
    private List<ZaPayChange> _earlierPays = [];
    private bool _hadPayChanges;

    public IReadOnlyList<ZaChoice<PayFrequency>> Frequencies { get; } =
    [
        new(PayFrequency.Weekly, "Weekly".Translate()), new(PayFrequency.Biweekly, "Fortnightly".Translate()), new(PayFrequency.Monthly, "Monthly".Translate()),
    ];

    public IReadOnlyList<ZaChoice<PayType>> PayTypes { get; } = [new(PayType.Salary, "Salary".Translate()), new(PayType.Hourly, "Hourly".Translate())];

    public IReadOnlyList<ZaChoice<ZaAllowanceKind>> AllowanceKinds { get; } =
    [
        new(ZaAllowanceKind.Travel, "Travel allowance".Translate()), new(ZaAllowanceKind.CellPhone, "Cell phone allowance".Translate()),
        new(ZaAllowanceKind.OtherTaxable, "Other taxable allowance".Translate()), new(ZaAllowanceKind.OtherNotTaxable, "Non-taxable allowance".Translate()),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PayUnit))]
    private int _frequencyIndex = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSalary), nameof(PayUnit))]
    private int _payTypeIndex;

    public bool IsSalary => PayKind == PayType.Salary;

    public string PayUnit => !IsSalary ? "an hour".Translate() : Frequency switch
    {
        PayFrequency.Weekly => "a week".Translate(),
        PayFrequency.Biweekly => "a fortnight".Translate(),
        PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
        _ => "a month".Translate(),
    };

    [ObservableProperty]
    private string _payAmount = string.Empty;

    [ObservableProperty]
    private string _payYearly = string.Empty;

    [ObservableProperty]
    private string _payError = string.Empty;

    [ObservableProperty]
    private string _hoursPerWeek = string.Empty;

    [ObservableProperty]
    private string _daysPerWeek = "5";

    [ObservableProperty]
    private string _hoursError = string.Empty;

    [ObservableProperty]
    private bool _worksSundays;

    [ObservableProperty]
    private IReadOnlyList<ZaChoice<ZaWageMeasureKind>> _minimumChoices = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOwnMinimum))]
    private int _minimumIndex;

    public bool IsOwnMinimum => MinimumKind == ZaWageMeasureKind.Own;

    [ObservableProperty]
    private string _ownMinimum = string.Empty;

    [ObservableProperty]
    private bool _isLearner;

    [ObservableProperty]
    private string _minimumWarning = string.Empty;

    [ObservableProperty]
    private string _minimumError = string.Empty;

    [ObservableProperty]
    private string _earlierPay = string.Empty;

    [ObservableProperty]
    private bool _hasEarlierPay;

    [ObservableProperty]
    private DateTimeOffset? _payFrom;

    [ObservableProperty]
    private string _payFromError = string.Empty;

    public ObservableCollection<ZaAllowanceRow> Allowances { get; } = [];

    [ObservableProperty]
    private string _allowancesError = string.Empty;

    [ObservableProperty]
    private bool _hasCompanyCar;

    [ObservableProperty]
    private string _carValue = string.Empty;

    [ObservableProperty]
    private bool _carMaintenancePlan;

    [ObservableProperty]
    private bool _carMostlyBusiness;

    [ObservableProperty]
    private string _carEmployeePays = string.Empty;

    [ObservableProperty]
    private string _carError = string.Empty;

    public ObservableCollection<ZaLoanRow> Loans { get; } = [];

    [ObservableProperty]
    private string _loanHelp = string.Empty;

    [ObservableProperty]
    private string _loansError = string.Empty;

    [ObservableProperty]
    private string _leaveNote = string.Empty;

    private PayFrequency Frequency => Pick(Frequencies, FrequencyIndex, PayFrequency.Monthly);

    private PayType PayKind => Pick(PayTypes, PayTypeIndex, PayType.Salary);

    private ZaWageMeasureKind MinimumKind => Pick(MinimumChoices, MinimumIndex, ZaWageMeasureKind.National);

    private int Periods => Frequency switch { PayFrequency.Weekly => 52, PayFrequency.Biweekly => 26, PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly), _ => 12 };

    private decimal Hours => ZaPayText.TryAmount(HoursPerWeek, out decimal hours) ? hours : 0m;

    /// <summary>The rate the pay is saved at: the year's salary, or the hourly rate.</summary>
    private decimal CurrentRate()
    {
        decimal amount = ZaPayText.AmountOf(PayAmount);
        return IsSalary ? amount * Periods : amount;
    }

    private decimal AnnualPay() => IsSalary ? CurrentRate() : CurrentRate() * Hours * 52m;

    private void LoadPay(Employee? e, ZaEmployee za, ZaPayrollRateTable? rates)
    {
        PayFrequency frequency = e?.PayFrequency is PayFrequency.Weekly or PayFrequency.Biweekly ? e.PayFrequency : PayFrequency.Monthly;
        FrequencyIndex = IndexOf(Frequencies, frequency);
        PayTypeIndex = IndexOf(PayTypes, e?.PayType ?? PayType.Salary);
        decimal rate = e?.PayRate ?? 0m;
        PayAmount = ZaPayText.Typed(IsSalary ? Math.Round(rate / Periods, 2, MidpointRounding.AwayFromZero) : rate);
        HoursPerWeek = e?.StandardHoursPerWeek is { } hours ? ZaPayText.Number(hours) : string.Empty;
        DaysPerWeek = ZaPayText.Number(za.DaysPerWeek);
        WorksSundays = za.WorksSundays;

        MinimumChoices = MinimumChoicesFor(rates);
        MinimumIndex = IndexOf(MinimumChoices, za.Minimum.Kind);
        OwnMinimum = ZaPayText.Typed(za.Minimum.OwnHourly);
        IsLearner = za.Minimum.Learnership;

        List<ZaPayChange> changes = za.PayChanges.OrderBy(c => c.From).ToList();
        _hadPayChanges = changes.Count > 0;
        _earlierPays = changes.Take(Math.Max(0, changes.Count - 1)).Select(c => new ZaPayChange { From = c.From, Rate = c.Rate }).ToList();
        PayFrom = changes.LastOrDefault()?.From is { } from ? new DateTimeOffset(from) : DateJoined;

        Allowances.Clear();
        foreach (ZaFixedAllowance allowance in za.Allowances)
            Allowances.Add(new ZaAllowanceRow(AllowanceKinds, allowance, Changed, RemoveAllowance));

        ZaCompanyCar? car = za.CompanyCar;
        HasCompanyCar = car != null;
        CarValue = ZaPayText.Typed(car?.DeterminedValue ?? 0m);
        CarMaintenancePlan = car?.MaintenancePlan ?? false;
        CarMostlyBusiness = car?.MostlyBusiness ?? false;
        CarEmployeePays = ZaPayText.Typed(car?.EmployeePaysMonthly ?? 0m);

        Loans.Clear();
        foreach (ZaStaffLoan loan in za.Loans)
            Loans.Add(new ZaLoanRow(loan, editing: false, Changed, RemoveLoan));
    }

    private IReadOnlyList<ZaChoice<ZaWageMeasureKind>> MinimumChoicesFor(ZaPayrollRateTable? rates)
    {
        string? national = null, publicWorks = null;
        try
        {
            if (rates != null)
            {
                national = ZaPayText.Rand(ZaMinimumWage.MinimumFor(new ZaWageMeasure(), Today, rates.MinimumWage));
                publicWorks = ZaPayText.Rand(ZaMinimumWage.MinimumFor(new ZaWageMeasure { Kind = ZaWageMeasureKind.PublicWorks }, Today, rates.MinimumWage));
            }
        }
        catch (ZaPayrollNotSupportedException)
        {
            national = publicWorks = null;
        }

        return
        [
            new(ZaWageMeasureKind.National, national == null ? "National minimum wage".Translate() : "National minimum wage, {0} an hour".TranslateFormat(national)),
            new(ZaWageMeasureKind.PublicWorks, publicWorks == null
                ? "Expanded public works programme".Translate()
                : "Expanded public works programme, {0} an hour".TranslateFormat(publicWorks)),
            new(ZaWageMeasureKind.Own, "Another minimum".Translate()),
        ];
    }

    /// <summary>Writes the Pay tab onto the shared employee fields: the type, how often, the rate and the ordinary hours.</summary>
    private void ApplyPayTo(Employee employee)
    {
        employee.PayType = PayKind;
        employee.PayFrequency = Frequency;
        employee.PayRate = CurrentRate();
        employee.StandardHoursPerWeek = Hours > 0m ? Hours : null;
    }

    private void BuildPay(ZaEmployee za)
    {
        za.DaysPerWeek = ZaPayText.TryAmount(DaysPerWeek, out decimal days) && days is >= 1m and <= 7m ? days : 5m;
        za.WorksSundays = WorksSundays;
        za.Minimum = new ZaWageMeasure
        {
            Kind = MinimumKind,
            OwnHourly = IsOwnMinimum ? ZaPayText.AmountOf(OwnMinimum) : 0m,
            Learnership = IsLearner,
        };

        // A raise is kept as a dated rate; with none, the one rate applies throughout and nothing is listed.
        if (_earlierPays.Count > 0 || _hadPayChanges)
        {
            List<ZaPayChange> changes = _earlierPays.Select(c => new ZaPayChange { From = c.From, Rate = c.Rate }).ToList();
            changes.Add(new ZaPayChange { From = PayFrom?.Date ?? DateJoined?.Date ?? Today, Rate = CurrentRate() });
            za.PayChanges = changes.OrderBy(c => c.From).ToList();
        }
        else
        {
            za.PayChanges = [];
        }

        za.Allowances = Allowances.Where(a => a.IsValid && a.IsComplete).Select(a => a.ToSaved()).ToList();
        za.CompanyCar = HasCompanyCar
            ? new ZaCompanyCar
            {
                DeterminedValue = ZaPayText.AmountOf(CarValue),
                MaintenancePlan = CarMaintenancePlan,
                MostlyBusiness = CarMostlyBusiness,
                EmployeePaysMonthly = ZaPayText.AmountOf(CarEmployeePays),
            }
            : null;
        za.Loans = Loans.Where(l => l.IsValid && l.IsComplete).Select(l => l.ToSaved()).ToList();
    }

    private void RefreshPay(CompanyData data, Employee draft, ZaPayrollRateTable rates)
    {
        decimal amount = ZaPayText.AmountOf(PayAmount);
        PayYearly = IsSalary && amount > 0m ? "({0} a year)".TranslateFormat(ZaPayText.Rand(amount * Periods)) : string.Empty;
        HasEarlierPay = _earlierPays.Count > 0;
        EarlierPay = _earlierPays.Count == 0 ? string.Empty : "Earlier pay: {0}".TranslateFormat(string.Join("; ", _earlierPays.Select(EarlierText)));

        MinimumWarning = string.Empty;
        try
        {
            if (amount > 0m && (!IsSalary || Hours > 0m))
            {
                decimal hourly = ZaMinimumWage.OrdinaryHourly(draft, amount, Frequency);
                decimal minimum = ZaMinimumWage.MinimumFor(draft.Za!.Minimum, Today, rates.MinimumWage);
                if (hourly < minimum)
                    MinimumWarning = "That's {0} an hour, under the minimum of {1} an hour.".TranslateFormat(ZaPayText.Rand(hourly), ZaPayText.Rand(minimum));
            }
        }
        catch (ZaPayrollNotSupportedException)
        {
            MinimumWarning = string.Empty;
        }

        try
        {
            LoanHelp = "Loans of {0} or less are ignored. On bigger loans, interest below the official rate ({1} now) is a taxable benefit.".TranslateFormat(
                ZaPayText.WholeRand(rates.FringeBenefits.CasualLoanLimit), ZaPayText.Percent(ZaFringeBenefits.OfficialRate(Today, rates.FringeBenefits)));
        }
        catch (ZaPayrollNotSupportedException)
        {
            LoanHelp = string.Empty;
        }

        Dictionary<string, decimal> repaid = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft)
            .SelectMany(r => r.Lines)
            .Where(l => l.EmployeeId == draft.Id && l.Za != null)
            .SelectMany(l => l.Za!.Recoveries)
            .Where(r => r.Code == ZaRecovery.LoanCode && r.LoanId != null)
            .GroupBy(r => r.LoanId!)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
        foreach (ZaLoanRow loan in Loans)
        {
            decimal lent = ZaPayText.AmountOf(loan.Amount);
            loan.Summary = "Lent {0}  {1}  Interest {2}  Repaid {3} a pay".TranslateFormat(
                loan.LentOn is { } on ? ZaPayText.Date(on.Date) : string.Empty, ZaPayText.Rand(lent),
                ZaPayText.Percent(ZaPayText.AmountOf(loan.Interest) / 100m), ZaPayText.Rand(ZaPayText.AmountOf(loan.Repayment)));
            loan.Owing = "Owing now {0}".TranslateFormat(ZaPayText.Rand(Math.Max(0m, lent - repaid.GetValueOrDefault(loan.Id))));
        }

        decimal balance = ZaLeave.Balance(data, draft, Today);
        decimal built = ZaLeave.BuiltPerPay(draft.Za!.DaysPerWeek, Periods, rates.Bcea);
        LeaveNote = (Frequency switch
        {
            PayFrequency.Weekly => "{0} days unused. Builds {1} days a week.",
            PayFrequency.Biweekly => "{0} days unused. Builds {1} days a fortnight.",
            PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
            _ => "{0} days unused. Builds {1} days a month.",
        }).TranslateFormat(ZaPayText.Days(balance), ZaPayText.Days(built));
    }

    private string EarlierText(ZaPayChange change)
    {
        string date = ZaPayText.Date(change.From);
        if (!IsSalary)
            return "{0} {1} an hour".TranslateFormat(date, ZaPayText.Rand(change.Rate));
        string amount = ZaPayText.Rand(Math.Round(change.Rate / Periods, 2, MidpointRounding.AwayFromZero));
        return (Frequency switch
        {
            PayFrequency.Weekly => "{0} {1} a week",
            PayFrequency.Biweekly => "{0} {1} a fortnight",
            PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
            _ => "{0} {1} a month",
        }).TranslateFormat(date, amount);
    }

    private bool ValidatePay()
    {
        PayError = !ZaPayText.TryAmount(PayAmount, out decimal amount) || amount < 0m
            ? "Enter amounts as numbers, like 25,000.".Translate()
            : amount == 0m ? "Enter their pay.".Translate() : string.Empty;
        HoursError = !ZaPayText.TryAmount(HoursPerWeek, out decimal hours) || hours <= 0m || hours > 168m
            ? "Enter their ordinary hours a week, such as 45.".Translate()
            : !ZaPayText.TryAmount(DaysPerWeek, out decimal days) || days < 1m || days > 7m
                ? "Enter the working days a week, from 1 to 7.".Translate()
                : string.Empty;
        DateTime? lastEarlier = _earlierPays.Count > 0 ? _earlierPays.Max(c => c.From) : null;
        PayFromError = lastEarlier == null ? string.Empty
            : PayFrom == null ? "Enter the date this pay starts.".Translate()
            : PayFrom.Value.Date <= lastEarlier.Value ? "A raise starts after the pay before it, which started on {0}.".TranslateFormat(ZaPayText.Date(lastEarlier.Value))
            : string.Empty;
        MinimumError = IsOwnMinimum && (!ZaPayText.TryAmount(OwnMinimum, out decimal own) || own <= 0m) ? "Enter the minimum an hour.".Translate() : string.Empty;
        AllowancesError = Allowances.Any(a => !a.IsValid)
            ? "Enter amounts as numbers, like 25,000.".Translate()
            : Allowances.Any(a => ZaPayText.AmountOf(a.Monthly) > 0m && a.Name.Trim().Length == 0)
                ? "Give each allowance a name and an amount a month.".Translate()
                : string.Empty;
        CarError = !HasCompanyCar ? string.Empty
            : !ZaPayText.TryAmount(CarValue, out decimal value) || value <= 0m ? "Enter the car's determined value.".Translate()
            : !ZaPayText.TryAmount(CarEmployeePays, out decimal pays) || pays < 0m ? "Enter amounts as numbers, like 25,000.".Translate()
            : string.Empty;
        LoansError = Loans.Any(l => !l.IsValid)
            ? "Enter amounts as numbers, like 25,000.".Translate()
            : Loans.Any(l => ZaPayText.AmountOf(l.Amount) > 0m && l.LentOn == null)
                ? "Give each loan the date it was lent and an amount.".Translate()
                : string.Empty;
        return PayError.Length + HoursError.Length + PayFromError.Length + MinimumError.Length + AllowancesError.Length + CarError.Length + LoansError.Length == 0;
    }

    /// <summary>Keeps the pay shown as the one before the raise, and starts a new one from the first of next month at the same amount.</summary>
    [RelayCommand]
    private void AddRaise()
    {
        if (!ZaPayText.TryAmount(PayAmount, out decimal amount) || amount <= 0m)
        {
            PayError = "Enter the pay before adding a raise.".Translate();
            SelectedTab = 1;
            return;
        }

        DateTime from = PayFrom?.Date ?? DateJoined?.Date ?? Today;
        _earlierPays.Add(new ZaPayChange { From = from, Rate = CurrentRate() });
        DateTime next = new DateTime(Today.Year, Today.Month, 1).AddMonths(1);
        PayFrom = new DateTimeOffset(next > from ? next : from.AddMonths(1));
        PayError = string.Empty;
        Refresh();
    }

    [RelayCommand]
    private void AddAllowance()
    {
        ZaAllowanceKind kind = Allowances.Any(a => a.Kind == ZaAllowanceKind.Travel) ? ZaAllowanceKind.OtherTaxable : ZaAllowanceKind.Travel;
        Allowances.Add(new ZaAllowanceRow(AllowanceKinds, new ZaFixedAllowance { Kind = kind, Name = AllowanceKinds[IndexOf(AllowanceKinds, kind)].Label },
            Changed, RemoveAllowance));
    }

    private void RemoveAllowance(ZaAllowanceRow row)
    {
        Allowances.Remove(row);
        Changed();
    }

    [RelayCommand]
    private void AddLoan()
    {
        Loans.Add(new ZaLoanRow(new ZaStaffLoan { Id = NextLoanId(), Name = "Staff loan".Translate(), LentOn = Today }, editing: true, Changed, RemoveLoan));
        Changed();
    }

    private void RemoveLoan(ZaLoanRow row)
    {
        Loans.Remove(row);
        Changed();
    }

    // Repayments on pay lines name their loan by id, so a new loan takes an id no other employee's loan has.
    private string NextLoanId()
    {
        HashSet<string> taken = (Data?.Employees ?? []).SelectMany(e => e.Za?.Loans ?? []).Select(l => l.Id).Concat(Loans.Select(l => l.Id))
            .ToHashSet(StringComparer.Ordinal);
        int n = 1;
        while (taken.Contains($"LOAN-{n:D3}"))
            n++;
        return $"LOAN-{n:D3}";
    }

    private string PaySnapshot() => string.Join(';', new object?[]
    {
        FrequencyIndex, PayTypeIndex, PayAmount, HoursPerWeek, DaysPerWeek, WorksSundays, MinimumIndex, OwnMinimum, IsLearner, PayFrom, _earlierPays.Count,
        string.Join(',', Allowances.Select(a => a.Snapshot())), HasCompanyCar, CarValue, CarMaintenancePlan, CarMostlyBusiness, CarEmployeePays,
        string.Join(',', Loans.Select(l => l.Snapshot())),
    });
}
