using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>One payment code's total in a CPF submission, with the number of people giving for a fund or Community Chest.</summary>
public record SgEzPaySummary(string Code, decimal Amount, int Count);

/// <summary>One employee's amount under one payment code; the CPF record also carries the month's actual wages and whether the employee joined or left.</summary>
/// <param name="Status">E, L, N or O on a CPF record; null on a fund record.</param>
public record SgEzPayDetail(string Code, string AccountNumber, decimal Amount, decimal Ow, decimal Aw, char? Status, string Name);

/// <summary>One CPF EZPay submission: the CPF Submission Number in its three parts, the advice code, the month the contributions are for, and the records.</summary>
public record SgEzPaySubmission(string Uen, string PaymentType, string Serial, string AdviceCode, DateTime ContributionMonth, DateTime CreatedAt, IReadOnlyList<SgEzPaySummary> Summaries, IReadOnlyList<SgEzPayDetail> Details);

/// <summary>Why a submission can't be written: Kind "csn", "advice-code", "account" or "negative", with the CPF Submission Number, the code, or the employee's name.</summary>
public record SgEzPayProblem(string Kind, string Detail);

/// <summary>The CPF EZPay (FTP) file for a month, per CPF Board's specification effective 15 December 2026: one submission, 150-character ASCII records each ending CRLF.</summary>
public static class SgEzPayFile
{
    private const int RecordLength = 150;

    private const int NameLength = 66;

    private const string RecordEnd = "\r\n";

    private const string Forbidden = "_+$<>:;?!=[]`^|\\\"~";

    private static readonly string[] SummaryCodes = ["01", "02", "03", "04", "05", "10", "11"];

    private static readonly string[] FundCodes = ["02", "03", "04", "05"];

    private static readonly string[] CountedCodes = ["02", "03", "04", "05", "10"];

    /// <summary>The month's next submission: the first approved run not yet marked as submitted, its advice code one above the last used, and the month's wages so far.</summary>
    public static SgEzPaySubmission For(CompanyData data, DateTime wageMonth, DateTime createdAt)
    {
        DateTime month = new(wageMonth.Year, wageMonth.Month, 1);
        NextRun next = Next(data, month);
        string csn = SgIds.Normalize(data.Settings.Company.SgPayroll?.CpfSubmissionNumber);
        (string uen, string paymentType, string serial) = SgIds.IsCsn(csn) ? (csn[..^5], csn[^5..^2], csn[^2..]) : (csn, "", "");

        var details = new List<SgEzPayDetail>();
        foreach (Paid paid in PaidIn(data, next).Where(p => p.Local))
        {
            details.Add(new SgEzPayDetail("01", paid.Account, Sum(paid.Owed, "01"), paid.OwSoFar, paid.AwSoFar, Status(paid.Person, month), paid.Name));
            details.AddRange(FundCodes.Where(code => Sum(paid.Owed, code) != 0m)
                .Select(code => new SgEzPayDetail(code, paid.Account, Sum(paid.Owed, code), 0m, 0m, null, paid.Name)));
        }

        var summaries = SummaryCodes.Select(code => new SgEzPaySummary(
            code,
            next.Lines.Sum(l => Sum(CpfBoardLines(l), code)),
            CountedCodes.Contains(code) ? next.Lines.GroupBy(l => l.EmployeeId).Count(e => e.Sum(l => Sum(CpfBoardLines(l), code)) != 0m) : 0)).ToList();

        return new SgEzPaySubmission(uen, paymentType, serial, next.AdviceCode, month, createdAt, summaries, details);
    }

    /// <summary>True while an approved run of the month that owes CPF Board anything is not yet marked as submitted.</summary>
    public static bool NeedsSubmission(CompanyData data, DateTime wageMonth) =>
        Next(data, new DateTime(wageMonth.Year, wageMonth.Month, 1)).Run != null;

    /// <summary>What stops the submission from being written; the writer checks the shape of each CPF account number only, as the employee window checks the letter.</summary>
    public static IReadOnlyList<SgEzPayProblem> Problems(SgEzPaySubmission submission)
    {
        var problems = new List<SgEzPayProblem>();
        if (!SgIds.IsUen(submission.Uen) || submission.Uen != SgIds.Normalize(submission.Uen)
            || submission.PaymentType.Length != 3 || !submission.PaymentType.All(char.IsAsciiLetterUpper)
            || submission.Serial.Length != 2 || !submission.Serial.All(char.IsAsciiDigit))
            problems.Add(new SgEzPayProblem("csn", submission.Uen + submission.PaymentType + submission.Serial));

        if (submission.AdviceCode.Length != 2 || !submission.AdviceCode.All(char.IsAsciiDigit) || submission.AdviceCode == "00")
            problems.Add(new SgEzPayProblem("advice-code", submission.AdviceCode));

        problems.AddRange(submission.Summaries.Where(s => s.Amount < 0m || s.Count < 0).Select(s => new SgEzPayProblem("negative", s.Code)));
        foreach (SgEzPayDetail detail in submission.Details)
        {
            if (!SgIds.HasCpfAccount(detail.AccountNumber))
                problems.Add(new SgEzPayProblem("account", detail.Name));
            if (detail.Amount < 0m || detail.Ow < 0m || detail.Aw < 0m)
                problems.Add(new SgEzPayProblem("negative", detail.Name));
        }

        return problems.Distinct().ToList();
    }

    /// <summary>The file's text: header, the summaries in payment code order, the detail records, and the trailer, whose amount adds every summary, SDL included.</summary>
    /// <exception cref="ArgumentException">The submission has a problem from <see cref="Problems"/>.</exception>
    public static string Write(SgEzPaySubmission submission)
    {
        IReadOnlyList<SgEzPayProblem> problems = Problems(submission);
        if (problems.Count > 0)
            throw new ArgumentException("The CPF submission can't be written: " + string.Join(", ", problems.Select(p => $"{p.Kind} {p.Detail}")), nameof(submission));

        string employer = submission.Uen.PadRight(10) + submission.PaymentType + submission.Serial + " " + submission.AdviceCode;
        string month = submission.ContributionMonth.ToString("yyyyMM", CultureInfo.InvariantCulture);
        List<SgEzPaySummary> summaries = [.. submission.Summaries.OrderBy(s => s.Code, StringComparer.Ordinal)];

        var records = new List<string> { "F " + employer + submission.CreatedAt.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "FTP.DTL".PadRight(13) };
        records.AddRange(summaries.Select(s => "F0" + employer + month + s.Code + Number(s.Amount, 12) + Count(s.Count)));
        records.AddRange(submission.Details.Select(d => "F1" + employer + month + d.Code + SgIds.Normalize(d.AccountNumber)
                                                        + Number(d.Amount, 12) + Number(d.Ow, 10) + Number(d.Aw, 10) + (d.Status ?? ' ') + CleanName(d.Name)));
        records.Add("F9" + employer + Count(records.Count + 1) + Number(summaries.Sum(s => s.Amount), 15));

        return string.Concat(records.Select(r => r.PadRight(RecordLength) + RecordEnd));
    }

    /// <summary>The CPF Submission Number and the contribution month, such as 201912345KPTE01DEC2026.DTL.</summary>
    public static string FileName(SgEzPaySubmission submission) =>
        submission.Uen + submission.PaymentType + submission.Serial
        + submission.ContributionMonth.ToString("MMMyyyy", CultureInfo.InvariantCulture).ToUpperInvariant() + ".DTL";

    /// <summary>The name in capitals, accents dropped, without the characters CPF forbids or anything outside ASCII, spaces closed up, cut to 66 characters.</summary>
    public static string CleanName(string name)
    {
        var kept = new StringBuilder();
        foreach (char c in (name ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (char.IsWhiteSpace(c))
                kept.Append(' ');
            else if (c is >= '!' and <= '~' && !Forbidden.Contains(c))
                kept.Append(char.ToUpperInvariant(c));
        }

        string cleaned = string.Join(' ', kept.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return cleaned.Length > NameLength ? cleaned[..NameLength].TrimEnd() : cleaned;
    }

    /// <summary>The SDL of the next submission's employees who have no CPF record, which EZPay Web takes typed in while it works out everyone else's.</summary>
    internal static decimal ForeignSdl(CompanyData data, DateTime wageMonth)
    {
        NextRun next = Next(data, new DateTime(wageMonth.Year, wageMonth.Month, 1));
        return PaidIn(data, next).Where(p => !p.Local).Sum(p => p.Owed.Where(s => s.Code == SgStatutoryCodes.Sdl).Sum(s => s.Employee + s.Employer));
    }

    private sealed record NextRun(string AdviceCode, PayRun? Run, IReadOnlyList<PayRunLine> Lines, IReadOnlyList<PayRunLine> MonthSoFar);

    private sealed record Paid(Employee? Person, string Name, string Account, bool Local, IReadOnlyList<PayrollStatutoryLine> Owed, decimal OwSoFar, decimal AwSoFar);

    // Each run of the month gets its own submission in approval order, since a filed submission records only its month and advice code.
    private static NextRun Next(CompanyData data, DateTime month)
    {
        List<PayRun> runs = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 } && LinesFor(r, month).Any())
            .OrderBy(r => r.ApprovedAt ?? r.CreatedAt)
            .ThenBy(r => r.PayDate)
            .ToList();
        List<PayRun> owing = runs.Where(r => LinesFor(r, month).Any(l => CpfBoardLines(l).Any(s => s.Employee + s.Employer != 0m))).ToList();

        string prefix = month.ToString("yyyy-MM", CultureInfo.InvariantCulture) + "|";
        List<PayrollFiledReturn> submitted = data.SgPayrollFilings?.Returns.Where(r => r.Kind == SgFilingKinds.EzPay && r.Key.StartsWith(prefix, StringComparison.Ordinal)).ToList() ?? [];
        int lastCode = submitted.Select(r => int.TryParse(r.Key[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int code) ? code : 0).DefaultIfEmpty(0).Max();
        string adviceCode = (lastCode + 1).ToString("00", CultureInfo.InvariantCulture);

        if (submitted.Count >= owing.Count)
            return new NextRun(adviceCode, null, [], []);

        PayRun run = owing[submitted.Count];
        List<PayRunLine> soFar = [.. runs.Take(runs.IndexOf(run) + 1).SelectMany(r => LinesFor(r, month))];
        return new NextRun(adviceCode, run, [.. LinesFor(run, month)], soFar);
    }

    // A second run's line holds only that run's wages, so the month's actual wages are added up over every run so far.
    private static IEnumerable<Paid> PaidIn(CompanyData data, NextRun next)
    {
        foreach (IGrouping<string, PayRunLine> lines in next.Lines.GroupBy(l => l.EmployeeId))
        {
            Employee? person = data.Employees.FirstOrDefault(e => e.Id == lines.Key);
            List<PayrollStatutoryLine> owed = [.. lines.SelectMany(CpfBoardLines)];
            bool local = person?.Sg?.Citizenship is SgCitizenship.Citizen or SgCitizenship.PermanentResident || owed.Any(s => Code(s) == "01");
            if (!lines.Any(l => l.Sg!.Ow != 0m || l.Sg.Aw != 0m) && owed.All(s => s.Employee + s.Employer == 0m))
                continue;

            List<PayRunLine> soFar = [.. next.MonthSoFar.Where(l => l.EmployeeId == lines.Key)];
            string name = CleanName(person?.Name is { Length: > 0 } current ? current : lines.First().EmployeeName);
            yield return new Paid(person, name, SgIds.Normalize(person?.Sg?.IdNumber), local, owed, soFar.Sum(l => l.Sg!.Ow), soFar.Sum(l => l.Sg!.Aw));
        }
    }

    private static IEnumerable<PayRunLine> LinesFor(PayRun run, DateTime month) =>
        run.Lines.Where(l => l.Sg != null && WageMonthOf(run, l) == month);

    private static DateTime WageMonthOf(PayRun run, PayRunLine line) =>
        line.Sg is { WageMonth: var month } && month != default ? new DateTime(month.Year, month.Month, 1) : new DateTime(run.PeriodEnd.Year, run.PeriodEnd.Month, 1);

    // MBMF and SINDA paid straight to MUIS or SINDA, and SDL paid to the agency by PayNow, are not CPF Board's to collect.
    private static IEnumerable<PayrollStatutoryLine> CpfBoardLines(PayRunLine line) =>
        line.Sg!.Statutory.Where(s => s.AgencyId == SgAgencies.Cpf && Code(s) != null);

    private static string? Code(PayrollStatutoryLine line) => SgStatutoryCodes.PaymentCode(line.Code);

    private static decimal Sum(IEnumerable<PayrollStatutoryLine> lines, string code) =>
        lines.Where(s => Code(s) == code).Sum(s => s.Employee + s.Employer);

    private static char Status(Employee? person, DateTime month)
    {
        bool joined = InMonth(person?.StartDate, month);
        bool left = InMonth(person?.EndDate ?? person?.Sg?.Leaving?.LastDay, month);
        return (joined, left) switch
        {
            (true, true) => 'O',
            (true, false) => 'N',
            (false, true) => 'L',
            _ => 'E',
        };
    }

    private static bool InMonth(DateTime? date, DateTime month) => date is { } d && d.Year == month.Year && d.Month == month.Month;

    private static string Number(decimal amount, int width)
    {
        string digits = ((long)Math.Round(amount * 100m, 0, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
        return digits.Length == width ? digits : throw new ArgumentOutOfRangeException(nameof(amount), amount, "The amount is too large for the CPF submission.");
    }

    private static string Count(int count) => count.ToString("D7", CultureInfo.InvariantCulture);
}
