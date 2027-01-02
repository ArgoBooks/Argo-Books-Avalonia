using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Colombia.ColombiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Colombia;

/// <summary>The NIT's check digit, DIAN's CUFE, and what Argo checks before a Colombian document goes to Dataico.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ColombiaChecksTests : IDisposable
{
    private readonly ColombiaScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Theory]
    [InlineData("901482736", 8)]
    [InlineData("900318452", 7)]
    [InlineData("800.197.268", 4)]
    [InlineData("899999068", 1)]
    [InlineData("860034313-7", 7)]
    public void CheckDigit_FollowsDiansModulus11(string nit, int expected) => Assert.Equal(expected, DianIds.CheckDigit(nit));

    [Fact]
    public void Nit_IsWrittenWithDotsAndItsCheckDigit()
    {
        Assert.Equal("901.482.736-8", DianIds.Format("901482736"));
        Assert.Equal("901482736", DianIds.Digits("901.482.736-8"));
        Assert.Equal(8, DianIds.TypedCheckDigit("901.482.736-8"));
        Assert.Null(DianIds.TypedCheckDigit("901482736"));
    }

    [Fact]
    public void Cufe_MatchesTheWorkedExampleInDiansTechnicalAnnex()
    {
        var issued = new DateTimeOffset(2019, 1, 16, 10, 53, 10, TimeSpan.FromHours(-5));

        var cufe = DianHashes.Cufe("323200000129", issued, 1_500_000m, 285_000m, 0m, 0m, 1_785_000m, "700085371", "800199436",
            "693ff6f2a553c3646a063436fd4dd9ded0311471", production: true);

        Assert.Equal("8bb918b19ba22a694f1da11c643b5e9de39adf60311cf179179e9b33381030bcd4c3c3f156c506ed5908f9276f5bd9b4", cufe);
    }

    [Fact]
    public void Cuds_MatchesTheWorkedExampleInTheSupportDocumentAnnex()
    {
        // Anexo Técnico Documento Soporte 1.1, section 14.1.1.3: seller 900373076 before buyer 8355990.
        var issued = new DateTimeOffset(2020, 10, 24, 14, 4, 35, TimeSpan.FromHours(-5));

        var cuds = DianHashes.Cuds("0000000001", issued, 15_000m, 19m, 16_350m, buyerNit: "8355990", sellerId: "900373076", softwarePin: "12345", production: true);

        Assert.Equal("bf4bb6920d5054ac065ddb7e6df0398e63e3ba2ff29cb341edd7d46ee8f2ea1802f84aaca91a19a24623e5e3baff3a71", cuds);
    }

    [Fact]
    public void ARangeReadFromDataicoButNotConfirmed_StopsTheFirstDocument()
    {
        var data = Company();
        var range = data.Settings.EInvoicing!.Colombia!.Resolutions.Single(r => r.Document == DianResolutionKind.Invoice);
        range.Confirmed = false;
        var invoice = Invoice(data, "FEHL1288", Hotel, new DateTime(2027, 1, 29), 30, Line("Pandebono", 10, 1_800m, "CO:reduced"));

        var problem = Assert.Single(ColombiaChecks.Run(data, EInvoiceBuilder.FromInvoice(data, invoice, Options)));

        Assert.Equal(("ARGO-CO-CONFIRM", "ColombiaResolutions"), (problem.Code, problem.Field!.Name));
    }

    [Fact]
    public void AReadyInvoice_PassesEveryCheck()
    {
        var data = Company();
        var document = EInvoiceBuilder.FromInvoice(data, Fehl1287(data), Options);

        Assert.Empty(ColombiaChecks.Run(data, document));
        Assert.Equal(1_076_580m, data.Invoices.Single().Total);
        Assert.Equal(98_580m, data.Invoices.Single().TaxAmount);
    }

    [Fact]
    public void ABusinessCustomerWithoutAnEmail_IsStoppedByRuleFak55OnTheCustomersEmail()
    {
        var data = Company();
        var invoice = Invoice(data, "FEHL1286", Ceiba, new DateTime(2027, 1, 28), 30, Line("Pan tajado integral 600 g", 60, 7_500m, "CO:excluded"));

        var problem = Assert.Single(ColombiaChecks.Run(data, EInvoiceBuilder.FromInvoice(data, invoice, Options)));

        Assert.Equal(("FAK55", EInvoiceFieldTarget.Customer, "Email"), (problem.Code, problem.Field!.Target, problem.Field.Name));
    }

    [Fact]
    public void AWrongCheckDigit_ANumberPastItsRangeAndAMissingKey_AreEachCaught()
    {
        var data = Company();
        data.Customers.Single(c => c.Id == Hotel).TaxNumber = "900318452-3";
        data.Settings.EInvoicing!.Credentials.DataicoToken = null;
        var invoice = Invoice(data, "FEHL5001", Hotel, new DateTime(2027, 1, 29), 30, Line("Pandebono", 10, 1_800m, "CO:reduced"));

        var codes = ColombiaChecks.Run(data, EInvoiceBuilder.FromInvoice(data, invoice, Options)).Select(p => p.Code).ToList();

        Assert.Equal(["ARGO-CO-TOKEN", "ARGO-CO-RANGE", "ARGO-CO-CUSTOMER-DV"], codes);
    }

    [Fact]
    public void AnInvoiceDatedAfterItsResolutionEnds_IsCaughtBeforeDianRejectsIt()
    {
        var data = Company();
        var invoice = Invoice(data, "FEHL1290", Hotel, new DateTime(2028, 3, 3), 30, Line("Pandebono", 10, 1_800m, "CO:reduced"));

        var problem = Assert.Single(ColombiaChecks.Run(data, EInvoiceBuilder.FromInvoice(data, invoice, Options)));

        Assert.Equal(("ARGO-CO-VALIDITY", "ColombiaResolutions"), (problem.Code, problem.Field!.Name));
    }
}
