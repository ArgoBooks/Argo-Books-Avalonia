using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Validation;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>One insured person's row of ESIC's monthly contribution upload.</summary>
/// <param name="ReasonCode">ESIC's reason for zero working days, such as 2 for "Left Service", and 0 for anyone paid for a day or more.</param>
/// <param name="LastWorkingDay">The last day worked, given only on a row with no days paid for someone who has left.</param>
public sealed record IndiaEsiMember(string EmployeeId, string IpNumber, string Name, int DaysPaid, decimal Wages, int ReasonCode, DateTime? LastWorkingDay);

/// <summary>What stops a month's ESI file from being made.</summary>
public enum IndiaEsiIssue
{
    /// <summary>A covered employee has no 10-digit IP number.</summary>
    NoIpNumber,
}

public sealed record IndiaEsiProblem(string EmployeeName, IndiaEsiIssue Issue);

/// <summary>The monthly .xls contribution file for ESIC's portal, laid out from copies of ESIC's template rather than an official page.</summary>
public static class IndiaEsiContributionFile
{
    /// <summary>False until the template's columns and reason codes are read on an official ESIC page; the window asks the owner to compare the file with the portal's template.</summary>
    public static bool IsLayoutChecked => false;

    /// <summary>ESIC's reason code "Without Reason", which every row paid for a day or more carries.</summary>
    public const int WithoutReason = 0;

    /// <summary>ESIC's reason code for someone who worked no days because of leave.</summary>
    public const int OnLeave = 1;

    /// <summary>ESIC's reason code "Left Service", after which the person drops out of the next month's file.</summary>
    public const int LeftService = 2;

    public const int Retired = 3;

    /// <summary>ESIC's reason code "Expired", for an employee who died.</summary>
    public const int Expired = 5;

    public const int Retrenchment = 10;

    public static readonly IReadOnlyList<string> Headings =
    [
        "IP Number",
        "IP Name",
        "No of Days for which wages paid/payable during the month",
        "Total Monthly Wages",
        "Reason Code for Zero working days",
        "Last Working Day",
    ];

    /// <summary>The month's insured people from every recorded pay run for it, one row each, and anyone who left last month after being paid for part of it.</summary>
    public static List<IndiaEsiMember> Members(CompanyData data, DateTime wageMonth)
    {
        DateTime monthEnd = wageMonth.AddMonths(1).AddDays(-1);
        var members = new List<IndiaEsiMember>();
        foreach ((string id, Employee? person, string name, int days, decimal wages) in Insured(data, wageMonth))
        {
            // Someone who left before the month began is reported by the month they left or the one after, not by a later line that pays no days, such as a gratuity.
            if (days == 0 && person?.EndDate is { } gone && gone.Date < wageMonth)
                continue;
            DateTime? left = days == 0 && person?.EndDate is { } end && end.Date <= monthEnd ? end.Date : null;
            int reason = days > 0 ? WithoutReason : left != null ? ReasonFor(data, id) : OnLeave;
            members.Add(new IndiaEsiMember(id, IndianIds.Clean(person?.India?.EsiNumber), name, days, wages, reason, left));
        }

        // ESIC takes a last working day only on a row with no days paid, so someone paid for part of the month they left goes in the next month's file.
        DateTime previous = wageMonth.AddMonths(-1);
        foreach ((string id, Employee? person, string name, int days, _) in Insured(data, previous))
        {
            if (days > 0 && members.All(m => m.EmployeeId != id) && person?.EndDate is { } end && end.Date >= previous && end.Date < wageMonth)
                members.Add(new IndiaEsiMember(id, IndianIds.Clean(person.India?.EsiNumber), name, 0, 0m, ReasonFor(data, id), end.Date));
        }

        return members;
    }

    /// <summary>ESIC's reason code for leaving the way the employee did.</summary>
    public static int ReasonFor(IndiaLeavingReason reason) => reason switch
    {
        IndiaLeavingReason.Retired => Retired,
        IndiaLeavingReason.Retrenched => Retrenchment,
        IndiaLeavingReason.Death => Expired,
        _ => LeftService,
    };

    // The reason the employee's final settlement gives, or "Left Service" when they left without one.
    private static int ReasonFor(CompanyData data, string employeeId) =>
        data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 })
            .SelectMany(r => r.Lines)
            .LastOrDefault(l => l.EmployeeId == employeeId && l.India?.Settlement is { GratuityOnly: false })?.India!.Settlement is { } settlement
            ? ReasonFor(settlement.Reason)
            : LeftService;

    // Each insured person with lines for the month: their days paid and their ESI wages, both in whole numbers as the template takes them.
    private static IEnumerable<(string Id, Employee? Person, string Name, int Days, decimal Wages)> Insured(CompanyData data, DateTime wageMonth)
    {
        foreach (IGrouping<string, PayRunLine> employee in IndiaMonthlyReturns.LinesFor(data, wageMonth).GroupBy(l => l.EmployeeId))
        {
            var esi = employee.SelectMany(l => l.India!.Statutory).Where(s => s.Code == IndiaStatutoryCodes.Esi).ToList();
            if (!employee.Any(l => l.India!.EsiCovered) && esi.Count == 0)
            {
                continue;
            }

            Employee? person = data.Employees.FirstOrDefault(e => e.Id == employee.Key);
            PayRunLine last = employee.Last();
            yield return (
                employee.Key,
                person,
                Name(string.IsNullOrWhiteSpace(last.EmployeeName) ? person?.Name ?? string.Empty : last.EmployeeName),
                (int)Math.Round(employee.Sum(l => l.India!.DaysPaid), MidpointRounding.AwayFromZero),
                Math.Round(esi.Sum(s => s.Wages), 0, MidpointRounding.AwayFromZero));
        }
    }

    public static List<IndiaEsiProblem> Problems(CompanyData data, DateTime wageMonth) =>
        Members(data, wageMonth).Where(m => !IndianIds.IsEsiNumber(m.IpNumber)).Select(m => new IndiaEsiProblem(m.Name, IndiaEsiIssue.NoIpNumber)).ToList();

    /// <summary>A row as the window's preview shows it, the columns separated by commas.</summary>
    public static string PreviewLine(IndiaEsiMember member) => string.Join(',', Cells(member));

    /// <summary>The workbook's bytes: one sheet with the heading row and a row per insured person, every cell stored as text as the template expects.</summary>
    public static byte[] Write(IEnumerable<IndiaEsiMember> members)
    {
        using var workbook = new HSSFWorkbook();
        ISheet sheet = workbook.CreateSheet("Sheet1");
        IRow heading = sheet.CreateRow(0);
        for (int i = 0; i < Headings.Count; i++)
        {
            heading.CreateCell(i).SetCellValue(Headings[i]);
        }

        int row = 1;
        foreach (IndiaEsiMember member in members)
        {
            IRow cells = sheet.CreateRow(row++);
            string[] values = Cells(member);
            for (int i = 0; i < values.Length; i++)
            {
                cells.CreateCell(i, CellType.String).SetCellValue(values[i]);
            }
        }

        using var stream = new MemoryStream();
        workbook.Write(stream);
        return stream.ToArray();
    }

    /// <summary>A name for the saved file, such as ESI contributions 2026-12.xls.</summary>
    public static string FileName(DateTime wageMonth) => $"ESI contributions {wageMonth:yyyy-MM}.xls";

    private static string[] Cells(IndiaEsiMember member) =>
    [
        member.IpNumber,
        member.Name,
        member.DaysPaid.ToString(CultureInfo.InvariantCulture),
        member.Wages.ToString("0", CultureInfo.InvariantCulture),
        member.ReasonCode.ToString(CultureInfo.InvariantCulture),
        member.LastWorkingDay?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? string.Empty,
    ];

    // The template takes only letters and spaces in the name.
    private static string Name(string name) =>
        string.Join(' ', new string(name.Select(c => char.IsLetter(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
