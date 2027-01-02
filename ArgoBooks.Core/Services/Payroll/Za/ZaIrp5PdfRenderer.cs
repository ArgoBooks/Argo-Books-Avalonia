using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Za;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Prints the employee's copy of IRP5 and IT3(a) certificates in black only, one certificate a page, with SARS's codes in numeric order and none of the Employment Tax Incentive fields.</summary>
public static class ZaIrp5PdfRenderer
{
    public const string TitleFormat = "EMPLOYEE'S TAX CERTIFICATE ({0})";
    public const string TaxYearFormat = "Tax year {0}";
    public const string NumberFormat = "Certificate number {0}";
    public const string CopyMark = "COPY ONLY";
    public const string CopySentence = "Copy for your records. Your final certificate follows once SARS accepts your employer's annual EMP501.";

    public const string EmployeeTitle = "EMPLOYEE";
    public const string EmployerTitle = "EMPLOYER";
    public const string CertificateTitle = "TAX CERTIFICATE INFORMATION";
    public const string IncomeTitle = "INCOME";
    public const string DeductionsTitle = "DEDUCTIONS AND CONTRIBUTIONS";
    public const string TaxTitle = "TAX";
    public const string CodeHead = "Code";
    public const string DescriptionHead = "Description";
    public const string AmountHead = "Amount";

    public const string NameLabel = "Name";
    public const string InitialsLabel = "Initials";
    public const string NatureLabel = "Nature of person";
    public const string IdNumberLabel = "ID number";
    public const string PassportLabel = "Passport number";
    public const string PassportCountryLabel = "Passport country";
    public const string PermitLabel = "Asylum seeker permit number";
    public const string BirthLabel = "Date of birth";
    public const string TaxNumberLabel = "Income tax number";
    public const string EmployeeNumberLabel = "Employee number";
    public const string HomeAddressLabel = "Home address";
    public const string PostalAddressLabel = "Postal address";
    public const string EmailLabel = "Email";
    public const string CellLabel = "Cell number";
    public const string WorkNumberLabel = "Work number";
    public const string BankLabel = "Bank";
    public const string BranchLabel = "Branch code";
    public const string AccountLabel = "Account number";
    public const string AccountTypeLabel = "Account type";
    public const string HolderLabel = "Account holder";
    public const string HolderRelationshipLabel = "Account holder relationship";

    public const string TradingNameLabel = "Trading name";
    public const string PayeReferenceLabel = "PAYE reference";
    public const string SdlReferenceLabel = "SDL reference";
    public const string UifReferenceLabel = "UIF reference";
    public const string IndustryLabel = "Industry code (SIC7)";
    public const string BusinessAddressLabel = "Business address";

    public const string PeriodLabel = "Period";
    public const string PeriodFormat = "{0} to {1}";
    public const string PeriodsInYearLabel = "Pay periods in the year";
    public const string PeriodsWorkedLabel = "Pay periods worked";
    public const string FixedRateLabel = "Fixed rate";
    public const string VoluntaryLabel = "Voluntary over-deduction";
    public const string DirectivesLabel = "Tax directives";

    public const string Current = "Current account";
    public const string Savings = "Savings account";
    public const string Transmission = "Transmission account";
    public const string Joint = "Joint";
    public const string ThirdParty = "Third party";
    public const string PoBoxFormat = "PO Box {0}";
    public const string PrivateBagFormat = "Private Bag {0}";

    // SARS forbids printing the Employment Tax Incentive on the employee's copy, so these codes are dropped even if they reach a list.
    private static readonly HashSet<string> EtiCodes = ["3026", "3190", ZaIrp5Codes.EtiTotal, "7002", "7003", "7004", "7005", "7006", "7007", "7008", "7009"];

    private sealed record Field(string Label, string Value);

    private sealed record CodeRow(string Code, string Title, string Amount, bool Bold = false);

    private sealed record Block(string Title, List<CodeRow> Rows);

    private sealed class Sheet
    {
        public string Title { get; set; } = "";
        public string TaxYear { get; set; } = "";
        public string Number { get; set; } = "";
        public string? CopyMark { get; set; }
        public string? CopySentence { get; set; }
        public List<(string Title, List<Field> Fields)> Details { get; } = [];
        public List<Block> Blocks { get; } = [];
        public string CodeHead { get; set; } = "";
        public string DescriptionHead { get; set; } = "";
        public string AmountHead { get; set; } = "";
    }

    /// <param name="copy">Marks every page as a copy, as year-end certificates are until SARS accepts the annual EMP501.</param>
    /// <param name="data">The company, for the employer's name and references.</param>
    public static byte[] Render(IReadOnlyList<ZaCertificate> certificates, bool copy, CompanyData data, ITranslationProvider t)
    {
        QuestPdfSetup.Apply();

        List<Sheet> sheets = certificates.Select(c => Build(c, copy, data, t)).ToList();
        using var ms = new MemoryStream();
        Document.Create(container =>
        {
            foreach (Sheet sheet in sheets)
            {
                container.Page(page => Compose(page, sheet));
            }
        }).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>The certificate's text as the page prints it, one string per row, for tests to read.</summary>
    public static IReadOnlyList<string> Lines(ZaCertificate certificate, bool copy, CompanyData data, ITranslationProvider? t = null)
    {
        Sheet sheet = Build(certificate, copy, data, t ?? DefaultTranslationProvider.Instance);
        var result = new List<string> { $"{sheet.Title} | {sheet.TaxYear}", sheet.Number };
        if (sheet.CopyMark != null)
        {
            result.Add($"{sheet.CopyMark} | {sheet.CopySentence}");
        }

        foreach ((string title, List<Field> fields) in sheet.Details)
        {
            result.Add(title);
            result.AddRange(fields.Select(f => $"{f.Label} | {f.Value}"));
        }

        foreach (Block block in sheet.Blocks)
        {
            result.Add($"{block.Title} | {sheet.CodeHead} | {sheet.DescriptionHead} | {sheet.AmountHead}");
            result.AddRange(block.Rows.Select(r => $"{r.Code} | {r.Title} | {r.Amount}"));
        }

        return result;
    }

    private static Sheet Build(ZaCertificate c, bool copy, CompanyData data, ITranslationProvider t)
    {
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        var sheet = new Sheet
        {
            Title = string.Format(t.Translate(TitleFormat), c.Kind == ZaCertificateKind.It3a ? "IT3(a)" : "IRP5"),
            TaxYear = string.Format(t.Translate(TaxYearFormat), c.TaxYear.ToString(CultureInfo.InvariantCulture)),
            Number = string.Format(t.Translate(NumberFormat), c.Number),
            CodeHead = t.Translate(CodeHead),
            DescriptionHead = t.Translate(DescriptionHead),
            AmountHead = t.Translate(AmountHead),
        };
        if (copy)
        {
            sheet.CopyMark = t.Translate(CopyMark);
            sheet.CopySentence = t.Translate(CopySentence);
        }

        var employee = new List<Field>
        {
            new(t.Translate(NameLabel), string.Join(", ", new[] { c.Surname, c.FirstNames }.Where(n => !string.IsNullOrWhiteSpace(n)))),
            new(t.Translate(InitialsLabel), c.Initials),
            new(t.Translate(NatureLabel), c.Nature),
        };
        Add(employee, t, IdNumberLabel, c.IdNumber);
        Add(employee, t, PassportLabel, c.PassportNumber);
        Add(employee, t, PassportCountryLabel, c.PassportCountry);
        Add(employee, t, PermitLabel, c.PermitNumber);
        Add(employee, t, BirthLabel, c.DateOfBirth is { } born ? ZaPayslips.Date(born) : null);
        Add(employee, t, TaxNumberLabel, c.IncomeTaxNumber);
        Add(employee, t, EmployeeNumberLabel, c.EmployeeNumber);
        Add(employee, t, HomeAddressLabel, Address(c.Residential));
        if (c.PostalKind != ZaPostalKind.SameAsResidential && c.Postal != null)
        {
            Add(employee, t, PostalAddressLabel, c.PostalKind == ZaPostalKind.PoBox ? Box(c.Postal, t) : Address(c.Postal));
        }

        Add(employee, t, EmailLabel, c.Email);
        Add(employee, t, CellLabel, c.CellNumber);
        Add(employee, t, WorkNumberLabel, c.WorkNumber);
        if (c.BankAccountType != ZaBankAccountType.NotElectronic)
        {
            Add(employee, t, BankLabel, c.BankName);
            Add(employee, t, BranchLabel, c.BranchCode);
            Add(employee, t, AccountLabel, c.BankAccountNumber);
            Add(employee, t, AccountTypeLabel, t.Translate(c.BankAccountType switch
            {
                ZaBankAccountType.Savings => Savings,
                ZaBankAccountType.Transmission => Transmission,
                _ => Current,
            }));
            Add(employee, t, HolderLabel, c.AccountHolder);
            if (c.HolderRelationship != ZaHolderRelationship.Own)
            {
                Add(employee, t, HolderRelationshipLabel, t.Translate(c.HolderRelationship == ZaHolderRelationship.Joint ? Joint : ThirdParty));
            }
        }

        sheet.Details.Add((t.Translate(EmployeeTitle), employee));

        var employer = new List<Field> { new(t.Translate(NameLabel), data.Settings.Company.Name) };
        if (!string.IsNullOrWhiteSpace(setup.TradingName) && setup.TradingName.Trim() != data.Settings.Company.Name.Trim())
        {
            Add(employer, t, TradingNameLabel, setup.TradingName);
        }

        // The certificate number starts with the PAYE reference, which stays right for a certificate printed after the setup changed.
        string? paye = c.Number.Length == 30 ? c.Number[..10] : setup.PayeReference;
        Add(employer, t, PayeReferenceLabel, paye);
        Add(employer, t, SdlReferenceLabel, setup.SdlReference);
        Add(employer, t, UifReferenceLabel, setup.UifReference);
        Add(employer, t, IndustryLabel, c.Sic7Code);
        Add(employer, t, BusinessAddressLabel, Address(c.WorkAddress));
        sheet.Details.Add((t.Translate(EmployerTitle), employer));

        var certificate = new List<Field>
        {
            new(t.Translate(PeriodLabel), string.Format(t.Translate(PeriodFormat), ZaPayslips.Date(c.From), ZaPayslips.Date(c.To))),
            new(t.Translate(PeriodsInYearLabel), c.PeriodsInYear.ToString("0.0000", CultureInfo.InvariantCulture)),
            new(t.Translate(PeriodsWorkedLabel), c.PeriodsWorked.ToString("0.0000", CultureInfo.InvariantCulture)),
            new(t.Translate(FixedRateLabel), c.FixedRate ? "Y" : "N"),
            new(t.Translate(VoluntaryLabel), c.Voluntary ? "Y" : "N"),
        };
        if (c.Directives.Count > 0)
        {
            certificate.Add(new Field(t.Translate(DirectivesLabel), string.Join(", ", c.Directives.Select(d => d.Number))));
        }

        sheet.Details.Add((t.Translate(CertificateTitle), certificate));

        List<CodeRow> income = Rows(c.Income, t);
        if (c.GrossNonTaxable != 0m)
        {
            income.Add(Row(ZaIrp5Codes.GrossNonTaxable, c.GrossNonTaxable, t, bold: true));
        }

        income.Add(Row(ZaIrp5Codes.GrossTaxable, c.GrossTaxable, t, bold: true));
        sheet.Blocks.Add(new Block(t.Translate(IncomeTitle), income));

        List<CodeRow> deductions = Rows(c.Deductions, t);
        if (deductions.Count > 0)
        {
            deductions.Add(Row(ZaIrp5Codes.TotalDeductions, c.TotalDeductions, t, bold: true));
            sheet.Blocks.Add(new Block(t.Translate(DeductionsTitle), deductions));
        }

        var tax = new List<CodeRow>();
        if (c.Kind == ZaCertificateKind.Irp5 || c.Paye != 0m)
        {
            tax.Add(Row(ZaIrp5Codes.Paye, c.Paye, t));
        }

        AddNonZero(tax, ZaIrp5Codes.SeveranceTax, c.Severance, t);
        AddNonZero(tax, ZaIrp5Codes.Uif, c.Uif, t);
        AddNonZero(tax, ZaIrp5Codes.Sdl, c.Sdl, t);
        tax.Add(Row(ZaIrp5Codes.TotalTax, c.TotalTax, t, bold: true));
        AddNonZero(tax, ZaIrp5Codes.MedicalCredit, c.MedicalCredit, t);
        AddNonZero(tax, ZaIrp5Codes.AdditionalMedicalCredit, c.AdditionalMedicalCredit, t);
        if (c.Kind == ZaCertificateKind.It3a && !string.IsNullOrWhiteSpace(c.ReasonNoTax))
        {
            tax.Add(new CodeRow(ZaIrp5Codes.ReasonNoTax, Title(ZaIrp5Codes.ReasonNoTax, t), c.ReasonNoTax));
        }

        sheet.Blocks.Add(new Block(t.Translate(TaxTitle), tax));
        return sheet;
    }

    private static List<CodeRow> Rows(IEnumerable<ZaCertificateAmount> amounts, ITranslationProvider t) =>
        amounts.Where(a => !EtiCodes.Contains(a.Code))
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .Select(a => Row(a.Code, a.Amount, t))
            .ToList();

    private static CodeRow Row(string code, decimal amount, ITranslationProvider t, bool bold = false) =>
        new(code, Title(code, t), Amount(code, amount), bold);

    private static void AddNonZero(List<CodeRow> rows, string code, decimal amount, ITranslationProvider t)
    {
        if (amount != 0m)
        {
            rows.Add(Row(code, amount, t));
        }
    }

    private static string Title(string code, ITranslationProvider t) => ZaIrp5Codes.Title(code) is { } title ? t.Translate(title) : "";

    // SARS keeps cents only on its listed codes; every other amount is whole rand.
    private static string Amount(string code, decimal amount) =>
        ZaIrp5Codes.IsCentsCode(code) ? ZaPayslips.Money(amount) : MoneyFormat.Number(Math.Floor(amount), "ZAR", 0);

    private static void Add(List<Field> fields, ITranslationProvider t, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            fields.Add(new Field(t.Translate(label), value.Trim()));
        }
    }

    /// <summary>An address on one line, such as "4 Milkwood Court, 9 Main Road, Sea Point, Cape Town 8005".</summary>
    internal static string Address(ZaAddress address) =>
        string.Join(", ", new[]
        {
            Joined(address.Unit, address.Complex),
            Joined(address.StreetNumber, address.Street),
            address.Suburb?.Trim(),
            Joined(address.City, address.PostalCode),
        }.Where(p => !string.IsNullOrEmpty(p)));

    private static string Box(ZaPostalAddress postal, ITranslationProvider t) =>
        string.Join(", ", new[]
        {
            string.IsNullOrWhiteSpace(postal.BoxNumber) ? null
                : string.Format(t.Translate(postal.BoxKind == ZaBoxKind.PrivateBag ? PrivateBagFormat : PoBoxFormat), postal.BoxNumber.Trim()),
            Joined(postal.PostOffice, postal.PostalCode),
        }.Where(p => !string.IsNullOrEmpty(p)));

    private static string Joined(string? first, string? second) =>
        string.Join(" ", new[] { first?.Trim(), second?.Trim() }.Where(p => !string.IsNullOrEmpty(p)));

    private static void Compose(PageDescriptor page, Sheet sheet)
    {
        page.Size(PageSizes.A4);
        page.Margin(36);
        page.DefaultTextStyle(t => t.FontSize(9).FontFamily("Helvetica").FontColor(Colors.Black));

        page.Header().Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Text(sheet.Title).FontSize(14).Bold();
                row.ConstantItem(140).AlignRight().Text(sheet.TaxYear).FontSize(12).Bold();
            });
            col.Item().PaddingTop(2).Text(sheet.Number).FontSize(10);
            if (sheet.CopyMark != null)
            {
                col.Item().PaddingTop(6).Row(row =>
                {
                    row.ConstantItem(90).Border(1).BorderColor(Colors.Black).AlignCenter().Text(sheet.CopyMark).FontSize(12).Bold();
                    row.RelativeItem().PaddingLeft(10).AlignMiddle().Text(sheet.CopySentence);
                });
            }

            col.Item().PaddingVertical(8).LineHorizontal(1).LineColor(Colors.Black);
        });

        page.Content().Column(col =>
        {
            col.Spacing(10);

            foreach ((string title, List<Field> fields) in sheet.Details)
            {
                col.Item().Column(c =>
                {
                    c.Item().Text(title).Bold();
                    c.Item().PaddingTop(3).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(150);
                            columns.RelativeColumn();
                        });

                        foreach (Field field in fields)
                        {
                            table.Cell().PaddingVertical(1).Text(field.Label);
                            table.Cell().PaddingVertical(1).Text(field.Value);
                        }
                    });
                });
            }

            foreach (Block block in sheet.Blocks)
            {
                col.Item().Column(c =>
                {
                    c.Item().Text(block.Title).Bold();
                    c.Item().PaddingTop(3).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(50);
                            columns.RelativeColumn();
                            columns.ConstantColumn(110);
                        });

                        table.Header(header =>
                        {
                            header.Cell().BorderBottom(1).BorderColor(Colors.Black).Text(sheet.CodeHead).Bold();
                            header.Cell().BorderBottom(1).BorderColor(Colors.Black).Text(sheet.DescriptionHead).Bold();
                            header.Cell().BorderBottom(1).BorderColor(Colors.Black).AlignRight().Text(sheet.AmountHead).Bold();
                        });

                        foreach (CodeRow row in block.Rows)
                        {
                            var code = table.Cell().PaddingVertical(1).Text(row.Code);
                            var title = table.Cell().PaddingVertical(1).Text(row.Title);
                            var amount = table.Cell().PaddingVertical(1).AlignRight().Text(row.Amount);
                            if (row.Bold)
                            {
                                code.Bold();
                                title.Bold();
                                amount.Bold();
                            }
                        }
                    });
                });
            }
        });
    }
}
