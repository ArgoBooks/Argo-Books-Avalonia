using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.MexicoStampKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

// The rules are CFDI 4.0's from Anexo 20 and the SAT's catalogues: c_RegimenFiscal, c_UsoCFDI, c_FormaPago and c_MetodoPago.
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class MexicoStampChecksTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public MexicoStampChecksTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);
        _scope.Clock.Now = Now;
    }

    public void Dispose() => _scope.Dispose();

    private static IReadOnlyList<EInvoiceProblem> Check(CompanyData data, Invoice invoice, decimal? rate = null) =>
        new MexicoModule().Check(data, Document(data, invoice, rate));

    private static EInvoiceProblem Only(IReadOnlyList<EInvoiceProblem> problems, string code)
    {
        var problem = Assert.Single(problems, p => p.Code == code);
        Assert.Equal(EInvoiceProblemSource.Check, problem.Source);
        Assert.False(string.IsNullOrWhiteSpace(problem.Meaning));
        Assert.NotEmpty(problem.WhatToDo);
        Assert.NotNull(problem.Field);
        return problem;
    }

    [Fact]
    public void TheSampleInvoices_PassEveryCheck()
    {
        var data = Company();
        Assert.Empty(Check(data, PaidInOne(data)));
        Assert.Empty(Check(data, PaidLater(data)));
    }

    [Fact]
    public void TheCompany_NeedsAnRfcLegalNameRegimenAndPostalCode()
    {
        var data = Company();
        data.Settings.Company.SalesTaxRegistrations[0].Number = "NDI-19";
        var mexico = data.Settings.EInvoicing!.Mexico!;
        mexico.LegalName = " ";
        mexico.PostalCode = "4416";

        var problems = Check(data, PaidInOne(data));

        Assert.Equal((EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"), (Only(problems, "ARGO-MX-COMPANY-RFC").Field!.Target, Only(problems, "ARGO-MX-COMPANY-RFC").Field!.Name));
        Assert.Equal("MexicoLegalName", Only(problems, "ARGO-MX-LEGAL-NAME").Field!.Name);
        Assert.Equal("MexicoPostalCode", Only(problems, "ARGO-MX-COMPANY-POSTAL-CODE").Field!.Name);
    }

    [Fact]
    public void TheCompanyRegimen_MustFitItsRfc()
    {
        var data = Company();
        data.Settings.EInvoicing!.Mexico!.RegimenFiscal = "605";
        Assert.Equal(MexicoChecks.CompanyRegimenWrong, Only(Check(data, PaidInOne(data)), "ARGO-MX-COMPANY-REGIMEN").Meaning);
    }

    [Fact]
    public void TheCustomerRfc_MustHaveTheSatsForm()
    {
        var data = Company();
        data.Customers[0].TaxNumber = "TLA15082";
        var problem = Only(Check(data, PaidInOne(data)), "ARGO-MX-CUSTOMER-RFC");
        Assert.Equal((EInvoiceFieldTarget.Customer, "TaxNumber"), (problem.Field!.Target, problem.Field.Name));
    }

    [Fact]
    public void TheCustomerRegimen_MustFitTheirRfc()
    {
        var data = Company();
        data.Customers[0].EInvoicing!.MexicoRegimenFiscal = "605";
        var problem = Only(Check(data, PaidInOne(data)), "ARGO-MX-CUSTOMER-REGIMEN");
        Assert.Equal("MexicoRegimenFiscal", problem.Field!.Name);
    }

    [Fact]
    public void TheUse_MustBeOneTheCustomersRegimenAllows()
    {
        var data = Company();
        var invoice = PaidInOne(data);
        invoice.EInvoiceDetails!.MexicoUsoCfdi = "D01";
        var problem = Only(Check(data, invoice), "ARGO-MX-USE");
        Assert.Equal((EInvoiceFieldTarget.Invoice, "MexicoUsoCfdi"), (problem.Field!.Target, problem.Field.Name));
    }

    [Fact]
    public void TheCustomerPostalCode_HasFiveDigits()
    {
        var data = Company();
        data.Customers[0].EInvoicing!.MexicoPostalCode = "4718O";
        Assert.Equal("MexicoPostalCode", Only(Check(data, PaidInOne(data)), "ARGO-MX-CUSTOMER-POSTAL-CODE").Field!.Name);
    }

    [Fact]
    public void AProductWithoutItsSatKey_IsStoppedOnItsLine()
    {
        var data = Company();
        data.Products.Single(p => p.Id == LicenceId).SatProductKey = null;
        var problem = Only(Check(data, PaidInOne(data)), "ARGO-MX-PRODUCT-KEY");
        Assert.Equal((EInvoiceFieldTarget.Product, "SatProductKey", 1), (problem.Field!.Target, problem.Field.Name, problem.Field.LineIndex));
    }

    [Fact]
    public void ALineTypedInWithoutAProduct_GoesThrough()
    {
        var data = Company();
        Assert.Empty(Check(data, Add(data, Invoice("A-0060", TequileraId, "G03", "PUE", "03", (null, "Soporte técnico", 2m, 500m)))));
    }

    [Fact]
    public void PaidLater_TakesForm99()
    {
        var data = Company();
        var invoice = PaidLater(data);
        invoice.EInvoiceDetails!.MexicoFormaPago = "03";
        Assert.Equal(MexicoChecks.PaidLaterForm, Only(Check(data, invoice), "ARGO-MX-PPD-FORM").Meaning);
    }

    [Fact]
    public void PaidInOne_NeedsTheRealForm()
    {
        var data = Company();
        var invoice = PaidInOne(data);
        invoice.EInvoiceDetails!.MexicoFormaPago = "99";
        Assert.Equal("MexicoFormaPago", Only(Check(data, invoice), "ARGO-MX-PUE-FORM").Field!.Name);

        invoice.EInvoiceDetails.MexicoFormaPago = null;
        Assert.Equal("MexicoFormaPago", Only(Check(data, invoice), "ARGO-MX-PAYMENT-FORM").Field!.Name);
    }

    [Fact]
    public void AForeignCurrencyInvoice_NeedsTheExchangeRate()
    {
        var data = Company();
        var invoice = PaidInOne(data);
        invoice.OriginalCurrency = "USD";

        Assert.Empty(Check(data, invoice, rate: 17.25m));
        Assert.Contains(Check(data, invoice, rate: 0m), p => p.Code is "ARGO-RATE" or "ARGO-MX-EXCHANGE-RATE");
    }

    [Fact]
    public void TheKey_MustMatchTestOrLive()
    {
        var data = Company(live: true);
        data.Settings.EInvoicing!.Credentials.FacturapiKey = TestKey;
        Assert.Equal(MexicoChecks.KeyModeWrong, Only(Check(data, PaidInOne(data)), "ARGO-MX-KEY-MODE").Meaning);

        data.Settings.EInvoicing.Credentials.FacturapiKey = "sk_user_account_0001";
        Assert.Equal("FacturapiKey", Only(Check(data, PaidInOne(data)), "ARGO-MX-USER-KEY").Field!.Name);

        data.Settings.EInvoicing.Credentials.FacturapiKey = null;
        Assert.Equal(MexicoChecks.KeyMissing, Only(Check(data, PaidInOne(data)), "ARGO-MX-KEY").Meaning);

        var test = Company(live: false);
        Assert.Empty(Check(test, PaidInOne(test)));
    }

    [Fact]
    public void TheDate_MustBeWithinTheSatsWindow()
    {
        var data = Company();
        var invoice = PaidInOne(data);
        invoice.IssueDate = IssueDay.AddDays(1);
        Assert.Equal("IssueDate", Only(Check(data, invoice), "ARGO-MX-DATE-FUTURE").Field!.Name);

        invoice.IssueDate = IssueDay.AddDays(-5);
        Assert.Equal("IssueDate", Only(Check(data, invoice), "ARGO-MX-DATE-OLD").Field!.Name);
    }

    [Fact]
    public void ANumberWithoutDigits_HasNoFolio()
    {
        var data = Company();
        var invoice = PaidInOne(data);
        invoice.InvoiceNumber = "BORRADOR";
        Assert.Equal("Numbering", Only(Check(data, invoice), "ARGO-MX-FOLIO").Field!.Name);
    }
}
