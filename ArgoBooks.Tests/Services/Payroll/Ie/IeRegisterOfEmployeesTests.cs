using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// Design 8.4: everyone employed in the year, casual and part-time included, with name, address, PPSN, start date and leave date.
public class IeRegisterOfEmployeesTests : IDisposable
{
    private const string CiaraId = "EMP-CIARA";
    private const string SeanId = "EMP-SEAN";
    private const string RoisinId = "EMP-ROISIN";

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-register-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IePayrollService Service() => new(rates: new IePayrollRateService(new UsCachePlatformService(_cache)));

    /// <summary>Corrib Bakehouse after January's runs, with a casual worker who has no PPSN yet, someone who left in 2026 and someone starting in 2028.</summary>
    private CompanyData Company()
    {
        CompanyData data = IeSampleCompany.Company();
        data.Settings.Company.Name = "Corrib Bakehouse Limited";
        data.Settings.Company.Address = "14 Dominick Street Lower";
        data.Settings.Company.City = "Galway";
        data.Settings.Company.PostalCode = "H91 X2R4";
        IeEmployee siobhan = IeSampleCompany.Employee(data, IeSampleCompany.SiobhanId).Ie!;
        siobhan.AddressLines = ["12 Sea Road", "Salthill", ""];
        siobhan.County = "Galway";
        siobhan.Eircode = "H91 AB12";

        data.Employees.Add(Person(CiaraId, "Ciara", "Doyle", "", new DateTime(2027, 6, 5), null, ie => ie.AddressLines = ["3 Quay Street"]));
        data.Employees.Add(Person(SeanId, "Seán", "Ó Briain", "0000005K", new DateTime(2024, 3, 4), new DateTime(2026, 11, 27), _ => { }, archived: true));
        data.Employees.Add(Person(RoisinId, "Róisín", "Ní Mhurchú", "0000006M", new DateTime(2028, 1, 10), null, _ => { }));

        IePayrollService service = Service();
        IeSampleCompany.RunWeeks(service, data);
        IeSampleCompany.January(service, data);
        return data;
    }

    private static Employee Person(string id, string first, string family, string ppsn, DateTime start, DateTime? end, Action<IeEmployee> more, bool archived = false)
    {
        var ie = new IeEmployee { FirstName = first, FamilyName = family, Ppsn = ppsn, Salaries = [new IeSalary { From = start, Amount = 15m }] };
        more(ie);
        return new Employee
        {
            Id = id,
            Name = $"{first} {family}",
            PayType = PayType.Hourly,
            PayFrequency = PayFrequency.Weekly,
            PayRate = 15m,
            StartDate = start,
            EndDate = end,
            IsArchived = archived,
            Province = string.Empty,
            Ie = ie,
        };
    }

    private static int PageCount(byte[] pdf) =>
        int.Parse(Regex.Match(Encoding.Latin1.GetString(pdf), @"/Type\s*/Pages\b.*?/Count\s+(\d+)", RegexOptions.Singleline).Groups[1].Value);

    [Fact]
    public void TwentyTwentySevenHoldsEveryoneEmployedThatYearByFamilyName()
    {
        CompanyData data = Company();

        IReadOnlyList<IeRegisterRow> rows = IeRegisterOfEmployees.Rows(data, 2027);

        Assert.Equal(
            new[] { IeSampleCompany.AoifeId, IeSampleCompany.TomasId, CiaraId, IeSampleCompany.NiamhId, IeSampleCompany.CianId, IeSampleCompany.DarraghId, IeSampleCompany.SiobhanId },
            rows.Select(r => r.EmployeeId));
    }

    [Fact]
    public void ALeaverAStarterAndSomeoneWithoutAPpsnEachHaveTheirRow()
    {
        CompanyData data = Company();

        IReadOnlyList<IeRegisterRow> rows = IeRegisterOfEmployees.Rows(data, 2027);

        Assert.Equal(new IeRegisterRow(IeSampleCompany.TomasId, "Tomás Byrne", "", "1234567T", new DateTime(2023, 4, 3), new DateTime(2027, 1, 29)),
            rows.Single(r => r.EmployeeId == IeSampleCompany.TomasId));
        Assert.Equal(new IeRegisterRow(IeSampleCompany.NiamhId, "Niamh Kelly", "", "0000009R", new DateTime(2027, 1, 11), null),
            rows.Single(r => r.EmployeeId == IeSampleCompany.NiamhId));
        Assert.Equal(new IeRegisterRow(CiaraId, "Ciara Doyle", "3 Quay Street", "", new DateTime(2027, 6, 5), null),
            rows.Single(r => r.EmployeeId == CiaraId));
        Assert.Equal("12 Sea Road, Salthill, Galway, H91 AB12", rows.Single(r => r.EmployeeId == IeSampleCompany.SiobhanId).Address);
    }

    [Fact]
    public void ATownNamedAfterItsCountyIsWrittenOnce()
    {
        CompanyData data = Company();
        IeEmployee ie = IeSampleCompany.Employee(data, IeSampleCompany.CianId).Ie!;
        ie.AddressLines = ["17 Seamus Quirke Road", "Galway"];
        ie.County = "Galway";
        ie.Eircode = "H91 T8C3";

        Assert.Equal("17 Seamus Quirke Road, Galway, H91 T8C3", IeRegisterOfEmployees.Rows(data, 2027).Single(r => r.EmployeeId == IeSampleCompany.CianId).Address);
    }

    [Fact]
    public void EachYearHoldsOnlyThePeopleEmployedInIt()
    {
        CompanyData data = Company();

        Assert.Equal(new[] { SeanId }, IeRegisterOfEmployees.Rows(data, 2026).Select(r => r.EmployeeId).Where(id => id is SeanId or RoisinId or CiaraId));
        Assert.DoesNotContain(IeRegisterOfEmployees.Rows(data, 2027), r => r.EmployeeId is SeanId or RoisinId);
        Assert.Contains(IeRegisterOfEmployees.Rows(data, 2028), r => r.EmployeeId == RoisinId);
        Assert.DoesNotContain(IeRegisterOfEmployees.Rows(data, 2028), r => r.EmployeeId == IeSampleCompany.TomasId);
    }

    [Fact]
    public void AnArchivedEmployeeWithNoLeaveDateCountsUpToTheirLastPay()
    {
        CompanyData data = Company();
        Employee darragh = IeSampleCompany.Employee(data, IeSampleCompany.DarraghId);
        darragh.IsArchived = true;

        Assert.Contains(IeRegisterOfEmployees.Rows(data, 2027), r => r.EmployeeId == IeSampleCompany.DarraghId);
        Assert.DoesNotContain(IeRegisterOfEmployees.Rows(data, 2028), r => r.EmployeeId == IeSampleCompany.DarraghId);
    }

    [Fact]
    public void TheYearsOnOfferAreTheYearsWithPayAndThisYear()
    {
        CompanyData data = Company();

        Assert.Equal(new[] { 2028, 2027 }, IeRegisterOfEmployees.Years(data, new DateTime(2028, 3, 1)));
        Assert.Equal(new[] { 2027 }, IeRegisterOfEmployees.Years(data, IeSampleCompany.January29));
    }

    [Fact]
    public void TheSpreadsheetHasTheRegistersFiveColumns()
    {
        CompanyData data = Company();

        using var stream = new MemoryStream(IeRegisterOfEmployees.Spreadsheet(data, 2027));
        using var workbook = new XLWorkbook(stream);
        IXLWorksheet sheet = workbook.Worksheets.Single();

        Assert.Equal("Register of Employees 2027", sheet.Name);
        Assert.Equal(new[] { "Name", "Address", "PPSN", "Start date", "Leave date" }, Enumerable.Range(1, 5).Select(c => sheet.Cell(1, c).GetString()));
        Assert.True(sheet.Cell(1, 6).IsEmpty());
        Assert.Equal(8, sheet.LastRowUsed()!.RowNumber());

        IXLRow tomas = sheet.Row(3);
        Assert.Equal(("Tomás Byrne", "1234567T"), (tomas.Cell(1).GetString(), tomas.Cell(3).GetString()));
        Assert.Equal((new DateTime(2023, 4, 3), new DateTime(2027, 1, 29)), (tomas.Cell(4).GetDateTime(), tomas.Cell(5).GetDateTime()));
        IXLRow ciara = sheet.Row(4);
        Assert.Equal(("Ciara Doyle", "3 Quay Street", ""), (ciara.Cell(1).GetString(), ciara.Cell(2).GetString(), ciara.Cell(3).GetString()));
        Assert.True(ciara.Cell(5).IsEmpty());
    }

    [Fact]
    public void ThePdfListsTheSameRowsAndRenders()
    {
        CompanyData data = Company();

        IReadOnlyList<string> lines = IeRegisterOfEmployees.Lines(data, 2027);
        byte[] pdf = IeRegisterOfEmployees.Pdf(data, 2027);

        Assert.Equal(
            new[]
            {
                "Corrib Bakehouse Limited",
                "Register of Employees 2027",
                "14 Dominick Street Lower, Galway H91 X2R4",
                "Employer registration number 1234567FA",
                "Name | Address | PPSN | Start date | Leave date",
            },
            lines.Take(5));
        Assert.Contains("Tomás Byrne |  | 1234567T | 03/04/2023 | 29/01/2027", lines);
        Assert.Contains("Ciara Doyle | 3 Quay Street |  | 05/06/2027 | ", lines);
        Assert.Contains("Siobhán Walsh | 12 Sea Road, Salthill, Galway, H91 AB12 | 0000003F | 06/09/2021 | ", lines);
        Assert.Equal(IeRegisterOfEmployees.Note, lines[^1]);
        Assert.StartsWith("%PDF", Encoding.Latin1.GetString(pdf, 0, 4));
        Assert.Equal(1, PageCount(pdf));
    }

    [Fact]
    public void AYearWithNobodySaysSo()
    {
        CompanyData data = Company();

        IReadOnlyList<string> lines = IeRegisterOfEmployees.Lines(data, 2018);

        Assert.Empty(IeRegisterOfEmployees.Rows(data, 2018));
        Assert.Contains("Nobody was employed in 2018.", lines);
        Assert.Equal(1, PageCount(IeRegisterOfEmployees.Pdf(data, 2018)));
    }

    [Fact]
    public void EveryHeadingGoesThroughTheTranslator()
    {
        CompanyData data = Company();

        IReadOnlyList<string> lines = IeRegisterOfEmployees.Lines(data, 2027, new Bracketed());

        Assert.Contains("[Register of Employees 2027]", lines);
        Assert.Contains("[Name] | [Address] | PPSN | [Start date] | [Leave date]", lines);
    }

    /// <summary>Puts every string it is given in brackets, so a test can see which ones were translated.</summary>
    private sealed class Bracketed : ITranslationProvider
    {
        public string Translate(string text) => $"[{text}]";
    }
}
