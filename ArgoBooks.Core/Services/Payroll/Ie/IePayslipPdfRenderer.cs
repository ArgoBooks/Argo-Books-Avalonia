using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Renders an Irish payslip to a PDF on A4, laid out as screen IE9: pay and deductions for this pay and the year to date, the net pay, the RPN's figures and what the employer paid.</summary>
public static class IePayslipPdfRenderer
{
    public const string Title = "PAYSLIP";
    public const string EmployerNumberFormat = "Employer registration number {0}";
    public const string WeekHeaderFormat = "Week {0}, {1}";
    public const string PeriodHeaderFormat = "Period {0}, {1}";
    public const string MonthHeaderFormat = "{0} {1}";
    public const string EmployeeLabel = "Employee";
    public const string PpsnLabel = "PPSN";
    public const string JobLabel = "Job";
    public const string EmploymentIdLabel = "Employment ID";
    public const string PayDateLabel = "Pay date";
    public const string PayPeriodLabel = "Pay period";
    public const string PaidByLabel = "Paid by";
    public const string None = "None";
    public const string WeeklyPeriodFormat = "Weekly, week {0}";
    public const string FortnightlyPeriodFormat = "Fortnightly, period {0}";
    public const string FourWeeklyPeriodFormat = "Four-weekly, period {0}";
    public const string MonthlyPeriodFormat = "Monthly, {0}";
    public const string LaterRunFormat = "{0}, run {1}";
    public const string BankTransfer = "Bank transfer";
    public const string Cheque = "Cheque";
    public const string Cash = "Cash";
    public const string PayTitle = "PAY";
    public const string ThisPayHead = "This pay";
    public const string YearToDateHead = "Year to date";
    public const string BenefitsHeading = "Benefits (not paid to you)";
    public const string TaxFreeTitle = "PAID TAX FREE";
    public const string DeductionsTitle = "DEDUCTIONS";
    public const string NetPay = "NET PAY";
    public const string BenefitsNote = "Benefits are taxed as pay but not paid to you, so net pay leaves them out.";
    public const string OwedNoteFormat = "This pay couldn't cover €{0} of the tax on your benefits. It comes off later pay.";
    public const string TaxTitle = "TAX DETAILS";
    public const string RpnFormat = "RPN {0}";
    public const string CumulativeBasis = "cumulative basis";
    public const string Week1Basis = "week 1 basis";
    public const string EmergencyBasis = "emergency basis";
    public const string UscOrdinary = "USC ordinary";
    public const string UscReduced = "USC reduced";
    public const string UscExempt = "USC exempt";
    public const string UscEmergencyFormat = "USC at {0}%";
    public const string PrsiFormat = "PRSI {0}";
    public const string PrsiExempt = "PRSI exempt";
    public const string OneWeekFormat = "{0}, 1 week";
    public const string WeeksFormat = "{0}, {1} weeks";
    public const string CreditsLabel = "Tax credits";
    public const string CutOffLabel = "Cut-off";
    public const string ThisWeekFormat = "{0} this week";
    public const string ThisFortnightFormat = "{0} this fortnight";
    public const string ThisPeriodFormat = "{0} this period";
    public const string ThisMonthFormat = "{0} this month";
    public const string ThisWeekToDateFormat = "{0} this week, {1} to date";
    public const string ThisFortnightToDateFormat = "{0} this fortnight, {1} to date";
    public const string ThisPeriodToDateFormat = "{0} this period, {1} to date";
    public const string ThisMonthToDateFormat = "{0} this month, {1} to date";
    public const string EmergencyNoRpn = "Emergency tax: Revenue hasn't issued an RPN for this job yet.";
    public const string EmergencyNoPpsn = "Emergency tax: your employer doesn't have your PPSN yet.";
    public const string EmergencyRpn = "Emergency tax: Revenue's RPN for this job is on the emergency basis.";
    public const string EmployerTitle = "YOUR EMPLOYER ALSO PAID";
    public const string Footer = "Statement of wages under section 4 of the Payment of Wages Act 1991. Rates {0}.";

    private const string Separator = " · ";

    private enum RowKind { Item, Heading, Benefit, Total }

    private sealed record Row(string Label, string ThisPay = "", string YearToDate = "", RowKind Kind = RowKind.Item);

    private sealed record Field(string Label, string Value);

    private sealed class Slip
    {
        public List<string> Header { get; } = [];
        public string Title { get; set; } = "";
        public string Period { get; set; } = "";
        public List<Field> Fields { get; } = [];
        public string PayTitle { get; set; } = "";
        public string ThisPayHead { get; set; } = "";
        public string YearToDateHead { get; set; } = "";
        public List<Row> Pay { get; } = [];
        public string TaxFreeTitle { get; set; } = "";
        public List<Row> TaxFree { get; } = [];
        public string DeductionsTitle { get; set; } = "";
        public List<Row> Deductions { get; } = [];
        public string NetLabel { get; set; } = "";
        public string Net { get; set; } = "";
        public List<string> NetNotes { get; } = [];
        public string TaxTitle { get; set; } = "";
        public string TaxSummary { get; set; } = "";
        public List<Field> TaxDetails { get; } = [];
        public string? Emergency { get; set; }
        public string? EmployerTitle { get; set; }
        public string EmployerPaid { get; set; } = "";
        public string Footer { get; set; } = "";
    }

    /// <summary>One employee's payslip for the run, which is what gets handed to them.</summary>
    public static byte[] Render(IePayslipFigures payslip, ITranslationProvider? t = null)
    {
        QuestPdfSetup.Apply();

        Slip slip = Build(payslip, t ?? DefaultTranslationProvider.Instance);
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page => Compose(page, slip))).GeneratePdf(ms);
        return ms.ToArray();
    }

    /// <summary>The payslip's text as the page prints it, one string per row with its parts joined by " | ", for tests to read.</summary>
    public static IReadOnlyList<string> Lines(IePayslipFigures payslip, ITranslationProvider? t = null)
    {
        Slip slip = Build(payslip, t ?? DefaultTranslationProvider.Instance);
        var result = new List<string>(slip.Header) { $"{slip.Title} | {slip.Period}" };
        result.AddRange(slip.Fields.Select(f => $"{f.Label} | {f.Value}"));
        result.Add($"{slip.PayTitle} | {slip.ThisPayHead} | {slip.YearToDateHead}");
        result.AddRange(slip.Pay.Select(RowText));
        if (slip.TaxFree.Count > 0)
        {
            result.Add(slip.TaxFreeTitle);
            result.AddRange(slip.TaxFree.Select(RowText));
        }

        result.Add(slip.DeductionsTitle);
        result.AddRange(slip.Deductions.Select(RowText));
        result.Add($"{slip.NetLabel} | {slip.Net}");
        result.AddRange(slip.NetNotes);
        result.Add(slip.TaxTitle);
        result.Add(slip.TaxSummary);
        result.AddRange(slip.TaxDetails.Select(f => $"{f.Label} | {f.Value}"));
        if (slip.Emergency != null)
        {
            result.Add(slip.Emergency);
        }

        if (slip.EmployerTitle != null)
        {
            result.Add(slip.EmployerTitle);
            result.Add(slip.EmployerPaid);
        }

        result.Add(slip.Footer);
        return result;
    }

    private static string RowText(Row row) =>
        string.Join(" | ", new[] { row.Label, row.ThisPay, row.YearToDate }.Where(s => s.Length > 0));

    private static Slip Build(IePayslipFigures p, ITranslationProvider t)
    {
        var slip = new Slip();
        slip.Header.Add(p.EmployerName);
        if (p.EmployerAddress.Length > 0)
        {
            slip.Header.Add(p.EmployerAddress);
        }

        if (p.EmployerNumber.Length > 0)
        {
            slip.Header.Add(string.Format(t.Translate(EmployerNumberFormat), p.EmployerNumber));
        }

        slip.Title = t.Translate(Title);
        slip.Period = HeaderPeriod(p, t);

        slip.Fields.Add(new Field(t.Translate(EmployeeLabel), p.EmployeeName));
        slip.Fields.Add(new Field(PpsnLabel, p.Ppsn.Length > 0 ? p.Ppsn : t.Translate(None)));
        slip.Fields.Add(new Field(t.Translate(JobLabel), p.JobTitle));
        slip.Fields.Add(new Field(t.Translate(EmploymentIdLabel), p.EmploymentId));
        slip.Fields.Add(new Field(t.Translate(PayDateLabel), Date(p.PayDate)));
        slip.Fields.Add(new Field(t.Translate(PayPeriodLabel), FieldPeriod(p, t)));
        slip.Fields.Add(new Field(t.Translate(PaidByLabel), PaidBy(p, t)));

        slip.PayTitle = t.Translate(PayTitle);
        slip.ThisPayHead = t.Translate(ThisPayHead);
        slip.YearToDateHead = t.Translate(YearToDateHead);
        slip.Pay.AddRange(p.Pay.Select(a => Amount(a, t)));
        if (p.Benefits.Count > 0)
        {
            slip.Pay.Add(new Row(t.Translate(BenefitsHeading), Kind: RowKind.Heading));
            slip.Pay.AddRange(p.Benefits.Select(a => Amount(a, t) with { Kind = RowKind.Benefit }));
        }

        slip.Pay.Add(Amount(p.Gross, t) with { Kind = RowKind.Total });

        slip.TaxFreeTitle = t.Translate(TaxFreeTitle);
        slip.TaxFree.AddRange(p.TaxFree.Select(a => Amount(a, t)));

        slip.DeductionsTitle = t.Translate(DeductionsTitle);
        slip.Deductions.AddRange(p.Deductions.Select(a => Amount(a, t)));
        slip.Deductions.Add(Amount(p.Total, t) with { Kind = RowKind.Total });

        slip.NetLabel = t.Translate(NetPay);
        slip.Net = MoneyFormat.Format(p.NetPay, "EUR", "€", 2);
        if (p.Benefits.Any(b => b.ThisPay != 0m))
        {
            slip.NetNotes.Add(t.Translate(BenefitsNote));
        }

        if (p.OwedCarried != 0m)
        {
            slip.NetNotes.Add(string.Format(t.Translate(OwedNoteFormat), Money(p.OwedCarried)));
        }

        slip.TaxTitle = t.Translate(TaxTitle);
        slip.TaxSummary = TaxSummary(p, t);
        bool toDate = p.Basis == IeTaxBasis.Cumulative;
        slip.TaxDetails.Add(new Field(t.Translate(CreditsLabel), Credits(p.Frequency, p.PeriodCredits, p.CumulativeCredits, toDate, t)));
        slip.TaxDetails.Add(new Field(t.Translate(CutOffLabel), Credits(p.Frequency, p.PeriodCutOff, p.CumulativeCutOff, toDate, t)));
        if (p.Basis == IeTaxBasis.Emergency)
        {
            slip.Emergency = t.Translate(p.EmergencyReason switch
            {
                IeEmergencyReason.NoPpsn => EmergencyNoPpsn,
                IeEmergencyReason.EmergencyRpn => EmergencyRpn,
                _ => EmergencyNoRpn,
            });
        }

        if (p.EmployerPaid.Count > 0)
        {
            slip.EmployerTitle = t.Translate(EmployerTitle);
            slip.EmployerPaid = string.Join(Separator, p.EmployerPaid.Select(a => $"{t.Translate(a.Name)} {Money(a.ThisPay)}"));
        }

        slip.Footer = string.Format(t.Translate(Footer), p.RateEdition);
        return slip;
    }

    private static Row Amount(IePayslipAmount amount, ITranslationProvider t) =>
        new(t.Translate(amount.Name), Money(amount.ThisPay), Money(amount.YearToDate));

    /// <summary>The period under the title: "Week 5, 2027", "Period 3, 2027" or "January 2027".</summary>
    private static string HeaderPeriod(IePayslipFigures p, ITranslationProvider t) => p.Frequency switch
    {
        PayFrequency.Weekly => string.Format(t.Translate(WeekHeaderFormat), p.PeriodNumber, p.TaxYear),
        PayFrequency.Biweekly or PayFrequency.FourWeekly => string.Format(t.Translate(PeriodHeaderFormat), p.PeriodNumber, p.TaxYear),
        _ => string.Format(t.Translate(MonthHeaderFormat), MonthName(p, t), p.TaxYear),
    };

    /// <summary>The frequency and period, as the Pay Runs page names a run: "Weekly, week 5" or "Monthly, January", with the run number for a later run.</summary>
    private static string FieldPeriod(IePayslipFigures p, ITranslationProvider t)
    {
        string text = p.Frequency switch
        {
            PayFrequency.Weekly => string.Format(t.Translate(WeeklyPeriodFormat), p.PeriodNumber),
            PayFrequency.Biweekly => string.Format(t.Translate(FortnightlyPeriodFormat), p.PeriodNumber),
            PayFrequency.FourWeekly => string.Format(t.Translate(FourWeeklyPeriodFormat), p.PeriodNumber),
            _ => string.Format(t.Translate(MonthlyPeriodFormat), MonthName(p, t)),
        };
        return p.RunSequence > 1 ? string.Format(t.Translate(LaterRunFormat), text, p.RunSequence) : text;
    }

    private static string MonthName(IePayslipFigures p, ITranslationProvider t) =>
        t.Translate(CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(p.PeriodNumber is >= 1 and <= 12 ? p.PeriodNumber : p.PayDate.Month));

    private static string PaidBy(IePayslipFigures p, ITranslationProvider t) => p.PaymentMethod switch
    {
        IePaymentMethod.Cheque => t.Translate(Cheque),
        IePaymentMethod.Cash => t.Translate(Cash),
        _ => p.MaskedIban.Length > 0 ? $"{t.Translate(BankTransfer)}, {p.MaskedIban}" : t.Translate(BankTransfer),
    };

    /// <summary>"RPN 2 · cumulative basis · USC ordinary · PRSI A1, 1 week", starting with a capital whatever comes first.</summary>
    private static string TaxSummary(IePayslipFigures p, ITranslationProvider t)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(p.RpnNumber))
        {
            parts.Add(string.Format(t.Translate(RpnFormat), p.RpnNumber.Trim()));
        }

        parts.Add(t.Translate(p.Basis switch
        {
            IeTaxBasis.Week1 => Week1Basis,
            IeTaxBasis.Emergency => EmergencyBasis,
            _ => CumulativeBasis,
        }));
        parts.Add(p.Basis == IeTaxBasis.Emergency
            ? string.Format(t.Translate(UscEmergencyFormat), p.EmergencyUscPercent.ToString("0.##", CultureInfo.InvariantCulture))
            : t.Translate(p.UscStatus switch
            {
                IeUscStatus.Reduced => UscReduced,
                IeUscStatus.Exempt => UscExempt,
                _ => UscOrdinary,
            }));
        parts.Add(p.PrsiExempt ? t.Translate(PrsiExempt) : string.Format(t.Translate(PrsiFormat), PrsiWeeks(p, t)));

        string text = string.Join(Separator, parts);
        return text.Length > 0 ? char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..] : text;
    }

    private static string PrsiWeeks(IePayslipFigures p, ITranslationProvider t)
    {
        IEnumerable<IePayslipPrsiWeeks> weeks = p.PrsiWeeks.Count > 0 ? p.PrsiWeeks : [new IePayslipPrsiWeeks(p.PrsiClass.ToString(), 0)];
        return string.Join("; ", weeks.Select(w => w.Weeks == 1
            ? string.Format(t.Translate(OneWeekFormat), w.Subclass)
            : string.Format(t.Translate(WeeksFormat), w.Subclass, w.Weeks)));
    }

    /// <summary>A credit or cut-off for the period, and to date on the cumulative basis.</summary>
    private static string Credits(PayFrequency frequency, decimal period, decimal toDate, bool withToDate, ITranslationProvider t)
    {
        (string alone, string both) = frequency switch
        {
            PayFrequency.Weekly => (ThisWeekFormat, ThisWeekToDateFormat),
            PayFrequency.Biweekly => (ThisFortnightFormat, ThisFortnightToDateFormat),
            PayFrequency.FourWeekly => (ThisPeriodFormat, ThisPeriodToDateFormat),
            _ => (ThisMonthFormat, ThisMonthToDateFormat),
        };
        return withToDate ? string.Format(t.Translate(both), Money(period), Money(toDate)) : string.Format(t.Translate(alone), Money(period));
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

                row.ConstantItem(200).AlignRight().Column(right =>
                {
                    right.Item().AlignRight().Text(slip.Title).FontSize(20).SemiBold().FontColor(Colors.Blue.Darken2);
                    right.Item().AlignRight().Text(slip.Period).FontSize(12).FontColor(Colors.Grey.Darken2);
                });
            });
            col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().PaddingVertical(10).Column(col =>
        {
            col.Spacing(16);

            col.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(100);
                    columns.RelativeColumn();
                    columns.ConstantColumn(84);
                    columns.RelativeColumn();
                });

                for (var i = 0; i < slip.Fields.Count; i++)
                {
                    Field field = slip.Fields[i];
                    table.Cell().PaddingVertical(2).Text(field.Label).FontColor(Colors.Grey.Darken1);
                    var value = table.Cell().PaddingVertical(2).Text(field.Value);
                    // The employee's name leads the block, the way it does on the other pay statements.
                    if (i == 0)
                    {
                        value.SemiBold();
                    }
                }
            });

            col.Item().Column(rows =>
            {
                Section(rows, slip.PayTitle, slip.ThisPayHead, slip.YearToDateHead);
                foreach (Row row in slip.Pay)
                {
                    Line(rows, row);
                }

                if (slip.TaxFree.Count > 0)
                {
                    Section(rows, slip.TaxFreeTitle, "", "");
                    foreach (Row row in slip.TaxFree)
                    {
                        Line(rows, row);
                    }
                }

                Section(rows, slip.DeductionsTitle, "", "");
                foreach (Row row in slip.Deductions)
                {
                    Line(rows, row);
                }
            });

            col.Item().Background(Colors.Grey.Lighten4).Padding(12).Column(net =>
            {
                net.Item().Row(r =>
                {
                    r.RelativeItem().AlignMiddle().Text(slip.NetLabel).FontSize(12).SemiBold();
                    r.ConstantItem(160).AlignRight().Text(slip.Net).FontSize(14).SemiBold();
                });
                foreach (string note in slip.NetNotes)
                {
                    net.Item().PaddingTop(6).Text(note).FontSize(9).FontColor(Colors.Grey.Darken2);
                }
            });

            col.Item().Column(tax =>
            {
                tax.Item().LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                tax.Item().PaddingTop(4).Text(slip.TaxTitle).SemiBold();
                tax.Item().PaddingTop(4).Text(slip.TaxSummary).FontColor(Colors.Grey.Darken3);
                foreach (Field field in slip.TaxDetails)
                {
                    tax.Item().PaddingTop(2).Row(r =>
                    {
                        r.ConstantItem(100).Text(field.Label).FontColor(Colors.Grey.Darken1);
                        r.RelativeItem().Text(field.Value).FontColor(Colors.Grey.Darken3);
                    });
                }

                if (slip.Emergency != null)
                {
                    tax.Item().PaddingTop(4).Text(slip.Emergency).SemiBold().FontColor(Colors.Grey.Darken3);
                }
            });

            if (slip.EmployerTitle != null)
            {
                col.Item().Column(employer =>
                {
                    employer.Item().LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                    employer.Item().PaddingTop(4).Text(slip.EmployerTitle).SemiBold();
                    employer.Item().PaddingTop(4).Text(slip.EmployerPaid).FontColor(Colors.Grey.Darken2);
                });
            }
        });

        page.Footer().AlignCenter().Text(slip.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
    }

    private static void Section(ColumnDescriptor rows, string title, string thisPay, string yearToDate)
    {
        rows.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
        rows.Item().PaddingTop(4).Row(r =>
        {
            r.RelativeItem().Text(title).SemiBold();
            r.ConstantItem(90).AlignRight().Text(thisPay).FontColor(Colors.Grey.Darken1);
            r.ConstantItem(100).AlignRight().Text(yearToDate).FontColor(Colors.Grey.Darken1);
        });
    }

    private static void Line(ColumnDescriptor rows, Row row)
    {
        rows.Item().PaddingTop(row.Kind == RowKind.Total ? 4 : 2).Row(r =>
        {
            var label = r.RelativeItem().PaddingLeft(row.Kind == RowKind.Benefit ? 24 : 12).Text(row.Label);
            var thisPay = r.ConstantItem(90).AlignRight().Text(row.ThisPay);
            var toDate = r.ConstantItem(100).AlignRight().Text(row.YearToDate);
            switch (row.Kind)
            {
                case RowKind.Total:
                    label.SemiBold();
                    thisPay.SemiBold();
                    toDate.SemiBold();
                    break;
                case RowKind.Heading:
                    label.Italic().FontColor(Colors.Grey.Darken2);
                    break;
                default:
                    label.FontColor(Colors.Grey.Darken3);
                    thisPay.FontColor(Colors.Grey.Darken3);
                    toDate.FontColor(Colors.Grey.Darken3);
                    break;
            }
        });
    }

    private static string Date(DateTime date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => MoneyFormat.Number(value, "EUR");
}
