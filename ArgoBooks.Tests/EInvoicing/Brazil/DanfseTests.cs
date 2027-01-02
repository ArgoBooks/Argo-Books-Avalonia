using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Brazil.BrazilTestKit;

namespace ArgoBooks.Tests.EInvoicing.Brazil;

/// <summary>When an invoice prints as its DANFSe, and what a MEI's DANFSe and ISS say.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class DanfseTests : IDisposable
{
    private readonly BrazilScope _scope = new();

    public void Dispose() => _scope.Dispose();

    private static string Print(Core.Data.CompanyData data) =>
        new InvoiceHtmlRenderer().RenderInvoice(Invoice(data, "198", Padaria, IssueDay, 4_800m), InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "R$");

    [Theory]
    [InlineData(BrazilSimplesOption.MeEpp, true, true)]
    [InlineData(BrazilSimplesOption.Mei, true, true)]
    [InlineData(BrazilSimplesOption.NotOptant, true, false)]
    [InlineData(BrazilSimplesOption.MeEpp, false, false)]
    public void TheDanfsePrints_OnlyWhileTheNfseIsSetUpForTheSimples(BrazilSimplesOption regime, bool enabled, bool danfse)
    {
        var data = Company(regime);
        BrazilCompany.Nfse(data)!.Enabled = enabled;

        Assert.Equal(danfse, Print(data).Contains("DANFSe", StringComparison.Ordinal));
    }

    [Fact]
    public void ForAMei_NoCustomerWithholdsIss_AndTheDanfseSpeaksOfTheSimei()
    {
        var mei = Company(BrazilSimplesOption.Mei);
        var company = Company();
        var fair = Invoice(mei, "200", Agromaquinas, IssueDay, 9_500m);

        Assert.False(BrazilCompany.Facts(mei, fair, BrazilServices.Fairs, BrazilCities.Campinas).IssWithheld);
        Assert.True(BrazilCompany.Facts(company, fair, BrazilServices.Fairs, BrazilCities.Campinas).IssWithheld);
        var html = Print(mei);
        Assert.Contains("SIMEI", html);
        Assert.DoesNotContain("ME ou EPP", html);
        Assert.DoesNotContain("Fator R", html);
    }
}
