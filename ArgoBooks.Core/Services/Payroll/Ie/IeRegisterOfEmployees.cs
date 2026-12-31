using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>One person on the Register of Employees; the PPSN is in full and empty when there is none.</summary>
public sealed record IeRegisterRow(string EmployeeId, string Name, string Address, string Ppsn, DateTime? StartDate, DateTime? LeaveDate);

/// <summary>The Register of Employees a Revenue officer can ask to see: everyone employed in a year, casual and part-time staff included, with their address, PPSN, start date and leave date, as a PDF and a spreadsheet.</summary>
public static class IeRegisterOfEmployees
{
    public const string TitleFormat = "Register of Employees {0}";
    public const string NameHead = "Name";
    public const string AddressHead = "Address";
    public const string PpsnHead = "PPSN";
    public const string StartHead = "Start date";
    public const string LeaveHead = "Leave date";
    public const string NobodyFormat = "Nobody was employed in {0}.";
    public const string Note = "Everyone employed during the year, casual and part-time staff included.";

    private static readonly StringComparer ByName = StringComparer.Create(CultureInfo.InvariantCulture, ignoreCase: true);

    /// <summary>The years the register can be made for, newest first: each year with Irish pay, and this year.</summary>
    public static IReadOnlyList<int> Years(CompanyData data, DateTime today) =>
    [
        .. StandingLines(data).Select(x => TaxYearOf(x.Run, x.Line)).Append(today.Year).Distinct().OrderDescending(),
    ];

    /// <summary>Everyone employed at any time in the year, by family name: anyone paid in it, and anyone whose employment overlaps it.</summary>
    public static IReadOnlyList<IeRegisterRow> Rows(CompanyData data, int year)
    {
        var first = new DateTime(year, 1, 1);
        var last = new DateTime(year, 12, 31);
        List<(PayRun Run, PayRunLine Line)> standing = [.. StandingLines(data)];

        return
        [
            .. data.Employees
                .Where(e => e.Ie != null && (PaidIn(standing, e.Id, year) || EmployedIn(e, standing, first, last)))
                .OrderBy(e => FamilyName(e), ByName)
                .ThenBy(e => FirstName(e), ByName)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .Select(e => new IeRegisterRow(e.Id, NameOf(e), AddressOf(e), IeIds.Normalize(e.Ie!.Ppsn), e.StartDate?.Date, IeWorkCalendar.LastDay(e))),
        ];
    }

    /// <summary>The column headings, in the register's order.</summary>
    public static IReadOnlyList<string> Headers(ITranslationProvider? t = null)
    {
        t ??= DefaultTranslationProvider.Instance;
        return [t.Translate(NameHead), t.Translate(AddressHead), PpsnHead, t.Translate(StartHead), t.Translate(LeaveHead)];
    }

    /// <summary>The register's text as the PDF prints it, one string per row with its cells joined by " | ", for tests to read.</summary>
    public static IReadOnlyList<string> Lines(CompanyData data, int year, ITranslationProvider? t = null)
    {
        Sheet sheet = Build(data, year, t ?? DefaultTranslationProvider.Instance);
        var result = new List<string> { sheet.Employer, sheet.Title };
        result.AddRange(sheet.Details);
        result.Add(string.Join(" | ", sheet.Headers));
        result.AddRange(sheet.Rows.Select(r => string.Join(" | ", r)));
        if (sheet.Nobody != null)
            result.Add(sheet.Nobody);
        result.Add(sheet.Note);
        return result;
    }

    public static byte[] Pdf(CompanyData data, int year, ITranslationProvider? t = null)
    {
        QuestPdfSetup.Apply();

        Sheet sheet = Build(data, year, t ?? DefaultTranslationProvider.Instance);
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page => Compose(page, sheet))).GeneratePdf(ms);
        return ms.ToArray();
    }

    /// <summary>The register as an Excel workbook: one sheet, the headings in the first row and a row for each person, dates as dates.</summary>
    public static byte[] Spreadsheet(CompanyData data, int year, ITranslationProvider? t = null)
    {
        t ??= DefaultTranslationProvider.Instance;
        using var workbook = new XLWorkbook();
        IXLWorksheet sheet = workbook.Worksheets.Add(ExcelSheetNames.Clean(string.Format(t.Translate(TitleFormat), year), "Register"));

        IReadOnlyList<string> headers = Headers(t);
        for (var col = 0; col < headers.Count; col++)
        {
            IXLCell cell = sheet.Cell(1, col + 1);
            cell.Value = headers[col];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightBlue;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        var row = 2;
        foreach (IeRegisterRow person in Rows(data, year))
        {
            sheet.Cell(row, 1).Value = person.Name;
            sheet.Cell(row, 2).Value = person.Address;
            // A PPSN is text, so a spreadsheet never drops its leading zeros.
            sheet.Cell(row, 3).SetValue(person.Ppsn);
            DateCell(sheet.Cell(row, 4), person.StartDate);
            DateCell(sheet.Cell(row, 5), person.LeaveDate);
            row++;
        }

        sheet.Column(3).Style.NumberFormat.Format = "@";
        sheet.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>The file name to suggest, such as "Register of Employees 2027.pdf".</summary>
    public static string FileName(int year, string extension, ITranslationProvider? t = null) =>
        $"{string.Format((t ?? DefaultTranslationProvider.Instance).Translate(TitleFormat), year)}.{extension}";

    private static void DateCell(IXLCell cell, DateTime? date)
    {
        if (date is not { } day)
            return;
        cell.Value = day;
        cell.Style.NumberFormat.Format = "dd/mm/yyyy";
    }

    /// <summary>Every Irish line of a run that stands, with its run.</summary>
    private static IEnumerable<(PayRun Run, PayRunLine Line)> StandingLines(CompanyData data) =>
        data.PayRuns.Where(IePayrollService.Stands).SelectMany(r => r.Lines.Where(l => l.Ie != null).Select(l => (r, l)));

    private static int TaxYearOf(PayRun run, PayRunLine line) => line.Ie is { TaxYear: > 0 } ie ? ie.TaxYear : run.PayDate.Year;

    private static bool PaidIn(List<(PayRun Run, PayRunLine Line)> standing, string employeeId, int year) =>
        standing.Any(x => x.Line.EmployeeId == employeeId && TaxYearOf(x.Run, x.Line) == year);

    private static bool EmployedIn(Employee employee, List<(PayRun Run, PayRunLine Line)> standing, DateTime first, DateTime last)
    {
        if (employee.StartDate is not { } start || employee.Ie?.Leaving?.Reason == IeLeavingReason.NeverStarted)
            return false;

        DateTime? leave = IeWorkCalendar.LastDay(employee);
        // Someone archived without a leave date is taken to have left with their last pay, or on their first day when never paid.
        if (leave == null && employee.IsArchived)
            leave = standing.Where(x => x.Line.EmployeeId == employee.Id).Select(x => (DateTime?)x.Run.PayDate.Date).Max() ?? start.Date;

        return start.Date <= last && (leave == null || leave >= first);
    }

    private static string FirstName(Employee e) => e.Ie is { FirstName.Length: > 0 } ie ? ie.FirstName.Trim() : e.Name.Trim();

    private static string FamilyName(Employee e) => e.Ie is { FamilyName.Length: > 0 } ie ? ie.FamilyName.Trim() : e.Name.Trim();

    private static string NameOf(Employee e)
    {
        string name = string.Join(" ", new[] { e.Ie?.FirstName.Trim(), e.Ie?.FamilyName.Trim() }.Where(p => !string.IsNullOrEmpty(p)));
        return name.Length > 0 ? name : e.Name.Trim();
    }

    /// <summary>The employee's address on one line: the Irish address lines, county and Eircode, or the shared address when those are empty.</summary>
    private static string AddressOf(Employee e)
    {
        IeEmployee ie = e.Ie!;
        // A town that names its county, such as Galway, is written once.
        List<string> parts = [.. ie.AddressLines.Append(ie.County).Append(ie.Eircode).Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (parts.Count > 0)
        {
            if (ie.Country.Trim() is { Length: > 0 } country && !country.Equals("IRL", StringComparison.OrdinalIgnoreCase) && !country.Equals("Ireland", StringComparison.OrdinalIgnoreCase))
                parts.Add(country);
            return string.Join(", ", parts);
        }

        return string.Join(", ", new[] { e.Address.Street, e.Address.City, e.Address.State, e.Address.ZipCode, e.Address.Country }
            .Select(p => p?.Trim() ?? string.Empty).Where(p => p.Length > 0));
    }

    private sealed class Sheet
    {
        public string Employer { get; set; } = "";
        public string Title { get; set; } = "";
        public List<string> Details { get; } = [];
        public IReadOnlyList<string> Headers { get; set; } = [];
        public List<string[]> Rows { get; } = [];
        public string? Nobody { get; set; }
        public string Note { get; set; } = "";
    }

    private static Sheet Build(CompanyData data, int year, ITranslationProvider t)
    {
        var sheet = new Sheet
        {
            Employer = data.Settings.Company.Name,
            Title = string.Format(t.Translate(TitleFormat), year),
            Headers = Headers(t),
            Note = t.Translate(Note),
        };

        string address = IePayslips.AddressLine(data.Settings.Company);
        if (address.Length > 0)
            sheet.Details.Add(address);
        string number = data.Settings.Company.IePayroll?.EmployerRegistrationNumber.Trim() ?? string.Empty;
        if (number.Length > 0)
            sheet.Details.Add(string.Format(t.Translate(IePayslipPdfRenderer.EmployerNumberFormat), number));

        sheet.Rows.AddRange(Rows(data, year).Select(r => new[] { r.Name, r.Address, r.Ppsn, Date(r.StartDate), Date(r.LeaveDate) }));
        if (sheet.Rows.Count == 0)
            sheet.Nobody = string.Format(t.Translate(NobodyFormat), year);
        return sheet;
    }

    private static string Date(DateTime? date) => date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? string.Empty;

    private static void Compose(PageDescriptor page, Sheet sheet)
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(t => t.FontSize(9).FontFamily("Helvetica"));

        page.Header().Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(sheet.Employer).FontSize(16).SemiBold();
                    foreach (string text in sheet.Details)
                        left.Item().Text(text).FontSize(10);
                });
                row.ConstantItem(220).AlignRight().Text(sheet.Title).FontSize(14).SemiBold().FontColor(Colors.Blue.Darken2);
            });
            col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().Column(col =>
        {
            col.Spacing(10);
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(3);
                    columns.RelativeColumn(5);
                    columns.ConstantColumn(70);
                    columns.ConstantColumn(64);
                    columns.ConstantColumn(64);
                });

                table.Header(header =>
                {
                    foreach (string heading in sheet.Headers)
                    {
                        header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten1).PaddingVertical(4).PaddingRight(6)
                            .Text(heading).SemiBold().FontColor(Colors.Grey.Darken2);
                    }
                });

                foreach (string[] row in sheet.Rows)
                {
                    foreach (string cell in row)
                    {
                        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).PaddingVertical(4).PaddingRight(6).Text(cell);
                    }
                }
            });

            if (sheet.Nobody != null)
                col.Item().Text(sheet.Nobody).FontColor(Colors.Grey.Darken2);
        });

        page.Footer().AlignCenter().Text(sheet.Note).FontSize(8).FontColor(Colors.Grey.Darken1);
    }
}
