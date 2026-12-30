using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>One member's line of the ECR, the eleven fields EPFO's Electronic Challan cum Return version 2 takes, in its order.</summary>
public sealed record IndiaEcrMember(
    string EmployeeId, string Uan, string Name, decimal GrossWages, decimal EpfWages, decimal EpsWages, decimal EdliWages,
    decimal EmployeeShare, decimal EpsContribution, decimal EmployerShare, int NcpDays, decimal Refunds);

/// <summary>What stops a month's ECR from being made.</summary>
public enum IndiaEcrIssue
{
    /// <summary>A PF member has no Universal Account Number, or one that isn't 12 digits.</summary>
    NoUan,

    /// <summary>Days without pay include half a day, which the ECR can't show.</summary>
    HalfDay,
}

public sealed record IndiaEcrProblem(string EmployeeName, IndiaEcrIssue Issue);

/// <summary>
/// The monthly ECR text file EPFO's employer portal takes under Payments › ECR Upload: one line per PF member, fields separated by "#~#",
/// whole rupees, no header line (EPFO's ECR 2.0 introduction and its ECR file structure).
/// </summary>
public static class IndiaEcrFile
{
    public const string Separator = "#~#";

    /// <summary>The month's members from every recorded pay run for it, one line for each, a final settlement's pay added to the month's run.</summary>
    public static List<IndiaEcrMember> Members(CompanyData data, DateTime wageMonth)
    {
        var members = new List<IndiaEcrMember>();
        foreach (IGrouping<string, PayRunLine> employee in IndiaMonthlyReturns.LinesFor(data, wageMonth).GroupBy(l => l.EmployeeId))
        {
            var pf = employee.SelectMany(l => l.India!.Statutory).Where(s => s.Code == IndiaStatutoryCodes.ProvidentFund).ToList();
            if (pf.Count == 0)
            {
                continue;
            }

            var eps = employee.SelectMany(l => l.India!.Statutory).Where(s => s.Code == IndiaStatutoryCodes.Pension).ToList();
            var edli = employee.SelectMany(l => l.India!.Statutory).Where(s => s.Code == IndiaStatutoryCodes.Edli).ToList();
            Employee? person = data.Employees.FirstOrDefault(e => e.Id == employee.Key);
            PayRunLine last = employee.Last();
            members.Add(new IndiaEcrMember(
                employee.Key,
                IndianIds.Clean(person?.India?.Uan),
                Name(string.IsNullOrWhiteSpace(last.EmployeeName) ? person?.Name ?? string.Empty : last.EmployeeName),
                Whole(employee.Sum(l => l.GrossPay)),
                Whole(pf.Sum(s => s.Wages)),
                Whole(eps.Sum(s => s.Wages)),
                Whole(edli.Sum(s => s.Wages)),
                Whole(pf.Sum(s => s.Employee)),
                Whole(eps.Sum(s => s.Employer)),
                Whole(pf.Sum(s => s.Employer)),
                (int)Math.Round(employee.Sum(l => l.India!.DaysWithoutPay), MidpointRounding.AwayFromZero),
                0m));
        }

        return members;
    }

    /// <summary>What has to be fixed before the month's file can be made: a member without a valid UAN, or half a day without pay.</summary>
    public static List<IndiaEcrProblem> Problems(CompanyData data, DateTime wageMonth)
    {
        var problems = new List<IndiaEcrProblem>();
        foreach (IndiaEcrMember member in Members(data, wageMonth))
        {
            if (!IndianIds.IsUan(member.Uan))
            {
                problems.Add(new IndiaEcrProblem(member.Name, IndiaEcrIssue.NoUan));
            }
        }

        foreach (IGrouping<string, PayRunLine> employee in IndiaMonthlyReturns.LinesFor(data, wageMonth).GroupBy(l => l.EmployeeId))
        {
            decimal days = employee.Sum(l => l.India!.DaysWithoutPay);
            if (days != decimal.Truncate(days) && employee.Any(l => l.India!.Statutory.Any(s => s.Code == IndiaStatutoryCodes.ProvidentFund)))
            {
                problems.Add(new IndiaEcrProblem(employee.Last().EmployeeName, IndiaEcrIssue.HalfDay));
            }
        }

        return problems;
    }

    /// <summary>A member's line as the file holds it.</summary>
    public static string Line(IndiaEcrMember member) => string.Join(Separator,
        member.Uan, member.Name, Number(member.GrossWages), Number(member.EpfWages), Number(member.EpsWages), Number(member.EdliWages),
        Number(member.EmployeeShare), Number(member.EpsContribution), Number(member.EmployerShare),
        member.NcpDays.ToString(CultureInfo.InvariantCulture), Number(member.Refunds));

    /// <summary>The file's bytes: one line per member, Windows line ends, no byte order mark.</summary>
    public static byte[] Write(IEnumerable<IndiaEcrMember> members) =>
        new UTF8Encoding(false).GetBytes(string.Concat(members.Select(m => Line(m) + "\r\n")));

    /// <summary>A name for the saved file, such as ECR MHPUN0123456000 2026-12.txt.</summary>
    public static string FileName(DateTime wageMonth, string? establishmentCode) =>
        string.IsNullOrWhiteSpace(establishmentCode)
            ? $"ECR {wageMonth:yyyy-MM}.txt"
            : $"ECR {IndianIds.Clean(establishmentCode)} {wageMonth:yyyy-MM}.txt";

    private static decimal Whole(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static string Number(decimal amount) => Whole(amount).ToString("0", CultureInfo.InvariantCulture);

    // The name is for display only on the portal, so anything that would break the line apart is left out.
    private static string Name(string name) =>
        string.Join(' ', name.Replace(Separator, " ").Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
}
