using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;

namespace ArgoBooks.Core.Services.Payroll.Co;

/// <summary>Builds the JSON of Dataico's nómina electrónica API (payroll-api v2) for a document, a replacement or a deletion.</summary>
public static class CoNominaPayload
{
    public static JsonObject Build(CompanyData data, CoNominaDocument document, bool production, DateTimeOffset issuedAt)
    {
        var (prefix, number) = Number(document.Number);
        var body = new JsonObject
        {
            ["env"] = production ? "PRODUCCION" : "PRUEBAS",
            ["prefix"] = prefix,
            ["number"] = number,
            ["issue-date"] = issuedAt.ToOffset(ColombiaDocuments.BogotaOffset).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
        };
        var original = document.Adjusts is { } adjusts ? data.CoPayrollFilings?.Documents.FirstOrDefault(d => d.Number == adjusts) : null;
        if (document.Kind == CoNominaKind.Delete)
        {
            body["entry"] = Original(original, document);
            Notes(body, document.Reason);
            return body;
        }

        var line = LineOf(data, document);
        var run = RunOf(data, document);
        var person = data.Employees.FirstOrDefault(e => e.Id == document.EmployeeId);
        var co = person?.Co ?? new CoEmployee();
        var month = new DateTime(document.Month.Year, document.Month.Month, 1);
        body["payment-date"] = Day(run?.PayDate ?? month.AddMonths(1).AddDays(-1));
        body["initial-settlement-date"] = Day(run?.PeriodStart ?? month);
        body["final-settlement-date"] = Day(run?.PeriodEnd ?? month.AddMonths(1).AddDays(-1));
        body["periodicity"] = "MENSUAL";
        body["salary"] = co.MonthlySalary;
        body["send-email"] = production && !string.IsNullOrWhiteSpace(co.Email);
        body["employee"] = Employee(person, co, document, line);
        body["accruals"] = Accruals(line, run == null ? CoPayrollRates.For(month) ?? CoPayrollRates.Latest : CoPayrollRates.Of(run), run?.PayDate ?? month, person?.StartDate,
            CoPayrollService.CesantiasDeposited(data, document.EmployeeId, month));
        body["deductions"] = Deductions(line);
        if (document.Kind == CoNominaKind.Replace)
            body["replacement-for"] = Original(original, document);
        Notes(body, document.Reason);
        return body;
    }

    public static string PathOf(CoNominaKind kind) => kind switch
    {
        CoNominaKind.Replace => "/payroll-replacements",
        CoNominaKind.Delete => "/payroll-deletions",
        _ => "/payroll-entries"
    };

    public static (string Prefix, long Number) Number(string documentNumber)
    {
        var (prefix, consecutive) = ColombiaDocuments.Split(documentNumber);
        return (prefix, long.TryParse(consecutive, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0);
    }

    internal static CoPayLine? LineOf(CompanyData data, CoNominaDocument document) =>
        (RunOf(data, document)?.Lines ?? CoPayrollService.LinesFor(data, document.Month)).FirstOrDefault(l => l.EmployeeId == document.EmployeeId)?.Co;

    private static PayRun? RunOf(CompanyData data, CoNominaDocument document) =>
        document.RunId is { } id ? data.PayRuns.FirstOrDefault(r => r.Id == id) : CoPayrollService.StandingRun(data, document.Month);

    private static JsonObject Original(CoNominaDocument? original, CoNominaDocument document)
    {
        var (prefix, number) = Number(original?.Number ?? document.Adjusts ?? string.Empty);
        return new JsonObject
        {
            ["number"] = number,
            ["prefix"] = prefix,
            ["cune"] = original?.Cune ?? document.AdjustsCune,
            ["issue-date"] = (original?.IssuedAt ?? document.IssuedAt).ToOffset(ColombiaDocuments.BogotaOffset).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture)
        };
    }

    private static JsonObject Employee(Employee? person, CoEmployee co, CoNominaDocument document, CoPayLine? line)
    {
        var words = (person?.Name ?? document.EmployeeName).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // A Colombian name is usually one or two given names and two surnames.
        var (first, other, last, second) = words.Length switch
        {
            >= 4 => (words[0], string.Join(' ', words[1..^2]), words[^2], words[^1]),
            3 => (words[0], null, words[1], words[2]),
            2 => (words[0], null, words[1], null),
            1 => (words[0], null, words[0], null),
            _ => (string.Empty, null, string.Empty, null)
        };
        var employee = new JsonObject
        {
            ["first-name"] = first,
            ["last-name"] = last,
            ["identification"] = DianIds.Digits(document.DocumentNumber),
            ["identification-type"] = IdType(co.DocumentType),
            ["contract-type"] = co.Contract switch
            {
                CoContract.FixedTerm => "TERMINO_FIJO",
                CoContract.ForWork => "OBRA_LABOR",
                CoContract.Apprenticeship => "APRENDIZAJE",
                _ => "TERMINO_INDEFINIDO"
            },
            ["worker-type"] = "DEPENDIENTE",
            ["sub-code"] = co.NoPension ? "DEPENDIENTE_PENSIONADO_POR_VEJEZ_ACTIVO" : "NO_APLICA",
            ["high-risk"] = false,
            ["integral-salary"] = co.IntegralSalary,
            ["transport-help"] = line?.TransportAllowance > 0,
            ["start-date"] = Day(person?.StartDate ?? document.Month),
            ["payment-means"] = string.IsNullOrWhiteSpace(co.AccountNumber) ? "EFECTIVO" : "CONSIGNACION_BANCARIA",
            ["address"] = new JsonObject
            {
                ["address-line"] = string.IsNullOrWhiteSpace(person?.Address.Street) ? "-" : person.Address.Street.Trim(),
                ["department"] = co.WorkCity.Length == 5 ? co.WorkCity[..2] : "05",
                ["city"] = co.WorkCity.Length == 5 ? co.WorkCity[2..] : "001"
            }
        };
        if (other is { Length: > 0 })
            employee["other-names"] = other;
        if (second != null)
            employee["second-last-name"] = second;
        if (!string.IsNullOrWhiteSpace(co.AccountNumber))
        {
            employee["bank"] = co.Bank;
            employee["account-type-kw"] = co.AccountType.StartsWith("Corriente", StringComparison.OrdinalIgnoreCase) ? "CORRIENTE" : "AHORROS";
            employee["account-number"] = co.AccountNumber;
        }
        if (!string.IsNullOrWhiteSpace(co.Email))
            employee["email"] = co.Email.Trim();
        if (!string.IsNullOrWhiteSpace(co.JobTitle))
            employee["job-position"] = co.JobTitle.Trim();
        return employee;
    }

    /// <summary>The devengados, each with the hours and surcharge DIAN's annex asks for, summing to what the month paid and deposited in the cesantías fund.</summary>
    internal static JsonArray Accruals(CoPayLine? line, CoPayrollRates rates, DateTime payDate, DateTime? startDate = null, decimal cesantias = 0m)
    {
        var accruals = new JsonArray();
        if (line == null)
            return accruals;
        accruals.Add(new JsonObject { ["code"] = "BASICO", ["days"] = line.Days, ["amount"] = line.Salary });
        if (line.TransportAllowance > 0)
            accruals.Add(new JsonObject { ["code"] = "AUXILIO_DE_TRANSPORTE", ["amount"] = line.TransportAllowance });
        if (line.NightPay > 0)
            accruals.Add(new JsonObject { ["code"] = "HORA_RECARGO_NOCTURNO", ["hours"] = line.NightHours, ["percentage"] = Percent(rates.NightSurcharge), ["amount"] = line.NightPay });
        if (line.HolidayPay > 0)
            accruals.Add(new JsonObject { ["code"] = "HORA_RECARGO_DIURNA_DF", ["hours"] = line.HolidayHours, ["percentage"] = Percent(rates.HolidaySurcharge(payDate)), ["amount"] = line.HolidayPay });
        if (line.OvertimePay > 0)
            accruals.Add(new JsonObject { ["code"] = "HORA_EXTRA_DIURNA", ["hours"] = line.OvertimeHours, ["percentage"] = Percent(rates.OvertimeDay - 1m), ["amount"] = line.OvertimePay });
        if (line.NonSalaryPay > 0)
            accruals.Add(new JsonObject { ["code"] = "AUXILIO", ["amount-ns"] = line.NonSalaryPay, ["description"] = line.NonSalaryName ?? "Auxilio no salarial" });
        // DIAN's annex has one Cesantias element for the deposit and the interest, so a month with both reports them together.
        if (cesantias > 0)
            accruals.Add(new JsonObject { ["code"] = "CESANTIAS", ["percentage"] = 12m, ["amount"] = cesantias, ["cesantias-interest"] = line.CesantiasInterestPaid });
        else if (line.CesantiasInterestPaid > 0)
            accruals.Add(new JsonObject { ["code"] = "CESANTIAS_INTERESES", ["percentage"] = 12m, ["amount"] = line.CesantiasInterestPaid, ["cesantias-interest"] = line.CesantiasInterestPaid });
        if (line.PrimaPaid > 0)
            accruals.Add(new JsonObject { ["code"] = "PRIMA", ["days"] = SemesterDays(payDate, startDate), ["amount"] = line.PrimaPaid });
        return accruals;
    }

    internal static JsonArray Deductions(CoPayLine? line)
    {
        var deductions = new JsonArray();
        if (line == null)
            return deductions;
        deductions.Add(new JsonObject { ["code"] = "SALUD", ["percentage"] = Percent(line.HealthRate), ["amount"] = line.Health });
        deductions.Add(new JsonObject { ["code"] = "FONDO_PENSION", ["percentage"] = line.Pension > 0 ? 4m : 0m, ["amount"] = line.Pension });
        if (line.Solidarity > 0)
            deductions.Add(new JsonObject
            {
                ["code"] = "FONDO_SOLIDARIDAD_PENSIONAL", ["percentage"] = line.Ibc == 0 ? 0m : Math.Round(line.Solidarity / line.Ibc * 100m, 2), ["amount"] = line.Solidarity
            });
        if (line.Withholding > 0)
            deductions.Add(new JsonObject { ["code"] = "RETENCION_FUENTE", ["amount"] = line.Withholding });
        return deductions;
    }

    /// <summary>The days of the half year a prima pays for, counted 30 to a month the way Colombian payroll counts them.</summary>
    internal static int SemesterDays(DateTime payDate, DateTime? startDate)
    {
        var from = new DateTime(payDate.Year, payDate.Month <= 6 ? 1 : 7, 1);
        if (startDate is { } start && start.Date > from)
            from = start.Date;
        var to = from.Month <= 6 ? new DateTime(from.Year, 6, 30) : new DateTime(from.Year, 12, 31);
        var days = (to.Year - from.Year) * 360 + (to.Month - from.Month) * 30 + Math.Min(to.Day, 30) - Math.Min(from.Day, 30) + 1;
        return Math.Clamp(days, 0, 180);
    }

    private static string IdType(string code) => code switch
    {
        "22" => "CEDULA_DE_EXTRANJERIA",
        "41" => "PASAPORTE",
        "47" => "PEP",
        "48" => "PPT",
        "12" => "TARJETA_DE_IDENTIDAD",
        "11" => "REGISTRO_CIVIL",
        "31" => "NIT",
        _ => "CEDULA_DE_CIUDADANIA"
    };

    private static void Notes(JsonObject body, string? reason)
    {
        if (!string.IsNullOrWhiteSpace(reason))
            body["notes"] = new JsonArray(new JsonObject { ["text"] = reason.Trim() });
    }

    private static decimal Percent(decimal rate) => Math.Round(rate * 100m, 2);

    private static string Day(DateTime day) => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}

/// <summary>Sends nómina electrónica documents to DIAN through the business's own Dataico account and reads DIAN's answer back.</summary>
public sealed class CoNominaSender(HttpClient? http = null, TimeProvider? clock = null)
{
    public const string TokenMissing = "Paste your Dataico API key in Settings, E-invoicing, then send again.";
    public const string TokenRefused = "Dataico didn't accept the API key. Check it in Settings, E-invoicing, then send again.";
    public const string Unreachable = "Couldn't reach Dataico. The document goes when you send again.";
    public const string Refused = "DIAN or Dataico refused the document.";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Sends each document that hasn't reached DIAN, or reads the answer of one waiting, in order; returns how many DIAN accepted.</summary>
    public async Task<int> SendAsync(CompanyData data, IEnumerable<CoNominaDocument> documents, CancellationToken cancellationToken = default)
    {
        var accepted = 0;
        foreach (var document in documents.ToList())
        {
            if (await SendAsync(data, document, cancellationToken) == CoNominaStatus.Accepted)
                accepted++;
        }
        return accepted;
    }

    /// <summary>Sends one document, first asking Dataico whether an earlier try already sent that number, so nothing goes twice.</summary>
    public async Task<CoNominaStatus> SendAsync(CompanyData data, CoNominaDocument document, CancellationToken cancellationToken = default)
    {
        if (document.Status is CoNominaStatus.Accepted or CoNominaStatus.Replaced or CoNominaStatus.Deleted)
            return document.Status;
        var eInvoicing = data.Settings.EInvoicing;
        if (eInvoicing?.Credentials.DataicoToken?.Trim() is not { Length: > 0 } token)
            return Stop(document, TokenMissing);

        var production = eInvoicing.Colombia?.Environment == EInvoiceEnvironment.Production;
        var client = new DataicoClient(http ?? EInvoiceRouteContext.SharedHttp, token, DataicoClient.PayrollAddress);
        var (prefix, number) = CoNominaPayload.Number(document.Number);
        var path = CoNominaPayload.PathOf(document.Kind);
        var lookup = $"{path}/{Uri.EscapeDataString(prefix)}/{number.ToString(CultureInfo.InvariantCulture)}";
        try
        {
            var earlier = await client.GetAsync(lookup, cancellationToken);
            if (earlier.TokenRefused)
                return Stop(document, TokenRefused);
            if (earlier.Passing)
                return Stop(document, Unreachable);
            if (earlier.Ok && StatusOf(earlier.Json) is { } status && status != "DIAN_RECHAZADO")
                return Apply(data, document, earlier, production);

            document.IssuedAt = _clock.GetUtcNow().ToOffset(ColombiaDocuments.BogotaOffset);
            var answer = await client.PostAsync(path, CoNominaPayload.Build(data, document, production, document.IssuedAt), cancellationToken);
            if (answer.Status == HttpStatusCode.SeeOther)
                answer = await client.GetAsync(lookup, cancellationToken);
            if (answer.Ok)
                return Apply(data, document, answer, production);
            if (answer.TokenRefused)
                return Stop(document, TokenRefused);
            if (answer.Passing || answer.Status == HttpStatusCode.SeeOther)
                return Stop(document, Unreachable);
            document.Status = CoNominaStatus.Rejected;
            document.Problem = ProblemOf(answer);
            return document.Status;
        }
        catch (DataicoUnreachableException)
        {
            return Stop(document, Unreachable);
        }
    }

    private static CoNominaStatus Stop(CoNominaDocument document, string problem)
    {
        document.Problem = problem;
        return document.Status;
    }

    private CoNominaStatus Apply(CompanyData data, CoNominaDocument document, DataicoAnswer answer, bool production)
    {
        var json = answer.Json as JsonObject;
        document.Test = !production;
        if (DataicoAnswer.Text(json?["cune"]) is { Length: > 0 } cune)
            document.Cune = cune;
        switch (StatusOf(json))
        {
            case "DIAN_ACEPTADO":
                document.Status = CoNominaStatus.Accepted;
                document.AcceptedAt = _clock.GetUtcNow().ToOffset(ColombiaDocuments.BogotaOffset);
                document.Problem = null;
                document.Xml = Base64(DataicoAnswer.Text(json?["xml"])) ?? document.Xml;
                if (document.Adjusts is { } adjusted && data.CoPayrollFilings?.Documents.FirstOrDefault(d => d.Number == adjusted) is { } original)
                    original.Status = document.Kind == CoNominaKind.Delete ? CoNominaStatus.Deleted : CoNominaStatus.Replaced;
                break;
            case "DIAN_RECHAZADO" or "DIAN_CONFLICTO":
                document.Status = CoNominaStatus.Rejected;
                document.Problem = ProblemOf(answer);
                break;
            default:
                document.Status = CoNominaStatus.Sent;
                document.Problem = null;
                break;
        }
        return document.Status;
    }

    private static string ProblemOf(DataicoAnswer answer) =>
        answer.Errors is { Count: > 0 } errors ? string.Join(" ", errors.Select(e => e.Message)) : Refused;

    private static string? StatusOf(JsonNode? json) => DataicoAnswer.Text(json?["dian-status"]) ?? DataicoAnswer.Text(json?["dian_status"]);

    private static byte[]? Base64(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var buffer = new byte[text.Length];
        return Convert.TryFromBase64String(text, buffer, out var written) ? buffer[..written] : null;
    }
}
