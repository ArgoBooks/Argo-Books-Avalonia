using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>The phone's copy of Fynbos Bakery's books after a whole tax year of South African payroll carries no employee's ID, tax or bank number.</summary>
[Collection(PayrollReleaseSwitchesCollection.Name)]
public class ZaSnapshotPrivacyTests
{
    private static readonly Lazy<CompanyData> Year = new(() => ZaSampleYear.Build(new DateTime(2027, 1, 4)));

    private static readonly Lazy<string> Snapshot = new(() =>
    {
        using var _ = new PayrollReleaseScope(southAfrica: true, singapore: false);
        return Encoding.UTF8.GetString(SnapshotBuilderV2.Serialize(SnapshotBuilderV2.Build(Year.Value, SnapshotV2TestSupport.Context(SalesTaxRulesService.BuiltInOnly()))));
    });

    /// <summary>The six employees' ID numbers, income tax numbers and bank account numbers, as design section 3 and the sample staff give them.</summary>
    private static readonly string[] PrivateNumbers =
    [
        "8206140231080", "6003145107080", "9509020449089", "0204205822081", "9911055390081", "0501220688086",
        "0123456782", "0305678120", "1044567897", "2013987652", "3120045673", "0228713400",
        "10045678901", "4078123456", "62012345678", "1452367890", "1187654321", "51012345678",
    ];

    public static TheoryData<string> Numbers => [.. PrivateNumbers];

    [Fact]
    public void TheNumbersCheckedAreTheSampleStaffsOwn()
    {
        var own = Year.Value.Employees.SelectMany(e => new[] { e.Za!.IdNumber ?? "", e.Za.IncomeTaxNumber ?? "", e.Za.BankAccountNumber ?? "" });

        Assert.Equal(PrivateNumbers.Order(), own.Order());
    }

    [Theory]
    [MemberData(nameof(Numbers))]
    public void TheSnapshot_NeverCarriesAnIdTaxOrBankNumber(string number)
    {
        Assert.Contains("\"Naledi Mokoena\"", Snapshot.Value);
        Assert.DoesNotContain(number, Snapshot.Value, StringComparison.Ordinal);
    }

    /// <summary>The PAYE, SDL and both UIF references and the COIDA number; the PAYE reference also starts every PRN and certificate number the year stored.</summary>
    [Theory]
    [InlineData("7230767891")]
    [InlineData("L230767891")]
    [InlineData("U230767891")]
    [InlineData("264875/7")]
    [InlineData("990001234567")]
    public void TheSnapshot_NeverCarriesTheCompanysPayrollReferences(string reference)
    {
        Assert.DoesNotContain(reference, Snapshot.Value, StringComparison.Ordinal);
    }
}
