using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>Every tax code an e-invoicing country starts with carries the codes its official file needs.</summary>
public class TaxCodeEInvoiceTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxRulesService.BuiltInOnly();

    public static TheoryData<EInvoiceCountry> Countries() => new(EInvoiceCountries.All);

    // A country still behind its release switch has no name lookup yet, so its codes are checked by ISO code.
    private static EInvoiceCountry CountryOf(string iso) => EInvoiceCountries.All.First(c => EInvoiceCountries.IsoCode(c) == iso);

    public static TheoryData<string, string> BuiltInCodes()
    {
        var codes = new TheoryData<string, string>();
        foreach (EInvoiceCountry country in EInvoiceCountries.All)
        {
            // FBR's file takes each line's sale type from the invoice, so Pakistan's tax codes carry no block.
            if (country == EInvoiceCountry.Pakistan)
                continue;
            string iso = EInvoiceCountries.IsoCode(country);
            foreach (TaxCodeRule code in Rules.For(iso)?.Codes ?? [])
                codes.Add(iso, code.Id);
        }

        return codes;
    }

    [Theory]
    [MemberData(nameof(BuiltInCodes))]
    public void BuiltInCode_HasABlockFromTheOfficialLists(string iso, string id)
    {
        EInvoiceCountry country = CountryOf(iso);
        TaxCodeEInvoice? block = Rules.For(iso)!.Code(id)!.EInvoice;

        Assert.NotNull(block);
        Assert.Contains(block.Category, EInvoiceCodeLists.Categories);

        // EN 16931's VATEX list and its ban on a reason for a taxed supply; the Gulf countries have their own lists, checked below.
        if (country is not (EInvoiceCountry.SaudiArabia or EInvoiceCountry.UnitedArabEmirates))
        {
            Assert.True(block.Vatex == null || EInvoiceCodeLists.IsVatex(block.Vatex), $"{iso}:{id} has VATEX {block.Vatex}");
            Assert.True(block.Vatex == null || EInvoiceCodeLists.VatexFor(block.Category).Contains(block.Vatex), $"{iso}:{id} pairs {block.Category} with {block.Vatex}");
            if (block.Category is "S" or "Z")
                Assert.True(string.IsNullOrEmpty(block.Vatex) && string.IsNullOrEmpty(block.VatexReason), $"{iso}:{id} gives a reason for a taxed supply");
        }

        switch (country)
        {
            case EInvoiceCountry.SaudiArabia:
                // ZATCA wants a VATEX-SA reason on every line not taxed at the standard rate, zero-rated ones included (BR-KSA-69).
                string zatca = ZatcaVatex.CategoryFor(block.Category);
                Assert.True(zatca == "S" ? block.Vatex == null : ZatcaVatex.For(zatca).Contains(block.Vatex ?? string.Empty),
                    $"{iso}:{id} pairs ZATCA's {zatca} with {block.Vatex}");
                break;
            case EInvoiceCountry.UnitedArabEmirates:
                Assert.True(block.Category == "E" ? UaeFacts.ExemptionReasons.Any(r => r.Code == block.Vatex) : block.Vatex == null,
                    $"{iso}:{id} pairs {block.Category} with {block.Vatex}");
                break;
            case EInvoiceCountry.Poland:
                Assert.True(EInvoiceCodeLists.Contains(EInvoiceCodeLists.KsefRates, block.KsefP12), $"{iso}:{id} has P_12 {block.KsefP12}");
                break;
            case EInvoiceCountry.Hungary:
                Assert.True(EInvoiceCodeLists.Contains(EInvoiceCodeLists.NavCases, block.NavCase), $"{iso}:{id} has case {block.NavCase}");
                break;
            case EInvoiceCountry.Italy:
                Assert.True(block.Category == "S" ? block.ItalyNatura == null : EInvoiceCodeLists.Contains(EInvoiceCodeLists.ItalyNatura, block.ItalyNatura),
                    $"{iso}:{id} has Natura {block.ItalyNatura}");
                break;
            case EInvoiceCountry.Greece:
                Assert.True(EInvoiceCodeLists.Contains(EInvoiceCodeLists.MyDataVatCategories, block.MyDataVatCategory?.ToString()), $"{iso}:{id} has category {block.MyDataVatCategory}");
                Assert.True(block.MyDataExemption == null || EInvoiceCodeLists.Contains(EInvoiceCodeLists.MyDataExemptions, block.MyDataExemption.ToString()),
                    $"{iso}:{id} has exemption {block.MyDataExemption}");
                break;
            case EInvoiceCountry.Croatia:
                Assert.True(EInvoiceCodeLists.Contains(EInvoiceCodeLists.CroatianCategories, block.HrCategoryName), $"{iso}:{id} has {block.HrCategoryName}");
                break;
            case EInvoiceCountry.Mexico:
                Assert.True(EInvoiceCodeLists.Contains(EInvoiceCodeLists.MexicoObjetoImp, block.MexicoObjetoImp), $"{iso}:{id} has ObjetoImp {block.MexicoObjetoImp}");
                Assert.True((block.Category == "O") == (block.MexicoObjetoImp == "01"), $"{iso}:{id} pairs {block.Category} with ObjetoImp {block.MexicoObjetoImp}");
                Assert.Null(block.Vatex);
                break;
            default:
                Assert.Null(EInvoiceCodeLists.CountryCodes(country));
                break;
        }
    }

    [Theory]
    [MemberData(nameof(BuiltInCodes))]
    public void BuiltInCode_IsCompleteOnEveryDateItsRateChanges(string iso, string id)
    {
        EInvoiceCountry country = CountryOf(iso);
        var data = new CompanyData();

        foreach (DateTime date in new[] { new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), new DateTime(2027, 6, 1) })
        {
            TaxCodeEInvoice? block = TaxCodeEInvoices.For(data, $"{iso}:{id}", date, Rules);
            Assert.True(TaxCodeEInvoices.IsComplete(country, block), $"{iso}:{id} on {date:yyyy-MM-dd} gives {block?.Category}");
        }
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void CountryCodes_ExistForTheCountriesWithTheirOwnList(EInvoiceCountry country)
    {
        bool hasOwn = country is EInvoiceCountry.Poland or EInvoiceCountry.Hungary or EInvoiceCountry.Italy or EInvoiceCountry.Greece or EInvoiceCountry.Croatia
            or EInvoiceCountry.Mexico;

        Assert.Equal(hasOwn, EInvoiceCodeLists.CountryCodes(country) != null);
    }

    [Fact]
    public void Vatex_HoldsTheCenListWithItsArticles()
    {
        Assert.Equal(62, EInvoiceCodeLists.Vatex.Count);
        Assert.Equal(EInvoiceCodeLists.Vatex.Count, EInvoiceCodeLists.Vatex.Distinct().Count());
        Assert.Contains("VATEX-EU-135-1", EInvoiceCodeLists.Vatex);
        Assert.Equal("132(1)(b)", EInvoiceCodeLists.VatexArticle("VATEX-EU-132-1B"));
        Assert.Equal(["VATEX-EU-AE"], EInvoiceCodeLists.VatexFor("AE"));
        Assert.Equal(["VATEX-EU-IC"], EInvoiceCodeLists.VatexFor("K"));
        Assert.Contains("VATEX-EU-148-G", EInvoiceCodeLists.VatexFor("E"));
        Assert.DoesNotContain("VATEX-EU-G", EInvoiceCodeLists.VatexFor("E"));
        Assert.Empty(EInvoiceCodeLists.VatexFor("S"));
    }

    [Fact]
    public void ItalyNatura_LeavesOutTheCodesSdiRefuses()
    {
        Assert.DoesNotContain(EInvoiceCodeLists.ItalyNatura, c => c.Code is "N2" or "N3" or "N6");
        Assert.True(EInvoiceCodeLists.Contains(EInvoiceCodeLists.ItalyNatura, "N6.9"));
    }

    [Fact]
    public void CroatianGas_FollowsItsRateIntoTheNewCategory()
    {
        var data = new CompanyData();

        Assert.Equal("HR:PDV5", TaxCodeEInvoices.For(data, "HR:gas", new DateTime(2027, 3, 31), Rules)!.HrCategoryName);
        Assert.Equal("HR:PDV13", TaxCodeEInvoices.For(data, "HR:gas", new DateTime(2027, 4, 1), Rules)!.HrCategoryName);
        Assert.Equal("HR:PDV5", Rules.For("HR")!.Code("gas")!.EInvoice!.HrCategoryName);
    }

    [Fact]
    public void HungarianPrescriptionMedicine_IsTaxedUntilItsRateFallsToZero()
    {
        var data = new CompanyData();

        Assert.Equal("S", TaxCodeEInvoices.For(data, "HU:rx-medicine", new DateTime(2026, 8, 31), Rules)!.Category);
        Assert.Equal("Z", TaxCodeEInvoices.For(data, "HU:rx-medicine", new DateTime(2026, 9, 1), Rules)!.Category);
    }

    [Fact]
    public void ExemptCodeWithoutAVatex_GivesItsInvoiceNoteAsTheReason()
    {
        TaxCodeEInvoice block = TaxCodeEInvoices.For(new CompanyData(), "DE:small-business", new DateTime(2026, 12, 31), Rules)!;

        Assert.Equal("E", block.Category);
        Assert.Null(block.Vatex);
        Assert.Equal(Rules.For("DE")!.Code("small-business")!.InvoiceNote, block.VatexReason);
    }

    [Fact]
    public void For_CopiesTheStoredBlock()
    {
        var data = new CompanyData();

        TaxCodeEInvoices.For(data, "PL:standard", new DateTime(2026, 12, 31), Rules)!.KsefP12 = "8";

        Assert.Equal("23", Rules.For("PL")!.Code("standard")!.EInvoice!.KsefP12);
    }

    [Fact]
    public void CustomCode_UsesItsOwnBlockOrASuggestionFromItsRate()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Poland";
        TaxCode chosen = CustomTaxCodes.Add(data, Rules, "Export", [new CustomPartInput("pl-ksa", "VAT", 0m, 100m)]);
        chosen.EInvoice = new TaxCodeEInvoice { Category = "G", Vatex = "VATEX-EU-G", KsefP12 = "0 EX" };
        TaxCode rated = CustomTaxCodes.Add(data, Rules, "Shop", [new CustomPartInput("pl-ksa", "VAT", 8m, 100m)]);
        TaxCode zero = CustomTaxCodes.Add(data, Rules, "Nothing", [new CustomPartInput("pl-ksa", "VAT", 0m, 100m)]);
        var date = new DateTime(2026, 12, 31);

        Assert.Equal("0 EX", TaxCodeEInvoices.For(data, chosen.Id, date, Rules)!.KsefP12);
        TaxCodeEInvoice suggested = TaxCodeEInvoices.For(data, rated.Id, date, Rules)!;
        Assert.Equal(("S", "8"), (suggested.Category, suggested.KsefP12));
        Assert.Null(TaxCodeEInvoices.For(data, zero.Id, date, Rules));
        Assert.Null(TaxCodeEInvoices.For(data, "custom:missing", date, Rules));
    }

    [Theory]
    [InlineData(EInvoiceCountry.Poland, "S", 23, "23")]
    [InlineData(EInvoiceCountry.Poland, "K", 0, "0 WDT")]
    [InlineData(EInvoiceCountry.Hungary, "G", 0, "vatExemption:EAM")]
    [InlineData(EInvoiceCountry.Italy, "O", 0, "N2.2")]
    [InlineData(EInvoiceCountry.Greece, "S", 4, "6")]
    [InlineData(EInvoiceCountry.Greece, "G", 0, "7/8")]
    [InlineData(EInvoiceCountry.Croatia, "S", 13, "HR:PDV13")]
    [InlineData(EInvoiceCountry.Croatia, "O", 0, "HR:O")]
    [InlineData(EInvoiceCountry.Mexico, "S", 16, "02")]
    [InlineData(EInvoiceCountry.Mexico, "E", 0, "02")]
    [InlineData(EInvoiceCountry.Mexico, "O", 0, "01")]
    public void WithDefaults_PicksTheCountryCodeTheCategoryAlwaysTakes(EInvoiceCountry country, string category, int percent, string expected)
    {
        TaxCodeEInvoice block = TaxCodeEInvoices.WithDefaults(country, category, percent);

        string actual = country switch
        {
            EInvoiceCountry.Poland => block.KsefP12!,
            EInvoiceCountry.Hungary => block.NavCase!,
            EInvoiceCountry.Italy => block.ItalyNatura!,
            EInvoiceCountry.Greece => block.MyDataExemption is { } exemption ? $"{block.MyDataVatCategory}/{exemption}" : block.MyDataVatCategory.ToString()!,
            EInvoiceCountry.Mexico => block.MexicoObjetoImp!,
            _ => block.HrCategoryName!
        };
        Assert.Equal(expected, actual);
        Assert.Equal(country == EInvoiceCountry.Mexico ? null : EInvoiceCodeLists.VatexOf(category), block.Vatex);
    }

    [Fact]
    public void IsComplete_AsksForAReasonOnAnExemptCodeAndACountryCode()
    {
        Assert.False(TaxCodeEInvoices.IsComplete(EInvoiceCountry.Germany, new TaxCodeEInvoice { Category = "E" }));
        Assert.True(TaxCodeEInvoices.IsComplete(EInvoiceCountry.Germany, new TaxCodeEInvoice { Category = "E", VatexReason = "Steuerfrei" }));
        Assert.False(TaxCodeEInvoices.IsComplete(EInvoiceCountry.Poland, new TaxCodeEInvoice { Category = "S" }));
        Assert.False(TaxCodeEInvoices.IsComplete(EInvoiceCountry.Greece, new TaxCodeEInvoice { Category = "O", MyDataVatCategory = 7 }));
        Assert.False(TaxCodeEInvoices.IsComplete(EInvoiceCountry.Italy, new TaxCodeEInvoice { Category = "B" }));
        Assert.False(TaxCodeEInvoices.IsComplete(EInvoiceCountry.Mexico, new TaxCodeEInvoice { Category = "E" }));
        Assert.True(TaxCodeEInvoices.IsComplete(EInvoiceCountry.Mexico, new TaxCodeEInvoice { Category = "E", MexicoObjetoImp = "02" }));
    }
}
