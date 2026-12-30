using System.Globalization;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;

namespace ArgoBooks.Services;

public static partial class HistoryFields
{
    // Comes before the employee's fields, which use it, because the fields are set up in the order they are written.
    private static readonly HistoryFields<ZaFundMembership> ZaFundShares = new HistoryFields<ZaFundMembership>(_ => "ZAR")
        .Field("Employee", (f, c) => ZaShare(f.Basis, f.Employee, c))
        .Field("Employer", (f, c) => ZaShare(f.Basis, f.Employer, c));

    public static readonly SecretHistoryFields<Employee> ZaEmployee = new HistoryFields<Employee>(_ => "ZAR")
        .Text("First names", e => e.Za?.FirstNames)
        .Text("Surname", e => e.Za?.Surname)
        .Text("Initials", e => e.Za?.Initials)
        .Text("Identity", e => e.Za is { } za ? ZaIdentityName(za.Identity) : null)
        .Text("Issued by", e => ZaCountryName(e.Za?.PassportCountry))
        .Date("Date of birth", e => e.Za?.DateOfBirth)
        .Text("Job title", e => e.Za?.JobTitle)
        .Text("Employee number", e => e.EmployeeNumber)
        .Date("Date joined", e => e.StartDate)
        .YesNo("Director or close corporation member", e => e.Za?.Director == true)
        .Text("Email", e => e.Za?.Email)
        .Text("Cell", e => e.Za?.CellNumber)
        .Text("Home address", e => e.Za is { } za ? ZaAddressLine(za.Residential) : null)
        .Text("Postal address", e => e.Za is { } za ? ZaPostalLine(za) : null)
        .Text("Type (bank account)", e => e.Za is { } za ? ZaBankTypeName(za.BankAccountType) : null)
        .Text("Bank", e => e.Za?.BankName)
        .Text("Account holder", e => e.Za?.AccountHolder)
        .Text("Holder", e => e.Za is { } za ? ZaHolderName(za.HolderRelationship) : null)
        .Text("Paid", e => e.PayFrequency == PayFrequency.Biweekly ? "Fortnightly" : e.PayFrequency.DisplayName())
        .Field("Pay", (e, c) => PayRate(e.PayType, e.PayRate, c))
        .Lines("Pay from", e => e.Za?.PayChanges ?? [], p => DateFormatService.Format(p.From), new HistoryFields<ZaPayChange>(_ => "ZAR")
            .Money("Rate", p => p.Rate))
        .Field("Ordinary hours", (e, _) => $"{Number(e.StandardHoursPerWeek)} a week over {Number(e.Za?.DaysPerWeek ?? 5m)} days")
        .YesNo("Normally works Sundays", e => e.Za?.WorksSundays == true)
        .Field("Minimum wage", (e, c) => e.Za is { } za ? ZaMinimumName(za.Minimum, c) : null)
        .YesNo("On a registered learnership", e => e.Za?.Minimum.Learnership == true)
        .Lines("Allowances", e => e.Za?.Allowances ?? [], a => a.Name, new HistoryFields<ZaFixedAllowance>(_ => "ZAR")
            .Text("Kind", a => ZaAllowanceName(a.Kind))
            .Field("Amount", (a, c) => $"{Money(a.MonthlyAmount, c)} a month")
            .YesNo("At least 80% of the travel is for work", a => a.MostlyBusiness))
        .YesNo("Has a company car", e => e.Za?.CompanyCar != null)
        .Field("Determined value", (e, c) => e.Za?.CompanyCar is { } car ? Money(car.DeterminedValue, c) : null)
        .YesNo("Has a maintenance plan", e => e.Za?.CompanyCar?.MaintenancePlan == true)
        .YesNo("At least 80% of the driving is for work", e => e.Za?.CompanyCar?.MostlyBusiness == true)
        .Field("Employee pays towards it", (e, c) => e.Za?.CompanyCar is { } car ? $"{Money(car.EmployeePaysMonthly, c)} a month" : null)
        .Lines("Staff loans", e => e.Za?.Loans ?? [], l => l.Name, new HistoryFields<ZaStaffLoan>(_ => "ZAR")
            .Date("Lent", l => l.LentOn)
            .Money("Amount", l => l.Amount)
            .Field("Interest %", (l, _) => Percent(l.InterestRate * 100m))
            .Money("Repaid a pay", l => l.RepaymentPerPay))
        .Text("Tax worked out by", e => e.Za is { } za ? ZaTaxMethodName(za.Tax.Method) : null)
        .Text("Directive number", e => e.Za?.Tax.DirectiveNumber)
        .Field("Percentage (directive)", (e, _) => e.Za?.Tax is { DirectivePercent: not 0m } tax ? Percent(tax.DirectivePercent) : null)
        .Field("Amount (directive)", (e, c) => e.Za?.Tax is { DirectiveAmount: not 0m } tax ? $"{Money(tax.DirectiveAmount, c)} a pay" : null)
        .Text("For the tax year", e => e.Za?.Tax is { DirectiveTaxYear: not 0 } tax ? ZaTaxYear.Label(tax.DirectiveTaxYear) : null)
        .Field("Extra tax they asked for", (e, c) => e.Za?.Tax is { ExtraPerPay: not 0m } tax ? $"{Money(tax.ExtraPerPay, c)} a pay" : null)
        .Lines("Retirement funds", e => ZaFunds(e, union: false), f => ZaFundName(f.FundId), ZaFundShares)
        .Text("Medical aid", e => e.Za?.MedicalAid is { } aid ? ZaFundName(aid.FundId) : null)
        .Number("People covered", e => e.Za?.MedicalAid?.Members)
        .Field("Contribution (medical aid)", (e, c) => e.Za?.MedicalAid is { } aid ? $"{Money(aid.MonthlyContribution, c)} a month" : null)
        .Field("The company pays (medical aid)", (e, c) => e.Za?.MedicalAid is { } aid ? $"{Money(aid.EmployerMonthly, c)} a month" : null)
        .Lines("Union or council", e => ZaFunds(e, union: true), f => ZaFundName(f.FundId), ZaFundShares)
        .YesNo("Pays UIF", e => e.Za?.Uif.Contributes ?? true)
        .Text("Reason (UIF)", e => e.Za?.Uif is { Contributes: false } uif ? ZaUifReasonName(uif.NotContributingReason) : null)
        .Date("Employed from", e => e.Za?.Eti.EmployedFrom ?? e.StartDate)
        .Number("Months claimed before Argo Books", e => e.Za?.Eti.MonthsBeforeArgo)
        .YesNo("Related to the owner", e => e.Za?.Eti.Connected == true)
        .YesNo("Domestic worker", e => e.Za?.Eti.DomesticWorker == true)
        .Number("Pays already made this tax year (before Argo Books)", e => e.Za?.BeforeArgo?.PeriodsPaid)
        .Field("Salary and wages (3601) (before Argo Books)", ZaBeforeArgoCode("3601"))
        .Field("Overtime (3607) (before Argo Books)", ZaBeforeArgoCode("3607"))
        .Field("Bonuses (3605) (before Argo Books)", ZaBeforeArgoCode("3605"))
        .Field("Commission (3606) (before Argo Books)", ZaBeforeArgoCode("3606"))
        .Field("Travel allowance (3701) (before Argo Books)", ZaBeforeArgoCode("3701"))
        .Field("Other allowances (3713) (before Argo Books)", ZaBeforeArgoCode("3713"))
        .Field("Taxable benefits (3801 to 3828) (before Argo Books)", ZaBeforeArgoCode("3801"))
        .Field("PAYE taken (before Argo Books)", ZaBeforeArgoAmount(b => b.Paye))
        .Field("UIF taken from them (before Argo Books)", ZaBeforeArgoAmount(b => b.UifEmployee))
        .Field("SDL (before Argo Books)", ZaBeforeArgoAmount(b => b.Sdl))
        .Field("Medical credits used (before Argo Books)", ZaBeforeArgoAmount(b => b.MedicalCredit))
        .Date("Unused leave on", e => e.Za?.LeaveStartDate)
        .Number("Unused leave days", e => e.Za?.LeaveDaysAtStart)
        .Secret("ID number", e => e.Za?.IdNumber)
        .Secret("Passport number", e => e.Za?.PassportNumber)
        .Secret("Permit number", e => e.Za?.PermitNumber)
        .Secret("Income tax number", e => e.Za?.IncomeTaxNumber)
        .Secret("Account number", e => e.Za?.BankAccountNumber)
        .Secret("Branch code", e => e.Za?.BranchCode);

    public static readonly SecretHistoryFields<ZaPayrollSetup> ZaPayrollSetup = new HistoryFields<ZaPayrollSetup>(_ => "ZAR")
        .Text("Industry code (SIC7)", s => ZaIndustryName(s.Sic7Code))
        .Text("COIDA registration number", s => s.CoidaNumber)
        .Text("Contact name", s => s.ContactName)
        .Text("Contact position", s => s.ContactPosition)
        .Text("Contact phone", s => s.ContactPhone)
        .Text("Contact email", s => s.ContactEmail)
        .Text("Monthly staff are paid on the", s => s.MonthlyPayDay == 0 ? "Last working day" : ZaOrdinal(s.MonthlyPayDay))
        .Text("Weekly staff are paid on", s => s.WeeklyPayDay.ToString())
        .Text("Fortnightly staff are paid every second", s => s.FortnightFirstPayDay is { } first
            ? $"{first.DayOfWeek} from {DateFormatService.Format(first)}"
            : null)
        .Text("When pay day is a weekend or public holiday, pay", s => s.PayDayMoves == ZaPayDayMove.WorkingDayAfter ? "the working day after" : "the working day before")
        .YesNo("Skills Development Levy (SDL)", s => s.SdlRegistered)
        .YesNo("Employment Tax Incentive (ETI)", s => s.ClaimEti)
        .Lines("Funds and medical aid", s => s.Funds, f => f.Name, new HistoryFields<ZaFund>(_ => "ZAR")
            .Text("Kind", f => ZaStatutoryCodes.NameFor(f.Kind))
            .Text("Your number with the fund", f => f.Number)
            .Number("Paid by day", f => f.DueDay))
        .Secret("PAYE reference", s => s.PayeReference)
        .Secret("SDL reference", s => s.SdlReference)
        .Secret("UIF reference (SARS)", s => s.UifReference)
        .Secret("UIF reference number (Department of Labour)", s => s.LabourUifReference);

    public static readonly HistoryFields<Employee> ZaLeaver = new HistoryFields<Employee>(_ => "ZAR")
        .Date("Last day", e => e.EndDate)
        .Text("Reason", e => e.Za?.Leaving is { } leaving ? ZaUi19.ReasonName(leaving.Status) ?? leaving.Status : null);

    // The PRN starts with the PAYE reference, so the history shows only its last characters.
    private static readonly HistoryFields<PayrollFiledReturn?> ZaFiledReturn = new HistoryFields<PayrollFiledReturn?>(_ => "ZAR")
        .Date("Filed on", r => r?.FiledOn)
        .Field("Payment reference number (PRN)", (r, _) => r is { Kind: ZaReturnKinds.Emp201 } ? Masked(r.Reference) : null)
        .Field("File", (r, _) => r is { Kind: ZaReturnKinds.Uif } ? r.Reference : null);

    /// <summary>The returns a step marked or unmarked as filed, and the certificates it issued.</summary>
    public static Dictionary<string, FieldChange> ZaFilingChanges(ZaPayrollFilingRecords? before, ZaPayrollFilingRecords? after)
    {
        var returns = new List<(string Record, Dictionary<string, FieldChange> Changes)>();
        foreach (var (kind, key) in (before?.Returns ?? []).Concat(after?.Returns ?? []).Select(r => (r.Kind, r.Key)).Distinct())
        {
            var changes = ZaFiledReturn.Changes(
                before?.Returns.FirstOrDefault(r => r.Kind == kind && r.Key == key),
                after?.Returns.FirstOrDefault(r => r.Kind == kind && r.Key == key));
            if (changes.Count > 0)
                returns.Add((ZaReturnName(kind, key), changes));
        }

        var all = returns.Count == 1 ? returns[0].Changes : ForEach(returns);
        int oldCount = ZaIssued(before), newCount = ZaIssued(after);
        if (oldCount != newCount)
            all["Certificates"] = new FieldChange { OldValue = Number(oldCount), NewValue = Number(newCount) };
        return all;
    }

    /// <summary>A recorded payment to SARS or a fund, which has no earlier values to show.</summary>
    public static Dictionary<string, FieldChange> ZaPaymentChanges(PayrollPayment payment)
    {
        bool sars = payment.AgencyId == ZaStatutoryCodes.SarsAgency;
        var changes = new Dictionary<string, FieldChange>
        {
            ["Paid on"] = new() { NewValue = DateFormatService.Format(payment.PaidOn) },
            ["Amount"] = new() { NewValue = Money(payment.Amount, "ZAR") },
        };
        if (payment.Reference is { Length: > 0 } reference)
            changes[sars ? "Payment reference number (PRN)" : "Reference"] = new() { NewValue = sars ? Masked(reference) : reference };
        if (payment.Interest > 0m)
            changes["Penalty and interest"] = new() { NewValue = Money(payment.Interest, "ZAR") };
        return changes;
    }

    private static int ZaIssued(ZaPayrollFilingRecords? records) => records?.Certificates.Count(c => !c.Cancelled) ?? 0;

    private static string ZaReturnName(string kind, string key) => kind switch
    {
        ZaReturnKinds.Emp201 => $"EMP201 {key}",
        ZaReturnKinds.Uif => $"UIF declaration {key}",
        ZaReturnKinds.Emp501Interim => $"EMP501 interim {key}",
        ZaReturnKinds.Emp501Annual => $"EMP501 annual {key}",
        ZaReturnKinds.Coida => $"Return of Earnings {key}",
        _ => $"{kind} {key}",
    };

    private static List<ZaFundMembership> ZaFunds(Employee employee, bool union) =>
        [.. (employee.Za?.Funds ?? []).Where(f => (Data?.Settings.Company.ZaPayroll?.Fund(f.FundId)?.Kind == ZaFundKind.UnionOrCouncil) == union)];

    private static string ZaFundName(string? id) => NameOf(id, i => Data?.Settings.Company.ZaPayroll?.Fund(i)?.Name);

    private static string ZaShare(ZaFundBasis basis, decimal value, string currency) =>
        basis == ZaFundBasis.PercentOfSalary ? $"{Percent(value)} of salary" : $"{Money(value, currency)} a month";

    private static Func<Employee, string, string?> ZaBeforeArgoCode(string code) =>
        (e, c) => e.Za?.BeforeArgo is { } before ? Money(before.ByCode.GetValueOrDefault(code), c) : null;

    private static Func<Employee, string, string?> ZaBeforeArgoAmount(Func<ZaBeforeArgo, decimal> amount) =>
        (e, c) => e.Za?.BeforeArgo is { } before ? Money(amount(before), c) : null;

    private static string ZaAddressLine(ZaAddress address) => string.Join(", ", new[]
    {
        address.Unit, address.Complex, string.Join(' ', new[] { address.StreetNumber, address.Street }.Where(s => !string.IsNullOrWhiteSpace(s))),
        address.Suburb, address.City, address.PostalCode,
    }.Where(s => !string.IsNullOrWhiteSpace(s)));

    private static string ZaPostalLine(Core.Models.Payroll.Za.ZaEmployee za) => za.PostalKind switch
    {
        ZaPostalKind.PoBox when za.Postal is { } box => string.Join(", ", new[]
        {
            $"{(box.BoxKind == ZaBoxKind.PrivateBag ? "Private Bag" : "PO Box")} {box.BoxNumber}".Trim(), box.PostOffice, box.PostalCode,
        }.Where(s => !string.IsNullOrWhiteSpace(s))),
        ZaPostalKind.Street when za.Postal is { } street => ZaAddressLine(street),
        _ => "Same as home address",
    };

    private static string? ZaCountryName(string? alpha3)
    {
        if (string.IsNullOrEmpty(alpha3)) return null;
        string? name = ZaCountryCodes.All.FirstOrDefault(c => c.Alpha3 == alpha3).Name;
        return string.IsNullOrEmpty(name) ? alpha3 : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant());
    }

    private static string? ZaIndustryName(string? code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        string? description = ZaSicCodes.All.FirstOrDefault(c => c.Code == code).Description;
        return string.IsNullOrEmpty(description) ? code : $"{code} {description}";
    }

    private static string ZaOrdinal(int day) => day + (day % 100 is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    private static string ZaIdentityName(ZaIdentityKind kind) => kind switch
    {
        ZaIdentityKind.Passport => "Passport",
        ZaIdentityKind.AsylumSeeker => "Asylum seeker permit",
        ZaIdentityKind.Refugee => "Refugee ID",
        _ => "South African ID",
    };

    private static string ZaBankTypeName(ZaBankAccountType type) => type switch
    {
        ZaBankAccountType.Savings => "Savings",
        ZaBankAccountType.Transmission => "Transmission",
        ZaBankAccountType.NotElectronic => "Not paid into a bank account",
        _ => "Cheque or current",
    };

    private static string ZaHolderName(ZaHolderRelationship holder) => holder switch
    {
        ZaHolderRelationship.Joint => "Joint account",
        ZaHolderRelationship.ThirdParty => "Someone else's account",
        _ => "Own account",
    };

    private static string ZaMinimumName(ZaWageMeasure minimum, string currency) => minimum.Kind switch
    {
        ZaWageMeasureKind.PublicWorks => "Expanded public works programme",
        ZaWageMeasureKind.Own => $"Another minimum, {Money(minimum.OwnHourly, currency)} an hour",
        _ => "National minimum wage",
    };

    private static string ZaAllowanceName(ZaAllowanceKind kind) => kind switch
    {
        ZaAllowanceKind.Travel => "Travel allowance",
        ZaAllowanceKind.CellPhone => "Cell phone allowance",
        ZaAllowanceKind.OtherNotTaxable => "Non-taxable allowance",
        _ => "Other taxable allowance",
    };

    private static string ZaTaxMethodName(ZaTaxMethod method) => method switch
    {
        ZaTaxMethod.Casual => "Casual worker",
        ZaTaxMethod.DirectivePercent => "Directive: a percentage",
        ZaTaxMethod.DirectiveAmount => "Directive: an amount a pay",
        ZaTaxMethod.NonResidentDirector => "Non-resident non-executive director",
        _ => "SARS tables",
    };

    private static string? ZaUifReasonName(string? code) => code switch
    {
        "01" => "Works under 24 hours a month",
        "03" => "Works for national or provincial government",
        "04" => "Going home at the end of a contract from abroad",
        "05" => "Earns only commission",
        _ => code,
    };
}
