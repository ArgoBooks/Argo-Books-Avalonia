using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Validation;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>One insured person's row of ESIC's monthly contribution upload.</summary>
/// <param name="ReasonCode">ESIC's reason code, such as 2 for "Left Service", or null when the person worked the month and stays.</param>
/// <param name="LastWorkingDay">The last day worked, for someone who left during the month.</param>
public sealed record IndiaEsiMember(string EmployeeId, string IpNumber, string Name, int DaysPaid, decimal Wages, int? ReasonCode, DateTime? LastWorkingDay);

/// <summary>What stops a month's ESI file from being made.</summary>
public enum IndiaEsiIssue
{
    /// <summary>A covered employee has no 10-digit IP number.</summary>
    NoIpNumber,
}

public sealed record IndiaEsiProblem(string EmployeeName, IndiaEsiIssue Issue);

/// <summary>
/// The monthly contribution file ESIC's employer portal takes under Monthly Contributions: an Excel 97-2003 workbook with a heading row,
/// then the IP number, name, days paid, wages, reason code and last working day of each insured person.
/// The layout comes from copies of ESIC's template, not an official page, so <see cref="IsLayoutChecked"/> is false.
/// </summary>
public static class IndiaEsiContributionFile
{
    /// <summary>False until the template's columns and reason codes are read on an official ESIC page; the window asks the owner to compare the file with the portal's template.</summary>
    public static bool IsLayoutChecked => false;

    /// <summary>ESIC's reason code for someone who worked no days because of leave.</summary>
    public const int OnLeave = 1;

    /// <summary>ESIC's reason code for someone who left the job, after which they drop out of the next month's file.</summary>
    public const int LeftService = 2;

    public static readonly IReadOnlyList<string> Headings =
    [
        "IP Number",
        "IP Name",
        "No of Days for which wages paid/payable during the month",
        "Total Monthly Wages",
        "Reason Code for Zero working days",
        "Last Working Day",
    ];

    /// <summary>The month's insured people from every recorded pay run for it, one row each.</summary>
    public static List<IndiaEsiMember> Members(CompanyData data, DateTime wageMonth)
    {
        DateTime monthEnd = wageMonth.AddMonths(1).AddDays(-1);
        var members = new List<IndiaEsiMember>();
        foreach (IGrouping<string, PayRunLine> employee in IndiaMonthlyReturns.LinesFor(data, wageMonth).GroupBy(l => l.EmployeeId))
        {
            var esi = employee.SelectMany(l => l.India!.Statutory).Where(s => s.Code == IndiaStatutoryCodes.Esi).ToList();
            if (!employee.Any(l => l.India!.EsiCovered) && esi.Count == 0)
            {
                continue;
            }

            Employee? person = data.Employees.FirstOrDefault(e => e.Id == employee.Key);
            PayRunLine last = employee.Last();
            int days = (int)Math.Round(employee.Sum(l => l.India!.DaysPaid), MidpointRounding.AwayFromZero);
            DateTime? left = person?.EndDate is { } end && end.Date >= wageMonth && end.Date <= monthEnd ? end.Date : null;
            int? reason = left != null ? LeftService : days == 0 ? OnLeave : null;
            members.Add(new IndiaEsiMember(
                employee.Key,
                IndianIds.Clean(person?.India?.EsiNumber),
                Name(string.IsNullOrWhiteSpace(last.EmployeeName) ? person?.Name ?? string.Empty : last.EmployeeName),
                days,
                Math.Round(esi.Sum(s => s.Wages), 0, MidpointRounding.AwayFromZero),
                reason,
                left));
        }

        return members;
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
        member.ReasonCode?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        member.LastWorkingDay?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? string.Empty,
    ];

    // The template takes only letters and spaces in the name.
    private static string Name(string name) =>
        string.Join(' ', new string(name.Select(c => char.IsLetter(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
