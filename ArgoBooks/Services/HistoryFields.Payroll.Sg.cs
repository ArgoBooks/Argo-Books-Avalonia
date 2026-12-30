using System.Globalization;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using SgLeavingRules = ArgoBooks.Core.Services.Payroll.Sg.SgLeaving;

namespace ArgoBooks.Services;

public static partial class HistoryFields
{
    private static readonly HistoryFields<SgSalary> SgSalaryFields = new HistoryFields<SgSalary>()
        .Date("From", s => s.From)
        .Field("Monthly", (s, c) => string.Join(", ", s.Items.Select(i => $"{SgPayItemName(i.ItemId)} {Money(i.MonthlyAmount, c)}")));

    private static readonly HistoryFields<SgEarlierMonth> SgEarlierMonthFields = new HistoryFields<SgEarlierMonth>()
        .Money("Ordinary wages", m => m.Ow)
        .Money("Additional wages", m => m.Aw)
        .Money("CPF, theirs", m => m.CpfEmployee)
        .Money("CPF, yours", m => m.CpfEmployer)
        .Money("Fund", m => m.FundAmount);

    private static readonly HistoryFields<SgEarlierIr8a> SgEarlierIr8aFields = new HistoryFields<SgEarlierIr8a>()
        .Money("a) Salary", a => a.Salary)
        .Money("b) Bonus", a => a.Bonus)
        .Money("c) Director's fees", a => a.DirectorFees)
        .Money("d1) Allowances", a => a.Allowances)
        .Money("d2) Commission", a => a.Commission)
        .Money("d3) Lump sum", a => a.LumpSum);

    public static readonly SecretHistoryFields<Employee> SgEmployee = new HistoryFields<Employee>(_ => "SGD")
        .Text("Full name as on NRIC or work pass", e => e.Name)
        .Text("Sex", e => e.Sg is { } sg ? Words(sg.Sex) : null)
        .Date("Date of birth", e => e.Sg?.DateOfBirth)
        .Text("Citizenship", e => e.Sg is { } sg ? SgCitizenshipName(sg.Citizenship) : null)
        .Date("PR since", e => e.Sg?.PrSince)
        .Text("PR CPF rates", e => e.Sg is { Citizenship: SgCitizenship.PermanentResident } sg ? SgPrRatesName(sg.PrRates) : null)
        .Text("Pass", e => e.Sg is { Citizenship: SgCitizenship.Foreigner } sg ? SgPassName(sg.Pass) : null)
        .Text("Race", e => e.Sg is { } sg ? Words(sg.Race) : null)
        .YesNo("Muslim", e => e.Sg?.Muslim == true)
        .Text("Job title", e => e.Sg?.JobTitle)
        .Date("Started", e => e.StartDate)
        .Text("Work week", e => e.Sg is { } sg ? SgWorkWeekName(sg.WorkWeek) : null)
        .Text("Rest day", e => e.Sg?.RestDay.ToString())
        .YesNo("Workman (mainly manual work)", e => e.Sg?.Workman == true)
        .YesNo("Manager or executive", e => e.Sg?.ManagerOrExecutive == true)
        .Text("Address", e => e.Address.Street)
        .Text("Postal code", e => e.Address.ZipCode)
        .Text("Email", e => e.Sg?.Email)
        .Text("Mobile", e => e.Sg?.Mobile)
        .Text("Bank", e => e.Sg?.BankName)
        .Number("Unused leave", e => e.Sg?.UnusedLeaveDays)
        .Text("Pay", e => e.PayType == PayType.Hourly ? "By the hour" : "A monthly salary")
        .Lines("Salary", e => e.Sg?.Salaries ?? [], s => DateFormatService.Format(s.From), SgSalaryFields)
        .Field("Hourly rate", (e, c) => e.PayType == PayType.Hourly ? Money(e.PayRate, c) : null)
        .Number("Usual hours a week", e => e.PayType == PayType.Hourly ? e.StandardHoursPerWeek : null)
        .Field("CDAC (Chinese)", (e, c) => SgFundChoiceText(e, SgFund.Cdac, c))
        .Field("ECF (Eurasian)", (e, c) => SgFundChoiceText(e, SgFund.Ecf, c))
        .Field("MBMF (Muslim)", (e, c) => SgFundChoiceText(e, SgFund.Mbmf, c))
        .Field("SINDA (Indian)", (e, c) => SgFundChoiceText(e, SgFund.Sinda, c))
        .Field("Community Chest", (e, c) => e.Sg?.Funds.FirstOrDefault(f => f.Fund == SgFund.CommunityChest) is { } chest
            ? $"{Money(chest.FixedAmount, c)} a month"
            : null)
        .Lines("Earlier this year", e => e.Sg?.EarlierMonths ?? [], m => m.Month.ToString("MMM yyyy", CultureInfo.InvariantCulture), SgEarlierMonthFields)
        .Lines("IR8A amounts from those months", e => e.Sg?.EarlierIr8a ?? [], a => a.Year.ToString(CultureInfo.InvariantCulture), SgEarlierIr8aFields)
        .Secret("NRIC or FIN", e => e.Sg?.IdNumber)
        .Secret("Bank account", e => e.Sg?.BankAccountNumber);

    public static readonly HistoryFields<Employee> SgLeavingDetails = new HistoryFields<Employee>(_ => "SGD")
        .Date("Notice given", e => e.Sg?.Leaving?.NoticeGivenOn)
        .Date("Last day", e => e.Sg?.Leaving?.LastDay)
        .Text("Reason", e => e.Sg?.Leaving is { } leaving ? SgLeavingReasonName(leaving.Reason) : null)
        .Text("Tax clearance (Form IR21)", e => e.Sg?.Leaving?.Ir21 is { } ir21 ? string.Join("; ", ir21.Exemptions.Select(SgExemptionName)) : null)
        .Date("Filed on", e => e.Sg?.Leaving?.Ir21?.FiledOn)
        .Text("Reference", e => e.Sg?.Leaving?.Ir21?.Reference)
        .Text("Years the IR21 includes", e => e.Sg?.Leaving?.Ir21 is { } ir21 ? string.Join(", ", ir21.IncludesYears) : null)
        .Date("Directive date", e => e.Sg?.Leaving?.Ir21?.DirectiveOn)
        .Field("Tax to pay", (e, c) => e.Sg?.Leaving?.Ir21 is { } ir21 && (ir21.DirectiveOn != null || ir21.TaxToPay != 0m) ? Money(ir21.TaxToPay, c) : null)
        .Date("Tax paid on", e => e.Sg?.Leaving?.Ir21?.TaxPaidOn)
        .Date("Released on", e => e.Sg?.Leaving?.Ir21?.ReleasedOn);

    private static readonly HistoryFields<SgPayItem> SgPayItemFields = new HistoryFields<SgPayItem>()
        .Text("Item", i => i.Name)
        .Text("Paid as", i => SgPaidAsName(i.PaidAs))
        .Text("CPF", i => Words(i.Cpf))
        .Text("IR8A box", i => SgIr8aBoxName(i.Ir8aBox))
        .Text("Reason", i => i.NotTaxableReason)
        .YesNo("In gross rate", i => i.InGrossRate);

    public static readonly HistoryFields<SgPayrollSetup> SgPayItems = new HistoryFields<SgPayrollSetup>()
        .Lines("Pay items", s => SgEarnings.Items(s), i => i.Name, SgPayItemFields);

    public static readonly HistoryFields<SgPayrollSetup> SgSetup = new HistoryFields<SgPayrollSetup>()
        .Text("UEN", s => s.Uen)
        .Text("CPF Submission Number", s => s.CpfSubmissionNumber)
        .Text("Work week", s => SgWorkWeekName(s.WorkWeek))
        .Text("Rest day", s => s.RestDay.ToString())
        .Text("Pay day", s => s.PayDay == SgPayDay.LastDay ? "Last day of the month" : "Last working day of the month")
        .YesNo("Community Chest", s => s.CommunityChest)
        .YesNo("Registered for the Auto-Inclusion Scheme (AIS)", s => s.AisRegistered)
        .Text("Declared by", s => s.DeclarantName)
        .Text("Designation", s => s.DeclarantDesignation)
        .Text("Phone", s => s.DeclarantPhone)
        .Text("Email", s => s.DeclarantEmail);

    private static readonly HistoryFields<SgAccommodation> SgAccommodationFields = new HistoryFields<SgAccommodation>()
        .Text("Address", a => a.Address)
        .Date("From", a => a.From)
        .Date("To", a => a.To)
        .Number("Sharing", a => a.EmployeesSharing)
        .Money("Rent you paid", a => a.RentPaidByEmployer)
        .Money("Rent from the employee", a => a.RentPaidByEmployee)
        .Money("Utilities", a => a.Utilities)
        .Money("Driver", a => a.Driver)
        .Money("Servant or gardener", a => a.Servant);

    public static readonly HistoryFields<SgYearBenefits> SgBenefits = new HistoryFields<SgYearBenefits>(_ => "SGD")
        .Lines("Places to live (rent paid)", b => b.Accommodation, a => a.Address, SgAccommodationFields)
        .Money("3a. Hotel", b => b.HotelCost)
        .Money("3b. Hotel paid by the employee", b => b.HotelPaidByEmployee)
        .Money("4a. Home leave passages", b => b.LeavePassages)
        .Money("4b. Interest paid on loans", b => b.InterestPaid)
        .Money("4c. Insurance premiums", b => b.InsurancePremiums)
        .Money("4d. Free or subsidised holidays", b => b.Holidays)
        .Money("4e. Education", b => b.Education)
        .Money("4f. Club fees", b => b.ClubFees)
        .Money("4g. Gains from assets", b => b.AssetGains)
        .Money("4h. Motor vehicles given", b => b.MotorVehicle)
        .Money("4i. Car benefit", b => b.CarBenefit)
        .Money("4j. Other benefits", b => b.OtherBenefits);

    /// <summary>The CPF submissions and IR8As marked as submitted, or taken back, between two states of the filing records.</summary>
    public static Dictionary<string, FieldChange> SgFilingChanges(SgPayrollFilingRecords? before, SgPayrollFilingRecords? after)
    {
        var changes = new Dictionary<string, FieldChange>();
        List<PayrollFiledReturn> old = before?.Returns ?? [];
        List<PayrollFiledReturn> now = after?.Returns ?? [];
        foreach (var filed in now.Where(n => !old.Any(o => o.Kind == n.Kind && o.Key == n.Key)))
            changes[SgReturnName(filed)] = new FieldChange { OldValue = "Not submitted", NewValue = SgSubmitted(filed) };
        foreach (var taken in old.Where(o => !now.Any(n => n.Kind == o.Kind && n.Key == o.Key)))
            changes[SgReturnName(taken)] = new FieldChange { OldValue = SgSubmitted(taken), NewValue = "Not submitted" };
        return changes;
    }

    /// <summary>A payment to a Singapore government body as it was recorded, each value new.</summary>
    public static Dictionary<string, FieldChange> SgPaymentChanges(PayrollPayment payment)
    {
        var changes = new Dictionary<string, FieldChange>
        {
            ["Wage month"] = new() { NewValue = payment.PeriodStart.ToString("MMMM yyyy", CultureInfo.InvariantCulture) },
            ["Amount"] = new() { NewValue = Money(payment.Amount, "SGD") },
            ["Paid on"] = new() { NewValue = DateFormatService.Format(payment.PaidOn) },
        };
        if (!string.IsNullOrWhiteSpace(payment.Reference))
            changes["Reference"] = new() { NewValue = payment.Reference.Trim() };
        if (payment.Interest != 0m)
            changes["Interest"] = new() { NewValue = Money(payment.Interest, "SGD") };
        return changes;
    }

    private static string SgPayItemName(string? id) =>
        NameOf(id, i => SgEarnings.Items(Data?.Settings.Company.SgPayroll ?? new SgPayrollSetup()).FirstOrDefault(p => p.Id == i)?.Name);

    // A fund with no choice saved is taken from the table, so that is what the history shows for it.
    private static string? SgFundChoiceText(Employee employee, SgFund fund, string currency)
    {
        if (employee.Sg is not { } sg)
            return null;
        if (sg.Funds.FirstOrDefault(f => f.Fund == fund) is not { } choice)
            return "From the table";
        return choice.Mode switch
        {
            SgFundMode.OptedOut => "Opted out",
            SgFundMode.Fixed when choice.MbmfParts is { } parts =>
                $"Mosque Building {Money(parts.MosqueBuilding, currency)}, Religious Education {Money(parts.ReligiousEducation, currency)}, Mendaki {Money(parts.Mendaki, currency)} a month",
            SgFundMode.Fixed => $"{Money(choice.FixedAmount, currency)} a month",
            _ => "From the table",
        };
    }

    private static string SgCitizenshipName(SgCitizenship citizenship) => citizenship switch
    {
        SgCitizenship.PermanentResident => "Permanent resident",
        SgCitizenship.Foreigner => "Foreigner",
        _ => "Singapore citizen",
    };

    private static string SgPrRatesName(SgPrRates rates) => rates switch
    {
        SgPrRates.FullEmployerGraduatedEmployee => "Full employer, graduated employee",
        SgPrRates.Full => "Full rates",
        _ => "Graduated (the default)",
    };

    private static string SgPassName(SgPass pass) => pass switch
    {
        SgPass.EmploymentPass => "Employment Pass",
        SgPass.SPass => "S Pass",
        SgPass.WorkPermit => "Work Permit",
        SgPass.Other => "Other",
        _ => string.Empty,
    };

    private static string SgWorkWeekName(SgWorkWeek week) => week switch
    {
        SgWorkWeek.FiveAndHalfDays => "5½ days (Saturday half)",
        SgWorkWeek.SixDays => "6 days, Monday to Saturday",
        _ => "5 days, Monday to Friday",
    };

    private static string SgLeavingReasonName(SgLeavingReason reason) => reason switch
    {
        SgLeavingReason.ResignedWithoutNotice => "Resigned without serving notice",
        SgLeavingReason.ContractEnded => "Contract ended",
        _ => reason.ToString(),
    };

    private static string SgExemptionName(string id) => id switch
    {
        SgLeavingRules.SixtyDays => "Worked 60 days or less this year",
        SgLeavingRules.LowIncomeYear => "Low income, 183 days or more in a year",
        SgLeavingRules.LowIncomeThreeYears => "Low income, 3 years or more in a row",
        SgLeavingRules.PrUndertaking => "Permanent resident with a Letter of Undertaking",
        SgLeavingRules.GroupTransfer => "Moving within the group, or in a merger or takeover",
        SgLeavingRules.ShortAbsence => "Away 3 to 6 months and coming back",
        _ => id,
    };

    private static string SgPaidAsName(SgPaidAs paidAs) => paidAs switch
    {
        SgPaidAs.OneOff => "One-off",
        SgPaidAs.HoursTimesRate => "Hours × rate",
        SgPaidAs.OvertimeHours => "Hours × 1.5 × hourly basic",
        SgPaidAs.DaysDailyBasic => "Days × daily basic",
        SgPaidAs.DaysDailyGross => "Days × daily gross",
        _ => "Monthly amount",
    };

    private static string SgIr8aBoxName(SgIr8aBox box) => box switch
    {
        SgIr8aBox.Salary => "a) Salary",
        SgIr8aBox.Bonus => "b) Bonus",
        SgIr8aBox.DirectorFees => "c) Director's fees",
        SgIr8aBox.Allowances => "d1) Allowances",
        SgIr8aBox.Commission => "d2) Commission",
        SgIr8aBox.LumpSum => "d3) Lump sum (gratuity, notice pay, ex-gratia)",
        SgIr8aBox.LossOfOffice => "d3) Compensation for loss of office",
        SgIr8aBox.Pension => "d4) Pension",
        SgIr8aBox.NotTaxable => "Not taxable",
        _ => string.Empty,
    };

    private static string SgReturnName(PayrollFiledReturn filed)
    {
        if (filed.Kind == SgFilingKinds.Ir8a)
            return $"IR8A for {filed.Key}";
        if (filed.Kind != SgFilingKinds.EzPay)
            return $"{filed.Kind} {filed.Key}";

        string[] parts = filed.Key.Split('|');
        string month = DateTime.TryParseExact(parts[0], "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime wageMonth)
            ? wageMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture)
            : parts[0];
        return parts.Length > 1 ? $"CPF submission for {month}, advice code {parts[1]}" : $"CPF submission for {month}";
    }

    private static string SgSubmitted(PayrollFiledReturn filed) =>
        string.IsNullOrWhiteSpace(filed.Reference)
            ? $"Submitted on {DateFormatService.Format(filed.FiledOn)}"
            : $"Submitted on {DateFormatService.Format(filed.FiledOn)}, acknowledgement {filed.Reference.Trim()}";
}
