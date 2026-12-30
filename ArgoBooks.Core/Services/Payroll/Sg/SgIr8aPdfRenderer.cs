using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll.Sg;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Renders each employee's Form IR8A for a year, one A4 page each, laid out as IRAS's YA form numbers its boxes.</summary>
public static class SgIr8aPdfRenderer
{
    /// <param name="rows">The employees' figures; they are rounded to whole dollars here as IRAS takes them.</param>
    /// <param name="declaredOn">The declaration's date; today when not given.</param>
    public static byte[] Render(CompanyData data, IReadOnlyList<SgIr8aFigures> rows, int year, ITranslationProvider? t = null, DateTime? declaredOn = null)
    {
        ITranslationProvider translations = t ?? DefaultTranslationProvider.Instance;
        return SgFormPdf.Render(rows.Select(row => Form(data, row, year, translations, declaredOn ?? DateTime.Today)).ToList());
    }

    /// <summary>One employee's form as text, one string per row with its parts joined by " | ", for tests to read.</summary>
    public static IReadOnlyList<string> Lines(CompanyData data, SgIr8aFigures row, int year, ITranslationProvider? t = null, DateTime? declaredOn = null) =>
        SgFormPdf.Lines(Form(data, row, year, t ?? DefaultTranslationProvider.Instance, declaredOn ?? DateTime.Today));

    private static SgForm Form(CompanyData data, SgIr8aFigures figures, int year, ITranslationProvider t, DateTime declaredOn)
    {
        SgIr8aFigures r = figures.Rounded();
        SgPayrollSetup setup = data.Settings.Company.SgPayroll ?? new SgPayrollSetup();

        var fields = new List<SgFormField>
        {
            new(t.Translate("Employer's tax ref. no. or UEN"), setup.Uen.Trim()),
            new(t.Translate("Employee's tax ref. no."), SgFormPdf.TaxReference(r.IdType, r.IdNumber, t)),
            new(t.Translate("Full name as on NRIC, FIN or passport"), r.Name),
            new(t.Translate("Date of birth"), SgFormPdf.Date(r.DateOfBirth)),
            new(t.Translate("Sex"), r.Sex == SgSex.Female ? t.Translate("Female") : t.Translate("Male")),
            new(t.Translate("Residential address"), r.PostalCode.Length > 0 ? $"{r.Address}, Singapore {r.PostalCode}" : r.Address),
            new(t.Translate("Designation"), r.Designation),
            new(t.Translate("Bank the salary is paid into"), r.BankName),
            new(t.Translate("Date of commencement"), SgFormPdf.Date(r.Commencement)),
            new(t.Translate("Date of cessation"), SgFormPdf.Date(r.Cessation)),
        };

        decimal others = r.Allowances + r.Commission + r.LumpSum + r.Pension + r.ExcessCpf + r.BenefitsInKind;
        var income = new List<SgFormRow>
        {
            new("a)", t.Translate("Gross salary, fees, leave pay, wages and overtime pay"), Dollars(r.Salary)),
            new("b)", string.Format(t.Translate("Bonus (non-contractual bonus paid in {0} and contractual bonus)"), year), Dollars(r.Bonus)),
            new("c)", t.Translate("Director's fees"), Dollars(r.DirectorFees)),
            new("d1", t.Translate("Allowances"), Dollars(r.Allowances)),
            new("d2", t.Translate("Gross commission"), Dollars(r.Commission)),
            new("d3", t.Translate("Lump sum payment: gratuity, notice pay or ex-gratia payment"), Dollars(r.LumpSum)),
            new("d3", t.Translate("Compensation for loss of office, which is not in the total"), Dollars(r.LossOfOffice)),
            new("d4", t.Translate("Pension or retirement benefits accrued from 1993, other than CPF benefits"), Dollars(r.Pension)),
            new("d5", t.Translate("Contributions by the employer to a pension or provident fund outside Singapore"), Dollars(0m)),
            new("d6", t.Translate("Excess or voluntary CPF contribution by the employer, less any amount refunded"), Dollars(r.ExcessCpf)),
            new("d7", t.Translate("Gains or profits from share options and other gains under section 10(1)(b)"), Dollars(0m)),
            new("d8", t.Translate("Value of benefits-in-kind (Appendix 8A)"), Dollars(r.BenefitsInKind)),
            new("", t.Translate("Total of items d1 to d8"), Dollars(others), Bold: true),
            new("e)", t.Translate("Remission, overseas posting or exempt income"), t.Translate("None")),
            new("f)", t.Translate("Employee's income tax borne by the employer"), t.Translate("No")),
        };

        var deductions = new List<SgFormRow>
        {
            new("", t.Translate("Employee's compulsory CPF contribution, less any amount refunded"), Dollars(r.EmployeeCpf)),
            new("", t.Translate("Donations deducted from salary for Yayasan Mendaki Fund, Community Chest, SINDA, CDAC or ECF"), Dollars(r.Donations)),
            new("", t.Translate("Contributions deducted from salary to the Mosque Building Fund"), Dollars(r.MosqueBuildingFund)),
            new("", t.Translate("Life insurance premiums deducted from salary"), Dollars(0m)),
        };

        return new SgForm(
            data.Settings.Company.Name,
            t.Translate("Form IR8A"),
            [
                string.Format(t.Translate("Year of Assessment {0}"), year + 1),
                string.Format(t.Translate("Return of employee's remuneration for the year ended {0}"), SgFormPdf.LongDate(new DateTime(year, 12, 31))),
            ],
            fields,
            [
                new SgFormSection(t.Translate("INCOME"), income),
                new SgFormSection(t.Translate("DEDUCTIONS"), deductions),
                SgFormPdf.Declaration(data, setup, declaredOn, t),
            ],
            t.Translate("Computer-printed form, so a signature is optional. Do not send it to IRAS unless IRAS asks for it."));
    }

    // IRAS takes every IR8A amount in whole dollars.
    private static string Dollars(decimal value) => MoneyFormat.Number(value, "SGD", 0);
}

/// <param name="Number">The form's own number for the line, such as "d1" or "2c"; blank for a line without one.</param>
internal sealed record SgFormRow(string Number, string Label, string Value, bool Bold = false);

/// <param name="TextValues">The values are words, such as names and addresses, set left in a wide column rather than right like amounts.</param>
internal sealed record SgFormSection(string Title, IReadOnlyList<SgFormRow> Rows, bool TextValues = false);

internal sealed record SgFormField(string Label, string Value);

/// <summary>One page of an IRAS form: the employer at the top, the form's name and year, the particulars, the numbered sections and a footer.</summary>
internal sealed record SgForm(string Employer, string Title, IReadOnlyList<string> Subtitles, IReadOnlyList<SgFormField> Fields, IReadOnlyList<SgFormSection> Sections, string Footer);

/// <summary>Draws IR8A and Appendix 8A pages, like the India worksheets, and the parts the two forms share.</summary>
internal static class SgFormPdf
{
    public static byte[] Render(IReadOnlyList<SgForm> forms)
    {
        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container =>
        {
            foreach (SgForm form in forms)
            {
                container.Page(page => Compose(page, form));
            }
        }).GeneratePdf(ms);
        return ms.ToArray();
    }

    public static IReadOnlyList<string> Lines(SgForm form)
    {
        var result = new List<string> { form.Employer, form.Title };
        result.AddRange(form.Subtitles);
        result.AddRange(form.Fields.Select(f => $"{f.Label} | {f.Value}"));
        foreach (SgFormSection section in form.Sections)
        {
            result.Add(section.Title);
            result.AddRange(section.Rows.Select(r => string.Join(" | ", new[] { r.Number, r.Label, r.Value }.Where(s => s.Length > 0))));
        }

        result.Add(form.Footer);
        return result;
    }

    /// <summary>The declaration both forms end with; on a computer-printed form IRAS needs the name, designation, contact and date, not a signature.</summary>
    public static SgFormSection Declaration(CompanyData data, SgPayrollSetup setup, DateTime declaredOn, ITranslationProvider t)
    {
        CompanyInfo company = data.Settings.Company;
        string address = string.Join(", ", new[]
        {
            company.Address?.Trim(),
            string.Join(" ", new[] { company.City?.Trim(), company.PostalCode?.Trim() }.Where(p => !string.IsNullOrEmpty(p))),
        }.Where(p => !string.IsNullOrEmpty(p)));
        string contact = string.Join(" / ", new[] { setup.DeclarantPhone.Trim(), setup.DeclarantEmail.Trim() }.Where(p => p.Length > 0));

        return new SgFormSection(t.Translate("DECLARATION"),
        [
            new("", t.Translate("Name of employer"), company.Name),
            new("", t.Translate("Address of employer"), address),
            new("", t.Translate("Name of the authorised person making the declaration"), setup.DeclarantName.Trim()),
            new("", t.Translate("Designation"), setup.DeclarantDesignation.Trim()),
            new("", t.Translate("Tel. no. or email"), contact),
            new("", t.Translate("Date"), Date(declaredOn)),
        ], TextValues: true);
    }

    /// <summary>The ID with its type in front, such as "NRIC S7812345A"; the printed forms carry it in full, as IRAS needs.</summary>
    public static string TaxReference(SgIdType type, string id, ITranslationProvider t)
    {
        string label = type switch
        {
            SgIdType.Fin => "FIN",
            SgIdType.MalaysianIc => t.Translate("Malaysian IC"),
            SgIdType.Passport => t.Translate("Passport"),
            _ => "NRIC",
        };
        string value = SgIds.Normalize(id);
        return value.Length > 0 ? $"{label} {value}" : string.Empty;
    }

    // IRAS's forms and Singapore's payslips write dates day first, whatever the computer's own date format is.
    public static string Date(DateTime? date) => date is { } d ? d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) : string.Empty;

    public static string LongDate(DateTime date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static void Compose(PageDescriptor page, SgForm form)
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(t => t.FontSize(9).FontFamily("Helvetica"));

        page.Header().Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().AlignBottom().Text(form.Employer).FontSize(14).SemiBold();
                row.ConstantItem(140).AlignRight().Text(form.Title).FontSize(16).SemiBold().FontColor(Colors.Blue.Darken2);
            });
            foreach (string subtitle in form.Subtitles)
            {
                col.Item().AlignRight().Text(subtitle).FontSize(9).FontColor(Colors.Grey.Darken1);
            }
            col.Item().PaddingVertical(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().Column(col =>
        {
            col.Spacing(12);

            col.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(130);
                    columns.RelativeColumn();
                    columns.ConstantColumn(130);
                    columns.RelativeColumn();
                });

                foreach (SgFormField field in form.Fields)
                {
                    table.Cell().PaddingVertical(2).PaddingRight(6).Text(field.Label).FontColor(Colors.Grey.Darken1);
                    table.Cell().PaddingVertical(2).PaddingRight(6).Text(field.Value);
                }
            });

            foreach (SgFormSection section in form.Sections)
            {
                col.Item().Column(c =>
                {
                    c.Item().Text(section.Title).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                    c.Item().PaddingTop(4).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(30);
                            if (section.TextValues)
                            {
                                columns.ConstantColumn(250);
                                columns.RelativeColumn();
                            }
                            else
                            {
                                columns.RelativeColumn();
                                columns.ConstantColumn(150);
                            }
                        });

                        foreach (SgFormRow row in section.Rows)
                        {
                            Cell(table.Cell().BorderTop(row.Bold ? 1 : 0).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2).Text(row.Number), row.Bold, label: true);
                            Cell(table.Cell().BorderTop(row.Bold ? 1 : 0).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2).PaddingRight(8).Text(row.Label), row.Bold, label: true);
                            var value = table.Cell().BorderTop(row.Bold ? 1 : 0).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2);
                            Cell((section.TextValues ? value : value.AlignRight()).Text(row.Value), row.Bold);
                        }
                    });
                });
            }
        });

        page.Footer().AlignCenter().Text(form.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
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
}
