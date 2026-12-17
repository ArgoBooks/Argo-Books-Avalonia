using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Contractors;
using ArgoBooks.Core.Services.Payroll;
using Xunit;

namespace ArgoBooks.Tests.Services;

[Collection("ExchangeRateSingleton")]
public class T4ATests
{
    private static Supplier Person(string id = "P1") => new()
    {
        Id = id, Name = "Jordan L", IsContractor = true, ContractorKind = ContractorKind.Person,
        TaxGivenName = "Jordan", TaxSurname = "Lee", TaxNumber = "046454286",
        Address = new() { Street = "1 Main St", City = "Ottawa", State = "ON", ZipCode = "K1A0B1", Country = "CAN" }
    };

    private static CompanyData Company()
    {
        var data = new CompanyData();
        var c = data.Settings.Company;
        c.Country = "Canada";
        c.Name = "Acme Ltd";
        c.PayrollAccountNumber = "123456789RP0001";
        c.PayrollContactName = "Pat Boss";
        c.PayrollContactPhone = "6135550100";
        c.PayrollContactEmail = "pat@acme.ca";
        return data;
    }

    private static T4ASlip Slip(Supplier s, decimal fees = 1000m, int pending = 0) => new()
    {
        SupplierId = s.Id, Kind = s.ContractorKind, Surname = s.TaxSurname, GivenName = s.TaxGivenName,
        Sin = s.ContractorKind == ContractorKind.Person ? s.TaxNumber : string.Empty,
        BusinessNumber = s.ContractorKind == ContractorKind.Person ? string.Empty : s.TaxNumber,
        Address = s.Address, Fees = fees, WorkedAmount = fees, PendingPayments = pending,
        DisplayName = ContractorDetails.DisplayName(s)
    };

    private static T4AReturn ValidReturn(params T4ASlip[] slips)
    {
        var t4a = T4AService.Build(Company(), 2026);
        t4a.Slips = [.. slips];
        return t4a;
    }

    private static Expense Paid(string id, string supplier, decimal total) => new()
    {
        Id = id, Date = new DateTime(2026, 3, 1), SupplierId = supplier, Total = total,
        OriginalCurrency = "CAD", TotalUSD = total, PaymentMethod = PaymentMethod.Check
    };

    [Fact]
    public void Build_PersonAndBusinessSlips()
    {
        var data = Company();
        data.Suppliers.Add(Person());
        data.Suppliers.Add(new Supplier
        {
            Id = "B1", Name = "Northline IT Services", IsContractor = true,
            ContractorKind = ContractorKind.Business, TaxNumber = "987654321RT0001"
        });
        data.Expenses.Add(Paid("E1", "P1", 800m));
        data.Expenses.Add(Paid("E2", "B1", 1500m));

        var t4a = T4AService.Build(data, 2026);

        Assert.Equal("Acme Ltd", t4a.PayerName);
        Assert.Equal("123456789RP0001", t4a.PayrollAccountNumber);
        Assert.Equal(2, t4a.Slips.Count);

        var person = t4a.Slips.Single(s => s.SupplierId == "P1");
        Assert.Equal("Lee", person.Surname);
        Assert.Equal("Jordan", person.GivenName);
        Assert.Equal("046454286", person.Sin);
        Assert.Equal(800m, person.Fees);

        var business = t4a.Slips.Single(s => s.SupplierId == "B1");
        Assert.Equal("Northline IT Services", business.BusinessName);
        Assert.Equal("987654321RT0001", business.BusinessNumber);
        Assert.Equal(1500m, business.Fees);
    }

    [Fact]
    public void SavedAmount_IsTheSlipAndSummaryAmount()
    {
        var data = Company();
        data.Suppliers.Add(Person());
        data.Expenses.Add(Paid("E1", "P1", 1950m));
        ContractorTotals.SaveAmount(data, "P1", 2026, 1200m);

        var edited = T4AService.Build(data, 2026);
        Assert.Equal(1200m, edited.Slips[0].Fees);
        Assert.True(edited.Slips[0].IsEdited);
        Assert.Equal(1200m, edited.TotalFees);

        ContractorTotals.SaveAmount(data, "P1", 2026, null);
        var plain = T4AService.Build(data, 2026);
        Assert.Equal(1950m, plain.Slips[0].Fees);
        Assert.False(plain.Slips[0].IsEdited);
    }

    [Fact]
    public void NeedsSlip_IsMoreThan500()
    {
        Assert.False(T4AService.NeedsSlip(500m));
        Assert.True(T4AService.NeedsSlip(500.01m));
    }

    [Fact]
    public void Validate_ContractorProblems()
    {
        var noAddress = Person("A");
        noAddress.Address = new();
        var noSurname = Person("S");
        noSurname.TaxSurname = string.Empty;
        noSurname.Name = "Jordan";
        var badSin = Person("N");
        badSin.TaxNumber = "123456789";
        var partial = new Supplier
        {
            Id = "B", Name = "Biz", IsContractor = true, ContractorKind = ContractorKind.Business,
            TaxNumber = "987654321", Address = Person().Address
        };

        var problems = T4AService.Validate(ValidReturn(
            Slip(noAddress), Slip(noSurname), Slip(badSin), Slip(partial), Slip(Person("Z"), 0m)))
            .Select(p => p.Message).ToList();

        Assert.Contains("Jordan Lee: add their address on the supplier form. CRA needs it on the slip.", problems);
        Assert.Contains("Jordan: add their last name in the Contractor section of the supplier form.", problems);
        Assert.Contains("Jordan Lee: 123456789 isn't a valid SIN. Check it on the supplier form.", problems);
        Assert.Contains("Biz: enter all 15 characters of the business number, such as 123456789RT0001, not just the first 9 digits.", problems);
        Assert.Contains("Jordan Lee: the slip amount must be more than $0.", problems);
    }

    [Fact]
    public void Validate_FlagsAProvinceThatIsNotACode()
    {
        var wrongProvince = Person("V");
        wrongProvince.Address = new() { Street = "1 Main St", City = "Victoria", State = "British Columbia", ZipCode = "V8W1A1", Country = "CAN" };

        var problems = T4AService.Validate(ValidReturn(Slip(wrongProvince))).Select(p => p.Message).ToList();

        Assert.Contains("Jordan Lee: the province \"British Columbia\" isn't a code CRA accepts. Use two letters, such as BC, on the supplier form.", problems);
    }

    private static T4ASlip BusinessSlip(Supplier s)
    {
        var slip = Slip(s);
        slip.BusinessName = ContractorDetails.LegalName(s);
        return slip;
    }

    [Fact]
    public void Validate_FlagsANameCleanedToNothing()
    {
        var person = Person("C");
        person.TaxSurname = "\u674e";
        var business = new Supplier
        {
            Id = "B", Name = "Biz", IsContractor = true, ContractorKind = ContractorKind.Business,
            TaxLegalName = "\u516c\u53f8", TaxNumber = "987654321RT0001", Address = Person().Address
        };

        var problems = T4AService.Validate(ValidReturn(Slip(person), BusinessSlip(business))).Select(p => p.Message).ToList();

        Assert.Equal(2, problems.Count(p => p.EndsWith("CRA needs the name in English or French letters. Add it in the Contractor section of the supplier form.")));
    }

    [Fact]
    public void Validate_PayerProblemsAreTaggedWithTheirBox()
    {
        var t4a = ValidReturn(Slip(Person()));
        t4a.PayrollAccountNumber = string.Empty;
        t4a.ContactName = string.Empty;

        var problems = T4AService.Validate(t4a);

        Assert.Contains(problems, p => p.Field == T4ProblemField.PayrollAccountNumber);
        Assert.Contains(problems, p => p.Field == T4ProblemField.ContactName && p.Message.Contains("T4A Summary"));
    }

    [Fact]
    public void Warnings_MissingNumberPendingAndElectronicFiling()
    {
        var missing = Person("M");
        missing.TaxNumber = string.Empty;
        var slips = new List<T4ASlip> { Slip(missing), Slip(Person("X"), 1000m, pending: 2) };
        for (var i = 0; i < 4; i++) slips.Add(Slip(Person($"F{i}")));

        var warnings = T4AService.Warnings(ValidReturn([.. slips]));

        Assert.Contains("Jordan Lee: no SIN or business number. You can file without it, but CRA can charge $100 if you didn't make a reasonable effort to get it.", warnings);
        Assert.Contains("Jordan Lee: 2 payments are waiting for an exchange rate and aren't counted yet.", warnings);
        Assert.Contains("With more than 5 T4A slips, CRA requires you to file electronically. Use Export for filing.", warnings);
    }
}
