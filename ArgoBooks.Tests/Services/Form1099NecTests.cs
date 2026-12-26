using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Contractors;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Contractors;
using ArgoBooks.Core.Services.Payroll;
using Xunit;

namespace ArgoBooks.Tests.Services;

[Collection("ExchangeRateSingleton")]
public class Form1099NecTests
{
    private static Supplier Person() => new()
    {
        Id = "P1", Name = "Jordan L", IsContractor = true, ContractorKind = ContractorKind.Person,
        TaxGivenName = "Jordan", TaxSurname = "Lee", TaxNumber = "123456789",
        Address = new() { Street = "1 Main St", City = "Austin", State = "TX", ZipCode = "78701", Country = "USA" }
    };

    private static Supplier Business() => new()
    {
        Id = "B1", Name = "Northline IT", IsContractor = true, ContractorKind = ContractorKind.Business,
        TaxNumber = "123456780",
        Address = new() { Street = "2 Side St", City = "Dallas", State = "TX", ZipCode = "75001", Country = "USA" }
    };

    private static Supplier Corp() => new()
    {
        Id = "C1", Name = "BigCo Inc", IsContractor = true, ContractorKind = ContractorKind.Corporation, TaxNumber = "123456781"
    };

    private static CompanyData Company()
    {
        var data = new CompanyData();
        var c = data.Settings.Company;
        c.Country = "United States";
        c.Name = "Acme LLC";
        c.Address = "9 Elm St";
        c.City = "Austin";
        c.ProvinceState = "TX";
        c.PostalCode = "78701";
        c.Ein = "123456789";
        c.PayrollContactPhone = "5125550100";
        return data;
    }

    private static Expense Paid(string id, string supplier, decimal total) => new()
    {
        Id = id, Date = new DateTime(2026, 3, 1), SupplierId = supplier, Total = total,
        OriginalCurrency = "USD", TotalUSD = total, PaymentMethod = PaymentMethod.Check
    };

    private static Form1099NecSlip Slip(Supplier s, decimal amount = 2500m) => new()
    {
        SupplierId = s.Id, Kind = s.ContractorKind, Tin = s.TaxNumber, Address = s.Address,
        GivenName = s.TaxGivenName, Surname = s.TaxSurname, BusinessName = s.Name,
        Compensation = amount, WorkedAmount = amount, DisplayName = ContractorDetails.DisplayName(s)
    };

    private static Form1099NecReturn Valid(params Form1099NecSlip[] slips)
    {
        var r = Form1099NecService.Build(Company(), 2026);
        r.Slips = [.. slips];
        return r;
    }

    [Fact]
    public void Build_LeavesOutCorporations()
    {
        var data = Company();
        data.Suppliers.AddRange([Person(), Business(), Corp()]);
        data.Expenses.AddRange([Paid("E1", "P1", 2500m), Paid("E2", "B1", 3000m), Paid("E3", "C1", 4000m)]);

        var r = Form1099NecService.Build(data, 2026);

        Assert.Equal(2, r.Slips.Count);
        Assert.Equal("Acme LLC", r.PayerName);
        Assert.Equal("123456789", r.PayerEin);
        Assert.Equal("5125550100", r.PayerPhone);
        Assert.Equal(["BigCo Inc"], r.LeftOutCorporations);
        Assert.Contains(Form1099NecService.Warnings(r), w => w == "BigCo Inc is a corporation, so they don't get a 1099-NEC.");
    }

    // IRS 1099-NEC instructions (Rev. April 2025): $600 or more; 26 U.S.C. 6041(a) as amended by P.L. 119-21 section 70433: $2,000 for payments after 2025; Rev. Proc. 2026-35 section 3.52: $2,100 for payments made in 2027.
    [Theory]
    [InlineData(2025, 599.99, false)]
    [InlineData(2025, 600, true)]
    [InlineData(2026, 1999.99, false)]
    [InlineData(2026, 2000, true)]
    [InlineData(2027, 2050, false)]
    [InlineData(2027, 2099.99, false)]
    [InlineData(2027, 2100, true)]
    public void NeedsForm_FollowsTheThresholdOfThePaymentYear(int year, decimal amount, bool expected)
    {
        Assert.Equal(expected, Form1099NecService.NeedsForm(amount, year));
    }

    [Fact]
    public void Threshold_AfterTheLastAnnouncedYear_KeepsTheLastAmount()
    {
        Assert.Equal(2100m, Form1099NecService.Threshold(2028));
    }

    [Fact]
    public void Validate_PayerAndRecipientProblems()
    {
        var bad = Person();
        bad.TaxNumber = "12345678";
        bad.Address = new();
        var r = Valid(Slip(bad));
        r.PayerEin = string.Empty;
        r.PayerPhone = "555";

        var problems = Form1099NecService.Validate(r);

        Assert.Contains(problems, p => p.Field == T4ProblemField.Ein);
        Assert.Contains(problems, p => p.Field == T4ProblemField.ContactPhone);
        Assert.Contains(problems, p => p.Message == "Jordan Lee: add their address on the supplier form.");
        Assert.Contains(problems, p => p.Message == "Jordan Lee: an SSN or EIN has 9 digits. Check it on the supplier form.");
        var noName = Slip(Person());
        noName.Surname = string.Empty;
        Assert.Contains(Form1099NecService.Validate(Valid(noName)),
            p => p.Message == "Jordan Lee: add their last name in the Contractor section of the supplier form.");
        Assert.Empty(Form1099NecService.Validate(Valid(Slip(Person()))));
    }

    [Fact]
    public void Warnings_MissingTinAndTenForms()
    {
        var noTin = Person();
        noTin.TaxNumber = string.Empty;
        Assert.Contains(Form1099NecService.Warnings(Valid(Slip(noTin))),
            w => w == "Jordan Lee: no SSN or EIN. Ask them to fill in a Form W-9.");

        var ten = Valid(Enumerable.Range(0, 10).Select(_ => Slip(Person())).ToArray());
        Assert.Contains(Form1099NecService.Warnings(ten),
            w => w == "With 10 or more forms, the IRS requires you to file electronically through IRIS.");
        Assert.DoesNotContain(Form1099NecService.Warnings(Valid(Slip(Person()))), w => w.Contains("IRIS"));
    }

    [Fact]
    public void CopyBAndIrisSheet_Render()
    {
        var noTin = Business();
        noTin.TaxNumber = string.Empty;
        var r = Valid(Slip(Person()), Slip(Business()), Slip(noTin));

        foreach (var slip in r.Slips)
        {
            Assert.NotEmpty(Form1099NecPdfRenderer.RenderCopyB(r, slip));
        }

        Assert.NotEmpty(Form1099NecPdfRenderer.RenderIrisSheet(r));
    }
}
