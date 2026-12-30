using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Prints the COIDA Return of Earnings figures for the employer to type into the Compensation Fund's site, which Argo Books doesn't file itself.</summary>
public static class ZaCoidaPdfRenderer
{
    public const string TitleFormat = "Return of Earnings figures {0}";
    public const string EmployerLabel = "Employer";
    public const string CoidaNumberLabel = "COIDA registration number";
    public const string UifReferenceLabel = "UIF reference";
    public const string RegistrationLabel = "Company registration";
    public const string PayeReferenceLabel = "PAYE reference";
    public const string AssessmentYearLabel = "Assessment year";
    public const string PeriodFormat = "{0} to {1}";

    public const string EarningsTitle = "EARNINGS";
    public const string NumberHead = "Number";
    public const string EarningsHead = "Earnings";
    public const string EmployeesCappedFormat = "Employees (earnings capped at R{0} each)";
    public const string DirectorsCappedFormat = "Directors and members (earnings capped at R{0} each)";
    public const string EmployeesRow = "Employees";
    public const string DirectorsRow = "Directors and members";
    public const string TotalRow = "Total";

    public const string HeadcountTitle = "PEOPLE PAID EACH MONTH";
    public const string MonthHead = "Month";

    public const string ProjectionFormat = "Estimated earnings for {0}: R{1}";
    public const string Note = "Enter these figures on CompEasy. Argo Books doesn't file the return.";

    private sealed record Field(string Label, string Value);

    private sealed record Row(string Label, string Number, string Earnings, bool Bold = false);

    private sealed class Sheet
    {
        public string Employer { get; set; } = "";
        public string Title { get; set; } = "";
        public List<Field> Fields { get; } = [];
        public string EarningsTitle { get; set; } = "";
        public (string Number, string Earnings) EarningsHeads { get; set; }
        public List<Row> Earnings { get; } = [];
        public string HeadcountTitle { get; set; } = "";
        public (string Month, string Employees, string Directors) HeadcountHeads { get; set; }
        public List<(string Month, string Employees, string Directors)> Headcount { get; } = [];
        public string Projection { get; set; } = "";
        public string Note { get; set; } = "";
    }

    public static byte[] Render(ZaCoidaReturn figures, CompanyData data, ITranslationProvider t)
    {
        QuestPdfSetup.Apply();

        Sheet sheet = Build(figures, data, t);
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page => Compose(page, sheet))).GeneratePdf(ms);
        return ms.ToArray();
    }

    /// <summary>The figures as the page prints them, one string per row, for tests to read.</summary>
    public static IReadOnlyList<string> Lines(ZaCoidaReturn figures, CompanyData data, ITranslationProvider? t = null)
    {
        Sheet sheet = Build(figures, data, t ?? DefaultTranslationProvider.Instance);
        var result = new List<string> { sheet.Employer, sheet.Title };
        result.AddRange(sheet.Fields.Select(f => $"{f.Label} | {f.Value}"));
        result.Add($"{sheet.EarningsTitle} | {sheet.EarningsHeads.Number} | {sheet.EarningsHeads.Earnings}");
        result.AddRange(sheet.Earnings.Select(r => $"{r.Label} | {r.Number} | {r.Earnings}"));
        result.Add($"{sheet.HeadcountTitle} | {sheet.HeadcountHeads.Month} | {sheet.HeadcountHeads.Employees} | {sheet.HeadcountHeads.Directors}");
        result.AddRange(sheet.Headcount.Select(h => $"{h.Month} | {h.Employees} | {h.Directors}"));
        result.Add(sheet.Projection);
        result.Add(sheet.Note);
        return result;
    }

    private static Sheet Build(ZaCoidaReturn figures, CompanyData data, ITranslationProvider t)
    {
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        DateTime start = ZaTaxYear.Start(figures.AssessmentYear);
        var sheet = new Sheet
        {
            Employer = data.Settings.Company.Name,
            Title = string.Format(t.Translate(TitleFormat), ZaTaxYear.Label(figures.AssessmentYear)),
            EarningsTitle = t.Translate(EarningsTitle),
            EarningsHeads = (t.Translate(NumberHead), t.Translate(EarningsHead)),
            HeadcountTitle = t.Translate(HeadcountTitle),
            HeadcountHeads = (t.Translate(MonthHead), t.Translate(EmployeesRow), t.Translate(DirectorsRow)),
        };

        Add(sheet.Fields, t, CoidaNumberLabel, setup.CoidaNumber);
        Add(sheet.Fields, t, UifReferenceLabel, setup.LabourUifReference);
        Add(sheet.Fields, t, RegistrationLabel, setup.CompanyRegistration);
        Add(sheet.Fields, t, PayeReferenceLabel, setup.PayeReference);
        sheet.Fields.Add(new Field(t.Translate(AssessmentYearLabel),
            string.Format(t.Translate(PeriodFormat), ZaPayslips.Date(start), ZaPayslips.Date(ZaTaxYear.End(figures.AssessmentYear)))));

        // The cap is read from the year's rates edition because the Compensation Fund sets a new maximum every assessment year.
        decimal cap = ZaPayrollRateService.Shared.GetForDate(start)?.Coida.MaximumEarnings ?? 0m;
        string capText = cap == Math.Floor(cap) ? MoneyFormat.Number(cap, "ZAR", 0) : ZaPayslips.Money(cap);
        sheet.Earnings.Add(new Row(
            cap > 0m ? string.Format(t.Translate(EmployeesCappedFormat), capText) : t.Translate(EmployeesRow),
            Count(figures.Employees.Count), ZaPayslips.Money(figures.EmployeesTotal)));
        sheet.Earnings.Add(new Row(
            cap > 0m ? string.Format(t.Translate(DirectorsCappedFormat), capText) : t.Translate(DirectorsRow),
            Count(figures.Directors.Count), ZaPayslips.Money(figures.DirectorsTotal)));
        sheet.Earnings.Add(new Row(t.Translate(TotalRow), Count(figures.Employees.Count + figures.Directors.Count),
            ZaPayslips.Money(figures.EmployeesTotal + figures.DirectorsTotal), Bold: true));

        sheet.Headcount.AddRange(figures.Headcount.Select(h =>
            (h.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture), Count(h.Employees), Count(h.Directors))));

        sheet.Projection = string.Format(t.Translate(ProjectionFormat), ZaTaxYear.Label(figures.AssessmentYear + 1), ZaPayslips.Money(figures.Projection));
        sheet.Note = t.Translate(Note);
        return sheet;
    }

    private static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);

    private static void Add(List<Field> fields, ITranslationProvider t, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            fields.Add(new Field(t.Translate(label), value.Trim()));
        }
    }

    private static void Compose(PageDescriptor page, Sheet sheet)
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Helvetica"));

        page.Header().Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Text(sheet.Employer).FontSize(16).SemiBold();
                row.ConstantItem(260).AlignRight().Text(sheet.Title).FontSize(14).SemiBold().FontColor(Colors.Blue.Darken2);
            });
            col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().Column(col =>
        {
            col.Spacing(16);

            col.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(170);
                    columns.RelativeColumn();
                });

                foreach (Field field in sheet.Fields)
                {
                    table.Cell().PaddingVertical(2).Text(field.Label).FontColor(Colors.Grey.Darken1);
                    table.Cell().PaddingVertical(2).Text(field.Value);
                }
            });

            col.Item().Column(c =>
            {
                c.Item().Row(r =>
                {
                    r.RelativeItem().Text(sheet.EarningsTitle).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                    r.ConstantItem(70).AlignRight().Text(sheet.EarningsHeads.Number).FontSize(8).FontColor(Colors.Grey.Darken1);
                    r.ConstantItem(120).AlignRight().Text(sheet.EarningsHeads.Earnings).FontSize(8).FontColor(Colors.Grey.Darken1);
                });
                foreach (Row row in sheet.Earnings)
                {
                    if (row.Bold)
                    {
                        c.Item().PaddingTop(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                    }

                    c.Item().PaddingTop(3).Row(r =>
                    {
                        var label = r.RelativeItem().Text(row.Label);
                        var number = r.ConstantItem(70).AlignRight().Text(row.Number);
                        var earnings = r.ConstantItem(120).AlignRight().Text(row.Earnings);
                        if (row.Bold)
                        {
                            label.SemiBold();
                            number.SemiBold();
                            earnings.SemiBold();
                        }
                    });
                }
            });

            col.Item().Column(c =>
            {
                c.Item().Row(r =>
                {
                    r.RelativeItem().Text(sheet.HeadcountTitle).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                });
                c.Item().PaddingTop(4).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn();
                        columns.ConstantColumn(100);
                        columns.ConstantColumn(150);
                    });

                    table.Header(header =>
                    {
                        header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten1).Text(sheet.HeadcountHeads.Month).FontSize(8).FontColor(Colors.Grey.Darken1);
                        header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten1).AlignRight().Text(sheet.HeadcountHeads.Employees).FontSize(8).FontColor(Colors.Grey.Darken1);
                        header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten1).AlignRight().Text(sheet.HeadcountHeads.Directors).FontSize(8).FontColor(Colors.Grey.Darken1);
                    });

                    foreach ((string month, string employees, string directors) in sheet.Headcount)
                    {
                        table.Cell().PaddingVertical(1).Text(month);
                        table.Cell().PaddingVertical(1).AlignRight().Text(employees);
                        table.Cell().PaddingVertical(1).AlignRight().Text(directors);
                    }
                });
            });

            col.Item().Text(sheet.Projection).SemiBold();
            col.Item().Background(Colors.Grey.Lighten4).Padding(10).Text(sheet.Note);
        });
    }
}
