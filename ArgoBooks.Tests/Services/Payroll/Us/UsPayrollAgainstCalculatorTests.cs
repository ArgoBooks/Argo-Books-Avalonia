using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>Every case captured from the PaycheckCity calculator, paid through the app on the editions built into it.</summary>
public class UsPayrollAgainstCalculatorTests
{
    // Each of these states' guides gives a formula rather than a wage-bracket table, so every tax has to match to the cent.
    private static readonly string[] States = ["CA", "NY", "NJ", "PA", "OH", "IL", "MA"];

    // The calculator's short labels for programs that the state files name by their own codes.
    private static readonly Dictionary<string, Dictionary<string, string>> ProgramCodes = new()
    {
        ["NY"] = new() { ["FLI"] = "PFL", ["SDI"] = "DBL" },
        ["NJ"] = new() { ["SDI"] = "TDI" },
    };

    // The areas an owner picks for each captured work address, since a ZIP code can offer several and New York City's offers none.
    private static readonly Dictionary<string, string[]> AreasByWorkZip = new()
    {
        ["10118"] = ["NY-NYC"],
        ["19107"] = ["PA-510101"],
        ["15219"] = ["PA-700102", "PA-700102-LST"],
        ["43215"] = ["OH-18000"],
        ["44114"] = ["OH-16000"],
    };

    private static readonly Dictionary<string, Dictionary<string, string>> FilingStatuses = new()
    {
        ["CA"] = new() { ["S"] = "single", ["M"] = "married", ["H"] = "headOfHousehold" },
        ["NY"] = new() { ["S"] = "single", ["M"] = "married" },
        ["NJ"] = new() { ["S"] = "single", ["MJ"] = "marriedJoint", ["MS"] = "marriedSeparate", ["H"] = "headOfHousehold" },
    };

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    // Only the built-in editions, so a copy the app downloaded on this machine never stands in for them.
    private static readonly UsPayrollRateService Rates =
        new(new UsCachePlatformService(Path.Combine(Path.GetTempPath(), "argo-us-none-" + Guid.NewGuid().ToString("N"))));

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (string state in States)
        {
            foreach (CalculatorCase c in Load(state).Cases)
            {
                data.Add(state, c.Name);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void MatchesTheCalculator(string state, string caseName)
    {
        CalculatorCase c = Load(state).Cases.Single(x => x.Name == caseName);
        var data = new CompanyData();
        data.Employees.Add(EmployeeFor(state, c));

        var service = new UsPayrollService(rates: Rates);
        int periods = Frequency(c.Frequency).PeriodsPerYear();
        PayRun run = service.CreateDraft(data, c.PayDate, c.PayDate.AddDays(1 - 364 / periods), c.PayDate)
                     ?? throw new InvalidOperationException($"No built-in edition covers {c.PayDate:yyyy-MM-dd}.");

        PayRunLine line = Assert.Single(run.Lines);
        decimal bonus = c.Bonus?.Amount ?? 0m;
        line.HoursWorked = c.Hourly?.Hours ?? 0m;
        line.Bonus = bonus;
        if (c.Hourly == null)
        {
            line.BasePay = c.Gross - bonus;
        }

        service.Recalculate(data, run);

        List<string> problems = Compare(state, c, line, Rates.GetEdition(run.RateEditionId)!);
        Assert.True(problems.Count == 0, $"{state} {caseName}: {string.Join("; ", problems)}");
    }

    private static Employee EmployeeFor(string state, CalculatorCase c)
    {
        PayFrequency frequency = Frequency(c.Frequency);
        decimal bonus = c.Bonus?.Amount ?? 0m;
        bool hourly = c.Hourly != null;

        // The calculator has one work address and a resident flag, so a non-resident has no home area and the work state as home.
        string[] areas = c.WorkZip is { } zip ? AreasByWorkZip[zip] : [];
        bool resident = c.HomeZip == c.WorkZip;

        var us = new UsEmployee
        {
            W4 = new UsW4
            {
                FilingStatus = c.W4.FilingStatus switch
                {
                    "Single" => UsFilingStatus.SingleOrMarriedSeparately,
                    "MarriedFilingJointly" => UsFilingStatus.MarriedJointly,
                    "HeadOfHousehold" => UsFilingStatus.HeadOfHousehold,
                    _ => throw new InvalidDataException($"Unknown W-4 filing status {c.W4.FilingStatus}."),
                },
                MultipleJobs = c.W4.Step2TwoJobs,
                DependentsAmount = c.W4.Step3Dependents,
                OtherIncome = c.W4.Step4aOtherIncome,
                Deductions = c.W4.Step4bDeductions,
                ExtraWithholding = c.W4.Step4cExtraWithholding,
            },
            StateForm = StateForm(state, c.StateForm),
            WorkLocalAreaIds = [.. areas],
            HomeLocalAreaIds = resident ? [.. areas] : [],
            Deductions = c.Deductions.Select(Deduction).ToList(),
        };

        // New York City's tax reads its marital status from the local part of the IT-2104, which is the same status as the state's.
        if (areas.Contains("NY-NYC"))
        {
            us.LocalForms["NY"] = new UsStateForm
            {
                Fields = { ["filingStatus"] = us.StateForm.Choice(UsStateForm.FilingStatusKey, "single") == "married" ? "married" : "single" },
            };
        }

        return new Employee
        {
            Id = "EMP-001",
            Name = "Calculator Case",
            Province = state,
            Address = new Address { State = state },
            PayType = hourly ? PayType.Hourly : PayType.Salary,
            PayRate = hourly ? c.Hourly!.Rate : (c.Gross - bonus) * frequency.PeriodsPerYear(),
            PayFrequency = frequency,
            Us = us,
        };
    }

    private static UsStateForm StateForm(string state, Dictionary<string, JsonElement> fields)
    {
        var form = new UsStateForm();
        foreach ((string key, JsonElement value) in fields)
        {
            string text = value.ValueKind == JsonValueKind.Number
                ? value.GetDecimal().ToString(CultureInfo.InvariantCulture)
                : value.GetString() ?? string.Empty;

            switch (key)
            {
                case "filingStatus":
                    form.Fields[UsStateForm.FilingStatusKey] = FilingStatuses[state][text];
                    break;
                case "allowances" when state == "PA":
                    // Pennsylvania has no withholding certificate, so the calculator's allowances box has nowhere to go.
                    break;
                case "allowances" when state == "OH":
                    // The IT 4 formula only adds the exemptions up, so the calculator's one count goes in the first box.
                    form.Fields["yourExemption"] = text;
                    break;
                case "allowances" when state == "MA":
                    // The M-4 asks for one total of exemptions, which is the calculator's allowances count.
                    form.Fields["exemptions"] = text;
                    break;
                case "allowances":
                case "basicAllowances":
                    form.Fields[UsStateForm.AllowancesKey] = text;
                    break;
                default:
                    form.Fields[key] = text;
                    break;
            }
        }

        return form;
    }

    private static UsDeduction Deduction(CalculatorDeduction d) => new()
    {
        Kind = d.Name switch
        {
            "401(k)" => UsDeductionKind.Traditional401k,
            _ => throw new InvalidDataException($"Unknown deduction {d.Name}."),
        },
        Amount = d.Value,
        IsPercentOfGross = d.Kind == "percentOfGross",
    };

    private static PayFrequency Frequency(string frequency) => frequency switch
    {
        "Weekly" => PayFrequency.Weekly,
        "BiWeekly" => PayFrequency.Biweekly,
        "SemiMonthly" => PayFrequency.SemiMonthly,
        "Monthly" => PayFrequency.Monthly,
        _ => throw new InvalidDataException($"Unknown pay frequency {frequency}."),
    };

    private static List<string> Compare(string state, CalculatorCase c, PayRunLine line, UsPayrollRateTable edition)
    {
        var problems = new List<string>();
        List<UsTaxLine> taxes = line.Us!.Taxes;
        CalculatorGuide guide = c.Guide ?? new CalculatorGuide();

        void Check(string what, decimal expected, decimal actual)
        {
            if (expected != actual)
            {
                problems.Add($"{what} expected {expected:0.00} actual {actual:0.00}");
            }
        }

        // Where the official guide and the calculator differ, the case records the guide's figure, and the app has to match that one.
        void CheckLine(string what, decimal? calculator, GuideFigure? figure, decimal actual)
        {
            if (figure == null)
            {
                Check(what, calculator ?? 0m, actual);
            }
            else if (figure.Amount is not { } amount || string.IsNullOrWhiteSpace(figure.Why) || string.IsNullOrWhiteSpace(figure.Source))
            {
                problems.Add($"guide.{what} needs an amount, a why and a source");
            }
            else if (amount != actual)
            {
                string captured = calculator is { } value ? value.ToString("0.00", CultureInfo.InvariantCulture) : "none";
                problems.Add($"{what} expected {amount:0.00} by the guide (calculator {captured}) actual {actual:0.00}");
            }
        }

        decimal Employee(Func<UsTaxLine, bool> which) => taxes.Where(which).Sum(t => t.Employee);

        Check("gross", c.Gross, line.GrossPay);
        CheckLine("federal", c.Expected.Federal, guide.Federal, Employee(t => t.Code == UsTaxCodes.Federal));
        CheckLine("socialSecurity", c.Expected.SocialSecurity, guide.SocialSecurity, Employee(t => t.Code == UsTaxCodes.SocialSecurity));
        CheckLine("medicare", c.Expected.Medicare, guide.Medicare, Employee(t => t.Code == UsTaxCodes.Medicare));
        CheckLine("state", c.Expected.State, guide.State, Employee(t => t.Code == UsTaxCodes.State(state)));

        var programCodes = new HashSet<string>();
        foreach (string key in c.Expected.Programs.Keys.Union(guide.Programs.Keys))
        {
            string code = key == "SUI"
                ? UsTaxCodes.Unemployment(state)
                : UsTaxCodes.Program(state, ProgramCodes.GetValueOrDefault(state)?.GetValueOrDefault(key) ?? key);
            programCodes.Add(code);
            CheckLine($"programs.{key}", Captured(c.Expected.Programs, key), guide.Programs.GetValueOrDefault(key), Employee(t => t.Code == code));
        }

        Check("programs not in the calculator", 0m,
            Employee(t => (t.Code.StartsWith("program:", StringComparison.Ordinal) || t.Code.StartsWith("sui:", StringComparison.Ordinal))
                          && !programCodes.Contains(t.Code)));

        List<UsTaxLine> locals = taxes.Where(t => t.Code.StartsWith("local:", StringComparison.Ordinal)).ToList();
        string KindOfLine(UsTaxLine t) => edition.Area(t.Code["local:".Length..])?.Family switch
        {
            "pa-lst" => "LST",
            "oh-school-district" => "School tax",
            _ => "income tax",
        };

        var kinds = new HashSet<string>();
        foreach (string key in c.Expected.Local.Keys.Union(guide.Local.Keys))
        {
            string kind = key.EndsWith("LST", StringComparison.Ordinal) ? "LST"
                : key.EndsWith("School tax", StringComparison.Ordinal) ? "School tax"
                : "income tax";
            kinds.Add(kind);
            CheckLine($"local.{key}", Captured(c.Expected.Local, key), guide.Local.GetValueOrDefault(key),
                locals.Where(t => KindOfLine(t) == kind).Sum(t => t.Employee));
        }

        Check("local taxes not in the calculator", 0m, locals.Where(t => !kinds.Contains(KindOfLine(t))).Sum(t => t.Employee));
        return problems;
    }

    private static decimal? Captured(Dictionary<string, decimal> lines, string key) =>
        lines.TryGetValue(key, out decimal amount) ? amount : null;

    private static CalculatorFile Load(string state)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "UsPayroll", $"{state}.json");
        return JsonSerializer.Deserialize<CalculatorFile>(File.ReadAllText(path), Json)
               ?? throw new InvalidDataException($"{path} is empty.");
    }

    private sealed class CalculatorFile
    {
        public List<CalculatorCase> Cases { get; set; } = [];
    }

    private sealed class CalculatorCase
    {
        public string Name { get; set; } = string.Empty;
        public DateTime PayDate { get; set; }
        public string Frequency { get; set; } = string.Empty;
        public decimal Gross { get; set; }
        public CalculatorHourly? Hourly { get; set; }
        public CalculatorW4 W4 { get; set; } = new();
        public Dictionary<string, JsonElement> StateForm { get; set; } = [];
        public List<CalculatorDeduction> Deductions { get; set; } = [];
        public CalculatorBonus? Bonus { get; set; }
        public string? HomeZip { get; set; }
        public string? WorkZip { get; set; }
        public CalculatorExpected Expected { get; set; } = new();
        public CalculatorGuide? Guide { get; set; }
    }

    private sealed class CalculatorHourly
    {
        public decimal Hours { get; set; }
        public decimal Rate { get; set; }
    }

    private sealed class CalculatorW4
    {
        public string FilingStatus { get; set; } = string.Empty;
        public bool Step2TwoJobs { get; set; }
        public decimal Step3Dependents { get; set; }
        public decimal Step4aOtherIncome { get; set; }
        public decimal Step4bDeductions { get; set; }
        public decimal Step4cExtraWithholding { get; set; }
    }

    private sealed class CalculatorDeduction
    {
        public string Name { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public decimal Value { get; set; }
    }

    private sealed class CalculatorBonus
    {
        public decimal Amount { get; set; }
    }

    private sealed class CalculatorExpected
    {
        public decimal Federal { get; set; }
        public decimal SocialSecurity { get; set; }
        public decimal Medicare { get; set; }
        public decimal State { get; set; }
        public Dictionary<string, decimal> Programs { get; set; } = [];
        public Dictionary<string, decimal> Local { get; set; } = [];
    }

    /// <summary>The official guide's figure for any line of <see cref="CalculatorExpected"/> where it differs from the calculator's, by the same line names.</summary>
    // A misspelled line name stops the file loading, so a guide figure is never skipped without notice.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed class CalculatorGuide
    {
        public GuideFigure? Federal { get; set; }
        public GuideFigure? SocialSecurity { get; set; }
        public GuideFigure? Medicare { get; set; }
        public GuideFigure? State { get; set; }
        public Dictionary<string, GuideFigure> Programs { get; set; } = [];
        public Dictionary<string, GuideFigure> Local { get; set; } = [];
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed class GuideFigure
    {
        public decimal? Amount { get; set; }

        /// <summary>One plain sentence on why the guide's figure differs from the calculator's.</summary>
        public string Why { get; set; } = string.Empty;

        /// <summary>The guide's document and page.</summary>
        public string Source { get; set; } = string.Empty;
    }
}
