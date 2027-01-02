using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Renders a full and final settlement statement to a PDF, laid out like the Indian payslip.</summary>
public static class IndiaSettlementPdfRenderer
{
    private sealed record Row(string Label, string Amount, bool Bold = false);

    private sealed record Section(string Title, List<Row> Rows);

    private sealed record Field(string Label, string Value);

    private sealed class Sheet
    {
        public List<string> Header { get; } = [];
        public string Title { get; set; } = "";
        public string Subtitle { get; set; } = "";
        public string EmployeeTitle { get; set; } = "";
        public List<Field> Employee { get; } = [];
        public List<Section> Sections { get; } = [];
        public List<string> Notes { get; } = [];
        public string NetLabel { get; set; } = "";
        public string Net { get; set; } = "";
        public string NetInWords { get; set; } = "";
        public string PaidTo { get; set; } = "";
        public string Footer { get; set; } = "";
        public string AmountHead { get; set; } = "";
    }

    public static byte[] Render(IndiaSettlementStatement statement, ITranslationProvider? translations = null)
    {
        QuestPdfSetup.Apply();

        Sheet sheet = Build(statement, translations ?? DefaultTranslationProvider.Instance);
        using var ms = new MemoryStream();

        Document.Create(container => container.Page(page => Compose(page, sheet))).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>A pay run line's document: the settlement statement for a final settlement, the payslip for any other line.</summary>
    public static byte[] RenderFor(CompanyData data, PayRun run, PayRunLine line, ITranslationProvider? translations = null) =>
        line.India?.Settlement != null
            ? Render(IndiaSettlementStatements.For(data, run, line), translations)
            : IndiaPayslipPdfRenderer.Render(IndiaPayslips.For(data, run, line), translations);

    /// <summary>The statement's text, one string per row, for tests to read.</summary>
    public static IReadOnlyList<string> Lines(IndiaSettlementStatement statement)
    {
        Sheet sheet = Build(statement, DefaultTranslationProvider.Instance);
        var result = new List<string>();
        result.AddRange(sheet.Header);
        result.Add($"{sheet.Title} | {sheet.Subtitle}");
        result.AddRange(sheet.Employee.Select(f => $"{f.Label} | {f.Value}"));
        foreach (Section section in sheet.Sections)
        {
            result.Add(section.Title);
            result.AddRange(section.Rows.Select(r => $"{r.Label} | {r.Amount}"));
        }

        result.AddRange(sheet.Notes);
        result.Add($"{sheet.NetLabel} | {sheet.Net}");
        result.Add(sheet.NetInWords);
        result.Add(sheet.PaidTo);
        result.Add(sheet.Footer);
        return result;
    }

    private static Sheet Build(IndiaSettlementStatement s, ITranslationProvider t)
    {
        var sheet = new Sheet();
        IndiaSettlement settlement = s.Settlement;
        sheet.Header.Add(s.CompanyName);
        sheet.Header.AddRange(s.CompanyAddress);
        sheet.Title = settlement.GratuityOnly ? t.Translate("GRATUITY") : t.Translate("FULL AND FINAL SETTLEMENT");
        sheet.Subtitle = string.Format(t.Translate("Last working day {0}"), Date(settlement.LastWorkingDay));
        sheet.AmountHead = t.Translate("Amount");

        sheet.EmployeeTitle = t.Translate("EMPLOYEE");
        sheet.Employee.Add(new Field(t.Translate("Name"), s.EmployeeName));
        sheet.Employee.Add(new Field(t.Translate("Designation"), s.Designation));
        sheet.Employee.Add(new Field(t.Translate("Date joined"), s.DateJoined is { } joined ? Date(joined) : ""));
        sheet.Employee.Add(new Field(t.Translate("Reason for leaving"), t.Translate(ReasonName(settlement.Reason))));
        sheet.Employee.Add(new Field(t.Translate("Service"), IndiaSettlementStatements.ServiceText(t, settlement.ServiceYears, settlement.ServiceMonths)));
        sheet.Employee.Add(new Field(t.Translate("UAN"), s.Uan));
        sheet.Employee.Add(new Field(t.Translate("PAN"), s.Pan));
        sheet.Employee.Add(new Field(t.Translate("Bank"), s.BankAccount));

        var earnings = s.Earnings.Select(r => new Row(r.Label(t), Money(r.Amount))).ToList();
        earnings.Add(new Row(t.Translate("Gross earnings"), Money(s.Gross), Bold: true));
        sheet.Sections.Add(new Section(t.Translate("EARNINGS"), earnings));

        var deductions = s.Deductions.Concat(s.Recoveries).Select(r => new Row(r.Label(t), Money(r.Amount))).ToList();
        deductions.Add(new Row(t.Translate("Total deductions"), Money(s.TotalDeductions), Bold: true));
        sheet.Sections.Add(new Section(t.Translate("DEDUCTIONS"), deductions));

        var taxFree = new List<string>();
        if (s.GratuityTaxFree > 0m)
            taxFree.Add(string.Format(t.Translate("gratuity {0}"), Rupees(s.GratuityTaxFree)));
        if (s.LeaveTaxFree > 0m)
            taxFree.Add(string.Format(t.Translate("leave not taken {0}"), Rupees(s.LeaveTaxFree)));
        if (s.RetrenchmentTaxFree > 0m)
            taxFree.Add(string.Format(t.Translate("retrenchment compensation {0}"), Rupees(s.RetrenchmentTaxFree)));
        if (taxFree.Count > 0)
            sheet.Notes.Add(string.Format(t.Translate("Free of income tax: {0}."), string.Join(", ", taxFree)));

        sheet.NetLabel = t.Translate("NET PAY");
        sheet.Net = MoneyFormat.Format(s.NetPay, "INR", "₹", 2);
        // Indian pay documents print the amount in words in English, whatever language the rest is in.
        sheet.NetInWords = IndianNumbers.InWords(s.NetPay);
        sheet.PaidTo = s.BankAccount.Length > 0
            ? string.Format(t.Translate("Paid to {0} on {1}"), s.BankAccount, Date(s.PayDate))
            : string.Format(t.Translate("Paid on {0}"), Date(s.PayDate));
        sheet.Footer = string.Format(t.Translate("Full and final settlement under the Code on Wages, 2019 and the Code on Social Security, 2020. Rates {0}."), s.RateEdition);
        return sheet;
    }

    /// <summary>The reason for leaving as the window's list names it.</summary>
    public static string ReasonName(IndiaLeavingReason reason) => reason switch
    {
        IndiaLeavingReason.Dismissed => "Dismissed",
        IndiaLeavingReason.Retrenched => "Retrenched",
        IndiaLeavingReason.Retired => "Retired",
        IndiaLeavingReason.ContractEnded => "Contract ended",
        IndiaLeavingReason.Death => "Death",
        IndiaLeavingReason.Disablement => "Permanent disablement",
        _ => "Resigned",
    };

    private static void Compose(PageDescriptor page, Sheet sheet)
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
                    left.Item().Text(sheet.Header[0]).FontSize(18).SemiBold();
                    foreach (string text in sheet.Header.Skip(1))
                    {
                        left.Item().Text(text);
                    }
                });

                row.ConstantItem(260).AlignRight().Column(right =>
                {
                    right.Item().AlignRight().Text(sheet.Title).FontSize(16).SemiBold().FontColor(Colors.Blue.Darken2);
                    right.Item().AlignRight().Text(sheet.Subtitle).FontSize(10).FontColor(Colors.Grey.Darken2);
                });
            });
            col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().PaddingVertical(10).Column(col =>
        {
            col.Spacing(16);

            col.Item().Column(e =>
            {
                e.Item().Text(sheet.EmployeeTitle).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                e.Item().PaddingTop(4).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(128);
                        columns.RelativeColumn();
                        columns.ConstantColumn(110);
                        columns.RelativeColumn();
                    });

                    for (var i = 0; i < sheet.Employee.Count; i++)
                    {
                        Field field = sheet.Employee[i];
                        table.Cell().PaddingVertical(2).Text(field.Label).FontColor(Colors.Grey.Darken1);
                        var value = table.Cell().PaddingVertical(2).Text(field.Value);
                        if (i == 0)
                        {
                            value.SemiBold();
                        }
                    }
                });
            });

            foreach (Section section in sheet.Sections)
            {
                col.Item().Column(c =>
                {
                    c.Item().Row(r =>
                    {
                        r.RelativeItem().Text(section.Title).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                        r.ConstantItem(110).AlignRight().Text(sheet.AmountHead).FontSize(8).FontColor(Colors.Grey.Darken1);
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
                                var label = r.RelativeItem().Text(row.Label);
                                var amount = r.ConstantItem(110).AlignRight().Text(row.Amount);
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
                });
            }

            foreach (string note in sheet.Notes)
            {
                col.Item().Text(note).FontSize(9).FontColor(Colors.Grey.Darken2);
            }

            col.Item().Background(Colors.Grey.Lighten4).Padding(12).Column(n =>
            {
                n.Item().Row(r =>
                {
                    r.RelativeItem().AlignMiddle().Text(sheet.NetLabel).FontSize(12).SemiBold();
                    r.ConstantItem(160).AlignRight().Text(sheet.Net).FontSize(14).SemiBold();
                });
                n.Item().PaddingTop(6).Text(sheet.NetInWords).FontSize(9).FontColor(Colors.Grey.Darken3);
                n.Item().PaddingTop(2).Text(sheet.PaidTo).FontSize(9).FontColor(Colors.Grey.Darken1);
            });
        });

        page.Footer().AlignCenter().Text(sheet.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
    }

    // Indian pay documents print dates day first with hyphens, whatever the computer's own date format is.
    private static string Date(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => MoneyFormat.Number(value, "INR");

    private static string Rupees(decimal value) => MoneyFormat.Format(value, "INR", "₹", 0);
}
