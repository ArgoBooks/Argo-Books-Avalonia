using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Services;

public static partial class HistoryFields
{
    private static readonly HistoryFields<UsDeduction> UsDeductionFields = new HistoryFields<UsDeduction>(_ => "USD")
        .Field("Taken from each paycheck", (d, c) => d.IsPercentOfGross ? $"{Percent(d.Amount)} of gross" : $"{Money(d.Amount, c)} each pay")
        .Text("HSA coverage", d => d.Kind != UsDeductionKind.Hsa ? null : d.HsaCoverage == UsHsaCoverage.Family ? "Family" : "Self-only");

    private static readonly HistoryFields<UsDeductionAmount> UsEarlierDeductionFields = new HistoryFields<UsDeductionAmount>(_ => "USD")
        .Money("Taken earlier this year", d => d.Amount);

    private static readonly HistoryFields<UsEarlierTax> UsEarlierTaxFields = new HistoryFields<UsEarlierTax>(_ => "USD")
        .Money("Taxable wages earlier this year", t => t.Tax.TaxableWages)
        .Money("Withheld earlier this year", t => t.Earlier.EmployeeShare(t.Tax))
        .Money("Your share earlier this year", t => t.Earlier.EmployerShare(t.Tax));

    private static readonly HistoryFields<UsEarlierTax> UsQuarterTaxFields = new HistoryFields<UsEarlierTax>(_ => "USD")
        .Money("Taxable wages this quarter", t => t.Tax.TaxableWages)
        .Money("Withheld this quarter", t => t.Earlier.EmployeeShare(t.Tax))
        .Money("Your share this quarter", t => t.Earlier.EmployerShare(t.Tax));

    public static readonly SecretHistoryFields<Employee> UsEmployee = new HistoryFields<Employee>(_ => "USD")
        .Text("Name", e => e.Name)
        .Text("Employee number", e => e.EmployeeNumber)
        .Field("Pay", (e, c) => PayRate(e.PayType, e.PayRate, c))
        .Text("Pay frequency", e => e.PayFrequency.DisplayName())
        .Text("Where they work", e => e.Us is { } us ? UsWorkAddress(us.WorkAddress) : null)
        .Text("Local tax where they work", e => UsAreas(e.Us?.WorkLocalAreaIds))
        .Text("Where they live", e => e.Address.ToString())
        .Text("Local tax where they live", e => UsAreas(e.Us?.HomeLocalAreaIds))
        .YesNo("They gave you the work state's exemption certificate", e => e.Us?.HomeStateCertificateFiled == true)
        .Date("Start date", e => e.StartDate)
        .Date("End date", e => e.EndDate)
        .Text("Notes", e => e.Notes)
        .Text("Which form", e => e.Us?.W4 is { } w4 ? w4.Version == UsW4Version.Before2020 ? "Before 2020" : "2020 or later" : null)
        .Text("Filing status", e => e.Us?.W4 is { Version: UsW4Version.Form2020OrLater } w4 ? UsFilingStatusName(w4.FilingStatus) : null)
        .Text("Marital status", e => e.Us?.W4 is { Version: UsW4Version.Before2020 } w4 ? w4.FilingStatus == UsFilingStatus.MarriedJointly ? "Married" : "Single" : null)
        .YesNo("Step 2: They have more than one job, or their spouse works", e => e.Us?.W4.MultipleJobs == true)
        .Field("Step 3: Dependents amount ($)", UsMoney(us => us.W4.DependentsAmount))
        .Field("Step 4(a): Other income ($)", UsMoney(us => us.W4.OtherIncome))
        .Field("Step 4(b): Deductions ($)", UsMoney(us => us.W4.Deductions))
        .Field("Extra withholding each pay ($)", UsMoney(us => us.W4.ExtraWithholding))
        .Number("Allowances", e => e.Us?.W4.Allowances)
        .YesNo("Exempt from federal income tax withholding", e => e.Us?.W4.Exempt == true)
        .Lines("Work state withholding form", e => UsStateAnswers(e.Province, e.Us?.StateForm), a => a.Name, UsCertificate("Work state withholding form"))
        .Lines("Home state withholding form", e => UsStateAnswers(e.Address.State, e.Us?.HomeStateForm), a => a.Name, UsCertificate("Home state withholding form"))
        .Lines("Local tax form", e => UsLocalAnswers(e.Us?.LocalForms), a => a.Name, UsCertificate("Local tax form"))
        .YesNo("Exempt from Social Security and Medicare", e => e.Us?.ExemptFromSocialSecurityAndMedicare == true)
        .YesNo("Exempt from FUTA", e => e.Us?.ExemptFromFuta == true)
        .YesNo("Nonresident alien", e => e.Us?.NonresidentAlien == true)
        .YesNo("Statutory employee", e => e.Us?.StatutoryEmployee == true)
        .YesNo("Gets tips", e => e.Us?.GetsTips == true)
        .Text("Tipped job", e => e.Us?.TippedOccupationCode is { Length: > 0 } code ? UsTippedOccupations.Name(code) : null)
        .Text("Exempt from state programs", e => string.Join(", ", (e.Us?.ProgramExemptions ?? []).Select(code => UsProgramName(e.Province, code)).Order(StringComparer.Ordinal)))
        .Lines("Deductions", e => e.Us?.Deductions ?? [], d => UsDeductionName(d.Kind), UsDeductionFields)
        .Field("Employer HSA contribution each pay ($)", UsMoney(us => us.EmployerHsaPerPeriod))
        .YesNo("Age 50 or older", e => e.Us?.Age50OrOlder == true)
        .YesNo("Age 55 or older", e => e.Us?.Age55OrOlder == true)
        .YesNo("Covered by a retirement plan (W-2 box 13)", e => e.Us?.RetirementPlan == true)
        .YesNo("Tracks paid sick leave", e => e.Us?.SickLeave != null)
        .Text("How they earn it", e => e.Us?.SickLeave is { } sick
            ? sick.Mode == UsSickAccrual.PerPayPeriod
                ? $"Earns {Number(sick.HoursEarned)} hours each pay period"
                : $"1 hour for every {Number(sick.PerHoursWorked)} hours worked"
            : null)
        .Text("Cap on the balance (hours)", e => e.Us?.SickLeave is { } sick ? sick.Cap is { } cap ? Number(cap) : "No cap" : null)
        .Number("Opening balance (hours)", e => e.Us?.SickLeave?.OpeningBalance)
        .Date("Paid up to (earlier this year)", e => e.EarlierThisYear?.PaidThrough)
        .Field("Gross pay (earlier this year)", UsEarlier(x => x.GrossPay))
        .Lines("Taxes earlier this year", e => UsEarlierTaxes(e.EarlierThisYear, false), t => UsTaxName(t.Tax.Code), UsEarlierTaxFields)
        .Lines("Deductions earlier this year", e => e.EarlierThisYear?.UsDeductions ?? [], d => UsDeductionName(d.Kind), UsEarlierDeductionFields)
        .Field("Your HSA contributions (earlier this year)", UsEarlier(x => x.EmployerHsa))
        .Field("Qualified overtime (earlier this year)", UsEarlier(x => x.QualifiedOvertime))
        .Field("Tips reported, box 12 TP (earlier this year)", UsEarlier(x => x.UsTipsReported))
        .Field("Social Security tips, box 7 (earlier this year)", UsEarlier(x => x.UsSocialSecurityTips))
        .Field("Uncollected Social Security on tips, code A (earlier this year)", UsEarlier(x => x.UsUncollectedSocialSecurity))
        .Field("Uncollected Medicare on tips, code B (earlier this year)", UsEarlier(x => x.UsUncollectedMedicare))
        .Field("Gross pay (this quarter)", UsQuarter(q => q.GrossPay))
        .Lines("Taxes this quarter", e => UsEarlierTaxes(e.EarlierThisYear, true), t => UsTaxName(t.Tax.Code), UsQuarterTaxFields)
        .Field("Tips reported, box 12 TP (this quarter)", UsQuarter(q => q.UsTipsReported))
        .Field("Social Security tips, box 7 (this quarter)", UsQuarter(q => q.UsSocialSecurityTips))
        .Field("Uncollected Social Security on tips, code A (this quarter)", UsQuarter(q => q.UsUncollectedSocialSecurity))
        .Field("Uncollected Medicare on tips, code B (this quarter)", UsQuarter(q => q.UsUncollectedMedicare))
        .Secret("Social Security number", e => e.Us?.Ssn);

    private static readonly HistoryFields<UsStateAccount> UsStateAccountFields = new HistoryFields<UsStateAccount>(_ => "USD")
        .Text("Withholding account number", a => a.WithholdingAccountNumber)
        .Text("Unemployment account number", a => a.UnemploymentAccountNumber)
        .Text("Unemployment rate %", a => a.UnemploymentRate is { } rate ? Percent(rate * 100m) : null)
        .Text("Deposit frequency", a => UsDepositName(a.DepositFrequency));

    private static readonly HistoryFields<UsProgramSetting> UsProgramSettingFields = new HistoryFields<UsProgramSetting>(_ => "USD")
        .Field("Employee amount each pay", (p, c) => p.Amount is { } amount ? Money(amount, c) : null)
        .Text("Your employer rate %", p => p.Rate is { } rate ? Percent(rate * 100m) : null)
        .Text("Part employees pay %", p => p.Share is { } share ? Percent(share * 100m) : null);

    public static readonly HistoryFields<CompanyInfo> UsSetup = new HistoryFields<CompanyInfo>(_ => "USD")
        .Text("Employer identification number (EIN)", c => c.Ein)
        .Text("IRS deposits", c => c.UsPayroll is { } setup ? setup.IrsDepositSchedule == UsIrsDepositSchedule.Semiweekly ? "Semiweekly" : "Monthly" : null)
        .YesNo("Files Form 944 once a year instead of Form 941 each quarter", c => c.UsPayroll?.FilesForm944 == true)
        .Text("Kind of employer", c => c.UsPayroll is { } setup ? UsKindOfEmployerName(setup.KindOfEmployer) : null)
        .Lines("State accounts", c => c.UsPayroll?.States ?? [], a => UsStates.Name(a.State), UsStateAccountFields)
        .Lines("State programs", c => UsProgramSettings(c.UsPayroll), p => p.Name, UsProgramSettingFields)
        .Lines("Local tax accounts", c => c.UsPayroll?.LocalAccounts ?? [], a => a.CollectorName, new HistoryFields<UsLocalAccount>()
            .Text("Account number", a => a.AccountNumber));

    private static readonly HistoryFields<UsFiledForm> UsFiling = new HistoryFields<UsFiledForm>(_ => "USD")
        .Date("Filed on", f => f.FiledAt == default ? (DateTime?)null : f.FiledAt.ToLocalTime())
        .Text("W-2s on file", f => f.Form != UsFormKind.W2 ? null : string.Join(", ", f.Figures.Keys
            .Select(k => k.Split(UsW2BoxSeparator)[0])
            .Distinct(StringComparer.Ordinal)
            .Select(Employee)
            .Order(StringComparer.CurrentCulture)));

    private static readonly HistoryFields<UsFiledForm> UsFiledFigures = new HistoryFields<UsFiledForm>(_ => "USD")
        .Lines("Figures", f => f.Figures.OrderBy(p => p.Key, StringComparer.Ordinal), p => UsFigureName(p.Key), new HistoryFields<KeyValuePair<string, decimal>>(_ => "USD")
            .Money("Amount filed", p => p.Value));

    // A filed W-2 keeps each employee's boxes under their id and the box, split by this character.
    private const char UsW2BoxSeparator = '|';

    /// <summary>The filed US forms, taken before a step that files, refiles or takes back any of them.</summary>
    public static Dictionary<string, (HistoryValues Filing, HistoryValues Figures)> UsCaptureFilings(CompanyData data) =>
        UsFilingsByName(data).ToDictionary(p => p.Key, p => (UsFiling.Capture(p.Value), UsFiledFigures.Capture(p.Value)));

    /// <summary>Each form the step filed, refiled or took back, with the figures that changed on one filed before.</summary>
    public static Dictionary<string, FieldChange> UsFilingChanges(Dictionary<string, (HistoryValues Filing, HistoryValues Figures)> before, CompanyData data)
    {
        var after = UsFilingsByName(data);
        var unfiled = UsFiling.Capture(new UsFiledForm());
        var forms = new List<(string Record, Dictionary<string, FieldChange> Changes)>();
        foreach (var (name, form) in after)
        {
            if (before.TryGetValue(name, out var was))
            {
                var changes = UsFiling.Changes(was.Filing, form);
                foreach (var (label, change) in UsFiledFigures.Changes(was.Figures, form))
                    changes[label] = change;
                forms.Add((name, changes));
            }
            else
            {
                forms.Add((name, unfiled.ChangesTo(UsFiling.Capture(form))));
            }
        }

        foreach (var (name, was) in before.Where(b => !after.ContainsKey(b.Key)))
            forms.Add((name, was.Filing.ChangesTo(unfiled)));

        return ForEach(forms);
    }

    /// <summary>A payment recorded to an agency or plan, which has no earlier value.</summary>
    public static Dictionary<string, FieldChange> UsPaid(string agency, decimal amount, DateTime paidOn) => new()
    {
        [$"Paid to {agency}"] = new FieldChange { NewValue = $"{Money(amount, "USD")} on {DateFormatService.Format(paidOn)}" },
    };

    private static Dictionary<string, UsFiledForm> UsFilingsByName(CompanyData data) =>
        (data.UsFiledForms ?? []).GroupBy(UsFormName).ToDictionary(g => g.Key, g => g.Last());

    private static string UsFormName(UsFiledForm form)
    {
        var state = UsStates.Name(form.Jurisdiction ?? string.Empty);
        var name = form.Form switch
        {
            UsFormKind.W2 => "W-2s and W-3",
            UsFormKind.Form941 => "Form 941",
            UsFormKind.Form944 => "Form 944",
            UsFormKind.Form940 => "Form 940",
            UsFormKind.StateWithholding when form.Quarter == null => $"{state} withholding reconciliation",
            UsFormKind.StateWithholding => $"{state} withholding return",
            UsFormKind.StateUnemployment => $"{state} unemployment wage report",
            _ => Data?.Settings.Company.UsPayroll?.LocalAccounts.FirstOrDefault(a => a.CollectorId == form.Jurisdiction)?.CollectorName
                 ?? form.Jurisdiction ?? "Local tax",
        };
        return form.Quarter is { } quarter ? $"{name}, Q{quarter} {form.Year}" : $"{name}, {form.Year}";
    }

    private static string UsFigureName(string key)
    {
        var at = key.IndexOf(UsW2BoxSeparator);
        return at < 0 ? $"Line {key}" : $"{Employee(key[..at])}, box {key[(at + 1)..]}";
    }

    private static HistoryFields<UsFormAnswer> UsCertificate(string title) =>
        new HistoryFields<UsFormAnswer>(_ => "USD").Text(title, a => a.Value);

    private static IEnumerable<UsFormAnswer> UsStateAnswers(string? state, UsStateForm? form)
    {
        if (form == null || new UsStateWithholdingRegistry().For(state ?? string.Empty) is not { } certificate)
            return [];

        return
        [
            .. certificate.FormFields.Select(f => new UsFormAnswer(f.Label, UsAnswer(form, f))),
            new UsFormAnswer("Additional withholding each pay ($)", Money(form.AdditionalWithholding, "USD")),
            new UsFormAnswer("Exempt from state income tax withholding", form.Exempt ? "Yes" : "No"),
        ];
    }

    private static IEnumerable<UsFormAnswer> UsLocalAnswers(Dictionary<string, UsStateForm>? forms)
    {
        if (forms == null)
            return [];

        return forms
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .SelectMany(f => (new UsLocalTaxRegistry().For(f.Key)?.FormFields ?? [])
                .Select(field => new UsFormAnswer($"{UsStates.Name(UsTaxCodes.Normalize(f.Key))}, {field.Label}", UsAnswer(f.Value, field))));
    }

    // A choice never answered shows the certificate's first option, as the employee window does.
    private static string UsAnswer(UsStateForm form, UsStateFormField field) => field.Kind switch
    {
        UsStateFormFieldKind.Choice => field.Options?.FirstOrDefault(o => string.Equals(o.Key, form.Choice(field.Key, string.Empty), StringComparison.OrdinalIgnoreCase))?.Label
                                       ?? field.Options?.FirstOrDefault()?.Label ?? string.Empty,
        UsStateFormFieldKind.Toggle => form.Toggle(field.Key) ? "Yes" : "No",
        _ when form.Choice(field.Key, string.Empty).Length == 0 => string.Empty,
        UsStateFormFieldKind.Money => Money(form.Number(field.Key), "USD"),
        UsStateFormFieldKind.Percent => Percent(form.Number(field.Key)),
        _ => Number(form.Number(field.Key)),
    };

    private static IEnumerable<UsEarlierTax> UsEarlierTaxes(EarlierThisYear? earlier, bool quarter)
    {
        if (earlier == null)
            return [];

        List<UsTaxAmount> taxes = quarter ? earlier.UsQuarter?.UsTaxes ?? [] : earlier.UsTaxes;
        return taxes.Select(t => new UsEarlierTax(earlier, t));
    }

    private static string UsTaxName(string code)
    {
        var parts = code.Split(':');
        return parts[0] switch
        {
            "federal" => "Federal income tax",
            "social-security" => "Social Security",
            "medicare" => "Medicare",
            "futa" => "FUTA",
            "state" when parts.Length > 1 => $"{UsStates.Name(parts[1])} income tax",
            "sui" when parts.Length > 1 => $"{UsStates.Name(parts[1])} unemployment tax",
            "program" when parts.Length > 2 => UsProgramName(parts[1], parts[2]),
            "local" when parts.Length > 1 => UsArea(code["local:".Length..]),
            _ => code,
        };
    }

    private static string UsAreas(List<string>? ids) =>
        string.Join(", ", (ids ?? []).Select(UsArea).Order(StringComparer.CurrentCulture));

    // The rate tables name local areas and state programs, and they are only read once the payroll windows have loaded them.
    private static string UsArea(string id) =>
        (UsPayrollRateService.Shared.IsLoaded
            ? UsPayrollRateService.Shared.GetAll()
                .OrderByDescending(t => t.EffectiveFrom)
                .Select(t => t.Area(id))
                .OfType<UsLocalAreaRates>()
                .FirstOrDefault()?.Name
            : null) ?? id;

    private static string UsProgramName(string? state, string code) =>
        (UsPayrollRateService.Shared.IsLoaded
            ? UsPayrollRateService.Shared.GetForDate(DateTime.Today)?.StateFor(state ?? string.Empty, DateTime.Today)?.Programs
                .FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase))?.Name
            : null) ?? code;

    private static IEnumerable<UsProgramSetting> UsProgramSettings(UsPayrollSetup? setup) =>
        (setup?.States ?? []).SelectMany(account => account.ProgramAmounts.Keys
            .Concat(account.ProgramEmployerRates.Keys)
            .Concat(account.ProgramEmployeeShares.Keys)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(code => new UsProgramSetting(
                $"{UsStates.Name(account.State)}, {UsProgramName(account.State, code)}",
                UsValue(account.ProgramAmounts, code),
                UsValue(account.ProgramEmployerRates, code),
                UsValue(account.ProgramEmployeeShares, code))));

    private static decimal? UsValue(Dictionary<string, decimal> values, string code) =>
        values.TryGetValue(code, out var value) ? (decimal?)value : null;

    private static string UsWorkAddress(Address address) =>
        string.Join(", ", new[] { address.Street, address.City, address.State, address.ZipCode }.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static Func<Employee, string, string?> UsMoney(Func<UsEmployee, decimal> amount) =>
        (e, c) => e.Us is { } us ? Money(amount(us), c) : null;

    private static Func<Employee, string, string?> UsEarlier(Func<EarlierThisYear, decimal> amount) =>
        (e, c) => e.EarlierThisYear is { } earlier ? Money(amount(earlier), c) : null;

    private static Func<Employee, string, string?> UsQuarter(Func<UsEarlierQuarter, decimal> amount) =>
        (e, c) => e.EarlierThisYear?.UsQuarter is { } quarter ? Money(amount(quarter), c) : null;

    private static string UsFilingStatusName(UsFilingStatus status) => status switch
    {
        UsFilingStatus.MarriedJointly => "Married filing jointly",
        UsFilingStatus.HeadOfHousehold => "Head of household",
        _ => "Single or married filing separately",
    };

    private static string UsDeductionName(UsDeductionKind kind) => kind switch
    {
        UsDeductionKind.Traditional401k => "401(k)",
        UsDeductionKind.SimpleIra => "SIMPLE IRA",
        UsDeductionKind.Section125Health => "Health insurance (Section 125)",
        _ => "HSA",
    };

    private static string UsDepositName(UsDepositFrequency frequency) => frequency switch
    {
        UsDepositFrequency.SemiMonthly => "Semi-monthly",
        UsDepositFrequency.MonthlyEarly => "Monthly, due earlier",
        _ => Words(frequency),
    };

    private static string UsKindOfEmployerName(UsKindOfEmployer kind) => kind switch
    {
        UsKindOfEmployer.TaxExempt => "A tax-exempt nonprofit, such as a charity, foundation or club",
        UsKindOfEmployer.StateOrLocalGovernment => "A state or local government, such as a city, county or school district",
        UsKindOfEmployer.TaxExemptStateOrLocalGovernment => "A state or local government the IRS also lists as a 501(c)(3) charity",
        UsKindOfEmployer.FederalGovernment => "A federal government agency",
        _ => "An ordinary business",
    };

    private sealed record UsFormAnswer(string Name, string Value);

    private sealed record UsEarlierTax(EarlierThisYear Earlier, UsTaxAmount Tax);

    private sealed record UsProgramSetting(string Name, decimal? Amount, decimal? Rate, decimal? Share);
}
