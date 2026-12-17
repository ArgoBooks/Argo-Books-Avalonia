using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Validates the generated T4A submission against CRA's own published XSD package.</summary>
[Collection("ExchangeRateSingleton")]
public class T4AXmlSchemaTests
{
    private const string Bn = "123456789RP0001";

    private static string SchemaDirectory =>
        Path.Combine(AppContext.BaseDirectory, "Schemas", "Cra");

    private static XmlSchemaSet Schemas()
    {
        var set = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        set.Add(null, Path.Combine(SchemaDirectory, "T619_T4A.xsd"));
        set.Compile();
        return set;
    }

    private static List<string> Validate(XDocument document)
    {
        var errors = new List<string>();
        document.Validate(Schemas(), (_, e) => errors.Add($"{e.Severity}: {e.Message}"));
        return errors;
    }

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Test Company";
        data.Settings.Company.Address = "1 Main Street";
        data.Settings.Company.City = "Calgary";
        data.Settings.Company.ProvinceState = "AB";
        data.Settings.Company.Country = "CAN";
        data.Settings.Company.PostalCode = "T2P1A1";
        data.Settings.Company.PayrollAccountNumber = Bn;
        data.Settings.Company.PayrollContactName = "Pat Owner";
        data.Settings.Company.PayrollContactPhone = "4035551234";
        data.Settings.Company.PayrollContactEmail = "pat@example.com";
        return data;
    }

    private static T4ASlip PersonSlip(string sin = "046454286") => new()
    {
        SupplierId = "P1", Kind = ContractorKind.Person, Surname = "Lee", GivenName = "Jordan", Initial = "Q",
        Sin = sin, Fees = 800m, WorkedAmount = 800m,
        Address = new() { Street = "1 Main St", City = "Ottawa", State = "ON", ZipCode = "K1A 0B1", Country = "CAN" }
    };

    private static T4ASlip BusinessSlip(string name = "Northline IT Services Ltd.", string bn = "987654321RT0001") => new()
    {
        SupplierId = "B1", Kind = ContractorKind.Business, BusinessName = name, BusinessNumber = bn,
        Fees = 1500.5m, WorkedAmount = 1500.5m,
        Address = new() { Street = "2 Side St", City = "Toronto", State = "ON", ZipCode = "M5V2T6", Country = "CAN" }
    };

    private static T4AReturn Return(params T4ASlip[] slips)
    {
        var t4a = T4AService.Build(Company(), 2026);
        t4a.Slips = [.. slips];
        return t4a;
    }

    [Fact]
    public void AnOriginalReturn_Validates()
    {
        XDocument xml = T4AXmlWriter.Build(Return(PersonSlip(), BusinessSlip()));

        Assert.Empty(Validate(xml));
    }

    [Fact]
    public void PunctuatedBusinessAndMissingSin_StillValidate()
    {
        XDocument xml = T4AXmlWriter.Build(Return(PersonSlip(sin: ""), BusinessSlip("Smith, Jones (Plumbing) Ltd.")));

        Assert.Empty(Validate(xml));

        XElement person = xml.Descendants("T4ASlip").First();
        Assert.Equal("000000000", person.Element("sin")!.Value);
        Assert.Equal("000000000RC0000", person.Element("rcpnt_bn")!.Value);
    }

    [Fact]
    public void AmendedAndCancelled_Validate()
    {
        T4AReturn amended = Return(PersonSlip(), BusinessSlip());
        amended.ReportType = T4ReportType.Amendment;
        amended.AmendmentNote = "Corrected the fees";
        T4AReturn cancelled = Return(PersonSlip());
        cancelled.ReportType = T4ReportType.Cancel;

        XDocument amendedXml = T4AXmlWriter.Build(amended);
        XDocument cancelledXml = T4AXmlWriter.Build(cancelled);

        Assert.Empty(Validate(amendedXml));
        Assert.Empty(Validate(cancelledXml));
        Assert.Equal("A", amendedXml.Descendants("T4ASummary").Single().Element("rpt_tcd")!.Value);
        Assert.Equal("A", cancelledXml.Descendants("T4ASummary").Single().Element("rpt_tcd")!.Value);
        Assert.All(amendedXml.Descendants("T4ASlip"), s => Assert.Equal("A", s.Element("rpt_tcd")!.Value));
        Assert.All(cancelledXml.Descendants("T4ASlip"), s => Assert.Equal("C", s.Element("rpt_tcd")!.Value));
    }

    [Fact]
    public void SlipAndSummaryAccountsMatch_AndBoxTotalsAdd()
    {
        XDocument xml = T4AXmlWriter.Build(Return(PersonSlip(), BusinessSlip()));

        string summaryBn = xml.Descendants("T4ASummary").Single().Element("bn")!.Value;
        Assert.All(xml.Descendants("T4ASlip"), s => Assert.Equal(summaryBn, s.Element("bn")!.Value));

        decimal sum = xml.Descendants("fee_or_oth_srvc_amt").Sum(e => decimal.Parse(e.Value, System.Globalization.CultureInfo.InvariantCulture));
        decimal total = decimal.Parse(xml.Descendants("rpt_tot_fee_srvc_amt").Single().Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(sum, total);
    }

    [Fact]
    public void NoEmptyOptionalElements()
    {
        // CRA rejects the whole submission for an optional element present but empty.
        XDocument xml = T4AXmlWriter.Build(Return(PersonSlip(), BusinessSlip()));

        string[] empty = xml.Descendants()
            .Where(e => !e.HasElements && string.IsNullOrEmpty(e.Value))
            .Select(e => e.Name.LocalName)
            .ToArray();

        Assert.Empty(empty);
    }

    [Fact]
    public void TheT619MatchesTheT4s()
    {
        CompanyData data = Company();
        data.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Dana Smith", Sin = "046454286", Province = "AB", PayType = PayType.Salary,
            PayRate = 52000m, PayFrequency = PayFrequency.Biweekly, DentalBenefit = DentalBenefitCode.PayeeOnly,
        });
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = new DateTime(2026, 7, 3), Status = PayRunStatus.Approved,
            Lines =
            {
                new PayRunLine
                {
                    EmployeeId = "EMP-001", EmployeeName = "Dana Smith", Province = "AB", GrossPay = 2000m,
                    CppEmployee = 100m, CppEmployer = 100m, EiEmployee = 30m, EiEmployer = 42m,
                    FederalTax = 200m, ProvincialTax = 90m, NetPay = 1580m,
                },
            },
        });

        T4AReturn t4a = T4AService.Build(data, 2026);
        t4a.Slips = [PersonSlip()];

        XElement fromT4 = T4XmlWriter.Build(new T4Service().Build(data, 2026)).Root!.Element("T619")!;
        XElement fromT4A = T4AXmlWriter.Build(t4a).Root!.Element("T619")!;

        Assert.True(XNode.DeepEquals(fromT4, fromT4A));
    }
}
