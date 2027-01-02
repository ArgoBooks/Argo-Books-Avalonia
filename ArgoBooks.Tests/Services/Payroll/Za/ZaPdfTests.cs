using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

public class ZaPdfTests
{
    private static string Text(IEnumerable<string> lines) => string.Join("\n", lines);

    private static int PageCount(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF", text);
        return int.Parse(Regex.Match(text, @"/Type\s*/Pages\b.*?/Count\s+(\d+)", RegexOptions.Singleline).Groups[1].Value);
    }

    /// <summary>Wraps every string it is given, so a test can see which text went through translation.</summary>
    private sealed class MarkingTranslator : ITranslationProvider
    {
        public string Translate(string text) => "«" + text + "»";
    }

    private static ZaPayItem Worked(ZaPayItemKind kind, string name, decimal hours, decimal rate) => new()
    {
        Code = ZaIrp5Codes.Salary,
        Kind = kind,
        Name = name,
        Hours = hours,
        Rate = rate,
        Amount = hours * rate,
        Taxable = hours * rate,
    };

    /// <summary>Lerato's week to Friday 18 December 2026: 40 ordinary hours at R32.00 and 5 Sunday hours at double.</summary>
    private static (CompanyData Data, PayRun Run, PayRunLine Line) LeratosSundayWeek()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee lerato = ZaTestRuns.Find(data, "Lerato");
        PayRunLine line = ZaTestRuns.Line(lerato, 52, 40m,
            [Worked(ZaPayItemKind.Wages, ZaPayItemNames.Wages, 40m, 32m), Worked(ZaPayItemKind.Sunday, ZaPayItemNames.Sunday, 5m, 64m)],
            [ZaTestRuns.Uif(16.00m, 1_600m), ZaTestRuns.Sdl(16.00m)],
            1_600m);
        line.Za!.SundayHours = 5m;
        PayRun run = ZaTestRuns.Add(data, new DateTime(2026, 12, 18), new DateTime(2026, 12, 12), new DateTime(2026, 12, 18), line);
        return (data, run, line);
    }

    [Fact]
    public void LeratosSundayWeekPayslipShowsTheHoursAndRatesSection33AsksFor()
    {
        (CompanyData data, PayRun run, PayRunLine line) = LeratosSundayWeek();

        IReadOnlyList<string> lines = ZaPayslipPdfRenderer.Lines(ZaPayslips.For(data, run, line));
        string text = Text(lines);

        foreach (string expected in new[] { "Ordinary hours", "40.00", "32.00", "1,280.00", "Sunday hours", "5.00", "64.00", "320.00", "1,600.00", "16.00", "1,584.00", "Overtime rate", "48.00" })
        {
            Assert.Contains(expected, text);
        }

        Assert.DoesNotContain("Employment Tax Incentive", text);
        Assert.Contains("PAYSLIP | Pay period 2026-12-12 to 2026-12-18 | Paid on 2026-12-18", lines);
        Assert.Contains("Ordinary hours | 40.00 | 32.00 | 1,280.00", lines);
        Assert.Contains("Sunday hours | 5.00 | 64.00 | 320.00", lines);
        Assert.Contains("Gross pay | 1,600.00", lines);
        Assert.Contains("UIF (unemployment insurance) | 16.00", lines);
        Assert.Contains("NET PAY | R1,584.00", lines);
        Assert.Contains("Ordinary rate R32.00 an hour · Overtime rate R48.00 an hour", lines);
        Assert.Contains("The company also paid: UIF 16.00 · SDL 16.00", lines);
        Assert.Contains("Employee number | 006", lines);
        Assert.Contains("Job title | Barista", lines);
    }

    [Fact]
    public void NaledisDecemberPayslipShowsHerFundsAndBenefitsButNotTheIncentive()
    {
        CompanyData data = ZaSampleStaff.Company();
        ZaTestRuns.December(data);
        Employee naledi = ZaTestRuns.Find(data, "Naledi");
        PayRun run = data.PayRuns.Single(r => r.Lines.Any(l => l.EmployeeId == naledi.Id));
        PayRunLine line = run.Lines.Single(l => l.EmployeeId == naledi.Id);
        line.Za!.Statutory.Add(new PayrollStatutoryLine
        {
            Code = ZaStatutoryCodes.Eti,
            Name = ZaStatutoryCodes.EtiName,
            AgencyId = ZaStatutoryCodes.SarsAgency,
            AgencyName = ZaStatutoryCodes.SarsName,
            Employer = -3_000m,
        });

        IReadOnlyList<string> lines = ZaPayslipPdfRenderer.Lines(ZaPayslips.For(data, run, line));
        string text = Text(lines);

        foreach (string expected in new[] { "Pension fund", "4,875.00", "Medical aid", "3,450.00", "45,501.55", "Taxable benefits" })
        {
            Assert.Contains(expected, text);
        }

        Assert.DoesNotContain("Employment Tax Incentive", text);
        Assert.DoesNotContain("3,000.00", text);
        Assert.Contains("PAYE (income tax) | 16,996.33", lines);
        Assert.Contains("Pension fund | 4,875.00", lines);
        Assert.Contains("Medical aid | 3,450.00", lines);
        Assert.Contains("NET PAY | R45,501.55", lines);
        Assert.Contains("The company also paid: UIF 177.12 · SDL 683.75 · Pension fund 4,875.00 · Medical aid 3,450.00", lines);
        Assert.Contains(lines, l => l.StartsWith("Taxable benefits: ", StringComparison.Ordinal) && l.Contains("Pension fund 4,875.00") && l.Contains("Medical aid 3,450.00"));
    }

    [Fact]
    public void PayslipsRenderOnePageEachWithEveryLabelTranslated()
    {
        (CompanyData data, PayRun run, PayRunLine line) = LeratosSundayWeek();
        ZaPayslip slip = ZaPayslips.For(data, run, line);

        Assert.Equal(2, PageCount(ZaPayslipPdfRenderer.Render([slip, slip], DefaultTranslationProvider.Instance)));

        IReadOnlyList<string> marked = ZaPayslipPdfRenderer.Lines(slip, new MarkingTranslator());
        Assert.Contains("«Ordinary hours» | 40.00 | 32.00 | 1,280.00", marked);
        Assert.Contains("«NET PAY» | R1,584.00", marked);
        Assert.Contains("«The company also paid: «UIF» 16.00 · «SDL» 16.00»", marked);
    }

    /// <summary>Ayesha's leaver's certificate, and an ETI month that must never print.</summary>
    private static ZaCertificate AyeshasCertificate() => new()
    {
        Number = "723076789120270200000000000007",
        Kind = ZaCertificateKind.Irp5,
        Nature = "A",
        TaxYear = 2027,
        Period = ZaCertificates.AnnualPeriod,
        From = new DateTime(2026, 3, 1),
        To = new DateTime(2027, 1, 29),
        PeriodsInYear = 12m,
        PeriodsWorked = 11m,
        EmployeeId = "EMP-003",
        EmployeeNumber = "003",
        Surname = "Patel",
        FirstNames = "Ayesha",
        Initials = "A",
        IdNumber = "9509020449089",
        DateOfBirth = new DateTime(1995, 9, 2),
        IncomeTaxNumber = "1044567897",
        Sic7Code = "10710",
        WorkNumber = "0214620188",
        WorkAddress = new ZaAddress { StreetNumber = "14", Street = "Kloof Street", Suburb = "Gardens", City = "Cape Town", PostalCode = "8001" },
        Residential = new ZaAddress { StreetNumber = "22", Street = "Rose Street", Suburb = "Bo-Kaap", City = "Cape Town", PostalCode = "8001" },
        Income = [new("3601", 242_000m), new("3605", 28_600m), new("3713", 5_500m)],
        GrossTaxable = 276_100m,
        Paye = 37_477.00m,
        Uif = 3_896.64m,
        Sdl = 2_761.00m,
        TotalTax = 44_134.64m,
        EtiIndicator = false,
        EtiFrom = new DateTime(2023, 5, 2),
        EtiMonths = [new ZaEtiCertificateMonth("03", 0, 195m, 22_500m, 30.23m, 115.38m, 0m)],
    };

    [Fact]
    public void AyeshasIrp5PrintsHerCodesInOrderAndNoIncentiveField()
    {
        CompanyData data = ZaSampleStaff.Company();

        IReadOnlyList<string> lines = ZaIrp5PdfRenderer.Lines(AyeshasCertificate(), copy: false, data);
        string text = Text(lines);

        foreach (string expected in new[] { "723076789120270200000000000007", "3601", "242,000", "4149", "44,134.64" })
        {
            Assert.Contains(expected, text);
        }

        Assert.DoesNotContain("7002", text);
        Assert.DoesNotContain("3026", text);
        Assert.DoesNotContain(ZaIrp5PdfRenderer.CopySentence, text);

        string[] rows =
        [
            "3601 | Salary and wages | 242,000",
            "3605 | Annual payment | 28,600",
            "3713 | Other allowances | 5,500",
            "3699 | Gross taxable income | 276,100",
            "4102 | PAYE | 37,477.00",
            "4141 | UIF | 3,896.64",
            "4142 | SDL | 2,761.00",
            "4149 | Total tax, UIF and SDL | 44,134.64",
        ];
        List<int> at = rows.Select(r => lines.ToList().IndexOf(r)).ToList();
        Assert.DoesNotContain(-1, at);
        Assert.Equal(at.Order().ToList(), at);

        Assert.Contains("EMPLOYEE'S TAX CERTIFICATE (IRP5) | Tax year 2027", lines);
        Assert.Contains("Name | Patel, Ayesha", lines);
        Assert.Contains("Period | 2026-03-01 to 2027-01-29", lines);
        Assert.Contains("Pay periods in the year | 12.0000", lines);
        Assert.Contains("Pay periods worked | 11.0000", lines);
        Assert.Contains("PAYE reference | 7230767891", lines);
        Assert.Contains("Business address | 14 Kloof Street, Gardens, Cape Town 8001", lines);
    }

    [Fact]
    public void TheMedicalCreditsPrintAfterTheTotalTheyAreNotPartOf()
    {
        ZaCertificate certificate = AyeshasCertificate();
        certificate.MedicalCredit = 4_392.00m;
        certificate.AdditionalMedicalCredit = 1_250.50m;

        List<string> lines = ZaIrp5PdfRenderer.Lines(certificate, copy: false, ZaSampleStaff.Company()).ToList();

        List<int> at = new[] { "4142", "4149", "4116", "4120" }.Select(code => lines.FindIndex(l => l.StartsWith(code + " | ", StringComparison.Ordinal))).ToList();
        Assert.DoesNotContain(-1, at);
        Assert.Equal(at.Order().ToList(), at);
    }

    [Fact]
    public void AYearEndIrp5BeforeTheEmp501IsAcceptedSaysItIsACopyOnEveryPage()
    {
        CompanyData data = ZaSampleStaff.Company();

        Assert.Contains(ZaIrp5PdfRenderer.CopySentence, Text(ZaIrp5PdfRenderer.Lines(AyeshasCertificate(), copy: true, data)));
        Assert.Equal(2, PageCount(ZaIrp5PdfRenderer.Render([AyeshasCertificate(), AyeshasCertificate()], true, data, DefaultTranslationProvider.Instance)));
        Assert.Contains("4149 | «Total tax, UIF and SDL» | 44,134.64", ZaIrp5PdfRenderer.Lines(AyeshasCertificate(), copy: true, data, new MarkingTranslator()));
    }

    [Fact]
    public void AyeshasUi19HasHerDatesReasonAndTheUifReference()
    {
        CompanyData data = ZaSampleStaff.Company();
        ZaTestRuns.AyeshaToLeaving(data);
        Employee ayesha = ZaTestRuns.Find(data, "Ayesha");

        ZaUi19 form = ZaUi19.For(data, ayesha);
        IReadOnlyList<string> lines = ZaUi19PdfRenderer.Lines(form);
        string text = Text(lines);

        foreach (string expected in new[] { "2023-05-02", "2027-01-29", "Resigned", "264875/7" })
        {
            Assert.Contains(expected, text);
        }

        Assert.Contains("Monthly remuneration | R22,500.00", lines);
        Assert.Contains("Hours worked a month | 195.00", lines);
        Assert.Contains("UIF contributed | Yes", lines);
        Assert.Contains("PAYE reference | 7230767891", lines);
        Assert.Equal(
            new[] { new DateTime(2026, 8, 1), new DateTime(2026, 9, 1), new DateTime(2026, 10, 1), new DateTime(2026, 11, 1), new DateTime(2026, 12, 1), new DateTime(2027, 1, 1) },
            form.Months.Select(m => m.Month).ToArray());
        Assert.Equal(1, PageCount(ZaUi19PdfRenderer.Render(form, DefaultTranslationProvider.Instance)));
    }

    [Fact]
    public void TheCertificateOfServiceGivesTheReasonOnlyWhenAsked()
    {
        CompanyData data = ZaSampleStaff.Company();
        ZaTestRuns.AyeshaToLeaving(data);
        Employee ayesha = ZaTestRuns.Find(data, "Ayesha");

        string without = Text(ZaServiceCertificatePdfRenderer.Lines(ZaServiceCertificate.For(data, ayesha, withReason: false)));
        ZaServiceCertificate asked = ZaServiceCertificate.For(data, ayesha, withReason: true);
        string with = Text(ZaServiceCertificatePdfRenderer.Lines(asked));

        Assert.DoesNotContain("She left because", without);
        Assert.Contains("She left because she resigned.", with);
        Assert.Contains("Ayesha Patel worked for Fynbos Bakery (Pty) Ltd, 14 Kloof Street, Gardens, Cape Town 8001, ", with);
        Assert.Contains(" from 2023-05-02 to 2027-01-29 as Café manager.", with);
        Assert.Contains("Her pay when she left was R22,500.00 a month.", with);
        Assert.Equal(1, PageCount(ZaServiceCertificatePdfRenderer.Render(asked, DefaultTranslationProvider.Instance)));
    }

    [Fact]
    public void TheCoidaFiguresShowEmployeesAndDirectorsApartUnderTheYearsMaximum()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee Find(string name) => ZaTestRuns.Find(data, name);
        ZaCoidaPerson Person(string name, decimal earnings) => new(Find(name), earnings, earnings);
        List<(DateTime Month, int Employees, int Directors)> headcount = Enumerable.Range(0, 12)
            .Select(i => new DateTime(2026, 3, 1).AddMonths(i))
            .Select(m => (m, m.Year == 2027 ? 0 : m.Month < 7 ? 4 : 5, m.Year == 2027 ? 0 : 1))
            .ToList();
        var figures = new ZaCoidaReturn(
            2027,
            [Person("Pieter", 280_000.00m), Person("Ayesha", 242_000.00m), Person("Sipho", 54_000.00m), Person("Thabo", 72_332.31m), Person("Lerato", 34_880.00m)],
            [Person("Naledi", 650_000.00m)],
            683_212.31m,
            650_000.00m,
            headcount,
            1_333_212.31m);

        IReadOnlyList<string> lines = ZaCoidaPdfRenderer.Lines(figures, data);
        string text = Text(lines);

        foreach (string expected in new[] { "683,212.31", "650,000.00", "668,000" })
        {
            Assert.Contains(expected, text);
        }

        Assert.Contains("Return of Earnings figures 2026/27", lines);
        Assert.Contains("Employees (earnings capped at R668,000 each) | 5 | 683,212.31", lines);
        Assert.Contains("Directors and members (earnings capped at R668,000 each) | 1 | 650,000.00", lines);
        Assert.Contains("COIDA registration number | 990001234567", lines);
        Assert.Contains("2026-07 | 5 | 1", lines);
        Assert.Contains("Estimated earnings for 2027/28: R1,333,212.31", lines);
        Assert.Contains(ZaCoidaPdfRenderer.Note, lines);
        Assert.Equal(1, PageCount(ZaCoidaPdfRenderer.Render(figures, data, DefaultTranslationProvider.Instance)));
    }
}
