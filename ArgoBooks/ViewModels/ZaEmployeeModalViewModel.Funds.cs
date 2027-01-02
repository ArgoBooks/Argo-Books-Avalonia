using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Funds and medical aid tab: retirement funds, medical aid and unions, with what this pay puts into each and how it changes the tax.</summary>
public partial class ZaEmployeeModalViewModel
{
    public IReadOnlyList<ZaChoice<ZaFundBasis>> FundBases { get; } =
    [
        new(ZaFundBasis.PercentOfSalary, "% of salary".Translate()), new(ZaFundBasis.AmountPerMonth, "An amount a month".Translate()),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRetirementChoices), nameof(NoRetirementChoices))]
    private IReadOnlyList<ZaChoice<string>> _retirementChoices = [];

    public bool HasRetirementChoices => RetirementChoices.Count > 0;

    public bool NoRetirementChoices => !HasRetirementChoices;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnionChoices), nameof(NoUnionChoices))]
    private IReadOnlyList<ZaChoice<string>> _unionChoices = [];

    public bool HasUnionChoices => UnionChoices.Count > 0;

    public bool NoUnionChoices => !HasUnionChoices;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoMedicalChoices))]
    private IReadOnlyList<ZaChoice<string>> _medicalChoices = [];

    /// <summary>Only "No medical aid" is offered, because payroll setup has no medical scheme yet.</summary>
    public bool NoMedicalChoices => MedicalChoices.Count <= 1;

    public ObservableCollection<ZaFundRow> RetirementFunds { get; } = [];

    public ObservableCollection<ZaFundRow> Unions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMedicalAid))]
    private int _medicalIndex;

    public bool HasMedicalAid => MedicalIndex > 0 && MedicalIndex < MedicalChoices.Count;

    [ObservableProperty]
    private string _medicalPeople = string.Empty;

    [ObservableProperty]
    private string _medicalPeopleNote = string.Empty;

    [ObservableProperty]
    private string _medicalContribution = string.Empty;

    [ObservableProperty]
    private string _medicalEmployer = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFundsCard))]
    private string _medicalNote = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFundsCard))]
    private string _retirementNote = string.Empty;

    public bool HasFundsCard => MedicalNote.Length > 0 || RetirementNote.Length > 0;

    [ObservableProperty]
    private string _fundsError = string.Empty;

    private static bool IsRetirement(ZaFundKind kind) => kind is ZaFundKind.Pension or ZaFundKind.Provident or ZaFundKind.RetirementAnnuity;

    private void LoadFunds(ZaEmployee za)
    {
        ZaPayrollSetup setup = Setup;
        string missing = "A fund no longer in payroll setup".Translate();
        List<ZaChoice<string>> Choices(Func<ZaFundKind, bool> kind, IEnumerable<string> held) =>
            setup.Funds.Where(f => kind(f.Kind)).Select(f => new ZaChoice<string>(f.Id, f.Name))
                .Concat(held.Where(id => setup.Fund(id) == null).Distinct().Select(id => new ZaChoice<string>(id, missing)))
                .ToList();

        // A membership whose fund was taken out of setup stays listed, so saving doesn't quietly drop what the employee pays into it.
        List<ZaFundMembership> unions = za.Funds.Where(m => setup.Fund(m.FundId)?.Kind == ZaFundKind.UnionOrCouncil).ToList();
        List<ZaFundMembership> retirement = za.Funds.Except(unions).ToList();
        RetirementChoices = Choices(IsRetirement, retirement.Select(m => m.FundId));
        UnionChoices = Choices(k => k == ZaFundKind.UnionOrCouncil, []);
        MedicalChoices =
        [
            new ZaChoice<string>(string.Empty, "No medical aid".Translate()),
            .. Choices(k => k == ZaFundKind.MedicalAid, za.MedicalAid is { } held ? new[] { held.FundId } : Array.Empty<string>()),
        ];

        RetirementFunds.Clear();
        foreach (ZaFundMembership membership in retirement)
            RetirementFunds.Add(new ZaFundRow(RetirementChoices, FundBases, membership, Changed, RemoveFund));
        Unions.Clear();
        foreach (ZaFundMembership membership in unions)
            Unions.Add(new ZaFundRow(UnionChoices, FundBases, membership, Changed, RemoveFund));

        ZaMedicalAid? medical = za.MedicalAid;
        MedicalIndex = medical == null ? 0 : Math.Max(0, MedicalChoices.ToList().FindIndex(c => c.Value == medical.FundId));
        MedicalPeople = medical is { Members: > 0 } aid ? aid.Members.ToString(CultureInfo.InvariantCulture) : string.Empty;
        MedicalContribution = ZaPayText.Typed(medical?.MonthlyContribution ?? 0m);
        MedicalEmployer = ZaPayText.Typed(medical?.EmployerMonthly ?? 0m);
    }

    private void BuildFunds(ZaEmployee za)
    {
        za.Funds = RetirementFunds.Concat(Unions).Where(r => r.FundId.Length > 0).Select(r => r.ToSaved()).ToList();
        za.MedicalAid = HasMedicalAid
            ? new ZaMedicalAid
            {
                FundId = MedicalChoices[MedicalIndex].Value,
                Members = int.TryParse(MedicalPeople.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int members) ? members : 0,
                MonthlyContribution = ZaPayText.AmountOf(MedicalContribution),
                EmployerMonthly = ZaPayText.AmountOf(MedicalEmployer),
            }
            : null;
    }

    /// <summary>Writes each fund's share of the pay the tax card worked out, and the medical aid and retirement sentences.</summary>
    private void RefreshFunds(Employee draft, ZaPayResult? pay, ZaPayrollRateTable rates)
    {
        string name = FirstName.Length > 0 ? FirstName : "the employee".Translate();
        string thisPay = draft.PayFrequency switch
        {
            PayFrequency.Weekly => "This week: {0} from {1}, {2} from the company",
            PayFrequency.Biweekly => "This fortnight: {0} from {1}, {2} from the company",
            PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
            _ => "This month: {0} from {1}, {2} from the company",
        };
        ZaPayrollSetup setup = Setup;
        List<PayrollStatutoryLine> statutory = pay?.Line.Statutory ?? [];

        decimal employeeRetirement = 0m, employerRetirement = 0m;
        HashSet<ZaFundKind> kinds = [];
        foreach (ZaFundRow row in RetirementFunds.Concat(Unions))
        {
            List<PayrollStatutoryLine> lines = statutory
                .Where(s => s.AgencyId == ZaStatutoryCodes.FundAgencyPrefix + row.FundId && s.Code != ZaStatutoryCodes.Medical)
                .ToList();
            decimal employee = lines.Sum(s => s.Employee), employer = lines.Sum(s => s.Employer);
            row.ThisPay = pay == null || row.FundId.Length == 0 ? string.Empty
                : thisPay.TranslateFormat(ZaPayText.Rand(employee), name, ZaPayText.Rand(employer));
            if (setup.Fund(row.FundId) is { } fund && IsRetirement(fund.Kind))
            {
                employeeRetirement += employee;
                employerRetirement += employer;
                kinds.Add(fund.Kind);
            }
        }

        int members = int.TryParse(MedicalPeople.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int people) ? people : 0;
        MedicalPeopleNote = !HasMedicalAid || members <= 0 ? string.Empty
            : members == 1 ? "Just {0}".TranslateFormat(name)
            : members == 2 ? "{0} and 1 dependant".TranslateFormat(name)
            : "{0} and {1} dependants".TranslateFormat(name, members - 1);

        decimal companyPays = ZaPayText.AmountOf(MedicalEmployer);
        string credit = ZaPayText.Rand(ZaMedicalCredits.MonthlyCredit(members, rates.IncomeTax));
        MedicalNote = !HasMedicalAid || members <= 0 ? string.Empty
            : companyPays > 0m
                ? "Medical tax credit {0} a month. The company's {1} is a taxable benefit and counts as paid by {2}.".TranslateFormat(credit, ZaPayText.Rand(companyPays), name)
                : "Medical tax credit {0} a month.".TranslateFormat(credit);

        string limit = ZaPayText.Percent(rates.IncomeTax.RetirementRate);
        string kind = kinds.Count != 1 ? "retirement fund".Translate() : kinds.Single() switch
        {
            ZaFundKind.Pension => "pension".Translate(),
            ZaFundKind.Provident => "provident fund".Translate(),
            _ => "retirement annuity".Translate(),
        };
        RetirementNote = employerRetirement > 0m
            ? (IsHer ? "The company's {0} {1} contribution is a taxable benefit, and both contributions come off her taxable pay, up to {2} of it."
                : IsHis ? "The company's {0} {1} contribution is a taxable benefit, and both contributions come off his taxable pay, up to {2} of it."
                : "The company's {0} {1} contribution is a taxable benefit, and both contributions come off their taxable pay, up to {2} of it.")
                .TranslateFormat(ZaPayText.Rand(employerRetirement), kind, limit)
            : employeeRetirement > 0m
                ? (IsHer ? "Her contributions come off her taxable pay, up to {0} of it."
                    : IsHis ? "His contributions come off his taxable pay, up to {0} of it."
                    : "Their contributions come off their taxable pay, up to {0} of it.").TranslateFormat(limit)
                : string.Empty;
    }

    private bool ValidateFunds()
    {
        bool people = int.TryParse(MedicalPeople.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int members) && members is >= 1 and <= 30;
        FundsError = RetirementFunds.Concat(Unions).Any(r => !r.IsValid)
            ? "Enter contributions as numbers, such as 7.5.".Translate()
            : !HasMedicalAid ? string.Empty
            : !people ? "Enter how many people the medical aid covers, the employee included.".Translate()
            : !ZaPayText.TryAmount(MedicalContribution, out decimal contribution) || contribution < 0m
              || !ZaPayText.TryAmount(MedicalEmployer, out decimal employer) || employer < 0m
                ? "Enter amounts as numbers, like 25,000.".Translate()
            : employer > contribution ? "The company can't pay more than the whole contribution.".Translate()
            : string.Empty;
        return FundsError.Length == 0;
    }

    [RelayCommand]
    private void AddRetirementFund()
    {
        if (RetirementChoices.Count == 0)
            return;
        var taken = RetirementFunds.Select(r => r.FundId).ToHashSet();
        string fund = RetirementChoices.FirstOrDefault(c => !taken.Contains(c.Value))?.Value ?? RetirementChoices[0].Value;
        RetirementFunds.Add(new ZaFundRow(RetirementChoices, FundBases, new ZaFundMembership { FundId = fund, Basis = ZaFundBasis.PercentOfSalary }, Changed, RemoveFund));
        Changed();
    }

    [RelayCommand]
    private void AddUnion()
    {
        if (UnionChoices.Count == 0)
            return;
        var taken = Unions.Select(r => r.FundId).ToHashSet();
        string fund = UnionChoices.FirstOrDefault(c => !taken.Contains(c.Value))?.Value ?? UnionChoices[0].Value;
        Unions.Add(new ZaFundRow(UnionChoices, FundBases, new ZaFundMembership { FundId = fund, Basis = ZaFundBasis.AmountPerMonth }, Changed, RemoveFund));
        Changed();
    }

    private void RemoveFund(ZaFundRow row)
    {
        if (!RetirementFunds.Remove(row))
            Unions.Remove(row);
        Changed();
    }

    private string FundsSnapshot() => string.Join(';', new object?[]
    {
        string.Join(',', RetirementFunds.Select(r => r.Snapshot())), string.Join(',', Unions.Select(r => r.Snapshot())), MedicalIndex, MedicalPeople,
        MedicalContribution, MedicalEmployer,
    });
}
