using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Renders South African payslips to a PDF, one page each, laid out like the Indian payslip.</summary>
public static class ZaPayslipPdfRenderer
{
    public const string Title = "PAYSLIP";
    public const string PeriodFormat = "Pay period {0} to {1}";
    public const string PaidOnFormat = "Paid on {0}";
    public const string EmployeeTitle = "EMPLOYEE";
    public const string NameLabel = "Name";
    public const string JobTitleLabel = "Job title";
    public const string EmployeeNumberLabel = "Employee number";
    public const string EarningsTitle = "EARNINGS";
    public const string HoursHead = "Hours";
    public const string RateHead = "Rate";
    public const string AmountHead = "Amount";
    public const string GrossPay = "Gross pay";
    public const string DeductionsTitle = "DEDUCTIONS";
    public const string TotalDeductions = "Total deductions";
    public const string NetPay = "NET PAY";
    public const string TotalPaid = "Total paid";
    public const string OrdinaryRateFormat = "Ordinary rate R{0} an hour";
    public const string OvertimeRateFormat = "Overtime rate R{0} an hour";
    public const string EmployerPaidFormat = "The company also paid: {0}";
    public const string TaxableBenefitsFormat = "Taxable benefits: {0}";
    public const string LeaveFormat = "Annual leave: {0} days unused";
    public const string YearToDateFormat = "Tax year to date: gross {0} · PAYE {1} · UIF {2}";
    public const string Footer = "Payslip under section 33 of the Basic Conditions of Employment Act. Rates {0}.";

    private const string Separator = " · ";

    private sealed record Row(string Label, string Hours = "", string Rate = "", string Amount = "", bool Bold = false);

    private sealed record Field(string Label, string Value);

    private sealed class Slip
    {
        public List<string> Header { get; } = [];
        public string Title { get; set; } = "";
        public string Period { get; set; } = "";
        public string Paid { get; set; } = "";
        public string EmployeeTitle { get; set; } = "";
        public List<Field> Employee { get; } = [];
        public string EarningsTitle { get; set; } = "";
        public string DeductionsTitle { get; set; } = "";
        public List<Row> Earnings { get; } = [];
        public List<Row> Deductions { get; } = [];
        public string HoursHead { get; set; } = "";
        public string RateHead { get; set; } = "";
        public string AmountHead { get; set; } = "";
        public List<Row> Net { get; } = [];
        public List<string> Information { get; } = [];
        public string Footer { get; set; } = "";
    }

    /// <summary>One page for each payslip, in the order given.</summary>
    public static byte[] Render(IReadOnlyList<ZaPayslip> payslips, ITranslationProvider t)
    {
        QuestPdfSetup.Apply();

        List<Slip> slips = payslips.Select(p => Build(p, t)).ToList();
        using var ms = new MemoryStream();
        Document.Create(container =>
        {
            foreach (Slip slip in slips)
            {
                container.Page(page => Compose(page, slip));
            }
        }).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>The payslip's text as the page prints it, one string per row, for tests to read.</summary>
    public static IReadOnlyList<string> Lines(ZaPayslip payslip, ITranslationProvider? t = null)
    {
        Slip slip = Build(payslip, t ?? DefaultTranslationProvider.Instance);
        var result = new List<string>();
        result.AddRange(slip.Header);
        result.Add($"{slip.Title} | {slip.Period} | {slip.Paid}");
        result.Add(slip.EmployeeTitle);
        result.AddRange(slip.Employee.Select(f => $"{f.Label} | {f.Value}"));
        result.Add($"{slip.EarningsTitle} | {slip.HoursHead} | {slip.RateHead} | {slip.AmountHead}");
        result.AddRange(slip.Earnings.Select(RowText));
        result.Add($"{slip.DeductionsTitle} | {slip.AmountHead}");
        result.AddRange(slip.Deductions.Select(RowText));
        result.AddRange(slip.Net.Select(RowText));
        result.AddRange(slip.Information);
        result.Add(slip.Footer);
        return result;
    }

    private static string RowText(Row row) =>
        string.Join(" | ", new[] { row.Label, row.Hours, row.Rate, row.Amount }.Where(s => s.Length > 0));

    private static Slip Build(ZaPayslip p, ITranslationProvider t)
    {
        var slip = new Slip();
        slip.Header.Add(p.EmployerName);
        if (p.EmployerAddress.Length > 0)
        {
            slip.Header.Add(p.EmployerAddress);
        }

        slip.Title = t.Translate(Title);
        slip.Period = string.Format(t.Translate(PeriodFormat), ZaPayslips.Date(p.PeriodStart), ZaPayslips.Date(p.PeriodEnd));
        slip.Paid = string.Format(t.Translate(PaidOnFormat), ZaPayslips.Date(p.PayDate));

        slip.EmployeeTitle = t.Translate(EmployeeTitle);
        slip.Employee.Add(new Field(t.Translate(NameLabel), p.EmployeeName));
        slip.Employee.Add(new Field(t.Translate(JobTitleLabel), p.JobTitle));
        slip.Employee.Add(new Field(t.Translate(EmployeeNumberLabel), p.EmployeeNumber));

        slip.EarningsTitle = t.Translate(EarningsTitle);
        slip.DeductionsTitle = t.Translate(DeductionsTitle);
        slip.HoursHead = t.Translate(HoursHead);
        slip.RateHead = t.Translate(RateHead);
        slip.AmountHead = t.Translate(AmountHead);

        // Hours and the rate print only for pay worked out from them, so a salary row shows its amount alone.
        slip.Earnings.AddRange(p.Earnings.Select(e => new Row(
            t.Translate(e.Name),
            e.Hours != 0m ? ZaPayslips.Hours(e.Hours) : "",
            e.Hours != 0m && e.Rate != 0m ? ZaPayslips.Money(e.Rate) : "",
            ZaPayslips.Money(e.Amount))));
        slip.Earnings.Add(new Row(t.Translate(GrossPay), Amount: ZaPayslips.Money(p.GrossPay), Bold: true));

        slip.Deductions.AddRange(p.Deductions.Select(d => new Row(t.Translate(d.Name), Amount: ZaPayslips.Money(d.Amount))));
        slip.Deductions.Add(new Row(t.Translate(TotalDeductions), Amount: ZaPayslips.Money(p.TotalDeductions), Bold: true));

        slip.Net.Add(new Row(t.Translate(NetPay), Amount: ZaPayslips.Rand(p.NetPay), Bold: true));
        if (p.KilometrePay != 0m)
        {
            slip.Net.Add(new Row(t.Translate(ZaPayItemNames.KilometrePay), Amount: ZaPayslips.Rand(p.KilometrePay)));
            slip.Net.Add(new Row(t.Translate(TotalPaid), Amount: ZaPayslips.Rand(p.NetPay + p.KilometrePay), Bold: true));
        }

        slip.Information.Add(string.Join(Separator,
            string.Format(t.Translate(OrdinaryRateFormat), ZaPayslips.Money(p.OrdinaryRate)),
            string.Format(t.Translate(OvertimeRateFormat), ZaPayslips.Money(p.OvertimeRate))));
        slip.Information.Add(string.Join(Separator,
            $"{t.Translate(ZaPayslips.OrdinaryHours)} {ZaPayslips.Hours(p.OrdinaryHours)}",
            $"{t.Translate(ZaPayslips.OvertimeHours)} {ZaPayslips.Hours(p.OvertimeHours)}",
            $"{t.Translate(ZaPayslips.SundayHours)} {ZaPayslips.Hours(p.SundayHours)}",
            $"{t.Translate(ZaPayslips.HolidayHours)} {ZaPayslips.Hours(p.HolidayHours)}"));
        if (p.EmployerContributions.Count > 0)
        {
            slip.Information.Add(string.Format(t.Translate(EmployerPaidFormat), Amounts(p.EmployerContributions, t)));
        }

        if (p.TaxableBenefits.Count > 0)
        {
            slip.Information.Add(string.Format(t.Translate(TaxableBenefitsFormat), Amounts(p.TaxableBenefits, t)));
        }

        slip.Information.Add(string.Format(t.Translate(LeaveFormat), ZaPayslips.Hours(p.LeaveBalance)));
        slip.Information.Add(string.Format(t.Translate(YearToDateFormat),
            ZaPayslips.Money(p.YearGross), ZaPayslips.Money(p.YearPaye), ZaPayslips.Money(p.YearUif)));

        slip.Footer = string.Format(t.Translate(Footer), p.RateEdition);
        return slip;
    }

    private static string Amounts(IEnumerable<ZaPayslipAmount> amounts, ITranslationProvider t) =>
        string.Join(Separator, amounts.Select(a => $"{t.Translate(a.Name)} {ZaPayslips.Money(a.Amount)}"));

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
                    right.Item().AlignRight().Text(slip.Period).FontSize(9).FontColor(Colors.Grey.Darken2);
                    right.Item().AlignRight().Text(slip.Paid).FontSize(9).FontColor(Colors.Grey.Darken1);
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
                    });

                    for (var i = 0; i < slip.Employee.Count; i++)
                    {
                        table.Cell().PaddingVertical(2).Text(slip.Employee[i].Label).FontColor(Colors.Grey.Darken1);
                        var value = table.Cell().PaddingVertical(2).Text(slip.Employee[i].Value);
                        // The employee's name leads the block, the way it does on the other pay statements.
                        if (i == 0)
                        {
                            value.SemiBold();
                        }
                    }
                });
            });

            col.Item().Column(c => Section(c, slip.EarningsTitle, slip.Earnings, slip.HoursHead, slip.RateHead, slip.AmountHead));
            col.Item().Column(c => Section(c, slip.DeductionsTitle, slip.Deductions, "", "", slip.AmountHead));

            col.Item().Background(Colors.Grey.Lighten4).Padding(12).Column(n =>
            {
                for (var i = 0; i < slip.Net.Count; i++)
                {
                    Row row = slip.Net[i];
                    n.Item().PaddingTop(i == 0 ? 0 : 4).Row(r =>
                    {
                        var label = r.RelativeItem().AlignMiddle().Text(row.Label);
                        var amount = r.ConstantItem(160).AlignRight().Text(row.Amount);
                        if (i == 0)
                        {
                            label.FontSize(12).SemiBold();
                            amount.FontSize(14).SemiBold();
                        }
                        else if (row.Bold)
                        {
                            label.SemiBold();
                            amount.SemiBold();
                        }
                    });
                }
            });

            col.Item().Column(info =>
            {
                foreach (string line in slip.Information)
                {
                    info.Item().PaddingTop(3).Text(line).FontSize(9).FontColor(Colors.Grey.Darken3);
                }
            });
        });

        page.Footer().AlignCenter().Text(slip.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
    }

    private static void Section(ColumnDescriptor c, string title, List<Row> rows, string hoursHead, string rateHead, string amountHead)
    {
        c.Item().Row(r =>
        {
            r.RelativeItem().Text(title).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
            r.ConstantItem(70).AlignRight().Text(hoursHead).FontSize(8).FontColor(Colors.Grey.Darken1);
            r.ConstantItem(80).AlignRight().Text(rateHead).FontSize(8).FontColor(Colors.Grey.Darken1);
            r.ConstantItem(95).AlignRight().Text(amountHead).FontSize(8).FontColor(Colors.Grey.Darken1);
        });
        c.Item().PaddingTop(4).Column(list =>
        {
            foreach (Row row in rows)
            {
                if (row.Bold)
                {
                    list.Item().PaddingTop(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                }

                list.Item().PaddingTop(2).Row(r =>
                {
                    var label = r.RelativeItem().Text(row.Label);
                    r.ConstantItem(70).AlignRight().Text(row.Hours);
                    r.ConstantItem(80).AlignRight().Text(row.Rate);
                    var amount = r.ConstantItem(95).AlignRight().Text(row.Amount);
                    if (row.Bold)
                    {
                        label.SemiBold();
                        amount.SemiBold();
                    }
                    else
                    {
                        label.FontColor(Colors.Grey.Darken3);
                    }
                });
            }
        });
    }
}
