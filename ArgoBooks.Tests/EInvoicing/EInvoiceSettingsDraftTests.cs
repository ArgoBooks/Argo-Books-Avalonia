using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>The copies the E-invoicing settings tab edits, the certificates it reads, and Germany's turnover line.</summary>
public class EInvoiceSettingsDraftTests
{
    [Fact]
    public void ACopyIsSeparateFromItsOriginal()
    {
        var original = new CroatiaEInvoiceSettings { Premises = [new CroatiaPremises { Mark = "ZG1" }] };

        var copy = EInvoiceSettingsDraft.Copy(original);
        copy.Premises[0].Devices.Add("2");

        Assert.IsType<CroatiaEInvoiceSettings>(copy);
        Assert.Equal(["1"], original.Premises[0].Devices);
        Assert.Equal(EInvoiceSettingsDraft.Fingerprint(original), EInvoiceSettingsDraft.Fingerprint(EInvoiceSettingsDraft.Copy(original)));
    }

    [Fact]
    public void OnlyTheChangedPropertiesReachTheLiveSettings()
    {
        var loaded = new ItalyEInvoiceSettings { PecAddress = "old@pec.it" };
        var live = EInvoiceSettingsDraft.Copy(loaded);
        var draft = EInvoiceSettingsDraft.Copy(loaded);
        live.SdiAddress = "sdi23@pec.fatturapa.it";
        draft.PecAddress = "new@pec.it";

        Assert.True(EInvoiceSettingsDraft.ApplyChanges(loaded, draft, live));

        Assert.Equal("new@pec.it", live.PecAddress);
        Assert.Equal("sdi23@pec.fatturapa.it", live.SdiAddress);
        Assert.False(EInvoiceSettingsDraft.ApplyChanges(loaded, loaded, live));
    }

    [Fact]
    public void TidyingDropsBlankTextAndKeepsPasswordsAsTyped()
    {
        var settings = new ItalyEInvoiceSettings { PecAddress = "  fatture@pec.it ", SdiAddress = "   " };
        var credentials = new EInvoiceCredentials { PecPassword = " spaced ", B2BrouterApiKey = " key " };

        EInvoiceSettingsDraft.Tidy(settings);
        EInvoiceSettingsDraft.Tidy(credentials);

        Assert.Equal("fatture@pec.it", settings.PecAddress);
        Assert.Null(settings.SdiAddress);
        Assert.Equal("RF01", settings.RegimeFiscale);
        Assert.Equal(" spaced ", credentials.PecPassword);
        Assert.Equal("key", credentials.B2BrouterApiKey);
    }

    [Fact]
    public void ATestCopyCarriesTheUnsavedSetupAndLeavesTheCompanyAlone()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Slovakia";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", IsHome = true, Number = "SK2023456787" });

        var copy = EInvoiceSettingsDraft.ForTest(data, new SlovakiaEInvoiceSettings { AccountId = "42" },
            new EInvoiceCredentials { B2BrouterApiKey = "key" }, new CompanyEInvoiceIdentity { LegalRegistrationId = "12345678" }, "SK999");

        Assert.Equal("42", copy.Settings.EInvoicing!.Slovakia!.AccountId);
        Assert.Equal("key", copy.Settings.EInvoicing.Credentials.B2BrouterApiKey);
        Assert.Equal("SK999", EInvoiceSettingsDraft.HomeRegistration(copy)!.Number);
        Assert.Null(data.Settings.EInvoicing);
        Assert.Equal("SK2023456787", EInvoiceSettingsDraft.HomeRegistration(data)!.Number);
    }

    [Fact]
    public void ACertificateFileIsReadOnlyWithItsPassword()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Atelier Test SRL", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
        var file = certificate.Export(X509ContentType.Pfx, "right");

        var info = EInvoiceCertificates.Read(file, "right");

        Assert.NotNull(info);
        Assert.Equal("Atelier Test SRL", info.Name);
        Assert.Equal(certificate.Thumbprint, info.Thumbprint);
        Assert.Null(EInvoiceCertificates.Read(file, "wrong"));
        Assert.Null(EInvoiceCertificates.Read([1, 2, 3], null));
    }

    [Fact]
    public void GermanTurnoverIsLastYearsSalesBeforeTax()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2026, 3, 1), Total = 595_000m, TaxAmount = 95_000m, OriginalCurrency = "EUR" });
        data.Revenues.Add(new Revenue { Id = "R2", Date = new DateTime(2026, 9, 1), Total = 357_000m, TaxAmount = 57_000m, OriginalCurrency = "EUR" });
        data.Revenues.Add(new Revenue { Id = "R3", Date = new DateTime(2025, 9, 1), Total = 9_000_000m, TaxAmount = 0m, OriginalCurrency = "EUR" });

        Assert.Equal(800_000m, GermanTurnover.InYear(data, 2026));
        Assert.False(GermanTurnover.OverThreshold(data, 2026));
        Assert.True(GermanTurnover.OverThreshold(data, 2025));
        Assert.Null(GermanTurnover.OverThreshold(data, 2024));
    }
}
