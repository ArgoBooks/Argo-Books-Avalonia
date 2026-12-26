using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>
/// Renders one US employee's pay statement to a PDF, laid out like the Canadian
/// <see cref="PayStubPdfRenderer"/> so the two read as one family.
/// </summary>
public static class UsPayStubPdfRenderer
{
    private sealed record Row(string Label, string Hours = "", string Rate = "", string Current = "",
                              string Ytd = "", bool Bold = false);

    private sealed record Section(string Title, List<Row> Rows);

    private sealed class Stub
    {
        public List<string> Header { get; } = [];
        public List<string> Employee { get; } = [];
        public List<Section> Sections { get; } = [];
        public string Net { get; set; } = string.Empty;
        public string NetYtd { get; set; } = string.Empty;
        public string Footer { get; set; } = string.Empty;
    }

    /// <summary>One employee's stub, which is what gets handed to them.</summary>
    public static byte[] Render(CompanyData data, PayRun run, PayRunLine line, string currencySymbol = "$",
        ITranslationProvider? translations = null)
    {
        QuestPdfSetup.Apply();

        Stub stub = Build(data, run, line, currencySymbol, translations ?? DefaultTranslationProvider.Instance);
        using var ms = new MemoryStream();

        Document.Create(container => container.Page(page => Compose(page, stub, run))).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>The stub's text, one string per row, for tests to read.</summary>
    public static IReadOnlyList<string> Lines(CompanyData data, PayRun run, PayRunLine line, string currencySymbol = "$")
    {
        Stub stub = Build(data, run, line, currencySymbol, DefaultTranslationProvider.Instance);
        var result = new List<string>();

        result.AddRange(stub.Header);
        result.AddRange(stub.Employee);

        foreach (Section section in stub.Sections)
        {
            result.Add(section.Title);
            result.AddRange(section.Rows.Select(r => string.Join(" | ",
                new[] { r.Label, r.Hours, r.Rate, r.Current, r.Ytd }.Where(s => s.Length > 0))));
        }

        result.Add($"NET PAY | {stub.Net} | {stub.NetYtd}");
        result.Add(stub.Footer);

        return result;
    }

    private static Stub Build(CompanyData data, PayRun run, PayRunLine line, string symbol, ITranslationProvider translations)
    {
        var company = data.Settings.Company;
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        UsPayLine us = line.Us ?? new UsPayLine();
        List<PayRunLine> ytdLines = YearToDateLines(data, run, line);
        EarlierThisYear? earlier = employee?.EarlierThisYear is { } entered && entered.Year == run.PayDate.Year ? entered : null;
        decimal earlierTaxes = earlier?.UsTaxes.Sum(earlier.EmployeeShare) ?? 0m;
        decimal earlierDeductions = earlier?.UsDeductions.Sum(d => d.Amount) ?? 0m;
        var stub = new Stub();

        stub.Header.Add(company.Name);
        AddIfAny(stub.Header, company.Address);
        AddIfAny(stub.Header, CityLine(company.City, company.ProvinceState, company.PostalCode));

        stub.Employee.Add(line.EmployeeName);

        if (employee != null)
        {
            var home = employee.Address;
            AddIfAny(stub.Employee, home.Street);
            AddIfAny(stub.Employee, CityLine(home.City, home.State, home.ZipCode));
        }

        string ssn = new string((employee?.Us?.Ssn ?? string.Empty).Where(char.IsDigit).ToArray());

        if (ssn.Length >= 4)
        {
            stub.Employee.Add($"SSN ending {ssn[^4..]}");
        }

        stub.Employee.Add($"Pay date: {run.PayDate:yyyy-MM-dd}");
        stub.Employee.Add($"Period: {run.PeriodStart:yyyy-MM-dd} to {run.PeriodEnd:yyyy-MM-dd}");

        // Earnings
        bool hourly = employee?.PayType == PayType.Hourly;
        decimal rate = employee?.PayRate ?? 0m;
        var earnings = new List<Row>
        {
            new("Regular pay", hourly ? Hours(line.HoursWorked) : "", hourly ? Money(rate, symbol) : "",
                Money(line.BasePay, symbol), Money(ytdLines.Sum(l => l.BasePay), symbol)),
        };

        if (us.OvertimePay != 0 || us.OvertimeHours != 0)
        {
            earnings.Add(new("Overtime pay", Hours(us.OvertimeHours), us.OvertimeHours > 0 ? Money(Math.Round(us.OvertimePay / us.OvertimeHours, 2), symbol) : "",
                Money(us.OvertimePay, symbol), Money(ytdLines.Sum(l => l.Us?.OvertimePay ?? 0m), symbol)));
        }

        decimal sickPayYtd = ytdLines.Sum(l => l.Us?.SickPay ?? 0m);
        if (us.SickPay != 0 || sickPayYtd != 0)
        {
            earnings.Add(new("Sick pay", Hours(us.SickHours), hourly ? Money(rate, symbol) : "",
                Money(us.SickPay, symbol), Money(sickPayYtd, symbol)));
        }

        if (line.Bonus != 0)
        {
            earnings.Add(new("Bonus", Current: Money(line.Bonus, symbol), Ytd: Money(ytdLines.Sum(l => l.Bonus), symbol)));
        }

        decimal cardTipsYtd = ytdLines.Sum(l => l.CardTips);
        if (line.CardTips != 0 || cardTipsYtd != 0)
        {
            earnings.Add(new(translations.Translate("Card tips"), Current: Money(line.CardTips, symbol), Ytd: Money(cardTipsYtd, symbol)));
        }

        decimal cashTipsYtd = ytdLines.Sum(l => l.CashTips);
        if (line.CashTips != 0 || cashTipsYtd != 0)
        {
            earnings.Add(new(translations.Translate("Cash tips (already received)"), Current: Money(line.CashTips, symbol), Ytd: Money(cashTipsYtd, symbol)));
        }

        // Pay from before the company used the app is not split by kind, so it is one line, which keeps the year-to-date column adding up.
        if (earlier is { GrossPay: not 0m })
        {
            earnings.Add(new("Earlier pay this year", Ytd: Money(earlier.GrossPay, symbol)));
        }

        earnings.Add(new("Gross pay", Current: Money(line.GrossPay, symbol),
            Ytd: Money(ytdLines.Sum(l => l.GrossPay) + (earlier?.GrossPay ?? 0m), symbol), Bold: true));
        stub.Sections.Add(new Section("EARNINGS", earnings));

        // A tax or deduction taken earlier in the year but not on this pay still gets a row, so each year-to-date column adds up to its total.
        var deductionRows = us.Deductions.Select(d => d.Kind)
            .Concat(ytdLines.SelectMany(l => l.Us?.Deductions ?? []).Select(d => d.Kind))
            .Concat(earlier?.UsDeductions.Select(d => d.Kind) ?? [])
            .Distinct()
            .Select(kind => (Kind: kind, OnThisPay: us.Deductions.Any(d => d.Kind == kind),
                Current: us.Deductions.Where(d => d.Kind == kind).Sum(d => d.Amount),
                Ytd: ytdLines.Sum(l => (l.Us?.Deductions ?? []).Where(x => x.Kind == kind).Sum(x => x.Amount))
                    + (earlier?.UsDeductions.Where(x => x.Kind == kind).Sum(x => x.Amount) ?? 0m)))
            .Where(x => x.OnThisPay || x.Ytd != 0)
            .Select(x => new Row(DeductionName(x.Kind), Current: Money(x.Current, symbol), Ytd: Money(x.Ytd, symbol)))
            .ToList();
        if (deductionRows.Count > 0)
        {
            stub.Sections.Add(new Section("DEDUCTIONS", deductionRows));
        }

        // Taxes
        List<UsTaxLine> ytdTaxes = ytdLines.SelectMany(l => l.Us?.Taxes ?? []).ToList();
        var taxRows = us.Taxes.Select(t => t.Code)
            .Concat(ytdTaxes.Select(t => t.Code))
            .Concat(earlier?.UsTaxes.Select(t => t.Code) ?? [])
            .Distinct()
            .Select(code => (Code: code, Current: us.Taxes.Where(t => t.Code == code).Sum(t => t.Employee),
                Ytd: ytdTaxes.Where(t => t.Code == code).Sum(t => t.Employee)
                    + (earlier?.UsTaxes.Where(x => x.Code == code).Sum(earlier.EmployeeShare) ?? 0m)))
            .Where(x => x.Current != 0 || x.Ytd != 0)
            .Select(x => new Row(TaxName(x.Code, us.Taxes.Concat(ytdTaxes), run.PayDate),
                Current: Money(x.Current, symbol), Ytd: Money(x.Ytd, symbol)))
            .ToList();
        taxRows.Add(new Row("Total taxes", Current: Money(us.Taxes.Sum(t => t.Employee), symbol),
            Ytd: Money(ytdLines.Sum(l => (l.Us?.Taxes ?? []).Sum(x => x.Employee)) + earlierTaxes, symbol), Bold: true));

        decimal uncollectedSocialSecurity = us.Taxes.Where(t => t.Code == UsTaxCodes.SocialSecurity).Sum(t => t.TipShortfall);
        if (uncollectedSocialSecurity != 0)
        {
            taxRows.Add(new Row(translations.Translate("Uncollected Social Security on tips"), Current: Money(uncollectedSocialSecurity, symbol)));
        }

        decimal uncollectedMedicare = us.Taxes.Where(t => t.Code == UsTaxCodes.Medicare).Sum(t => t.TipShortfall);
        if (uncollectedMedicare != 0)
        {
            taxRows.Add(new Row(translations.Translate("Uncollected Medicare on tips"), Current: Money(uncollectedMedicare, symbol)));
        }

        stub.Sections.Add(new Section("TAXES", taxRows));

        // Sick leave
        if (employee?.Us?.SickLeave != null)
        {
            stub.Sections.Add(new Section("SICK LEAVE",
            [
                new("Earned this period", Hours: Balance(us.SickHoursEarned)),
                new("Taken this period", Hours: Balance(us.SickHours)),
                new("Available", Hours: Balance(us.SickBalanceAfter), Bold: true),
            ]));
        }

        stub.Net = Money(line.NetPay, symbol);
        // Run lines' net pay already leaves cash tips out, and earlier tips aren't split by kind, so all of them come off.
        stub.NetYtd = Money(ytdLines.Sum(l => l.NetPay)
            + (earlier == null ? 0m : earlier.GrossPay - earlier.UsTipsReported - earlierDeductions - earlierTaxes), symbol);
        stub.Footer = $"US payroll tables {run.RateEditionId}";

        return stub;
    }

    // Approved, non-reversal runs of the pay date's year up to this run, plus this line itself.
    private static List<PayRunLine> YearToDateLines(CompanyData data, PayRun run, PayRunLine line)
    {
        var lines = data.PayRuns
            .Where(r => r.Id != run.Id
                && r.Status == PayRunStatus.Approved
                && string.IsNullOrEmpty(r.VoidsPayRunId)
                && r.PayDate.Year == run.PayDate.Year
                && r.PayDate <= run.PayDate)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == line.EmployeeId))
            .ToList();

        lines.Add(line);

        return lines;
    }

    private static void Compose(PageDescriptor page, Stub stub, PayRun run)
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
                    left.Item().Text(stub.Header[0]).FontSize(18).SemiBold();

                    foreach (string text in stub.Header.Skip(1))
                    {
                        left.Item().Text(text);
                    }
                });

                row.ConstantItem(180).AlignRight().Column(right =>
                {
                    right.Item().AlignRight().Text("PAY STATEMENT")
                        .FontSize(20).SemiBold().FontColor(Colors.Blue.Darken2);
                    right.Item().AlignRight().Text(run.Id)
                        .FontSize(12).FontColor(Colors.Grey.Darken2);
                });
            });
            col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().PaddingVertical(10).Column(col =>
        {
            col.Spacing(16);

            col.Item().Column(e =>
            {
                e.Item().Text("EMPLOYEE").FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                e.Item().PaddingTop(4).Text(stub.Employee[0]).SemiBold();

                foreach (string text in stub.Employee.Skip(1))
                {
                    e.Item().Text(text);
                }
            });

            foreach (Section section in stub.Sections)
            {
                col.Item().Column(c =>
                {
                    c.Item().Text(section.Title).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                    c.Item().PaddingTop(2).Row(r =>
                    {
                        r.RelativeItem();
                        r.ConstantItem(50).AlignRight().Text(section.Rows.Any(x => x.Hours.Length > 0) ? "Hours" : "").FontSize(8).FontColor(Colors.Grey.Darken1);
                        r.ConstantItem(65).AlignRight().Text(section.Rows.Any(x => x.Rate.Length > 0) ? "Rate" : "").FontSize(8).FontColor(Colors.Grey.Darken1);
                        r.ConstantItem(85).AlignRight().Text(section.Rows.Any(x => x.Current.Length > 0) ? "This period" : "").FontSize(8).FontColor(Colors.Grey.Darken1);
                        r.ConstantItem(90).AlignRight().Text(section.Rows.Any(x => x.Ytd.Length > 0) ? "Year to date" : "").FontSize(8).FontColor(Colors.Grey.Darken1);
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
                                Cell(r.ConstantItem(50).AlignRight().Text(row.Hours), row.Bold);
                                Cell(r.ConstantItem(65).AlignRight().Text(row.Rate), row.Bold);
                                Cell(r.ConstantItem(85).AlignRight().Text(row.Current), row.Bold);
                                Cell(r.ConstantItem(90).AlignRight().Text(row.Ytd), row.Bold);
                            });
                        }
                    });
                });
            }

            col.Item().Background(Colors.Grey.Lighten4).Padding(12).Row(r =>
            {
                r.RelativeItem().Text("NET PAY").FontSize(12).SemiBold();
                r.ConstantItem(140).AlignRight().Column(n =>
                {
                    n.Item().AlignRight().Text(stub.Net).FontSize(14).SemiBold();
                    n.Item().AlignRight().Text($"Year to date {stub.NetYtd}").FontSize(8).FontColor(Colors.Grey.Darken1);
                });
            });
        });

        page.Footer().AlignCenter().Text(stub.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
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

    // A US address has no comma before the ZIP code.
    private static string CityLine(string? city, string? state, string? zip)
    {
        string region = string.Join(" ", new[] { state, zip }.Where(s => !string.IsNullOrWhiteSpace(s)));

        return string.Join(", ", new[] { city, region }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    private static void AddIfAny(List<string> list, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            list.Add(value);
        }
    }

    /// <summary>The name a pay gave the tax, or for one only on pay from before the app, a name from its code.</summary>
    private static string TaxName(string code, IEnumerable<UsTaxLine> paid, DateTime payDate)
    {
        if (paid.FirstOrDefault(t => t.Code == code && t.Name.Length > 0) is { } named)
        {
            return named.Name;
        }

        string[] parts = code.Split(':');
        UsPayrollRateService rates = UsPayrollRateService.Shared;

        // The tables give local and program names, read only once loaded so a stub never waits on them.
        UsPayrollRateTable? edition = rates.IsLoaded && parts[0] is "local" or "program" ? rates.GetForDate(payDate) : null;
        return parts[0] switch
        {
            UsTaxCodes.Federal => "Federal income tax",
            UsTaxCodes.SocialSecurity => "Social Security",
            UsTaxCodes.Medicare => "Medicare",
            "state" when parts.Length > 1 => $"{UsStates.Name(parts[1])} income tax",
            "sui" when parts.Length > 1 => $"{UsStates.Name(parts[1])} unemployment",
            "local" when parts.Length > 1 => edition?.Area(code["local:".Length..])?.Name ?? code["local:".Length..],
            "program" when parts.Length > 2 => edition?.StateFor(parts[1], payDate)?.Programs
                .FirstOrDefault(p => string.Equals(p.Code, parts[2], StringComparison.OrdinalIgnoreCase))?.Name
                ?? $"{UsStates.Name(parts[1])} {parts[2]}",
            _ => code,
        };
    }

    private static string DeductionName(UsDeductionKind kind) => kind switch
    {
        UsDeductionKind.Traditional401k => "Traditional 401(k)",
        UsDeductionKind.SimpleIra => "SIMPLE IRA",
        UsDeductionKind.Section125Health => "Section 125 health",
        UsDeductionKind.Hsa => "HSA",
        _ => kind.ToString(),
    };

    private static string Hours(decimal hours) => hours == 0 ? "" : $"{hours:0.##}";

    private static string Balance(decimal hours) => $"{hours:0.##}";

    private static string Money(decimal value, string symbol) => MoneyFormat.Format(value, symbol, 2);
}
