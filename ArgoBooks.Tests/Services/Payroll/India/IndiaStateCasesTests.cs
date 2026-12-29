using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>
/// Each state's worked cases in <c>StateCases/{ST}.json</c>, run against that state's rule files read straight from the edition's source folder,
/// so a state's figures and cases can be added without rebuilding the edition or the tests, and a broken file fails only its own state.
/// </summary>
public class IndiaStateCasesTests
{
    private const string EditionFileId = "2026-27";

    private static readonly JsonSerializerOptions CaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // Each case is shown as "[ST] name", so a filter on a state's code finds its cases and not an employee whose name holds the letters.
    public static TheoryData<string> Cases()
    {
        var cases = new TheoryData<string>();
        foreach (string file in Directory.GetFiles(CasesFolder(), "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            string state = Path.GetFileNameWithoutExtension(file).ToUpperInvariant();
            List<string> names;
            try
            {
                names = ReadCases(file).Cases.Select(c => c.Name).ToList();
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                names = [];
            }

            foreach (string name in names.Count > 0 ? names : ["(file)"])
            {
                cases.Add($"[{state}] {name}");
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Case(string name)
    {
        string state = name[1..name.IndexOf(']')];
        name = name[(name.IndexOf(']') + 2)..];
        StateCaseFile file = ReadCases(Path.Combine(CasesFolder(), state + ".json"));
        Assert.True(string.Equals(file.State, state, StringComparison.OrdinalIgnoreCase), $"{state}.json says it is for '{file.State}'.");
        Assert.True(file.Cases.Count > 0, $"{state}.json has no cases.");
        Assert.True(file.Cases.Select(c => c.Name).Distinct().Count() == file.Cases.Count, $"{state}.json uses a case name twice.");

        StateCase stateCase = file.Cases.Single(c => c.Name == name);
        List<string> failures = Run(state, stateCase);
        Assert.True(failures.Count == 0, $"{state} '{name}':\n" + string.Join("\n", failures));
    }

    private static List<string> Run(string state, StateCase stateCase)
    {
        var failures = new List<string>();
        var states = stateCase.Employees.Select(e => (e.WorkState ?? state).ToUpperInvariant()).Append(state).Distinct().ToList();
        IndiaPayrollRateTable table = TableFor(states);
        foreach (string problem in IndiaPayrollRateValidator.Validate(table))
        {
            failures.Add($"rule files: {problem}");
        }

        if (failures.Count > 0)
        {
            return failures;
        }

        StateCaseCompany company = stateCase.Company;
        var context = new IndiaStateLevyContext
        {
            WelfareFunds = company.WelfareFund is { } fund ? states.ToDictionary(s => s, _ => fund) : new Dictionary<string, string>(),
            LocalBodies = company.LocalBody is { } body ? states.ToDictionary(s => s, _ => body) : new Dictionary<string, string>(),
            CustomBands = company.CustomBands is { } bands ? states.ToDictionary(s => s, _ => (IReadOnlyList<IndiaPtBand>)bands) : new Dictionary<string, IReadOnlyList<IndiaPtBand>>(),
            LumpSumStates = company.LumpSum ? states : [],
            StaffByState = company.Staff is { } staff ? states.ToDictionary(s => s, _ => staff) : new Dictionary<string, int>(),
            EstablishmentKind = company.EstablishmentKind ?? (company.Factory ? IndiaEstablishmentKind.Factory : IndiaEstablishmentKind.Shop),
            MicroEnterprise = company.MicroEnterprise,
            BusinessKind = company.BusinessKind,
            Turnover = company.Turnover,
        };

        var employerLwf = new Dictionary<DateTime, decimal>();
        foreach (StateCaseEmployee person in stateCase.Employees)
        {
            string workState = (person.WorkState ?? state).ToUpperInvariant();
            Employee employee = EmployeeFor(person, workState);
            var earlier = new List<PayRunLine>();
            var welfareHistory = new List<(DateTime WageDate, IndiaStatutoryLine Line)>();
            DateTime? taxYear = null;
            foreach ((DateTime month, StateCaseMonth entry) in Expand(person.Months))
            {
                if (IndiaTaxYear.Start(month) != taxYear)
                {
                    taxYear = IndiaTaxYear.Start(month);
                    earlier.Clear();
                }

                DateTime end = month.AddMonths(1).AddDays(-1);
                var line = new PayRunLine { EmployeeId = employee.Id, EmployeeName = employee.Name, Province = workState, BasePay = entry.Gross, GrossPay = entry.Gross };
                var input = new IndiaPayInput(employee, line, end, month, end, table, earlier.ToList());
                IndiaStateLevyContext monthContext = context with { PayByKind = entry.PayByKind ?? new Dictionary<IndiaPayKind, decimal>() };
                List<IndiaStatutoryLine> lines = IndiaStateLevies.Calculate(input, entry.Gross, monthContext).ToList();

                string at = $"{person.Name} {month:yyyy-MM}";
                IndiaStatutoryLine? pt = lines.FirstOrDefault(l => l.Code.StartsWith("pt:", StringComparison.Ordinal));
                IndiaStatutoryLine? lwf = lines.FirstOrDefault(l => l.Code.StartsWith("lwf:", StringComparison.Ordinal));
                Expect(failures, at, "PT", entry.Pt, pt?.Employee ?? 0m);
                Expect(failures, at, "LWF employee", entry.Lwf, lwf?.Employee ?? 0m);
                Expect(failures, at, "LWF employer", entry.LwfEmployer, lwf?.Employer ?? 0m);
                if (entry.PtAgency is { } ptAgency && pt?.AgencyId != ptAgency)
                {
                    failures.Add($"{at}: PT paid to '{pt?.AgencyId}', expected '{ptAgency}'.");
                }

                if (entry.LwfAgency is { } lwfAgency && lwf?.AgencyId != lwfAgency)
                {
                    failures.Add($"{at}: LWF paid to '{lwf?.AgencyId}', expected '{lwfAgency}'.");
                }

                if (entry.PtUnchecked != null || entry.LwfUnchecked != null)
                {
                    IReadOnlyList<IndiaUncheckedLevy> notChecked = IndiaStateLevies.Unchecked(table, workState, end, employee, monthContext);
                    ExpectParts(failures, at, "PT", entry.PtUnchecked, notChecked.FirstOrDefault(u => u.Rates is IndiaProfessionalTaxRates));
                    ExpectParts(failures, at, "LWF", entry.LwfUnchecked, notChecked.FirstOrDefault(u => u.Rates is IndiaLabourWelfareFundRates));
                }

                decimal caughtUpEmployee = 0m, caughtUpEmployer = 0m;
                if (entry.LwfCatchUp != null || entry.LwfCatchUpEmployer != null || entry.LwfCatchUpTaken)
                {
                    (decimal catchUpEmployee, decimal catchUpEmployer) = IndiaStateLevies.LabourWelfareFundCatchUp(
                        welfareHistory, d => table.LabourWelfareFundFor(workState, d, company.WelfareFund), end);
                    Expect(failures, at, "LWF catch-up employee", entry.LwfCatchUp, catchUpEmployee);
                    Expect(failures, at, "LWF catch-up employer", entry.LwfCatchUpEmployer, catchUpEmployer);
                    if (entry.LwfCatchUpTaken)
                    {
                        (caughtUpEmployee, caughtUpEmployer) = (catchUpEmployee, catchUpEmployer);
                    }
                }

                // What the pay run actually took then, as when a rise was published after the month was paid.
                if (entry.RecordedLwf != null || entry.RecordedLwfEmployer != null)
                {
                    if (lwf == null)
                    {
                        lwf = new IndiaStatutoryLine { Code = IndiaStatutoryCodes.LabourWelfareFund(workState), Wages = entry.Gross };
                        lines.Add(lwf);
                    }

                    lwf.Employee = entry.RecordedLwf ?? lwf.Employee;
                    lwf.Employer = entry.RecordedLwfEmployer ?? lwf.Employer;
                }

                // The pay run adds the catch-up to the month's own welfare fund line.
                if (caughtUpEmployee + caughtUpEmployer > 0)
                {
                    if (lwf == null)
                    {
                        lwf = new IndiaStatutoryLine { Code = IndiaStatutoryCodes.LabourWelfareFund(workState), Wages = entry.Gross };
                        lines.Add(lwf);
                    }

                    lwf.Employee += caughtUpEmployee;
                    lwf.Employer += caughtUpEmployer;
                }

                if (lwf != null)
                {
                    welfareHistory.Add((end, lwf));
                    employerLwf[month] = employerLwf.GetValueOrDefault(month) + lwf.Employer;
                }

                line.India = new IndiaPayLine { Statutory = lines, WageMonth = month, Earnings = EarningsFor(entry.PayByKind) };
                earlier.Add(line);
            }
        }

        foreach (StateCaseTopUp topUp in stateCase.TopUps)
        {
            DateTime month = Month(topUp.Month);
            IndiaLabourWelfareFundRates? lwf = table.LabourWelfareFundFor(state, month.AddMonths(1).AddDays(-1), company.WelfareFund);
            decimal actual = lwf == null ? 0m : IndiaStateLevies.EmployerTopUp(lwf, employerLwf.GetValueOrDefault(month));
            Expect(failures, $"top-up {topUp.Month}", "employer top-up", topUp.Amount, actual);
        }

        foreach (StateCaseDue due in stateCase.Dues)
        {
            CheckDue(failures, table, state, company, due);
        }

        foreach (StateCaseBusinessTax business in stateCase.BusinessOwnTax)
        {
            string at = $"{business.Kind?.ToString() ?? "business"} with {business.Staff} staff and turnover {business.Turnover?.ToString(CultureInfo.InvariantCulture) ?? "not given"}";
            DateTime date = business.Date ?? table.EffectiveTo;
            decimal? actual = table.ProfessionalTaxFor(state, date)?.BusinessOwnTax?.AmountFor(business.Staff, business.Kind, business.Turnover);
            Expect(failures, at, "own Professional Tax", business.Amount, actual ?? 0m);
            if (business.Unchecked is { } expected)
            {
                bool actualUnchecked = IndiaStateLevies.Unchecked(table, state, date, null, context with
                {
                    BusinessKind = business.Kind,
                    Turnover = business.Turnover,
                    StaffByState = new Dictionary<string, int> { [state] = business.Staff },
                }).Any(u => u.Parts.Contains(IndiaUncheckedPart.BusinessOwnTax));
                if (actualUnchecked != expected)
                {
                    failures.Add($"{at}: own Professional Tax {(actualUnchecked ? "warned" : "not warned")} as unchecked, expected the opposite.");
                }
            }
        }

        return failures;
    }

    private static void CheckDue(List<string> failures, IndiaPayrollRateTable table, string state, StateCaseCompany company, StateCaseDue due)
    {
        DateTime wageDate = Month(due.WageMonth).AddMonths(1).AddDays(-1);
        IndiaProfessionalTaxRates? pt = table.ProfessionalTaxFor(state, wageDate)?.ForLocalBody(due.LocalBody ?? company.LocalBody);
        IndiaPtBusinessTax? business = pt?.BusinessOwnTax;
        List<IndiaLevyDue> dues = due.Levy switch
        {
            "pt" => pt?.Dues ?? [],
            "ptLumpSum" => pt?.LumpSum?.Dues ?? [],
            "ptBusinessOwnTax" => business != null ? [business.Due] : [],
            "lwf" => table.LabourWelfareFundFor(state, wageDate, company.WelfareFund)?.Dues ?? [],
            _ => throw new InvalidDataException($"Unknown levy '{due.Levy}' in a due; use pt, ptLumpSum, ptBusinessOwnTax or lwf."),
        };

        var found = dues
            .Where(d => d.Task == due.Task && (due.Form == null || d.Form == due.Form) && d.AppliesTo(due.LastYearTax ?? 0m, due.Staff ?? company.Staff))
            .Select(d => (Date: due.Levy == "ptBusinessOwnTax" ? business!.DueDate(wageDate, due.Enrolled) : d.DueDate(wageDate, due.PayDate),
                Start: d.PeriodStart(wageDate), End: d.PeriodEnd(wageDate)))
            .ToList();
        string what = $"{due.Levy} {due.Task} {due.Form} for {due.WageMonth}";
        if (!found.Any(f => f.Date == due.Due.Date))
        {
            failures.Add($"{what}: due {string.Join(", ", found.Select(f => f.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))}, expected {due.Due:yyyy-MM-dd}.");
        }
        else if (!found.Any(f => f.Date == due.Due.Date && (due.PeriodStart is not { } start || f.Start == start.Date) && (due.PeriodEnd is not { } periodEnd || f.End == periodEnd.Date)))
        {
            failures.Add($"{what}: period {string.Join(", ", found.Where(f => f.Date == due.Due.Date).Select(f => $"{f.Start:yyyy-MM-dd} to {f.End:yyyy-MM-dd}"))}, expected {due.PeriodStart:yyyy-MM-dd} to {due.PeriodEnd:yyyy-MM-dd}.");
        }
    }

    private static void ExpectParts(List<string> failures, string at, string levy, List<IndiaUncheckedPart>? expected, IndiaUncheckedLevy? actual)
    {
        List<IndiaUncheckedPart> parts = actual?.Parts.ToList() ?? [];
        if (expected != null && !parts.Order().SequenceEqual(expected.Order()))
        {
            failures.Add($"{at}: {levy} unchecked parts [{string.Join(", ", parts)}], expected [{string.Join(", ", expected)}].");
        }
    }

    // The kinds of pay the case names become the line's earnings, so a later month can tell a bonus or an excluded allowance apart from salary.
    private static List<IndiaEarning> EarningsFor(Dictionary<IndiaPayKind, decimal>? payByKind) =>
        (payByKind ?? []).Select(p => (Treatment: TreatmentOf(p.Key), p.Value))
            .Where(p => p.Treatment != null)
            .Select(p => new IndiaEarning { ComponentId = p.Treatment!.Value.ToString(), Name = p.Treatment.Value.ToString(), CodeWages = p.Treatment.Value, Amount = p.Value })
            .ToList();

    private static IndiaCodeWagesTreatment? TreatmentOf(IndiaPayKind kind) =>
        Enum.GetValues<IndiaCodeWagesTreatment>().Cast<IndiaCodeWagesTreatment?>().FirstOrDefault(t => IndiaStateLevies.PayKindOf(t!.Value) == kind);

    private static void Expect(List<string> failures, string at, string what, decimal? expected, decimal actual)
    {
        if (expected is { } value && value != actual)
        {
            failures.Add($"{at}: {what} {actual}, expected {value}.");
        }
    }

    private static Employee EmployeeFor(StateCaseEmployee person, string workState) => new()
    {
        Id = person.Name,
        Name = person.Name,
        Province = workState,
        PayType = PayType.Salary,
        PayFrequency = PayFrequency.Monthly,
        StartDate = person.Joined,
        EndDate = person.Left,
        India = new IndiaEmployee
        {
            Gender = person.Gender,
            TaxRegime = person.TaxRegime,
            DateOfBirth = person.DateOfBirth,
            HasDisability = person.HasDisability,
            StateLevies = new IndiaStateLevyChoices
            {
                ProfessionalTaxExempt = person.PtExempt || person.PtExemptReason != null,
                ProfessionalTaxExemptReason = person.PtExemptReason,
                ProfessionalTaxLocalBody = person.LocalBody,
                LabourWelfareFundExempt = person.LwfExempt,
                Role = person.LwfRole,
            },
        },
    };

    // A month entry with "through" stands for every month from "month" to "through" with the same pay and expectations.
    private static IEnumerable<(DateTime Month, StateCaseMonth Entry)> Expand(List<StateCaseMonth> months) =>
        months.SelectMany(m =>
        {
            DateTime first = Month(m.Month), last = m.Through is { } through ? Month(through) : first;
            return Enumerable.Range(0, (last.Year - first.Year) * 12 + last.Month - first.Month + 1).Select(i => (first.AddMonths(i), m));
        }).OrderBy(m => m.Item1);

    private static DateTime Month(string month) => DateTime.ParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture);

    // Central figures come from the built-in edition and the state's own figures from its source files, so other states' files don't matter.
    private static IndiaPayrollRateTable TableFor(IEnumerable<string> states)
    {
        Assembly core = typeof(IndiaPayrollRateService).Assembly;
        string resource = core.GetManifestResourceNames().Single(n => n.StartsWith(IndiaPayrollRateService.ResourcePrefix, StringComparison.Ordinal)
                                                                       && n.EndsWith(EditionFileId + ".json.gz", StringComparison.Ordinal));
        using Stream stream = core.GetManifestResourceStream(resource)!;
        IndiaPayrollRateTable table = IndiaRateFile.Read(stream)!;
        table.ProfessionalTax.Clear();
        table.LabourWelfareFund.Clear();

        string folder = Path.Combine(EditionsFolder(), EditionFileId);
        foreach (string state in states)
        {
            string pt = Path.Combine(folder, IndiaEditionAssembler.ProfessionalTaxFolder, state + ".json");
            if (File.Exists(pt))
            {
                table.ProfessionalTax[state] = IndiaEditionAssembler.ReadState<IndiaProfessionalTaxRates>(pt);
            }

            string lwf = Path.Combine(folder, IndiaEditionAssembler.LabourWelfareFundFolder, state + ".json");
            if (File.Exists(lwf))
            {
                table.LabourWelfareFund[state] = IndiaEditionAssembler.ReadState<IndiaLabourWelfareFundRates>(lwf);
            }
        }

        return table;
    }

    private static StateCaseFile ReadCases(string file) =>
        JsonSerializer.Deserialize<StateCaseFile>(File.ReadAllText(file), CaseJson) ?? throw new InvalidDataException($"{file} is empty.");

    private static string CasesFolder() => FindAbove(Path.Combine("ArgoBooks.Tests", "Services", "Payroll", "India", "StateCases"));

    private static string EditionsFolder() => FindAbove(Path.Combine("tools", "ArgoBooks.IndiaPayrollRates", "Editions"));

    private static string FindAbove(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string path = Path.Combine(dir.FullName, relative);
            if (Directory.Exists(path))
            {
                return path;
            }
        }

        throw new DirectoryNotFoundException($"{relative} was not found above the test assembly.");
    }

    private sealed class StateCaseFile
    {
        public string State { get; set; } = string.Empty;

        public List<StateCase> Cases { get; set; } = [];
    }

    private sealed class StateCase
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>Where the worked figures come from, for the reader.</summary>
        public string? Source { get; set; }

        public StateCaseCompany Company { get; set; } = new();

        public List<StateCaseEmployee> Employees { get; set; } = [];

        public List<StateCaseTopUp> TopUps { get; set; } = [];

        public List<StateCaseDue> Dues { get; set; } = [];

        public List<StateCaseBusinessTax> BusinessOwnTax { get; set; } = [];
    }

    private sealed class StateCaseCompany
    {
        public string? WelfareFund { get; set; }

        public int? Staff { get; set; }

        /// <summary>The older way of saying the establishment is a factory, kept so either spelling reads.</summary>
        public bool Factory { get; set; }

        public IndiaEstablishmentKind? EstablishmentKind { get; set; }

        public IndiaBusinessKind? BusinessKind { get; set; }

        public decimal? Turnover { get; set; }

        public bool MicroEnterprise { get; set; }

        public bool LumpSum { get; set; }

        public string? LocalBody { get; set; }

        public List<IndiaPtBand>? CustomBands { get; set; }
    }

    private sealed class StateCaseEmployee
    {
        public string Name { get; set; } = string.Empty;

        public string? WorkState { get; set; }

        public IndiaGender Gender { get; set; }

        public IndiaTaxRegime TaxRegime { get; set; }

        public DateTime? DateOfBirth { get; set; }

        /// <summary>A disability recorded for ESI, which exempts where the state lists disability as a reason read on an official page.</summary>
        public bool HasDisability { get; set; }

        public DateTime? Joined { get; set; }

        public DateTime? Left { get; set; }

        public string? LocalBody { get; set; }

        public bool PtExempt { get; set; }

        public IndiaPtExemptReason? PtExemptReason { get; set; }

        public bool LwfExempt { get; set; }

        public IndiaLwfRole LwfRole { get; set; }

        public List<StateCaseMonth> Months { get; set; } = [];
    }

    private sealed class StateCaseMonth
    {
        public string Month { get; set; } = string.Empty;

        public string? Through { get; set; }

        public decimal Gross { get; set; }

        public Dictionary<IndiaPayKind, decimal>? PayByKind { get; set; }

        public decimal? Pt { get; set; }

        public decimal? Lwf { get; set; }

        public decimal? LwfEmployer { get; set; }

        public string? PtAgency { get; set; }

        public string? LwfAgency { get; set; }

        public decimal? RecordedLwf { get; set; }

        public decimal? RecordedLwfEmployer { get; set; }

        public decimal? LwfCatchUp { get; set; }

        public decimal? LwfCatchUpEmployer { get; set; }

        /// <summary>True when the pay run took the month's catch-up, so later months see it on the month's line.</summary>
        public bool LwfCatchUpTaken { get; set; }

        /// <summary>The parts the "confirm before you pay" warning names for the month's Professional Tax; empty for no warning.</summary>
        public List<IndiaUncheckedPart>? PtUnchecked { get; set; }

        public List<IndiaUncheckedPart>? LwfUnchecked { get; set; }
    }

    private sealed class StateCaseTopUp
    {
        public string Month { get; set; } = string.Empty;

        public decimal Amount { get; set; }
    }

    private sealed class StateCaseDue
    {
        public string Levy { get; set; } = string.Empty;

        public string WageMonth { get; set; } = string.Empty;

        public IndiaDueTask Task { get; set; }

        public string? Form { get; set; }

        public decimal? LastYearTax { get; set; }

        public string? LocalBody { get; set; }

        /// <summary>The pay date, for a due counted in days after the deduction.</summary>
        public DateTime? PayDate { get; set; }

        /// <summary>The headcount, for dues that differ by size, in place of the company's.</summary>
        public int? Staff { get; set; }

        /// <summary>When the business enrolled, for a business's own tax due a set time after a late enrolment.</summary>
        public DateTime? Enrolled { get; set; }

        public DateTime Due { get; set; }

        /// <summary>The first day of the period the due is shown for.</summary>
        public DateTime? PeriodStart { get; set; }

        public DateTime? PeriodEnd { get; set; }
    }

    private sealed class StateCaseBusinessTax
    {
        public int Staff { get; set; }

        public IndiaBusinessKind? Kind { get; set; }

        public decimal? Turnover { get; set; }

        /// <summary>The day whose figures apply, for a state that changes its own tax in the year; the edition's last day when not given.</summary>
        public DateTime? Date { get; set; }

        public decimal Amount { get; set; }

        /// <summary>Whether the "confirm before you pay" warning names the business's own tax.</summary>
        public bool? Unchecked { get; set; }
    }
}
