using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Prints a leaver's UI-19 with the fields of the Department of Employment and Labour's form and a line for the employer to sign.</summary>
public static class ZaUi19PdfRenderer
{
    public const string Title = "UI-19: Declaration of information of employees (termination)";
    public const string EmployerTitle = "EMPLOYER";
    public const string EmployeeTitle = "EMPLOYEE";
    public const string PayTitle = "PAY IN THE LAST SIX MONTHS";

    public const string EmployerLabel = "Employer";
    public const string TradingNameLabel = "Trading name";
    public const string AddressLabel = "Address";
    public const string UifReferenceLabel = "UIF reference";
    public const string PayeReferenceLabel = "PAYE reference";
    public const string RegistrationLabel = "Company registration";
    public const string EmailLabel = "Email";
    public const string PhoneLabel = "Phone";

    public const string SurnameLabel = "Surname";
    public const string FirstNamesLabel = "First names";
    public const string InitialsLabel = "Initials";
    public const string IdNumberLabel = "ID number";
    public const string OtherNumberLabel = "Passport or permit number";
    public const string StartedLabel = "Started";
    public const string LastDayLabel = "Last day";
    public const string ReasonLabel = "Reason for leaving";
    public const string MonthlyRemunerationLabel = "Monthly remuneration";
    public const string HoursLabel = "Hours worked a month";
    public const string ContributedLabel = "UIF contributed";
    public const string NoContributionLabel = "Reason for not contributing";
    public const string Yes = "Yes";
    public const string No = "No";

    public const string MonthHead = "Month";
    public const string RemunerationHead = "Remuneration";
    public const string HoursHead = "Hours";

    public const string Declaration = "I declare that the information on this form is true and correct.";
    public const string SignatureLabel = "Signature";
    public const string NameLabel = "Name";
    public const string PositionLabel = "Position";
    public const string DateLabel = "Date";
    public const string Footer = "Give the employee a copy. They need it to claim from the UIF.";

    private sealed record Field(string Label, string Value);

    private sealed class Sheet
    {
        public string Title { get; set; } = "";
        public List<(string Title, List<Field> Fields)> Sections { get; } = [];
        public string PayTitle { get; set; } = "";
        public (string Month, string Remuneration, string Hours) PayHeads { get; set; }
        public List<(string Month, string Remuneration, string Hours)> Pay { get; } = [];
        public string Declaration { get; set; } = "";
        public List<Field> Signature { get; } = [];
        public string Footer { get; set; } = "";
    }

    public static byte[] Render(ZaUi19 form, ITranslationProvider t)
    {
        QuestPdfSetup.Apply();

        Sheet sheet = Build(form, t);
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page => Compose(page, sheet))).GeneratePdf(ms);
        return ms.ToArray();
    }

    /// <summary>The form's text as the page prints it, one string per row, for tests to read.</summary>
    public static IReadOnlyList<string> Lines(ZaUi19 form, ITranslationProvider? t = null)
    {
        Sheet sheet = Build(form, t ?? DefaultTranslationProvider.Instance);
        var result = new List<string> { sheet.Title };
        foreach ((string title, List<Field> fields) in sheet.Sections)
        {
            result.Add(title);
            result.AddRange(fields.Select(f => $"{f.Label} | {f.Value}"));
        }

        result.Add(sheet.PayTitle);
        result.Add($"{sheet.PayHeads.Month} | {sheet.PayHeads.Remuneration} | {sheet.PayHeads.Hours}");
        result.AddRange(sheet.Pay.Select(p => $"{p.Month} | {p.Remuneration} | {p.Hours}"));
        result.Add(sheet.Declaration);
        result.AddRange(sheet.Signature.Select(f => $"{f.Label} | {f.Value}"));
        result.Add(sheet.Footer);
        return result;
    }

    private static Sheet Build(ZaUi19 f, ITranslationProvider t)
    {
        var sheet = new Sheet { Title = t.Translate(Title) };

        var employer = new List<Field> { new(t.Translate(EmployerLabel), f.EmployerName) };
        Add(employer, t, TradingNameLabel, f.TradingName);
        Add(employer, t, AddressLabel, f.EmployerAddress);
        Add(employer, t, UifReferenceLabel, f.UifReference);
        Add(employer, t, PayeReferenceLabel, f.PayeReference);
        Add(employer, t, RegistrationLabel, f.CompanyRegistration);
        Add(employer, t, EmailLabel, f.Email);
        Add(employer, t, PhoneLabel, f.Phone);
        sheet.Sections.Add((t.Translate(EmployerTitle), employer));

        var employee = new List<Field>
        {
            new(t.Translate(SurnameLabel), f.Surname),
            new(t.Translate(FirstNamesLabel), f.FirstNames),
            new(t.Translate(InitialsLabel), f.Initials),
        };
        Add(employee, t, IdNumberLabel, f.IdNumber);
        Add(employee, t, OtherNumberLabel, f.OtherNumber);
        Add(employee, t, StartedLabel, f.StartDate is { } start ? ZaPayslips.Date(start) : null);
        Add(employee, t, LastDayLabel, f.LastDay is { } last ? ZaPayslips.Date(last) : null);
        if (f.ReasonCode != null)
        {
            Add(employee, t, ReasonLabel, ZaUi19.ReasonName(f.ReasonCode) is { } reason ? t.Translate(reason) : f.ReasonCode);
        }

        employee.Add(new Field(t.Translate(MonthlyRemunerationLabel), ZaPayslips.Rand(f.MonthlyRemuneration)));
        employee.Add(new Field(t.Translate(HoursLabel), ZaPayslips.Hours(f.HoursPerMonth)));
        employee.Add(new Field(t.Translate(ContributedLabel), t.Translate(f.Contributor ? Yes : No)));
        if (!f.Contributor && f.NoContributionReason != null)
        {
            Add(employee, t, NoContributionLabel, ZaUi19.NoContributionName(f.NoContributionReason) is { } why ? t.Translate(why) : f.NoContributionReason);
        }

        sheet.Sections.Add((t.Translate(EmployeeTitle), employee));

        sheet.PayTitle = t.Translate(PayTitle);
        sheet.PayHeads = (t.Translate(MonthHead), t.Translate(RemunerationHead), t.Translate(HoursHead));
        sheet.Pay.AddRange(f.Months.Select(m => (m.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture), ZaPayslips.Money(m.Remuneration), ZaPayslips.Hours(m.Hours))));

        sheet.Declaration = t.Translate(Declaration);
        sheet.Signature.Add(new Field(t.Translate(SignatureLabel), ""));
        sheet.Signature.Add(new Field(t.Translate(NameLabel), f.ContactName ?? ""));
        sheet.Signature.Add(new Field(t.Translate(PositionLabel), f.ContactPosition ?? ""));
        sheet.Signature.Add(new Field(t.Translate(DateLabel), ""));
        sheet.Footer = t.Translate(Footer);
        return sheet;
    }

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
            col.Item().Text(sheet.Title).FontSize(14).SemiBold();
            col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().Column(col =>
        {
            col.Spacing(14);

            foreach ((string title, List<Field> fields) in sheet.Sections)
            {
                col.Item().Column(c =>
                {
                    c.Item().Text(title).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                    c.Item().PaddingTop(4).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(170);
                            columns.RelativeColumn();
                        });

                        foreach (Field field in fields)
                        {
                            table.Cell().PaddingVertical(2).Text(field.Label).FontColor(Colors.Grey.Darken1);
                            table.Cell().PaddingVertical(2).Text(field.Value);
                        }
                    });
                });
            }

            col.Item().Column(c =>
            {
                c.Item().Text(sheet.PayTitle).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                c.Item().PaddingTop(4).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn();
                        columns.ConstantColumn(120);
                        columns.ConstantColumn(90);
                    });

                    table.Header(header =>
                    {
                        header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten1).Text(sheet.PayHeads.Month).FontSize(8).FontColor(Colors.Grey.Darken1);
                        header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten1).AlignRight().Text(sheet.PayHeads.Remuneration).FontSize(8).FontColor(Colors.Grey.Darken1);
                        header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten1).AlignRight().Text(sheet.PayHeads.Hours).FontSize(8).FontColor(Colors.Grey.Darken1);
                    });

                    foreach ((string month, string remuneration, string hours) in sheet.Pay)
                    {
                        table.Cell().PaddingVertical(2).Text(month);
                        table.Cell().PaddingVertical(2).AlignRight().Text(remuneration);
                        table.Cell().PaddingVertical(2).AlignRight().Text(hours);
                    }
                });
            });

            col.Item().PaddingTop(10).Text(sheet.Declaration);
            foreach (Field field in sheet.Signature)
            {
                col.Item().PaddingTop(6).Row(r =>
                {
                    r.ConstantItem(90).AlignBottom().Text(field.Label).FontColor(Colors.Grey.Darken1);
                    r.RelativeItem().BorderBottom(1).BorderColor(Colors.Grey.Darken1).PaddingBottom(2).Text(field.Value);
                });
            }
        });

        page.Footer().AlignCenter().Text(sheet.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
    }
}
