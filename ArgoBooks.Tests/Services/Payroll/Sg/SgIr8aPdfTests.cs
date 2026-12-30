using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The printed Form IR8A and Appendix 8A (design P12) for the sample bakery's 2026, from the year's IR8A figures (design 3.5).</summary>
public class SgIr8aPdfTests
{
    private static readonly DateTime DeclaredOn = new(2027, 1, 8);

    private static CompanyData Bakery()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        data.Settings.Company.Name = "Kampong Glam Bakehouse Pte. Ltd.";
        data.Settings.Company.Address = "45 Bussorah Street";
        data.Settings.Company.City = "Singapore";
        data.Settings.Company.PostalCode = "199463";
        data.Settings.Company.SgPayroll = SgSampleStaff.Setup();
        return data;
    }

    private static int PageCount(byte[] pdf) =>
        int.Parse(Regex.Match(Encoding.Latin1.GetString(pdf), @"/Type\s*/Pages\b.*?/Count\s+(\d+)", RegexOptions.Singleline).Groups[1].Value);

    [Fact]
    public void FarahsIr8aHasTheYearAndHerRoundedBoxes()
    {
        CompanyData data = Bakery();
        SgIr8aFigures farah = SgIr8a.For(data, 2026).Single(f => f.EmployeeId == "EMP-001");

        IReadOnlyList<string> lines = SgIr8aPdfRenderer.Lines(data, farah, 2026, declaredOn: DeclaredOn);

        Assert.Equal("Kampong Glam Bakehouse Pte. Ltd.", lines[0]);
        Assert.Contains("Form IR8A", lines);
        Assert.Contains("Year of Assessment 2027", lines);
        Assert.Contains("Return of employee's remuneration for the year ended 31 Dec 2026", lines);
        Assert.Contains("Employer's tax ref. no. or UEN | 201912345K", lines);
        Assert.Contains("Employee's tax ref. no. | NRIC S7812345A", lines);
        Assert.Contains("Full name as on NRIC, FIN or passport | Farah Rahman", lines);
        Assert.Contains("Date of birth | 14-03-1978", lines);
        Assert.Contains("Sex | Female", lines);
        Assert.Contains("Residential address | Blk 5 Jalan Sultan, #04-12, Singapore 199005", lines);
        Assert.Contains("Designation | Managing director", lines);
        Assert.Contains("Bank the salary is paid into | DBS/POSB", lines);
        Assert.Contains("a) | Gross salary, fees, leave pay, wages and overtime pay | 108,000", lines);
        Assert.Contains("b) | Bonus (non-contractual bonus paid in 2026 and contractual bonus) | 9,000", lines);
        Assert.Contains("d1 | Allowances | 0", lines);
        Assert.Contains("Total of items d1 to d8 | 0", lines);
        Assert.Contains("Employee's compulsory CPF contribution, less any amount refunded | 20,400", lines);
        Assert.Contains("Donations deducted from salary for Yayasan Mendaki Fund, Community Chest, SINDA, CDAC or ECF | 97", lines);
        Assert.Contains("Contributions deducted from salary to the Mosque Building Fund | 194", lines);
        Assert.Contains("Name of the authorised person making the declaration | Farah Rahman", lines);
        Assert.Contains("Tel. no. or email | 6291 4455 / farah@kgbakehouse.sg", lines);
        Assert.Contains("Date | 08-01-2027", lines);
    }

    [Fact]
    public void ArjunsSalaryDropsTheCentsAndTheDeductionsRoundUp()
    {
        CompanyData data = Bakery();
        SgIr8aFigures arjun = SgIr8a.For(data, 2026).Single(f => f.EmployeeId == "EMP-004");

        IReadOnlyList<string> lines = SgIr8aPdfRenderer.Lines(data, arjun, 2026, declaredOn: DeclaredOn);

        Assert.Contains("a) | Gross salary, fees, leave pay, wages and overtime pay | 28,988", lines);
        Assert.Contains("b) | Bonus (non-contractual bonus paid in 2026 and contractual bonus) | 2,400", lines);
        Assert.Contains("Employee's compulsory CPF contribution, less any amount refunded | 5,375", lines);
        Assert.Contains("Donations deducted from salary for Yayasan Mendaki Fund, Community Chest, SINDA, CDAC or ECF | 64", lines);
    }

    [Fact]
    public void NurulsAllowancesGoInD1AndTheTotal()
    {
        CompanyData data = Bakery();
        SgIr8aFigures nurul = SgIr8a.For(data, 2026).Single(f => f.EmployeeId == "EMP-003");

        IReadOnlyList<string> lines = SgIr8aPdfRenderer.Lines(data, nurul, 2026, declaredOn: DeclaredOn);

        Assert.Contains("d1 | Allowances | 1,800", lines);
        Assert.Contains("Total of items d1 to d8 | 1,800", lines);
        Assert.Contains("Contributions deducted from salary to the Mosque Building Fund | 136", lines);
    }

    [Fact]
    public void TheFormsPrintOnePagePerEmployee()
    {
        CompanyData data = Bakery();
        IReadOnlyList<SgIr8aFigures> rows = SgIr8a.For(data, 2026);

        byte[] pdf = SgIr8aPdfRenderer.Render(data, rows, 2026, declaredOn: DeclaredOn);

        Assert.StartsWith("%PDF", Encoding.Latin1.GetString(pdf));
        Assert.Equal(7, PageCount(pdf));
    }

    [Fact]
    public void Appendix8aTotalsTheHousingTheEmployerPaysFor()
    {
        CompanyData data = Bakery();
        Employee tan = data.Employees.Single(e => e.Id == "EMP-002");
        SgYearBenefits housing = SgIr8aSampleCompany.Housing();

        IReadOnlyList<string> lines = SgAppendix8aPdfRenderer.Lines(data, tan, housing, 2026, declaredOn: DeclaredOn);

        Assert.Contains("Appendix 8A", lines);
        Assert.Contains("Year of Assessment 2027", lines);
        Assert.Contains("Value of benefits-in-kind for the year ended 31 Dec 2026", lines);
        Assert.Contains("Employee's tax ref. no. | NRIC S8023456B", lines);
        Assert.Contains("1 | Address | Blk 88 Tiong Bahru Road, #10-21", lines);
        Assert.Contains("Period of occupation | 01-01-2026 to 31-12-2026", lines);
        Assert.Contains("Number of days | 365", lines);
        Assert.Contains("Number of employees sharing the premises | 2", lines);
        Assert.Contains("2c | Rent paid by the employer, furniture and fittings included | 24,000.00", lines);
        Assert.Contains("2e | Total rent paid by the employee | 6,000.00", lines);
        Assert.Contains("2f | Total taxable value of the place of residence (2d − 2e) | 18,000.00", lines);
        Assert.Contains("2g | Utilities, telephone, suitcase, golf bag, camera and electronic gadgets | 1,200.00", lines);
        Assert.Contains("2j | Taxable value of utilities and housekeeping costs (2g + 2h + 2i) | 1,200.00", lines);
        Assert.Contains("Total value of benefits-in-kind (items 2 to 4), for item d8 of Form IR8A | 19,200.00", lines);
    }

    [Fact]
    public void TheIr8aCarriesTheAppendix8aTotalInD8WithoutTheCents()
    {
        CompanyData data = Bakery();
        Employee tan = data.Employees.Single(e => e.Id == "EMP-002");
        SgYearBenefits housing = SgIr8aSampleCompany.Housing();
        housing.Accommodation[0].Utilities = 1_200.75m;
        tan.Sg!.Benefits.Add(housing);

        IReadOnlyList<string> lines = SgIr8aPdfRenderer.Lines(data, SgIr8a.ForEmployee(data, tan, 2026), 2026, declaredOn: DeclaredOn);
        byte[] pdf = SgAppendix8aPdfRenderer.Render(data, [(tan, housing)], 2026, declaredOn: DeclaredOn);

        Assert.Contains("d8 | Value of benefits-in-kind (Appendix 8A) | 19,200", lines);
        Assert.Contains("Total of items d1 to d8 | 19,200", lines);
        Assert.Equal(1, PageCount(pdf));
    }
}
