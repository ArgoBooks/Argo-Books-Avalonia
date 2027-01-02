using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>One person's line of a month's UIF declaration.</summary>
/// <param name="IdNumber">A valid South African ID number, or null for someone declared by another number.</param>
/// <param name="OtherNumber">The passport or permit number of someone without a valid South African ID.</param>
/// <param name="GrossTaxable">The month's pay as the IRP5's gross taxable income counts it, with the whole travel allowance.</param>
/// <param name="UifRemuneration">The month's pay UIF was worked on, after the monthly ceiling.</param>
/// <param name="Contribution">The employee's and the employer's UIF together.</param>
/// <param name="Status">The employment status at the month's end, such as "01" for employed or "06" for resigned.</param>
/// <param name="EmployedTo">The last day of someone who left by the month's end.</param>
/// <param name="NoContributionReason">Why nothing was contributed, such as "06" when nothing was paid in the month; null when UIF was paid.</param>
public sealed record ZaUifDeclarationRow(
    Employee Employee, string? IdNumber, string? OtherNumber, decimal GrossTaxable, decimal UifRemuneration, decimal Contribution, string Status,
    DateTime? EmployedTo, string? NoContributionReason);

/// <summary>The month's UIF declaration file for the Department of Employment and Labour, in the U1 code and value format of its E03 specification.</summary>
public static class ZaUifDeclarationFile
{
    /// <summary>The employment status of someone still employed at the month's end.</summary>
    public const string Employed = "01";

    /// <summary>The reason for no contribution when the employee works under 24 hours a month.</summary>
    public const string UnderTwentyFourHours = "01";

    /// <summary>The reason for no contribution when the employee earns only commission.</summary>
    public const string CommissionOnly = "05";

    /// <summary>The reason for no contribution when nothing was paid in the month.</summary>
    public const string NoIncomePaid = "06";

    /// <summary>The status given to someone who left with no reason recorded.</summary>
    private const string Resigned = "06";

    /// <summary>Everyone employed in the month or paid in it, in the company's employee order, contributors or not.</summary>
    public static IReadOnlyList<ZaUifDeclarationRow> Rows(CompanyData data, DateTime month)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        DateTime last = first.AddMonths(1).AddDays(-1);
        List<PayRunLine> lines = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId) && r.PayDate.Date >= first && r.PayDate.Date <= last)
            .OrderBy(r => r.PayDate)
            .SelectMany(r => r.Lines.Where(l => l.Za != null))
            .ToList();

        var rows = new List<ZaUifDeclarationRow>();
        foreach (Employee employee in data.Employees.Where(e => e.Za != null))
        {
            ZaEmployee za = employee.Za!;
            List<ZaPayLine> own = lines.Where(l => l.EmployeeId == employee.Id).Select(l => l.Za!).ToList();
            DateTime? lastDay = (za.Leaving?.LastDay ?? employee.EndDate)?.Date;
            bool employed = employee.StartDate is { } start && start.Date <= last && (!employee.IsArchived || lastDay != null) && (lastDay == null || lastDay >= first);
            if (own.Count == 0 && !employed)
            {
                continue;
            }

            List<ZaPayItem> items = own.SelectMany(l => l.Items).ToList();
            decimal gross = items.Where(i => i.Code.Length == 4 && i.Code[0] == '3' && !ZaIrp5Codes.IsNonTaxable(i.Code)).Sum(i => i.Amount);
            decimal capped = own.Sum(l => l.UifCapped);
            decimal contribution = own.SelectMany(l => l.Statutory).Where(s => s.Code == ZaStatutoryCodes.Uif).Sum(s => s.Employee + s.Employer);
            bool left = lastDay is { } day && day <= last;

            string? reason = contribution != 0m ? null
                : items.Count == 0 ? NoIncomePaid
                : !za.Uif.Contributes ? za.Uif.NotContributingReason ?? UnderTwentyFourHours
                : items.Where(i => i.Amount != 0m).All(i => i.Code == ZaIrp5Codes.Commission) ? CommissionOnly
                : UnderTwentyFourHours;

            string? id = ZaIdNumbers.IsValidIdNumber(za.IdNumber) ? za.IdNumber!.Trim() : null;
            string? other = id != null ? null : new[] { za.PassportNumber, za.PermitNumber, za.IdNumber }
                .Select(n => n?.Replace(" ", string.Empty))
                .FirstOrDefault(n => !string.IsNullOrEmpty(n));

            rows.Add(new ZaUifDeclarationRow(
                employee, id, other, gross, capped, contribution, left ? Blank(za.Leaving?.Status) ?? Resigned : Employed, left ? lastDay : null, reason));
        }

        return rows;
    }

    /// <summary>The file and the name the Department requires: the Labour UIF reference's last eight digits and the three-digit file number.</summary>
    /// <param name="fileNumber">The number after the dot; the same number again replaces the file sent under it.</param>
    /// <param name="test">Marks the file TEST, which the Department checks without storing.</param>
    public static (string FileName, byte[] Bytes) Write(CompanyData data, DateTime month, int fileNumber, bool test)
    {
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        string labourReference = setup.LabourUifReference ?? string.Empty;
        string reference = ZaIdNumbers.LabourUifFileReference(labourReference);
        string? email = Blank(setup.ContactEmail) ?? Blank(data.Settings.Company.Email);
        IReadOnlyList<ZaUifDeclarationRow> rows = Rows(data, month);

        var text = new StringBuilder();
        text.Append(new Record()
            .Text("8000", "UICR", 4)
            .Text("8010", "U1", 2)
            .Text("8015", "E03", 3)
            .Text("8020", reference, 9)
            .Text("8030", test ? "TEST" : "LIVE", 4)
            .Text("8040", setup.ContactName, 30)
            .Text("8050", ZaCertificates.Telephone(setup.ContactPhone ?? data.Settings.Company.Phone), 16)
            .Text("8060", email, 50)
            .Number("8070", month.ToString("yyyyMM", CultureInfo.InvariantCulture))
            .End());

        foreach (ZaUifDeclarationRow row in rows)
        {
            text.Append(Employee(row, reference, month));
        }

        text.Append(new Record()
            .Text("8002", "UIEM", 4)
            .Text("8115", reference, 9)
            .Number("8120", ZaIdNumbers.IsValidPayeReference(setup.PayeReference) ? setup.PayeReference!.Trim() : null)
            .Amount("8130", rows.Sum(r => r.GrossTaxable))
            .Amount("8135", rows.Sum(r => r.UifRemuneration))
            .Amount("8140", rows.Sum(r => r.Contribution))
            .Number("8150", rows.Count > 0 ? rows.Count.ToString(CultureInfo.InvariantCulture) : null)
            .Text("8160", email, 50)
            .End());

        return (ZaIdNumbers.LabourUifFileName(labourReference, fileNumber), Encoding.ASCII.GetBytes(text.ToString()));
    }

    private static string Employee(ZaUifDeclarationRow row, string reference, DateTime month)
    {
        Employee employee = row.Employee;
        ZaEmployee za = employee.Za!;
        string name = employee.Name.Trim();
        int lastSpace = name.LastIndexOf(' ');
        DateTime monthEnd = new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(-1);

        // The Department takes no end date for someone still employed, on maternity leave or on illness leave.
        bool ended = row.Status is not ("01" or "09" or "10");

        return new Record()
            .Text("8001", "UIWK", 4)
            .Text("8110", reference, 9)
            .Number("8200", row.IdNumber)
            .Text("8210", row.OtherNumber, 16)
            .Text("8220", Blank(employee.EmployeeNumber) ?? employee.Id, 25)
            .Text("8230", Blank(za.Surname) ?? (lastSpace > 0 ? name[(lastSpace + 1)..] : name), 120)
            .Text("8240", Blank(za.FirstNames) ?? (lastSpace > 0 ? name[..lastSpace] : null), 90)
            .Number("8250", Date(za.DateOfBirth ?? ZaIdNumbers.BirthDate(za.IdNumber, monthEnd)))
            .Number("8260", Date(employee.StartDate))
            .Number("8270", ended ? Date(row.EmployedTo) : null)
            .Number("8280", Code(row.Status))
            .Number("8290", row.NoContributionReason == null ? null : Code(row.NoContributionReason))
            .Amount("8300", row.GrossTaxable)
            .Amount("8310", row.UifRemuneration)
            .Amount("8320", row.Contribution)
            .End();
    }

    // The Department prefers numeric codes without their leading zero, so "01" is written 1.
    private static string Code(string code) =>
        int.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number.ToString(CultureInfo.InvariantCulture) : code;

    private static string? Date(DateTime? date) => date?.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>One record of code and value pairs with every blank or zero value left out, each record on its own line.</summary>
    private sealed class Record
    {
        private readonly List<string> _parts = [];

        public Record Number(string code, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                _parts.Add(code);
                _parts.Add(value);
            }

            return this;
        }

        public Record Text(string code, string? value, int length)
        {
            string clean = Clean(value);
            if (clean.Length > length)
            {
                clean = clean[..length].TrimEnd();
            }

            return clean.Length == 0 ? this : Number(code, "\"" + clean + "\"");
        }

        public Record Amount(string code, decimal value) =>
            value == 0m ? this : Number(code, value.ToString("0.00", CultureInfo.InvariantCulture));

        public string End() => string.Join(",", _parts) + "\r\n";

        // The file is plain ASCII with comma-separated values in double quotes, so accents are dropped and commas and quotes taken out.
        private static string Clean(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var clean = new StringBuilder();
            foreach (char ch in value.Normalize(NormalizationForm.FormD).Replace('\u2018', '\'').Replace('\u2019', '\''))
            {
                if (ch is ',' or '"' || (ch > '\u007F' && !char.IsWhiteSpace(ch)))
                {
                    continue;
                }

                clean.Append(char.IsControl(ch) || char.IsWhiteSpace(ch) ? ' ' : ch);
            }

            return clean.ToString().Trim();
        }
    }
}
