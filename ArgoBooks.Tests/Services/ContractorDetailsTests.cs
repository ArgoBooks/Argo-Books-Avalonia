using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Contractors;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class ContractorDetailsTests : IDisposable
{
    private readonly List<string> _files = [];

    public void Dispose()
    {
        foreach (var file in _files)
        {
            try { File.Delete(file); }
            catch { /* A temp file left behind is not worth failing a test run over. */ }
        }
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("046454286", TaxNumberIssue.None)]
    [InlineData("046454287", TaxNumberIssue.BadSin)]
    [InlineData("12345678", TaxNumberIssue.BadSin)]
    [InlineData("", TaxNumberIssue.Missing)]
    public void Check_Sin(string number, TaxNumberIssue expected) =>
        Assert.Equal(expected, ContractorDetails.Check(number, ContractorKind.Person, unitedStates: false));

    [Theory]
    [InlineData("123456789RT0001", TaxNumberIssue.None)]
    [InlineData("123456789", TaxNumberIssue.PartialBusinessNumber)]
    [InlineData("123456789XX01", TaxNumberIssue.BadBusinessNumber)]
    public void Check_BusinessNumber(string number, TaxNumberIssue expected) =>
        Assert.Equal(expected, ContractorDetails.Check(number, ContractorKind.Business, unitedStates: false));

    [Theory]
    [InlineData(ContractorKind.Person, "123456789", TaxNumberIssue.None)]
    [InlineData(ContractorKind.Business, "123456789", TaxNumberIssue.None)]
    [InlineData(ContractorKind.Person, "12345678", TaxNumberIssue.NotNineDigits)]
    public void Check_Us(ContractorKind kind, string number, TaxNumberIssue expected) =>
        Assert.Equal(expected, ContractorDetails.Check(number, kind, unitedStates: true));

    [Fact]
    public void Normalize_KeepsLettersOnlyForCanadianBusinessNumbers()
    {
        Assert.Equal("123456789RT0001", ContractorDetails.Normalize("123 456 789 rt 0001", ContractorKind.Business, false));
        Assert.Equal("046454286", ContractorDetails.Normalize("046-454-286", ContractorKind.Person, false));
        Assert.Equal("123456789", ContractorDetails.Normalize("12-3456789", ContractorKind.Business, true));
    }

    [Fact]
    public void Format_And_Truncated()
    {
        Assert.Equal("123 456 789", ContractorDetails.Format("123456789", ContractorKind.Person, false));
        Assert.Equal("123456789 RT 0001", ContractorDetails.Format("123456789RT0001", ContractorKind.Business, false));
        Assert.Equal("123-45-6789", ContractorDetails.Format("123456789", ContractorKind.Person, true));
        Assert.Equal("12-3456789", ContractorDetails.Format("123456789", ContractorKind.Business, true));
        Assert.Equal("12345", ContractorDetails.Format("12345", ContractorKind.Person, true));
        Assert.Equal("***-**-6789", ContractorDetails.Truncated("123456789", ContractorKind.Person));
        Assert.Equal("**-***6789", ContractorDetails.Truncated("123456789", ContractorKind.Business));
    }

    [Fact]
    public void Names()
    {
        var business = new Supplier { Name = "Acme Ltd", ContractorKind = ContractorKind.Business };
        Assert.Equal("Acme Ltd", ContractorDetails.LegalName(business));

        var person = new Supplier { Name = "J Lee", TaxGivenName = "Jordan", TaxSurname = "Lee" };
        Assert.Equal("Jordan Lee", ContractorDetails.DisplayName(person));
        Assert.Equal("J Lee", ContractorDetails.DisplayName(new Supplier { Name = "J Lee" }));
    }

    [Fact]
    public void OldSupplierJson_LoadsAsNotAContractor()
    {
        var supplier = JsonSerializer.Deserialize<Supplier>("""{"id":"SUP-001","name":"A"}""", FileService.JsonOptions)!;

        Assert.False(supplier.IsContractor);
        Assert.Equal(ContractorKind.Person, supplier.ContractorKind);
        Assert.Equal("", supplier.TaxNumber);
    }

    [Fact]
    public async Task SuppliersSheet_RoundTripsContractorFields()
    {
        var source = new CompanyData();
        source.Suppliers.Add(new Supplier
        {
            Id = "SUP-001", Name = "Acme Ltd", IsContractor = true, ContractorKind = ContractorKind.Corporation,
            TaxGivenName = "Jordan", TaxSurname = "Lee", TaxLegalName = "Acme Limited", TaxNumber = "123456789RT0001"
        });
        var path = Path.Combine(Path.GetTempPath(), $"argo-contractors-{Guid.NewGuid():N}.xlsx");
        _files.Add(path);

        await new SpreadsheetExportService().ExportToExcelAsync(path, source, ["Suppliers"], null, null);
        var target = new CompanyData();
        await new SpreadsheetImportService().ImportFromExcelAsync(path, target);

        var actual = Assert.Single(target.Suppliers);
        Assert.True(actual.IsContractor);
        Assert.Equal(ContractorKind.Corporation, actual.ContractorKind);
        Assert.Equal("Jordan", actual.TaxGivenName);
        Assert.Equal("Lee", actual.TaxSurname);
        Assert.Equal("Acme Limited", actual.TaxLegalName);
        Assert.Equal("123456789RT0001", actual.TaxNumber);
    }
}
