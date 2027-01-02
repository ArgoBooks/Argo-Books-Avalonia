using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Services;

public static partial class HistoryFields
{
    private static readonly HistoryFields<IndiaSalary> IndiaSalaryFields = new HistoryFields<IndiaSalary>()
        .Date("From", s => s.From)
        .Field("Monthly salary", (s, c) => string.Join(", ", s.Components.Select(a => $"{IndiaComponentName(a.ComponentId)} {Money(a.Amount, c)}")));

    private static readonly HistoryFields<IndiaEarlierMonth> IndiaEarlierMonthFields = new HistoryFields<IndiaEarlierMonth>()
        .Money("Gross", m => m.Gross)
        .Money("PF", m => m.ProvidentFund)
        .Money("ESI", m => m.Esi)
        .Money("Prof. Tax", m => m.ProfessionalTax)
        .Money("LWF", m => m.LabourWelfareFund)
        .Money("TDS", m => m.Tds);

    private static readonly HistoryFields<(IndiaPayrollSetup Setup, string State)> IndiaStateLevyFields = new HistoryFields<(IndiaPayrollSetup Setup, string State)>()
        .Text("Professional Tax", l => IndiaOnOff(!IndiaHas(l.Setup.StateLevies.ProfessionalTaxOff, l.State)))
        .Text("Local body that collects it", l => IndiaLocalBody(l.State, l.Setup.StateLevies.ProfessionalTaxLocalBodies.GetValueOrDefault(l.State)))
        .Text("How you pay", l => IndiaHas(l.Setup.StateLevies.ProfessionalTaxLumpSumStates, l.State) ? "Once a year" : "Each month")
        .Field("Your own table, from your assessment order", (l, c) => IndiaBands(l.Setup.StateLevies.ProfessionalTaxCustomBands.GetValueOrDefault(l.State), c))
        .Text("Professional Tax employer no.", l => l.Setup.StateLevies.Registrations.GetValueOrDefault(IndiaStatutoryCodes.ProfessionalTax(l.State)))
        .Text("Labour Welfare Fund", l => IndiaOnOff(!IndiaHas(l.Setup.StateLevies.WelfareFundOff, l.State)))
        .Text("Fund your business pays into", l => IndiaWelfareFund(l.State, l.Setup.StateLevies.WelfareFunds.GetValueOrDefault(l.State)))
        .Text("Labour Welfare Fund employer no.", l => l.Setup.StateLevies.Registrations.GetValueOrDefault(IndiaStatutoryCodes.LabourWelfareFund(l.State)));

    private static readonly HistoryFields<IndiaFiledPayrollReturn> IndiaFiledReturnFields = new HistoryFields<IndiaFiledPayrollReturn>()
        .Date("Filed on", r => IndiaDay(r.FiledOn))
        .Text("Reference", r => r.Reference);

    private static readonly HistoryFields<IndiaSalaryTdsChallan> IndiaChallanFields = new HistoryFields<IndiaSalaryTdsChallan>(_ => "INR")
        .Date("Paid on", c => c.PaidOn)
        .Text("BSR code", c => c.BsrCode)
        .Text("Challan serial number", c => c.ChallanNumber)
        .Field("Amount", (c, currency) => IndiaAmount(c.Amount, currency))
        .Field("Interest", (c, currency) => IndiaAmount(c.Interest, currency));

    private static readonly HistoryFields<IndiaStatutoryPayment> IndiaPaymentFields = new HistoryFields<IndiaStatutoryPayment>(_ => "INR")
        .Date("Paid on", p => IndiaDay(p.PaidOn))
        .Field("Amount", (p, c) => IndiaAmount(p.Amount, c))
        .Text("Reference", p => p.Reference);

    public static readonly SecretHistoryFields<Employee> IndiaEmployee = new HistoryFields<Employee>(_ => "INR")
        .Text("Name", e => e.Name)
        .Text("Gender", e => e.India is { } india ? Words(india.Gender) : null)
        .Text("Father's or spouse's name", e => e.India?.FatherOrSpouseName)
        .Date("Date of birth", e => e.India?.DateOfBirth)
        .Date("Date joined", e => e.StartDate)
        .Text("Job title", e => e.India?.JobTitle)
        .Text("Employment", e => e.India is { } india ? IndiaEmploymentName(india.Employment) : null)
        .Date("Contract ends", e => e.India?.ContractEnds)
        .Text("Work state", e => IndiaState(e.Province))
        .Text("City", e => e.Address.City)
        .Field("Unused leave", (e, _) => e.India is { } india ? $"{Number(india.UnusedLeaveDays)} days" : null)
        .Text("Email", e => e.India?.Email)
        .Text("Mobile", e => e.India?.Mobile)
        .Lines("Salary", e => e.India?.Salaries ?? [], s => DateFormatService.Format(s.From), IndiaSalaryFields)
        .YesNo("PF member", e => e.India?.PfMember == true)
        .YesNo("In the pension scheme (EPS)", e => e.India?.InPensionScheme == true)
        .Text("PF is worked out on", e => e.India is { } india ? IndiaPfBasisName(india.PfWageBasis) : null)
        .Field("Extra PF they choose to pay (VPF)", (e, _) => e.India is { } india ? Percent(india.VoluntaryPfPercent) : null)
        .YesNo("Has a disability", e => e.India?.HasDisability == true)
        .YesNo("Exempt (Professional Tax)", e => e.India?.StateLevies.ProfessionalTaxExempt == true)
        .Text("Reason (Professional Tax)", e => e.India?.StateLevies.ProfessionalTaxExemptReason is { } reason ? IndiaPtReasonName(reason) : null)
        .Text("Local body that collects it", e => IndiaLocalBody(e.Province, e.India?.StateLevies.ProfessionalTaxLocalBody))
        .Text("Manager or supervisor (not covered)", e => e.India?.StateLevies.Role is { } role and not IndiaLwfRole.Worker ? Words(role) : "No")
        .YesNo("Apprentice or part-timer (not covered)", e => e.India?.StateLevies.LabourWelfareFundExempt == true)
        .Text("Tax regime", e => e.India is { } india ? Words(india.TaxRegime) : null)
        .Field("Rent paid a month (declared)", IndiaDeclared(d => d.RentPerMonth))
        .YesNo("Rent paid a month (proof received)", e => IndiaThisYear(e)?.Declarations.RentPerMonth.ProofReceived == true)
        .Field("PPF, life insurance, ELSS, home-loan principal (declared)", IndiaDeclared(d => d.Savings))
        .YesNo("PPF, life insurance, ELSS, home-loan principal (proof received)", e => IndiaThisYear(e)?.Declarations.Savings.ProofReceived == true)
        .Field("Health insurance (declared)", IndiaDeclared(d => d.HealthInsurance))
        .YesNo("Health insurance (proof received)", e => IndiaThisYear(e)?.Declarations.HealthInsurance.ProofReceived == true)
        .Field("Health insurance for parents (declared)", IndiaDeclared(d => d.ParentsHealthInsurance))
        .YesNo("Health insurance for parents (proof received)", e => IndiaThisYear(e)?.Declarations.ParentsHealthInsurance.ProofReceived == true)
        .YesNo("Parents are 60 or over", e => IndiaThisYear(e)?.Declarations.ParentsAreSenior == true)
        .Field("Home-loan interest (declared)", IndiaDeclared(d => d.HomeLoanInterest))
        .YesNo("Home-loan interest (proof received)", e => IndiaThisYear(e)?.Declarations.HomeLoanInterest.ProofReceived == true)
        .Field("NPS, their own (declared)", IndiaDeclared(d => d.OwnPension))
        .YesNo("NPS, their own (proof received)", e => IndiaThisYear(e)?.Declarations.OwnPension.ProofReceived == true)
        .Lines("Paid by you before Argo Books", e => IndiaThisYear(e)?.PaidBeforeArgo ?? [], m => IndiaMonth(m.Month), IndiaEarlierMonthFields)
        .Field("Salary (from earlier employers this year)", IndiaFromEarlierEmployers(x => x.Salary))
        .Field("TDS they took (from earlier employers this year)", IndiaFromEarlierEmployers(x => x.Tds))
        .Field("PF they took (from earlier employers this year)", IndiaFromEarlierEmployers(x => x.ProvidentFund))
        .Field("Professional Tax they took (from earlier employers this year)", IndiaFromEarlierEmployers(x => x.ProfessionalTax))
        .Field("Other income they asked you to include (from earlier employers this year)", IndiaFromEarlierEmployers(x => x.OtherIncome))
        .Secret("PAN (permanent account number)", e => e.India?.Pan)
        .Secret("Bank account", e => e.India?.BankAccount)
        .Secret("IFSC (bank branch code)", e => e.India?.Ifsc)
        .Secret("UAN (universal account number)", e => e.India?.Uan)
        .Secret("IP number (insured person)", e => e.India?.EsiNumber)
        .Secret("State ID numbers", e => e.India is { } india
            ? string.Join(" ", india.StateLevies.StateIds.OrderBy(id => id.Key, StringComparer.OrdinalIgnoreCase).Select(id => id.Value))
            : null);

    /// <summary>What a final settlement changes on the employee it settles.</summary>
    public static readonly HistoryFields<Employee> IndiaLeaver = new HistoryFields<Employee>(_ => "INR")
        .Date("Last working day", e => e.EndDate)
        .Text("Status", e => e.IsArchived ? "Archived" : "Active")
        .Field("Unused leave", (e, _) => e.India is { } india ? $"{Number(india.UnusedLeaveDays)} days" : null);

    public static readonly SecretHistoryFields<IndiaPayrollSetup> IndiaPayrollSetup = new HistoryFields<IndiaPayrollSetup>(_ => "INR")
        .Text("PF establishment code", s => s.PfEstablishmentCode)
        .Text("Working days", s => s.WorkingDays switch
        {
            IndiaWorkingDays.MondayToFriday => "Monday to Friday",
            IndiaWorkingDays.EveryDay => "Every day",
            _ => "Monday to Saturday",
        })
        .Text("Pay day", s => s.PayDay switch
        {
            IndiaPayDay.LastDay => "Last day of the month",
            IndiaPayDay.SeventhOfNextMonth => "7th of the next month",
            _ => "Last working day of the month",
        })
        .Text("Days without pay are taken off at", s => s.UnpaidDayBasis switch
        {
            IndiaUnpaidDayBasis.Thirty => "1 ÷ 30",
            IndiaUnpaidDayBasis.TwentySix => "1 ÷ 26 working days",
            _ => "1 ÷ days in the month",
        })
        .Field("Lowest minimum wage for your staff", (s, c) => s.MinimumWage is { } wage ? Money(wage, c) : null)
        .Text("Kind of business", s => s.StateLevies.BusinessKind is { } kind ? IndiaBusinessKindName(kind) : null)
        .Field("Yearly turnover", (s, c) => s.StateLevies.Turnover is { } turnover ? Money(turnover, c) : null)
        .Text("What your business runs", s => IndiaEstablishmentName(s.StateLevies.EstablishmentKind))
        .YesNo("Micro enterprise (Udyam)", s => s.StateLevies.MicroEnterprise)
        .Text("Provident Fund (EPFO)", s => IndiaOnOff(s.ProvidentFund))
        .YesNo("PF on wages above the ceiling", s => s.PfAboveCeiling)
        .Text("ESI", s => IndiaOnOff(s.Esi))
        .Text("Gratuity", s => IndiaOnOff(s.Gratuity))
        .Text("Bonus", s => IndiaOnOff(s.Bonus))
        .Percent("Bonus percentage", s => s.BonusPercent)
        .Lines("State levies", s => IndiaLevyStates(s), l => IndiaState(l.State), IndiaStateLevyFields)
        .Secret("ESI employer code", s => s.EsiEmployerCode);

    public static readonly HistoryFields<List<IndiaSalaryComponent>> IndiaSalaryComponents = new HistoryFields<List<IndiaSalaryComponent>>()
        .Lines("Salary components", l => l, c => c.Name, new HistoryFields<IndiaSalaryComponent>()
            .Text("Component", c => c.Name)
            .Text("Paid as", c => c.PaidAs switch
            {
                IndiaComponentPaidAs.OvertimeHours => "Hours × 2 × rate",
                IndiaComponentPaidAs.OneOff => "One-off",
                _ => "Monthly amount",
            })
            .Text("Counts as Code wages", c => IndiaCodeWagesName(c.CodeWages))
            .Text("Taxable", c => c.Taxable switch
            {
                IndiaTaxTreatment.HraOldRegime => "Part, old regime",
                IndiaTaxTreatment.Exempt => "No",
                _ => "Yes",
            }));

    /// <summary>What a change to the payroll filing records did: each return marked or unmarked as filed, and each challan or payment recorded.</summary>
    public static Dictionary<string, FieldChange> IndiaFilingChanges(IndiaPayrollFilingRecords? before, IndiaPayrollFilingRecords? after)
    {
        var changes = new Dictionary<string, FieldChange>();
        IndiaCompare(changes, before?.Returns ?? [], after?.Returns ?? [], IndiaReturnName, IndiaFiledReturnFields, new IndiaFiledPayrollReturn());
        IndiaCompare(changes, before?.SalaryTdsChallans ?? [], after?.SalaryTdsChallans ?? [], c => $"TDS challan, {IndiaMonth(c.Month)}",
            IndiaChallanFields, new IndiaSalaryTdsChallan());
        IndiaCompare(changes, before?.Payments ?? [], after?.Payments ?? [], p => $"{IndiaAgency(p.AgencyId)}, {IndiaPeriod(p.PeriodStart, p.PeriodEnd)}",
            IndiaPaymentFields, new IndiaStatutoryPayment());
        return changes;
    }

    /// <summary>A payment to EPFO, ESIC, the Income Tax Department or a state, as the pay dues window records it.</summary>
    public static Dictionary<string, FieldChange> IndiaPaymentChanges(IndiaAgencyOwed owed, IndiaPaymentDetails details, IndiaRemittanceRecorded recorded)
    {
        // A challan recorded again for the same month replaces the earlier one, so its figures are the old values.
        IndiaSalaryTdsChallan? replaced = recorded.ReplacedChallan;
        var changes = new Dictionary<string, FieldChange>
        {
            ["Amount"] = new() { NewValue = Money(owed.Amount, "INR") },
            ["Paid on"] = new() { OldValue = replaced == null ? null : DateFormatService.Format(replaced.PaidOn), NewValue = DateFormatService.Format(details.PaidOn) },
        };
        if (details.BsrCode is { Length: > 0 } bsr)
            changes["BSR code"] = new() { OldValue = replaced?.BsrCode, NewValue = bsr };
        if (details.ChallanSerial is { Length: > 0 } serial)
            changes["Challan serial number"] = new() { OldValue = replaced?.ChallanNumber, NewValue = serial };
        if (details.BsrCode == null && details.Reference?.Trim() is { Length: > 0 } reference)
            changes[owed.KindOrder switch { 0 => "TRRN", 1 => "Challan no.", _ => "Receipt no." }] = new() { NewValue = reference };
        return changes;
    }

    /// <summary>A final settlement's changes to the employee, with the net pay it paid.</summary>
    public static Dictionary<string, FieldChange> IndiaSettlementChanges(HistoryValues before, Employee employee, decimal netPay)
    {
        var changes = IndiaLeaver.Changes(before, employee);
        changes["Net pay"] = new FieldChange { NewValue = Money(netPay, "INR") };
        return changes;
    }

    public static Dictionary<string, FieldChange> IndiaGratuityPaid(decimal amount) => new()
    {
        ["Gratuity"] = new FieldChange { OldValue = $"{Money(amount, "INR")} owed", NewValue = $"{Money(amount, "INR")} paid" },
    };

    public static Dictionary<string, FieldChange> IndiaBonusPercentChange(decimal before, decimal after) => new()
    {
        ["Bonus percentage"] = new FieldChange { OldValue = Percent(before), NewValue = Percent(after) },
    };

    // Items are matched by name, and one missing on either side reads as blank, so marking a return filed shows its date and reference.
    private static void IndiaCompare<TItem>(Dictionary<string, FieldChange> changes, List<TItem> before, List<TItem> after,
        Func<TItem, string> name, HistoryFields<TItem> fields, TItem blank) where TItem : class
    {
        Dictionary<string, TItem> old = IndiaByName(before, name), now = IndiaByName(after, name);
        foreach (string key in old.Keys.Union(now.Keys))
        {
            foreach (var (label, change) in fields.Changes(old.GetValueOrDefault(key) ?? blank, now.GetValueOrDefault(key) ?? blank))
                changes[$"{label} ({key})"] = change;
        }
    }

    private static Dictionary<string, TItem> IndiaByName<TItem>(List<TItem> items, Func<TItem, string> name) where TItem : class
    {
        var byName = new Dictionary<string, TItem>();
        foreach (TItem item in items)
        {
            string key = name(item);
            for (int n = 2; byName.ContainsKey(key); n++)
                key = $"{name(item)} {n}";
            byName[key] = item;
        }
        return byName;
    }

    private static string IndiaReturnName(IndiaFiledPayrollReturn filed) => filed.Kind switch
    {
        IndiaPayrollReturnKind.Form138 => $"Form 138, {filed.Key}",
        IndiaPayrollReturnKind.Ecr => $"ECR, {IndiaMonthKey(filed.Key)}",
        IndiaPayrollReturnKind.EsiContributions => $"ESI contributions, {IndiaMonthKey(filed.Key)}",
        _ => filed.Key.Split('|') is [var state, var form, var month] ? $"{IndiaState(state)} {form}, {IndiaMonthKey(month)}" : filed.Key,
    };

    private static string IndiaAgency(string id) => id switch
    {
        IndiaStatutoryCodes.Epfo => "EPFO",
        IndiaStatutoryCodes.Esic => "ESIC",
        IndiaStatutoryCodes.IncomeTax => "Income Tax Department",
        _ when id.StartsWith(IndiaRemittances.OwnProfessionalTaxPrefix, StringComparison.OrdinalIgnoreCase) =>
            $"Your own Professional Tax, {IndiaState(id[IndiaRemittances.OwnProfessionalTaxPrefix.Length..])}",
        _ when id.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.OrdinalIgnoreCase) =>
            $"Professional Tax, {IndiaState(id[IndiaStatutoryCodes.ProfessionalTaxPrefix.Length..])}",
        _ when id.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.OrdinalIgnoreCase) =>
            $"Labour Welfare Fund, {IndiaState(id[IndiaStatutoryCodes.LabourWelfareFundPrefix.Length..])}",
        _ => id,
    };

    // The states the setup window lists, plus any the setup still holds a choice for.
    private static IEnumerable<(IndiaPayrollSetup Setup, string State)> IndiaLevyStates(IndiaPayrollSetup setup)
    {
        IndiaStateLevySetup levies = setup.StateLevies;
        return IndiaWorkStates.Of(Data)
            .Concat(levies.ProfessionalTaxOff).Concat(levies.WelfareFundOff).Concat(levies.ProfessionalTaxLumpSumStates)
            .Concat(levies.ProfessionalTaxCustomBands.Keys).Concat(levies.ProfessionalTaxLocalBodies.Keys).Concat(levies.WelfareFunds.Keys)
            .Concat(levies.Registrations.Keys.Select(key => key[(key.IndexOf(':') + 1)..]))
            .Select(state => state.Trim().ToUpperInvariant())
            .Where(state => state.Length > 0)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .Select(state => (Setup: setup, State: state));
    }

    private static IndiaTaxYearDetails? IndiaThisYear(Employee employee) => employee.India?.TaxYear(IndiaTaxYear.Label(DateTime.Today));

    private static Func<Employee, string, string?> IndiaDeclared(Func<IndiaTaxDeclarations, IndiaTaxDeclaration> declaration) =>
        (e, c) => IndiaThisYear(e) is { } year ? IndiaAmount(declaration(year.Declarations).Amount, c) : null;

    private static Func<Employee, string, string?> IndiaFromEarlierEmployers(Func<IndiaEarlierEmployers, decimal> amount) =>
        (e, c) => IndiaThisYear(e) is { } year ? IndiaAmount(amount(year.EarlierEmployers), c) : null;

    // Blank and zero read alike, so a tax year saved with nothing in it changes nothing in the history.
    private static string? IndiaAmount(decimal amount, string currency) => amount == 0m ? null : Money(amount, currency);

    private static DateTime? IndiaDay(DateTime day) => day == default ? null : day;

    private static string IndiaMonth(DateTime month) => month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    private static string IndiaMonthKey(string key) =>
        DateTime.TryParseExact(key, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime month) ? IndiaMonth(month) : key;

    private static string IndiaPeriod(DateTime start, DateTime end) =>
        start.Year == end.Year && start.Month == end.Month ? IndiaMonth(start) : $"{IndiaMonth(start)} to {IndiaMonth(end)}";

    private static string IndiaState(string? code) => string.IsNullOrWhiteSpace(code) ? string.Empty : RegionCodes.NameOf("India", code.Trim());

    private static string IndiaOnOff(bool on) => on ? "On" : "Off";

    private static bool IndiaHas(List<string> states, string state) => states.Contains(state, StringComparer.OrdinalIgnoreCase);

    private static string IndiaComponentName(string id) => Data?.Settings.Company.IndiaPayroll?.Component(id)?.Name ?? id;

    private static IndiaPayrollRateTable? IndiaRatesToday =>
        IndiaPayrollRateService.Shared.IsLoaded ? IndiaPayrollRateService.Shared.GetForDate(DateTime.Today) : null;

    private static string IndiaLocalBody(string state, string? id)
    {
        if (string.IsNullOrEmpty(id))
            return string.Empty;
        if (string.Equals(id, IndiaProfessionalTaxRates.CustomLocalBodyId, StringComparison.OrdinalIgnoreCase))
            return "Your own table, from your assessment order";
        return IndiaRatesToday?.ProfessionalTaxFor(state, DateTime.Today)?.LocalBodies
            .FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id;
    }

    private static string IndiaWelfareFund(string state, string? id)
    {
        if (string.IsNullOrEmpty(id))
            return string.Empty;
        if (IndiaRatesToday?.LabourWelfareFundFor(state, DateTime.Today, id) is not { } fund)
            return id;
        return fund.Covers is { Length: > 0 } covers ? $"{fund.AgencyNameOrDefault()}: {covers}" : fund.AgencyNameOrDefault();
    }

    private static string? IndiaBands(List<IndiaPtBand>? bands, string currency) =>
        bands is not { Count: > 0 }
            ? null
            : string.Join("; ", bands.Select(b => b.Edge is { } edge
                ? $"up to {Money(edge, currency)}: {Money(b.Amount, currency)}"
                : $"above that: {Money(b.Amount, currency)}"));

    private static string IndiaEmploymentName(IndiaEmploymentKind kind) => kind == IndiaEmploymentKind.FixedTerm ? "Fixed-term" : Words(kind);

    private static string IndiaPfBasisName(IndiaPfWageBasis basis) => basis switch
    {
        IndiaPfWageBasis.AllCodeWages => "All of Code wages",
        IndiaPfWageBasis.BasicUpToCeiling => "Basic only, up to the ceiling",
        _ => "Code wages, up to the ceiling",
    };

    private static string IndiaPtReasonName(IndiaPtExemptReason reason) => reason switch
    {
        IndiaPtExemptReason.Disability => "Disability of 40% or more",
        IndiaPtExemptReason.ParentOfChildWithDisability => "Parent of a child with a disability",
        IndiaPtExemptReason.ArmedForces => "Member of the armed forces",
        IndiaPtExemptReason.CentralArmedPolice => "Member of a central armed police force",
        IndiaPtExemptReason.SeniorCitizen => "Senior citizen",
        IndiaPtExemptReason.PaysTheTaxThemselves => "Pays the tax directly to the state",
        IndiaPtExemptReason.CasualWorker => "Casual worker",
        _ => "Other",
    };

    private static string IndiaBusinessKindName(IndiaBusinessKind kind) => kind switch
    {
        IndiaBusinessKind.Company => "Company",
        IndiaBusinessKind.Firm => "Partnership firm or LLP",
        IndiaBusinessKind.Dealer => "Trader registered for GST",
        IndiaBusinessKind.ShopOrEstablishment => "Shop or other establishment",
        IndiaBusinessKind.Factory => "Factory",
        _ => "Other profession or trade",
    };

    private static string IndiaEstablishmentName(IndiaEstablishmentKind kind) => kind switch
    {
        IndiaEstablishmentKind.Shop => "Shop or office",
        IndiaEstablishmentKind.MotorTransport => "Motor transport",
        IndiaEstablishmentKind.SocietyOrTrust => "Society or trust",
        _ => Words(kind),
    };

    private static string IndiaCodeWagesName(IndiaCodeWagesTreatment treatment) => treatment switch
    {
        IndiaCodeWagesTreatment.MedicalAllowance => "Yes: medical allowance",
        IndiaCodeWagesTreatment.HouseRentAllowance => "No: HRA",
        IndiaCodeWagesTreatment.Conveyance => "No: conveyance",
        IndiaCodeWagesTreatment.TravellingAllowance => "No: travelling allowance",
        IndiaCodeWagesTreatment.Overtime => "No: overtime",
        IndiaCodeWagesTreatment.Bonus => "No: bonus",
        IndiaCodeWagesTreatment.Commission => "No: commission",
        IndiaCodeWagesTreatment.EmployerPfOrPension => "No: employer PF or pension",
        IndiaCodeWagesTreatment.Gratuity => "No: gratuity",
        IndiaCodeWagesTreatment.OtherExcluded => "No: other excluded item",
        IndiaCodeWagesTreatment.PaidOnLeaving => "No: paid on leaving",
        _ => "Yes",
    };
}
