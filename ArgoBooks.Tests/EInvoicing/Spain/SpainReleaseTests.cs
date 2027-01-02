using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Spain.SpainTestKit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>While Spain's release switch is off, a Spanish company sees none of its features.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class SpainReleaseTests : IDisposable
{
    private readonly SpainScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void SwitchedOff_NothingOfSpainAppears()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Spain, false);
        var data = Company();
        var invoice = Coffee(data);

        Assert.False(SpainRelease.Ready);
        Assert.False(SpainRelease.IsOn(data));
        Assert.Null(EInvoiceCountries.For(data));
        Assert.Null(EInvoiceIssuer.Begin(data, invoice));
        Assert.Null(data.Verifactu);
        Assert.False(SpainReturnsPageViewModel.AppliesTo(data));
        Assert.Empty(Norma43Reader.OfferedExtensions);
        Assert.False(Norma43Reader.IsNorma43File("extracto-diciembre.n43"));
    }

    [Fact]
    public void SwitchedOn_TheSameCompanyGetsThem()
    {
        var data = Company();

        Assert.True(SpainRelease.IsOn(data));
        Assert.Equal(EInvoiceCountry.Spain, EInvoiceCountries.For(data));
        Assert.True(SpainReturnsPageViewModel.AppliesTo(data));
        Assert.Contains(".n43", Norma43Reader.OfferedExtensions);
    }
}
