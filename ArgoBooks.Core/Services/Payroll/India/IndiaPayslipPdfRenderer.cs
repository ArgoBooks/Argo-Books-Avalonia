using System.Globalization;
using ArgoBooks.Core.Models.Payroll.India;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Renders an Indian payslip (the Form V wage slip) to a PDF, laid out like the Canadian and US pay statements.</summary>
public static class IndiaPayslipPdfRenderer
{
    private sealed record Row(string Label, string Rate = "", string Current = "", string Ytd = "", bool Bold = false);

    private sealed record Section(string Title, List<Row> Rows, string? Note = null);

    private sealed record Field(string Label, string Value);

    private sealed class Slip
    {
        public List<string> Header { get; } = [];
        public string Title { get; set; } = "";
        public string Month { get; set; } = "";
        public string Period { get; set; } = "";
        public List<Field> Employee { get; } = [];
        public List<Field> Attendance { get; } = [];
        public string AttendanceTitle { get; set; } = "";
        public string EmployeeTitle { get; set; } = "";
        public List<Section> Sections { get; } = [];
        public string NetLabel { get; set; } = "";
        public string Net { get; set; } = "";
        public string NetInWords { get; set; } = "";
        public string PaidTo { get; set; } = "";
        public string EmployerTitle { get; set; } = "";
        public string EmployerCosts { get; set; } = "";
        public string Footer { get; set; } = "";
        public Dictionary<string, string> ColumnHeads { get; } = [];
    }

    /// <summary>One employee's payslip, which is what gets handed to them.</summary>
    public static byte[] Render(IndiaPayslip payslip, ITranslationProvider? translations = null)
    {
        QuestPdfSetup.Apply();

        Slip slip = Build(payslip, translations ?? DefaultTranslationProvider.Instance);
        using var ms = new MemoryStream();

        Document.Create(container => container.Page(page => Compose(page, slip))).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>The payslip's text, one string per row, for tests to read.</summary>
    public static IReadOnlyList<string> Lines(IndiaPayslip payslip)
    {
        Slip slip = Build(payslip, DefaultTranslationProvider.Instance);
        var result = new List<string>();

        result.AddRange(slip.Header);
        result.Add($"{slip.Title} | {slip.Month} | {slip.Period}");
        result.AddRange(slip.Employee.Select(f => $"{f.Label} | {f.Value}"));
        result.AddRange(slip.Attendance.Select(f => $"{f.Label} | {f.Value}"));

        foreach (Section section in slip.Sections)
        {
            result.Add(section.Title);
            result.AddRange(section.Rows.Select(r => string.Join(" | ",
                new[] { r.Label, r.Rate, r.Current, r.Ytd }.Where(s => s.Length > 0))));
            if (section.Note != null)
            {
                result.Add(section.Note);
            }
        }

        result.Add($"{slip.NetLabel} | {slip.Net}");
        result.Add(slip.NetInWords);
        result.Add(slip.PaidTo);
        if (slip.EmployerCosts.Length > 0)
        {
            result.Add(slip.EmployerCosts);
        }

        result.Add(slip.Footer);

        return result;
    }

    private static Slip Build(IndiaPayslip p, ITranslationProvider t)
    {
        var slip = new Slip();

        slip.Header.Add(p.CompanyName);
        slip.Header.AddRange(p.CompanyAddress.Where(line => !string.IsNullOrWhiteSpace(line)));
        slip.Title = t.Translate("PAYSLIP");
        slip.Month = p.PeriodStart.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        slip.Period = string.Format(t.Translate("Wage period {0} to {1} (monthly)"), Date(p.PeriodStart), Date(p.PeriodEnd));

        slip.EmployeeTitle = t.Translate("EMPLOYEE");
        slip.Employee.Add(new Field(t.Translate("Name"), p.EmployeeName));
        slip.Employee.Add(new Field(t.Translate("Designation"), p.Designation));
        slip.Employee.Add(new Field(t.Translate("Father's or spouse's name"), p.FatherOrSpouseName));
        slip.Employee.Add(new Field(t.Translate("Date joined"), p.DateJoined is { } joined ? Date(joined) : ""));
        slip.Employee.Add(new Field(t.Translate("UAN"), p.Uan));
        slip.Employee.Add(new Field(t.Translate("ESI IP no."), p.EsiNumber.Length > 0 ? p.EsiNumber : t.Translate("Not covered")));
        slip.Employee.Add(new Field(t.Translate("PAN"), p.Pan));
        slip.Employee.Add(new Field(t.Translate("Bank"), p.BankAccount));

        slip.AttendanceTitle = t.Translate("ATTENDANCE");
        slip.Attendance.Add(new Field(t.Translate("Days in month"), p.DaysInMonth.ToString(CultureInfo.InvariantCulture)));
        slip.Attendance.Add(new Field(t.Translate("Days paid"), Count(p.DaysPaid)));
        slip.Attendance.Add(new Field(t.Translate("Days without pay"), Count(p.DaysWithoutPay)));
        slip.Attendance.Add(new Field(t.Translate("Overtime hours"), Count(p.OvertimeHours)));

        slip.ColumnHeads["rate"] = t.Translate("Monthly rate");
        slip.ColumnHeads["current"] = t.Translate("This month");
        slip.ColumnHeads["ytd"] = t.Translate("Year to date");

        // Overtime, bonus and other pay that came to nothing this year would only be a row of zeros.
        var earnings = p.Earnings
            .Where(e => e.ThisMonth != 0 || e.YearToDate != 0)
            .Select(e => new Row(e.Name, e.MonthlyRate is { } rate ? Money(rate) : "", Money(e.ThisMonth), Money(e.YearToDate)))
            .ToList();
        earnings.Add(new Row(t.Translate("Gross earnings"), Money(p.Earnings.Sum(e => e.MonthlyRate ?? 0m)), Money(p.GrossPay),
            Money(p.Earnings.Sum(e => e.YearToDate)), Bold: true));
        slip.Sections.Add(new Section(t.Translate("EARNINGS"), earnings));

        var deductions = p.Deductions
            .Select(d => new Row(t.Translate(d.Name), Current: Money(d.ThisMonth), Ytd: Money(d.YearToDate)))
            .ToList();
        deductions.Add(new Row(t.Translate("Total deductions"), Current: Money(p.TotalDeductions),
            Ytd: Money(p.Deductions.Sum(d => d.YearToDate)), Bold: true));
        string? taxNote = p.TaxForYear is { } tax
            ? string.Format(t.Translate(p.NewTaxRegime ? "Tax for {0} (new regime): {1}. Taken so far: {2}." : "Tax for {0} (old regime): {1}. Taken so far: {2}."),
                p.TaxYear, Rupees(tax, 0), Rupees(p.TaxTakenSoFar, 0))
            : null;
        slip.Sections.Add(new Section(t.Translate("DEDUCTIONS"), deductions, taxNote));

        slip.NetLabel = t.Translate("NET PAY");
        slip.Net = Rupees(p.NetPay, 2);
        // Indian payslips print the amount in words in English, whatever language the rest is in.
        slip.NetInWords = IndianNumbers.InWords(p.NetPay);
        slip.PaidTo = p.BankAccount.Length > 0
            ? string.Format(t.Translate("Paid to {0} on {1}"), p.BankAccount, Date(p.PayDate))
            : string.Format(t.Translate("Paid on {0}"), Date(p.PayDate));

        slip.EmployerTitle = t.Translate("PAID BY YOUR EMPLOYER, NOT TAKEN FROM YOUR PAY");
        slip.EmployerCosts = string.Join("  ·  ", p.EmployerCosts.Where(c => c.Amount != 0).Select(c => $"{t.Translate(c.Name)} {Money(c.Amount)}"));

        slip.Footer = string.Format(t.Translate("Wage slip under the Code on Wages, 2019 (Form V). Rates {0}."), p.RateEdition);

        return slip;
    }

    private static void Compose(PageDescriptor page, Slip slip)
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Helvetica"));

        page.Header().Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(slip.Header[0]).FontSize(18).SemiBold();

                    foreach (string text in slip.Header.Skip(1))
                    {
                        left.Item().Text(text);
                    }
                });

                row.ConstantItem(230).AlignRight().Column(right =>
                {
                    right.Item().AlignRight().Text(slip.Title).FontSize(20).SemiBold().FontColor(Colors.Blue.Darken2);
                    right.Item().AlignRight().Text(slip.Month).FontSize(12).FontColor(Colors.Grey.Darken2);
                    right.Item().AlignRight().Text(slip.Period).FontSize(9).FontColor(Colors.Grey.Darken1);
                });
            });
            col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().PaddingVertical(10).Column(col =>
        {
            col.Spacing(16);

            col.Item().Column(e =>
            {
                e.Item().Text(slip.EmployeeTitle).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                e.Item().PaddingTop(4).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(128);
                        columns.RelativeColumn();
                        columns.ConstantColumn(84);
                        columns.RelativeColumn();
                    });

                    for (var i = 0; i < slip.Employee.Count; i++)
                    {
                        Field field = slip.Employee[i];
                        table.Cell().PaddingVertical(2).Text(field.Label).FontColor(Colors.Grey.Darken1);
                        var value = table.Cell().PaddingVertical(2).Text(field.Value);
                        // The employee's name leads the block, the way it does on the other pay statements.
                        if (i == 0)
                        {
                            value.SemiBold();
                        }
                    }
                });
            });

            col.Item().Column(a =>
            {
                a.Item().Text(slip.AttendanceTitle).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                a.Item().PaddingTop(4).Text(text =>
                {
                    for (var i = 0; i < slip.Attendance.Count; i++)
                    {
                        if (i > 0)
                        {
                            text.Span("   ·   ").FontColor(Colors.Grey.Lighten1);
                        }

                        text.Span(slip.Attendance[i].Label + " ").FontColor(Colors.Grey.Darken1);
                        text.Span(slip.Attendance[i].Value).SemiBold();
                    }
                });
            });

            foreach (Section section in slip.Sections)
            {
                col.Item().Column(c =>
                {
                    bool hasRate = section.Rows.Any(r => r.Rate.Length > 0);
                    c.Item().Row(r =>
                    {
                        r.RelativeItem().Text(section.Title).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                        r.ConstantItem(90).AlignRight().Text(hasRate ? slip.ColumnHeads["rate"] : "").FontSize(8).FontColor(Colors.Grey.Darken1);
                        r.ConstantItem(90).AlignRight().Text(slip.ColumnHeads["current"]).FontSize(8).FontColor(Colors.Grey.Darken1);
                        r.ConstantItem(95).AlignRight().Text(slip.ColumnHeads["ytd"]).FontSize(8).FontColor(Colors.Grey.Darken1);
                    });
                    c.Item().PaddingTop(4).Column(rows =>
                    {
                        foreach (Row row in section.Rows)
                        {
                            if (row.Bold)
                            {
                                rows.Item().PaddingTop(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                            }

                            rows.Item().PaddingTop(2).Row(r =>
                            {
                                Cell(r.RelativeItem().Text(row.Label), row.Bold, label: true);
                                Cell(r.ConstantItem(90).AlignRight().Text(row.Rate), row.Bold);
                                Cell(r.ConstantItem(90).AlignRight().Text(row.Current), row.Bold);
                                Cell(r.ConstantItem(95).AlignRight().Text(row.Ytd), row.Bold);
                            });
                        }
                    });

                    if (section.Note != null)
                    {
                        c.Item().PaddingTop(6).Text(section.Note).FontSize(9).FontColor(Colors.Grey.Darken2);
                    }
                });
            }

            col.Item().Background(Colors.Grey.Lighten4).Padding(12).Column(n =>
            {
                n.Item().Row(r =>
                {
                    r.RelativeItem().AlignMiddle().Text(slip.NetLabel).FontSize(12).SemiBold();
                    r.ConstantItem(160).AlignRight().Text(slip.Net).FontSize(14).SemiBold();
                });
                n.Item().PaddingTop(6).Text(slip.NetInWords).FontSize(9).FontColor(Colors.Grey.Darken3);
                n.Item().PaddingTop(2).Text(slip.PaidTo).FontSize(9).FontColor(Colors.Grey.Darken1);
            });

            if (slip.EmployerCosts.Length > 0)
            {
                col.Item().Column(e =>
                {
                    e.Item().Text(slip.EmployerTitle).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                    e.Item().PaddingTop(4).Text(slip.EmployerCosts).FontColor(Colors.Grey.Darken3);
                });
            }
        });

        page.Footer().AlignCenter().Text(slip.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
    }

    private static void Cell(TextBlockDescriptor text, bool bold, bool label = false)
    {
        if (bold)
        {
            text.SemiBold();
        }
        else if (label)
        {
            text.FontColor(Colors.Grey.Darken3);
        }
    }

    private static string Count(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    // Indian payslips print dates day first with hyphens, whatever the computer's own date format is.
    private static string Date(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => MoneyFormat.Number(value, "INR");

    private static string Rupees(decimal value, int decimals) => MoneyFormat.Format(value, "INR", "₹", decimals);
}
