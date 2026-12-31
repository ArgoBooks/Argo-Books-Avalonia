using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The e-invoice rows of the tax code and customer windows save what the official files need.</summary>
public class EInvoicingFieldsTests
{
    [Fact]
    public void TaxCodeRows_StayHiddenOutsideTheEInvoicingCountries()
    {
        var rows = new TaxCodeEInvoiceFieldsViewModel();
        rows.Open(null, 13m);

        Assert.False(rows.IsShown);
        Assert.True(rows.TryBuild(13m, out TaxCodeEInvoice? block, out _));
        Assert.Null(block);
    }

    [Fact]
    public void PolishZeroRateCode_TakesTheDomesticZeroRateCode()
    {
        var rows = new TaxCodeEInvoiceFieldsViewModel();
        rows.Open(EInvoiceCountry.Poland, 0m);

        Assert.Equal("Z", rows.SelectedCategory!.Value);
        Assert.True(rows.TryBuild(0m, out TaxCodeEInvoice? block, out _));
        Assert.Equal(("Z", "0 KR"), (block!.Category, block.KsefP12));
    }

    [Fact]
    public void TaxedCode_MustBeStandardAndTakesTheRateCode()
    {
        var rows = new TaxCodeEInvoiceFieldsViewModel();
        rows.Open(EInvoiceCountry.Poland, 0m);

        Assert.False(rows.TryBuild(8m, out _, out string? error));
        Assert.NotNull(error);

        rows.SelectedCategory = rows.Categories.First(c => c.Value == "S");
        Assert.False(rows.ShowCountryCode);
        Assert.True(rows.TryBuild(8m, out TaxCodeEInvoice? block, out _));
        Assert.Equal(("S", "8"), (block!.Category, block.KsefP12));
    }

    [Fact]
    public void ExemptCode_NeedsAVatexOrAReason()
    {
        var rows = new TaxCodeEInvoiceFieldsViewModel();
        rows.Open(EInvoiceCountry.Germany, 0m);
        rows.SelectedCategory = rows.Categories.First(c => c.Value == "E");

        Assert.True(rows.ShowReason);
        Assert.False(rows.TryBuild(0m, out _, out _));

        rows.Reason = "Steuerfrei nach § 4 Nr. 14 UStG";
        Assert.True(rows.TryBuild(0m, out TaxCodeEInvoice? block, out _));
        Assert.Equal(("E", "Steuerfrei nach § 4 Nr. 14 UStG"), (block!.Category, block.VatexReason));
    }

    [Fact]
    public void GreekOutOfScopeCode_TakesCategorySevenWithItsExemption()
    {
        var rows = new TaxCodeEInvoiceFieldsViewModel();
        rows.Open(EInvoiceCountry.Greece, 0m);
        rows.SelectedCategory = rows.Categories.First(c => c.Value == "O");

        Assert.True(rows.ShowExemption);
        Assert.True(rows.TryBuild(0m, out TaxCodeEInvoice? block, out _));
        Assert.Equal((7, 1, "VATEX-EU-O"), (block!.MyDataVatCategory, block.MyDataExemption, block.Vatex));
    }

    [Fact]
    public void ItalianZeroRateCode_AsksForItsNatura()
    {
        var rows = new TaxCodeEInvoiceFieldsViewModel();
        rows.Open(EInvoiceCountry.Italy, 0m);

        Assert.True(rows.ShowCountryCode);
        Assert.False(rows.TryBuild(0m, out _, out _));

        rows.SelectedCountryCode = rows.CountryCodes.First(c => c.Value == "N3.5");
        Assert.True(rows.TryBuild(0m, out TaxCodeEInvoice? block, out _));
        Assert.Equal("N3.5", block!.ItalyNatura);
    }

    [Fact]
    public void CustomerRows_SaveNothingUntilSomethingIsGiven()
    {
        var rows = new CustomerEInvoicingFieldsViewModel();
        rows.Load(null, "PL5260250995", EInvoiceCountry.Poland);

        Assert.True(rows.IsBusiness);
        Assert.False(rows.HasChanges);
        Assert.Null(rows.ToSave());

        rows.FollowTaxNumber("");
        Assert.True(rows.IsConsumer);
        Assert.Null(rows.ToSave());
    }

    [Fact]
    public void CustomerRows_KeepWhatTheOwnerPicked()
    {
        var rows = new CustomerEInvoicingFieldsViewModel();
        rows.Load(null, null, EInvoiceCountry.Italy);

        rows.IsBusiness = true;
        rows.CodiceDestinatario = "abc1234";
        rows.Pec = " shop@pec.example.it ";
        rows.FollowTaxNumber("");

        CustomerEInvoiceDetails details = rows.ToSave()!;
        Assert.True(rows.Validate());
        Assert.True(rows.HasChanges);
        Assert.Equal((false, "ABC1234", "shop@pec.example.it"), (details.IsConsumer, details.CodiceDestinatario, details.Pec));
        Assert.False(CustomerKind.IsConsumer(new Core.Models.Entities.Customer { EInvoicing = details }));
    }

    [Fact]
    public void CustomerRows_RefuseARecipientCodeOfTheWrongLength()
    {
        var rows = new CustomerEInvoicingFieldsViewModel();
        rows.Load(new CustomerEInvoiceDetails { CodiceDestinatario = "ABC" }, null, EInvoiceCountry.Italy);

        Assert.False(rows.Validate());
        Assert.True(rows.IsOpen);
        Assert.NotNull(rows.CodiceError);
    }
}
