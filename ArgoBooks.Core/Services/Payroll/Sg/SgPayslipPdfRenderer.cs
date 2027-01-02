using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Renders a Singapore itemised payslip to a PDF, with MOM's sections (A) to (F) in MOM's order, from a pay run line's stored figures.</summary>
public static class SgPayslipPdfRenderer
{
    /// <param name="Code">MOM's letter for a section's total, such as "(A)"; blank for an item under it.</param>
    private sealed record Row(string Code, string Label, string Item = "", string Total = "")
    {
        public bool IsSection => Code.Length > 0;
    }

    private sealed record Field(string Label, string Value);

    private sealed class Slip
    {
        public List<string> Header { get; } = [];
        public string Title { get; set; } = "";
        public string Month { get; set; } = "";
        public List<Field> Fields { get; } = [];
        public List<Row> Rows { get; } = [];
        public string NetLabel { get; set; } = "";
        public string Net { get; set; } = "";
        public string? HeldNote { get; set; }
        public Field? EmployerCpf { get; set; }
        public string Footer { get; set; } = "";
    }

    private enum Part { Basic, Allowance, Overtime, Additional }

    private const string Currency = "SGD";

    // The order deductions are listed in: CPF first, as MOM's sample does, then the funds as CPF Board numbers them.
    private static readonly string[] DeductionOrder =
    [
        SgStatutoryCodes.Cpf, SgStatutoryCodes.CpfAwTopUp, SgStatutoryCodes.Mbmf, SgStatutoryCodes.Sinda,
        SgStatutoryCodes.Cdac, SgStatutoryCodes.Ecf, SgStatutoryCodes.CommunityChest,
    ];

    /// <summary>One employee's payslip for the run, which is what gets handed to them.</summary>
    public static byte[] Render(CompanyData data, PayRun run, PayRunLine line, ITranslationProvider? t = null)
    {
        QuestPdfSetup.Apply();

        Slip slip = Build(data, run, line, t ?? DefaultTranslationProvider.Instance);
        using var ms = new MemoryStream();

        Document.Create(container => container.Page(page => Compose(page, slip))).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>The payslip's text, one string per row with its parts joined by " | ", for tests to read.</summary>
    public static IReadOnlyList<string> Lines(CompanyData data, PayRun run, PayRunLine line, ITranslationProvider? t = null)
    {
        Slip slip = Build(data, run, line, t ?? DefaultTranslationProvider.Instance);
        var result = new List<string>(slip.Header) { $"{slip.Title} | {slip.Month}" };

        result.AddRange(slip.Fields.Select(f => $"{f.Label} | {f.Value}"));
        result.AddRange(slip.Rows.Select(r => string.Join(" | ", new[] { r.Code, r.Label, r.Item, r.Total }.Where(s => s.Length > 0))));
        result.Add($"{slip.NetLabel} | {slip.Net}");
        if (slip.HeldNote != null)
        {
            result.Add(slip.HeldNote);
        }

        if (slip.EmployerCpf != null)
        {
            result.Add($"{slip.EmployerCpf.Label} | {slip.EmployerCpf.Value}");
        }

        result.Add(slip.Footer);
        return result;
    }

    private static Slip Build(CompanyData data, PayRun run, PayRunLine line, ITranslationProvider t)
    {
        CompanyInfo company = data.Settings.Company;
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        SgEmployee sg = employee?.Sg ?? new SgEmployee();
        SgPayLine pay = line.Sg ?? new SgPayLine();
        DateTime wageMonth = pay.WageMonth.Year > 1 ? pay.WageMonth : run.PeriodStart;
        var slip = new Slip();

        slip.Header.Add(company.Name);
        string address = AddressLine(company);
        if (address.Length > 0)
        {
            slip.Header.Add(address);
        }

        slip.Title = t.Translate("PAYSLIP");
        slip.Month = wageMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

        string id = sg.IdNumber.Trim();
        slip.Fields.Add(new Field(t.Translate("Employee"), line.EmployeeName));
        slip.Fields.Add(new Field(IdLabel(SgIds.TypeOf(sg), t), id.Length > 0 ? SgIds.Mask(id) : ""));
        slip.Fields.Add(new Field(t.Translate("Designation"), sg.JobTitle.Trim()));
        slip.Fields.Add(new Field(t.Translate("Pay period"), Period(run.PeriodStart, run.PeriodEnd, t)));
        slip.Fields.Add(new Field(t.Translate("Date of payment"), Date(run.PayDate)));
        slip.Fields.Add(new Field(t.Translate("Paid by"), PaidBy(sg, t)));

        List<SgEarning> basic = pay.Earnings.Where(e => PartOf(e) == Part.Basic).ToList();
        List<SgEarning> allowances = pay.Earnings.Where(e => PartOf(e) == Part.Allowance).ToList();
        List<SgEarning> overtime = pay.Earnings.Where(e => PartOf(e) == Part.Overtime).ToList();
        List<SgEarning> additional = pay.Earnings.Where(e => PartOf(e) == Part.Additional).ToList();
        List<(string Label, decimal Amount)> deductions = Deductions(pay, t);

        decimal basicPay = basic.Sum(x => x.Amount);
        decimal allowancePay = allowances.Sum(x => x.Amount);

        slip.Rows.Add(new Row("(A)", BasicLabel(basic, t), Total: Money(basicPay)));
        slip.Rows.Add(new Row("(B)", t.Translate("Allowances"), Total: Money(allowancePay)));
        slip.Rows.AddRange(Items(allowances));
        slip.Rows.Add(new Row("(C)", t.Translate("Gross pay (A + B)"), Total: Money(basicPay + allowancePay)));
        slip.Rows.Add(new Row("(D)", t.Translate("Deductions"), Total: Money(deductions.Sum(x => x.Amount))));
        slip.Rows.AddRange(deductions.Select(x => new Row("", x.Label, Money(x.Amount))));
        slip.Rows.Add(new Row("(E)", t.Translate("Overtime"), Total: Money(overtime.Sum(x => x.Amount))));
        if (overtime.Count > 0)
        {
            slip.Rows.Add(new Row("", string.Format(t.Translate("Overtime hours {0} · Overtime period {1} to {2}"),
                Count(overtime.Sum(x => x.Quantity)), Date(run.PeriodStart), Date(run.PeriodEnd))));
        }

        slip.Rows.Add(new Row("(F)", t.Translate("Other additional payments"), Total: Money(additional.Sum(x => x.Amount))));
        slip.Rows.AddRange(Items(additional));

        slip.NetLabel = t.Translate("NET PAY (C − D + E + F)");
        slip.Net = MoneyFormat.Format(line.NetPay, Currency, "S$", 2);
        if (pay.HeldForTaxClearance)
        {
            slip.HeldNote = t.Translate("Held for tax clearance (Form IR21). Paid when IRAS releases it.");
        }

        List<PayrollStatutoryLine> cpf = pay.Statutory.Where(s => s.Code is SgStatutoryCodes.Cpf or SgStatutoryCodes.CpfAwTopUp).ToList();
        if (cpf.Count > 0)
        {
            slip.EmployerCpf = new Field(t.Translate("Employer's CPF contribution"), Money(cpf.Sum(s => s.Employer)));
        }

        slip.Footer = string.Format(t.Translate("Itemised payslip under the Employment Act. Rates {0}."), run.RateEditionId);
        return slip;
    }

    // MOM's sample puts fixed and one-off allowances under (B) and every other extra, such as bonuses and rest day pay, under (F).
    private static Part PartOf(SgEarning earning) => earning.Role switch
    {
        SgItemRole.Basic => Part.Basic,
        SgItemRole.Overtime => Part.Overtime,
        SgItemRole.FixedAllowance or SgItemRole.TransportAllowance => Part.Allowance,
        SgItemRole.Custom when earning.Ir8aBox == SgIr8aBox.Allowances => Part.Allowance,
        _ => Part.Additional,
    };

    /// <summary>The section's items, one row per pay item with its amounts for the month added together.</summary>
    private static IEnumerable<Row> Items(IEnumerable<SgEarning> earnings) =>
        earnings
            .GroupBy(e => e.ItemId.Length > 0 ? e.ItemId : e.Name, StringComparer.Ordinal)
            .Select(g => new Row("", g.First().Name, Money(g.Sum(e => e.Amount))));

    private static List<(string Label, decimal Amount)> Deductions(SgPayLine pay, ITranslationProvider t)
    {
        var result = pay.Statutory
            .Where(s => s.Employee != 0m)
            .GroupBy(s => s.Code, StringComparer.Ordinal)
            .OrderBy(g => Array.IndexOf(DeductionOrder, g.Key) is var at and >= 0 ? at : int.MaxValue)
            .Select(g => (Label: g.Key switch
            {
                SgStatutoryCodes.Cpf => t.Translate("Employee's CPF"),
                SgStatutoryCodes.CpfAwTopUp => t.Translate("Employee's CPF on earlier bonuses"),
                _ => t.Translate(g.First().Name),
            }, Amount: g.Sum(s => s.Employee)))
            .ToList();

        result.AddRange(pay.Deductions
            .Where(d => d.Amount != 0m)
            .Select(d => (d.Name.Trim().Length > 0 ? d.Name.Trim() : DeductionName(d.Kind, t), d.Amount)));
        return result;
    }

    private static string DeductionName(SgDeductionKind kind, ITranslationProvider t) => kind switch
    {
        SgDeductionKind.Advance => t.Translate("Advance"),
        SgDeductionKind.Loan => t.Translate("Loan repayment"),
        SgDeductionKind.Damage => t.Translate("Damage or loss"),
        SgDeductionKind.Accommodation => t.Translate("Accommodation"),
        SgDeductionKind.Absence => t.Translate("Absence"),
        _ => t.Translate("Other deduction"),
    };

    /// <summary>"Basic pay", or for someone paid by the hour the hours and the rate the run paid, which MOM requires on the payslip.</summary>
    private static string BasicLabel(List<SgEarning> basic, ITranslationProvider t)
    {
        // A monthly salary's basic earning has no quantity, so only hourly pay carries hours.
        decimal hours = basic.Sum(e => e.Quantity);
        if (hours != 0m && basic.Count > 0)
        {
            return string.Format(t.Translate("Basic pay: {0} hours × {1}"), Count(hours), Money(basic[0].Rate));
        }

        return t.Translate("Basic pay");
    }

    private static string IdLabel(SgIdType type, ITranslationProvider t) => type switch
    {
        SgIdType.Fin => "FIN",
        SgIdType.MalaysianIc => t.Translate("Malaysian IC"),
        SgIdType.Passport => t.Translate("Passport"),
        _ => "NRIC",
    };

    /// <summary>MOM's mode of payment: a bank deposit with the bank and the account's last four digits, or cash or cheque.</summary>
    private static string PaidBy(SgEmployee sg, ITranslationProvider t)
    {
        string account = sg.BankAccountNumber.Trim();
        if (account.Length == 0)
        {
            return t.Translate("Cash or cheque");
        }

        string last = account.Length > 4 ? account[^4..] : account;
        string bank = sg.BankName.Trim();
        return bank.Length > 0
            ? $"{t.Translate("Bank deposit")}, {bank} ···{last}"
            : $"{t.Translate("Bank deposit")} ···{last}";
    }

    private static string AddressLine(CompanyInfo company) =>
        string.Join(", ", new[]
        {
            company.Address?.Trim(),
            string.Join(" ", new[] { company.City?.Trim(), company.PostalCode?.Trim() }.Where(p => !string.IsNullOrEmpty(p))),
        }.Where(p => !string.IsNullOrEmpty(p)));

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
                    right.Item().AlignRight().Text(slip.Month).FontSize(12).FontColor(Colors.Grey.Darken2);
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
                foreach (Row row in slip.Rows)
                {
                    if (row.IsSection)
                    {
                        rows.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                    }

                    rows.Item().PaddingTop(row.IsSection ? 4 : 2).Row(r =>
                    {
                        r.ConstantItem(30).Text(row.Code).SemiBold();
                        var label = r.RelativeItem().PaddingLeft(row.IsSection ? 0 : 12).Text(row.Label);
                        var item = r.ConstantItem(90).AlignRight().Text(row.Item);
                        var total = r.ConstantItem(90).AlignRight().Text(row.Total);
                        if (row.IsSection)
                        {
                            label.SemiBold();
                            total.SemiBold();
                        }
                        else
                        {
                            label.FontColor(Colors.Grey.Darken3);
                            item.FontColor(Colors.Grey.Darken3);
                        }
                    });
                }
            });

            col.Item().Background(Colors.Grey.Lighten4).Padding(12).Column(n =>
            {
                n.Item().Row(r =>
                {
                    r.RelativeItem().AlignMiddle().Text(slip.NetLabel).FontSize(12).SemiBold();
                    r.ConstantItem(160).AlignRight().Text(slip.Net).FontSize(14).SemiBold();
                });
                if (slip.HeldNote != null)
                {
                    n.Item().PaddingTop(6).Text(slip.HeldNote).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken3);
                }
            });

            if (slip.EmployerCpf != null)
            {
                col.Item().Row(r =>
                {
                    r.RelativeItem().Text(slip.EmployerCpf.Label).FontColor(Colors.Grey.Darken2);
                    r.ConstantItem(90).AlignRight().Text(slip.EmployerCpf.Value).FontColor(Colors.Grey.Darken2);
                });
            }
        });

        page.Footer().AlignCenter().Text(slip.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
    }

    private static string Period(DateTime from, DateTime to, ITranslationProvider t) =>
        string.Format(t.Translate("{0} to {1}"), Date(from), Date(to));

    private static string Count(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    // MOM's payslips print dates day first, whatever the computer's own date format is.
    private static string Date(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => MoneyFormat.Number(value, Currency);
}
