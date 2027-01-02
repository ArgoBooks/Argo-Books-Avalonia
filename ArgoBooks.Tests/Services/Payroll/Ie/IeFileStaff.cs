using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Corrib Bakehouse as design 3 has it on the morning of Friday 29 January 2027, for the RPN, AEPN and MyFutureFund file tests.</summary>
internal static class IeFileStaff
{
    public const string Employer = "1234567FA";

    public const string Version = "2.0.28";

    public static readonly DateTime Morning = new(2027, 1, 29, 8, 30, 0);

    public static readonly DateTime PayDate = new(2027, 1, 29);

    public static readonly DateTime AepnDownloaded = new(2027, 1, 29, 8, 44, 51);

    /// <summary>The company before the morning's imports: last month's RPNs held, Cian's without LPT, Niamh with none, and no AEPN yet unless asked.</summary>
    public static CompanyData Company(bool withAepn = false)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Ireland";
        data.Settings.Company.IePayroll = new IePayrollSetup { EmployerRegistrationNumber = Employer, MffSending = IeMffSending.UploadFile };

        Employee aoife = With(IePayStaff.Aoife(), "0000001B", "1", Rpn("3", "0000001B", "1", "Aoife", "Brennan"));
        Employee cian = With(IePayStaff.Cian(), "0000002D", "2", Rpn("4", "0000002D", "2", "Cian", "Murphy"));
        cian.Ie!.Pensions.Add(new IePension { Id = "PEN-1", Type = IePensionType.Prsa, Provider = "Irish Life", EmployeeAmount = 5m, EmployerAmount = 3m });
        Employee siobhan = With(IePayStaff.Siobhan(), "0000003F", "4", Rpn("2", "0000003F", "4", "Siobhán", "Walsh"));
        Employee darragh = With(IePayStaff.Darragh(), "0000004H", "7", Rpn("1", "0000004H", "7", "Darragh", "O'Connor", IeTaxBasis.Week1));
        Employee tomas = With(IePayStaff.Tomas(), "1234567T", "5", Rpn("4", "1234567T", "5", "Tomás", "Byrne"));
        Employee niamh = With(IePayStaff.Niamh(), "0000009R", "8", null);

        if (withAepn)
        {
            siobhan.Ie!.Aepn = Aepn("0000003F", "4", new DateTime(2026, 1, 1));
            tomas.Ie!.Aepn = Aepn("1234567T", "5", new DateTime(2026, 7, 1));
        }

        data.Employees.AddRange([aoife, cian, siobhan, darragh, tomas, niamh]);
        return data;
    }

    public static Employee Get(CompanyData data, string id) => data.Employees.Single(e => e.Id == id);

    public static IeRpn Rpn(string number, string ppsn, string employmentId, string first, string family, IeTaxBasis basis = IeTaxBasis.Cumulative, decimal lpt = 0m) => new()
    {
        RpnNumber = number,
        TaxYear = 2027,
        Ppsn = ppsn,
        EmploymentId = employmentId,
        FirstName = first,
        FamilyName = family,
        EffectiveDate = new DateTime(2027, 1, 1),
        EndDate = new DateTime(2027, 12, 31),
        IssueDate = new DateTime(2026, 12, 15),
        Basis = basis,
        YearlyTaxCredits = 4_250m,
        TaxRates = [new IeRateBand { Rate = 20m, YearlyCutOff = 46_500m }, new IeRateBand { Rate = 40m }],
        UscStatus = IeUscStatus.Ordinary,
        UscRates =
        [
            new IeRateBand { Rate = 0.5m, YearlyCutOff = 12_012m },
            new IeRateBand { Rate = 2m, YearlyCutOff = 30_300m },
            new IeRateBand { Rate = 3m, YearlyCutOff = 70_044m },
            new IeRateBand { Rate = 8m },
        ],
        LptToDeduct = lpt,
        ImportedAt = new DateTime(2026, 12, 18, 9, 0, 0),
        SourceFileName = "RPN-lookup-response-1234567FA-2026-12-18.json",
    };

    public static IeAepnEntry Aepn(string ppsn, string employmentId, DateTime enrolled) => new()
    {
        AepnNumber = "1",
        Ppsn = ppsn,
        EmploymentId = employmentId,
        EnrolmentDate = enrolled,
        Status = "Active",
        ChangeEvent = "Auto Enrolment",
        IssueDate = enrolled,
        EmployeeRate = 1.5m,
        EmployerRate = 1.5m,
        DownloadedAt = AepnDownloaded,
    };

    /// <summary>The approved week 5 weekly run: Siobhán and Tomás contribute, Tomás on his final pay, Darragh not enrolled.</summary>
    public static PayRun Week5(CompanyData data, int week = 5)
    {
        string reference = $"WEEKLY-2027-W{week:00}";
        DateTime payDate = new DateTime(2027, 1, 1).AddDays(7 * (week - 1));
        var run = new PayRun
        {
            Id = $"RUN-W{week:00}",
            PayDate = payDate,
            PeriodStart = payDate.AddDays(-6),
            PeriodEnd = payDate,
            Status = PayRunStatus.Approved,
            Lines =
            [
                Line("EMP-SIOBHAN", "Siobhán Walsh", "4", reference, week, 650m, Mff(650m, 9.75m, 9.75m)),
                Line("EMP-DARRAGH", "Darragh O'Connor", "7", reference, week, 372m, null),
                Line("EMP-TOMAS", "Tomás Byrne", "5", reference, week, 896m, Mff(896m, 13.44m, 13.44m, week == 5 ? new DateTime(2027, 1, 29) : null), isFinal: week == 5),
            ],
        };
        data.PayRuns.Add(run);
        return run;
    }

    public static IeMffLine Mff(decimal gross, decimal employee, decimal employer, DateTime? exit = null) => new()
    {
        AepnNumber = "1",
        AepnDownloadedAt = AepnDownloaded,
        EmployeeRate = 1.5m,
        EmployerRate = 1.5m,
        Gross = gross,
        Employee = employee,
        Employer = employer,
        ExitDate = exit,
    };

    public static PayRunLine Line(string employeeId, string name, string employmentId, string reference, int week, decimal gross, IeMffLine? mff, bool isFinal = false) => new()
    {
        EmployeeId = employeeId,
        EmployeeName = name,
        GrossPay = gross,
        Ie = new IePayLine
        {
            Frequency = PayFrequency.Weekly,
            TaxYear = 2027,
            PeriodNumber = week,
            PeriodsInYear = 52,
            WeekNumber = week,
            PayrollRunReference = reference,
            GrossPay = gross,
            IsFinal = isFinal,
            MyFutureFund = mff,
            LineItemId = $"{reference}-{employmentId}-1",
            SubmissionCount = 1,
        },
    };

    private static Employee With(Employee employee, string ppsn, string employmentId, IeRpn? rpn)
    {
        employee.Ie!.Ppsn = ppsn;
        employee.Ie.EmploymentId = employmentId;
        employee.Ie.Rpn = rpn;
        return employee;
    }
}

/// <summary>Reads the example files under ArgoBooks.Tests/Fixtures/IePayroll where they sit, found by walking up from the test output folder.</summary>
internal static class IeFileFixtures
{
    private static readonly Lazy<string> Root = new(() =>
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            string candidate = Path.Combine(folder.FullName, "ArgoBooks.Tests", "Fixtures", "IePayroll");
            if (Directory.Exists(candidate))
                return candidate;
        }
        throw new DirectoryNotFoundException("ArgoBooks.Tests/Fixtures/IePayroll wasn't found above " + AppContext.BaseDirectory);
    });

    public static string Text(params string[] parts) => File.ReadAllText(Path.Combine([Root.Value, .. parts]));

    public static JsonDocument Json(params string[] parts) => JsonDocument.Parse(Text(parts));
}

/// <summary>Checks a JSON value against the parts of JSON Schema that Revenue's and NAERSA's schemas use, treating every pattern as the whole value and every property the schema doesn't name as an error.</summary>
internal static class IeSchemaCheck
{
    public static List<string> Errors(JsonElement schema, JsonElement value, JsonElement? root = null, string path = "$")
    {
        JsonElement top = root ?? schema;
        var errors = new List<string>();
        if (schema.TryGetProperty("$ref", out JsonElement reference))
        {
            string name = reference.GetString()!.Split('/').Last();
            return Errors(top.GetProperty("definitions").GetProperty(name), value, top, path);
        }

        if (schema.TryGetProperty("type", out JsonElement type) && !TypeFits(type.GetString()!, value))
        {
            errors.Add($"{path}: {value.ValueKind} isn't {type.GetString()}");
            return errors;
        }

        if (schema.TryGetProperty("enum", out JsonElement allowed) && !allowed.EnumerateArray().Any(a => a.ToString() == value.ToString()))
            errors.Add($"{path}: {value} isn't one of {allowed}");

        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                string text = value.GetString()!;
                if (schema.TryGetProperty("minLength", out JsonElement min) && text.Length < min.GetInt32())
                    errors.Add($"{path}: shorter than {min}");
                if (schema.TryGetProperty("maxLength", out JsonElement max) && text.Length > max.GetInt32())
                    errors.Add($"{path}: longer than {max}");
                if (schema.TryGetProperty("pattern", out JsonElement pattern) && !Regex.IsMatch(text, "^(?:" + pattern.GetString() + ")$"))
                    errors.Add($"{path}: {text} doesn't match {pattern}");
                if (schema.TryGetProperty("format", out JsonElement format) && format.GetString() == "date"
                    && !DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    errors.Add($"{path}: {text} isn't a date");
                break;
            case JsonValueKind.Number:
                decimal number = value.GetDecimal();
                if (schema.TryGetProperty("minimum", out JsonElement low) && number < low.GetDecimal())
                    errors.Add($"{path}: below {low}");
                if (schema.TryGetProperty("maximum", out JsonElement high) && number > high.GetDecimal())
                    errors.Add($"{path}: above {high}");
                if (schema.TryGetProperty("multipleOf", out JsonElement step) && number % step.GetDecimal() != 0m)
                    errors.Add($"{path}: not a multiple of {step}");
                break;
            case JsonValueKind.Array:
                if (schema.TryGetProperty("maxItems", out JsonElement most) && value.GetArrayLength() > most.GetInt32())
                    errors.Add($"{path}: more than {most} items");
                if (schema.TryGetProperty("items", out JsonElement items))
                {
                    int i = 0;
                    foreach (JsonElement item in value.EnumerateArray())
                        errors.AddRange(Errors(items, item, top, $"{path}[{i++}]"));
                }
                break;
            case JsonValueKind.Object:
                JsonElement? properties = schema.TryGetProperty("properties", out JsonElement p) ? p : null;
                if (schema.TryGetProperty("required", out JsonElement required))
                {
                    foreach (JsonElement name in required.EnumerateArray())
                    {
                        if (!value.TryGetProperty(name.GetString()!, out _))
                            errors.Add($"{path}: {name} is missing");
                    }
                }
                if (properties is { } named)
                {
                    foreach (JsonProperty property in value.EnumerateObject())
                    {
                        if (named.TryGetProperty(property.Name, out JsonElement inner))
                            errors.AddRange(Errors(inner, property.Value, top, $"{path}.{property.Name}"));
                        else
                            errors.Add($"{path}: {property.Name} isn't in the schema");
                    }
                }
                break;
        }

        return errors;
    }

    private static bool TypeFits(string type, JsonElement value) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _) && !value.GetRawText().Contains('.'),
        "number" => value.ValueKind == JsonValueKind.Number,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        _ => true,
    };

    /// <summary>Whether two JSON values hold the same names, order aside, and the same values, numbers compared as numbers.</summary>
    public static bool Same(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind)
            return false;
        return a.ValueKind switch
        {
            JsonValueKind.Object => a.EnumerateObject().Count() == b.EnumerateObject().Count()
                && a.EnumerateObject().All(p => b.TryGetProperty(p.Name, out JsonElement other) && Same(p.Value, other)),
            JsonValueKind.Array => a.GetArrayLength() == b.GetArrayLength() && a.EnumerateArray().Zip(b.EnumerateArray()).All(x => Same(x.First, x.Second)),
            JsonValueKind.Number => a.GetDecimal() == b.GetDecimal(),
            _ => a.ToString() == b.ToString(),
        };
    }
}
