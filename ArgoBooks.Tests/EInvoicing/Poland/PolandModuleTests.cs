using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.EInvoicing.Poland.Ksef;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Poland.PolandTestData;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>Poland's module checks, writes and routes an invoice the way KSeF needs, and stays switched off until the owner's live test.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public class PolandModuleTests
{
    private readonly PolandModule _module = new();

    [Fact]
    public void Poland_IsRegisteredButNotReleased()
    {
        Assert.IsType<PolandModule>(EInvoiceModules.For(EInvoiceCountry.Poland));
        Assert.Contains(EInvoiceModules.Readers, r => r is Fa3Reader);
        Assert.False(EInvoicingRelease.IsOn(EInvoiceCountry.Poland));
    }

    [Fact]
    public void Fa3File_IsReadByTheSharedReaders()
    {
        var (data, invoice) = Company();
        var read = EInvoiceModules.TryRead(Write(data, Document(data, invoice)), "faktura.xml");

        Assert.Equal(EInvoiceSourceFormat.KsefFa3, read!.Source!.Format);
    }

    [Fact]
    public void ValidInvoice_HasNoProblems()
    {
        var (data, invoice) = Company();

        Assert.Empty(_module.Check(data, Document(data, invoice)));
        Assert.Null(_module.CoreProfile(data, Document(data, invoice)));
        Assert.Equal(EInvoiceFormat.KsefFa3, _module.FormatFor(data, Document(data, invoice)));
    }

    [Fact]
    public void MissingOrWrongNips_AreFoundBeforeSending()
    {
        var (data, invoice) = Company();
        data.Settings.Company.SalesTaxRegistrations[0].Number = "PL1234563219";
        data.Customers[0].TaxNumber = "1111111112";

        var codes = _module.Check(data, Document(data, invoice)).Select(p => p.Code).ToList();

        Assert.Contains("ARGO-PL-NIP", codes);
        Assert.Contains("ARGO-PL-BUYER-NIP", codes);
    }

    [Fact]
    public void LineWithoutAKsefRate_IsFound()
    {
        var (data, invoice) = Company();
        var document = Document(data, invoice);
        document.Lines[1].TaxCodeId = null;
        document.Lines[1].VatRate = 17m;

        var problem = Assert.Single(_module.Check(data, document));

        Assert.Equal("ARGO-PL-P12", problem.Code);
        Assert.Equal(1, problem.Field!.LineIndex);
        Assert.Equal(EInvoiceFieldTarget.TaxCode, problem.Field.Target);
    }

    [Fact]
    public void ForeignCurrencyWithoutARateToZloty_IsFound()
    {
        var (data, invoice) = Company("EUR");
        var document = EInvoiceBuilder.FromInvoice(data, invoice, new EInvoiceBuildOptions { Rules = Rules, TaxCurrencyRate = _ => null });
        _module.Prepare(data, document);

        Assert.Contains(_module.Check(data, document), p => p.Code == "ARGO-PL-PLN");
    }

    [Fact]
    public void CorrectionOfAnInvoiceStillWaitingForKsef_IsHeldBack()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Poland, Status = EInvoiceStatus.Sending };
        var after = new List<LineItem> { new() { Description = "Usługi doradcze", Quantity = 1, UnitPrice = 150m, TaxCodeId = "PL:standard" } };
        var waiting = Correction(data, invoice, after, EInvoiceTypeCodes.CreditNote, ksefNumber: null);

        Assert.Contains(_module.Check(data, waiting), p => p.Code == "ARGO-PL-ORIGINAL");

        invoice.EInvoice.Status = EInvoiceStatus.Accepted;
        var cited = Correction(data, invoice, after, EInvoiceTypeCodes.CreditNote);
        Assert.DoesNotContain(_module.Check(data, cited), p => p.Code == "ARGO-PL-ORIGINAL");
    }

    [Fact]
    public void Prepare_MarksCorrectionsAndSplitPayment()
    {
        var (data, invoice) = Company();
        invoice.LineItems[0].TaxCodeId = PolandModule.SplitPaymentCode;
        var after = new List<LineItem> { new() { Description = "Usługi doradcze", Quantity = 1, UnitPrice = 150m, TaxCodeId = PolandModule.SplitPaymentCode } };

        Assert.True(Document(data, invoice).Country.Poland!.SplitPayment);
        var correction = Correction(data, invoice, after, EInvoiceTypeCodes.CreditNote);
        Assert.Equal("KOR", correction.Country.Poland!.Kind);
        Assert.Equal("Błędna cena", correction.Country.Poland.CorrectionReason);
    }

    [Fact]
    public void Write_GivesAValidFileWithItsHashAndQrCode()
    {
        var (data, invoice) = Company();
        var document = Document(data, invoice);
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Poland, Environment = EInvoiceEnvironment.Test, IssuedAt = new DateTime(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc),
            Ids = new EInvoiceIdentifiers { QrUrl2 = "old", KsefReference = "old", KsefSession = "old" }
        };

        var file = _module.Write(data, document, record);

        Assert.Empty(SchemaErrors(file.Content));
        Assert.Equal(EInvoiceFormat.KsefFa3, file.Format);
        Assert.Equal("FV_2027_03_12.xml", file.FileName);
        Assert.Equal(KsefQr.FileHash(file.Content), record.Ids.FileHash);
        Assert.Equal(KsefQr.InvoiceUrl(KsefSystem.Test, SellerNip, new DateOnly(2027, 3, 10), record.Ids.FileHash!), record.Ids.QrUrl);
        Assert.Null(record.Ids.QrUrl2);
        Assert.Null(record.Ids.KsefReference);
        Assert.Null(record.Ids.KsefSession);
        Assert.Contains("<DataWytworzeniaFa>2027-03-10T09:00:00Z</DataWytworzeniaFa>", System.Text.Encoding.UTF8.GetString(file.Content));
    }

    [Fact]
    public void Write_InProduction_PointsTheQrCodeAtLiveKsef()
    {
        var (data, invoice) = Company();
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Poland, Environment = EInvoiceEnvironment.Production };

        _module.Write(data, Document(data, invoice), record);

        Assert.StartsWith("https://qr.ksef.mf.gov.pl/invoice/" + SellerNip + "/10-03-2027/", record.Ids.QrUrl);
    }

    [Fact]
    public void Write_RestatedCorrection_ShowsTheOriginalAsIssued()
    {
        var (data, invoice) = Company();
        var after = new List<LineItem>
        {
            new() { Description = "Usługi doradcze", Quantity = 2, UnitPrice = 100m, TaxCodeId = "PL:standard", Unit = "hr" },
            new() { Description = "Książka fachowa", Quantity = 1, UnitPrice = 40m, TaxCodeId = "PL:reduced-8" }
        };
        var document = Correction(data, invoice, after, EInvoiceTypeCodes.Corrected);

        var file = _module.Write(data, document, new EInvoiceRecord { Country = EInvoiceCountry.Poland, Environment = EInvoiceEnvironment.Test });

        Assert.Empty(SchemaErrors(file.Content));
        Assert.Equal(2, Fa(file.Content).Elements(Ns + "FaWiersz").Count(r => r.Element(Ns + "StanPrzed")?.Value == "1"));
    }

    [Fact]
    public void Route_IsKsefUnlessTheCompanyOnlyExportsFiles()
    {
        var (data, _) = Company();
        var context = EInvoiceRouteContext.For(data, EInvoiceCountry.Poland, new HttpClient(new FakeKsef()));

        Assert.IsType<KsefRoute>(_module.CreateRoute(context));
        Settings(data).Route = EInvoiceRouteChoice.FileExport;
        Assert.Null(_module.CreateRoute(context));
    }
}
