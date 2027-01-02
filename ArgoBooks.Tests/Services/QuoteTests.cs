using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// The things about quotes that would cost real money if they broke: the records surviving a save,
/// old files still opening, a customer's answer landing on the right quote, a conversion producing
/// the same figures the customer agreed to, and the shared templates still printing invoices the
/// way they always did.
/// </summary>
[Collection("ExchangeRateSingleton")]
public class QuoteTests
{
    private static FileService CreateService() =>
        new(new CompressionService(), new FooterService(), new EncryptionService());

    private static Quote SampleQuote(string id = "QUO-2026-00001") => new()
    {
        Id = id,
        QuoteNumber = $"#{id}",
        CustomerId = "CUS-001",
        IssueDate = new DateTime(2026, 9, 1),
        ValidUntil = new DateTime(2026, 10, 1),
        LineItems =
        [
            new() { Description = "Design work", Quantity = 10m, UnitPrice = 95m, ProductId = "PRD-007" },
            new() { Description = "Hosting", Quantity = 1m, UnitPrice = 240m, Discount = 40m }
        ],
        Subtotal = 1150m,
        TaxRate = 13m,
        TaxAmount = 149.50m,
        Total = 1299.50m,
        Notes = "Prices hold for 30 days.",
        TemplateId = "TPL-001",
        OriginalCurrency = "CAD",
        Status = QuoteStatus.Sent,
        SentAt = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc)
    };

    #region Persistence

    [Fact]
    public async Task Quotes_SurviveSaveAndReopen()
    {
        var service = CreateService();
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-quotes-{Guid.NewGuid():N}.argo");
        string? temp = null;

        try
        {
            await service.CreateCompanyAsync(filePath, "Quote Co");
            temp = await service.OpenCompanyAsync(filePath);
            var data = await service.LoadCompanyDataAsync(temp);

            data.Quotes.Add(SampleQuote());
            data.IdCounters.Quote = 1;

            // OpenCompanyAsync extracts the data files straight into the temp root.
            await service.SaveCompanyDataAsync(temp, data);
            await service.SaveCompanyAsync(filePath, temp, null);

            CleanupTemp(temp);
            temp = await service.OpenCompanyAsync(filePath);
            var reopened = await service.LoadCompanyDataAsync(temp);

            var quote = Assert.Single(reopened.Quotes);
            Assert.Equal("QUO-2026-00001", quote.Id);
            Assert.Equal(QuoteStatus.Sent, quote.Status);
            Assert.Equal(1299.50m, quote.Total);
            Assert.Equal("CAD", quote.OriginalCurrency);
            Assert.Equal(2, quote.LineItems.Count);
            Assert.Equal(new DateTime(2026, 10, 1), quote.ValidUntil);
            Assert.Equal(1, reopened.IdCounters.Quote);
        }
        finally
        {
            CleanupTemp(temp);
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    [Fact]
    public async Task CompanyFileWithoutQuotesJson_StillOpens()
    {
        var service = CreateService();
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-noquotes-{Guid.NewGuid():N}.argo");
        string? temp = null;

        try
        {
            await service.CreateCompanyAsync(filePath, "Legacy Co");
            temp = await service.OpenCompanyAsync(filePath);

            // Every file written before quotes shipped looks like this.
            var quotesFile = Path.Combine(temp, "quotes.json");
            if (File.Exists(quotesFile)) File.Delete(quotesFile);
            await service.SaveCompanyAsync(filePath, temp, null);

            CleanupTemp(temp);
            temp = await service.OpenCompanyAsync(filePath);
            var data = await service.LoadCompanyDataAsync(temp);

            Assert.Empty(data.Quotes);
            Assert.Equal("Legacy Co", data.Settings.Company.Name);
        }
        finally
        {
            CleanupTemp(temp);
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    private static void CleanupTemp(string? temp)
    {
        if (temp != null && Directory.Exists(temp))
            Directory.Delete(temp, recursive: true);
    }

    #endregion

    #region Portal responses

    [Fact]
    public void ApplyQuoteResponses_AcceptedAnswer_UpdatesTheQuote()
    {
        var data = new CompanyData();
        var quote = SampleQuote();
        data.Quotes.Add(quote);

        var respondedAt = new DateTime(2026, 9, 20, 14, 3, 0, DateTimeKind.Utc);
        var (settledIds, localIds, changed) = PaymentPortalService.ApplyQuoteResponses(
        [
            new PortalQuoteResponseRecord
            {
                QuoteId = quote.Id,
                Status = "accepted",
                RespondedAt = respondedAt,
                ResponseNote = "Looks good, go ahead."
            }
        ], data);

        Assert.Equal(1, changed);
        Assert.Empty(settledIds);
        Assert.Equal([quote.Id], localIds);
        Assert.Equal(QuoteStatus.Accepted, quote.Status);
        Assert.Equal(respondedAt, quote.RespondedAt);
        Assert.Equal("Looks good, go ahead.", quote.ResponseNote);
        Assert.Contains(quote.History, h => h.Action == "Accepted");
    }

    [Fact]
    public void ApplyQuoteResponses_ConvertedQuote_IsNotDowngraded()
    {
        var data = new CompanyData();
        var quote = SampleQuote();
        quote.Status = QuoteStatus.Converted;
        quote.ConvertedInvoiceId = "INV-2026-00001";
        data.Quotes.Add(quote);

        var (settledIds, localIds, changed) = PaymentPortalService.ApplyQuoteResponses(
        [
            new PortalQuoteResponseRecord { QuoteId = quote.Id, Status = "declined", RespondedAt = DateTime.UtcNow }
        ], data);

        Assert.Equal(0, changed);
        Assert.Equal(QuoteStatus.Converted, quote.Status);
        Assert.Null(quote.RespondedAt);
        // The quote is here, so its id waits on a save before the server is told to drop it.
        Assert.Empty(settledIds);
        Assert.Equal([quote.Id], localIds);
    }

    [Fact]
    public void ApplyQuoteAnswer_FromAPublishResponse_WritesTheAnswerOntoTheQuote()
    {
        // The customer answered between the last sync and a resend. The server keeps their answer
        // and emails nobody, so the app has to take the answer back off the publish response.
        var quote = SampleQuote();
        var respondedAt = new DateTime(2026, 9, 21, 9, 30, 0, DateTimeKind.Utc);

        var applied = PaymentPortalService.ApplyQuoteAnswer(quote, "declined", respondedAt, "Too expensive.");

        Assert.True(applied);
        Assert.Equal(QuoteStatus.Declined, quote.Status);
        Assert.Equal(respondedAt, quote.RespondedAt);
        Assert.Equal("Too expensive.", quote.ResponseNote);
        Assert.Contains(quote.History, h => h.Action == "Declined");
    }

    [Fact]
    public void ApplyQuoteAnswer_OnAPlainSentResponse_ChangesNothing()
    {
        var quote = SampleQuote();
        quote.Status = QuoteStatus.Draft;

        Assert.False(PaymentPortalService.ApplyQuoteAnswer(quote, "sent", DateTime.UtcNow, null));
        Assert.Equal(QuoteStatus.Draft, quote.Status);
        Assert.Null(quote.RespondedAt);
    }

    [Fact]
    public void QuotePublishRequest_SendsRevisionOnlyWhenAsked()
    {
        var data = new CompanyData();
        var customer = new Core.Models.Entities.Customer { Id = "CUS-001", Name = "Bright Ltd", Email = "hi@bright.test" };
        var quote = SampleQuote();

        var plain = PaymentPortalService.BuildQuotePublishRequest(quote, data, customer, sendEmail: true, message: null);
        Assert.False(plain.Revision);

        var revised = PaymentPortalService.BuildQuotePublishRequest(
            quote, data, customer, sendEmail: true, message: null, status: "sent", revision: true);
        Assert.True(revised.Revision);

        // The wire name is what the server reads; a rename here would silently reopen nothing.
        var json = System.Text.Json.JsonSerializer.Serialize(revised);
        Assert.Contains("\"revision\":true", json);
    }

    [Fact]
    public void ApplyQuoteResponses_QuoteMissingLocally_IsStillConfirmed()
    {
        var data = new CompanyData();

        var (settledIds, localIds, changed) = PaymentPortalService.ApplyQuoteResponses(
        [
            new PortalQuoteResponseRecord { QuoteId = "QUO-2026-09999", Status = "accepted", RespondedAt = DateTime.UtcNow }
        ], data);

        // Nothing local to lose, so it is confirmed at once rather than coming back for ever.
        Assert.Equal(0, changed);
        Assert.Equal(["QUO-2026-09999"], settledIds);
        Assert.Empty(localIds);
    }

    #endregion

    #region Conversion

    [Fact]
    public void Convert_ProducesADraftInvoiceWithTheSameFigures()
    {
        var data = new CompanyData();
        var quote = SampleQuote();
        quote.Status = QuoteStatus.Accepted;
        data.Quotes.Add(quote);

        var invoice = QuoteConversionService.Convert(quote, data);

        Assert.NotNull(invoice);
        Assert.Equal(InvoiceStatus.Draft, invoice!.Status);
        Assert.Equal(quote.CustomerId, invoice.CustomerId);
        Assert.Equal(quote.Subtotal, invoice.Subtotal);
        Assert.Equal(quote.TaxRate, invoice.TaxRate);
        Assert.Equal(quote.TaxAmount, invoice.TaxAmount);
        Assert.Equal(quote.Total, invoice.Total);
        Assert.Equal(quote.Total, invoice.Balance);
        Assert.Equal(quote.Notes, invoice.Notes);
        Assert.Equal(quote.TemplateId, invoice.TemplateId);
        Assert.Equal(quote.OriginalCurrency, invoice.OriginalCurrency);
        Assert.Contains(invoice.History, h => h.Details == $"Created from quote {quote.Id}");

        Assert.Equal(quote.LineItems.Count, invoice.LineItems.Count);
        for (var i = 0; i < quote.LineItems.Count; i++)
        {
            Assert.Equal(quote.LineItems[i].Description, invoice.LineItems[i].Description);
            Assert.Equal(quote.LineItems[i].Quantity, invoice.LineItems[i].Quantity);
            Assert.Equal(quote.LineItems[i].UnitPrice, invoice.LineItems[i].UnitPrice);
            Assert.Equal(quote.LineItems[i].Discount, invoice.LineItems[i].Discount);
            // The line remembers the product it was priced from, all the way onto the invoice.
            Assert.Equal(quote.LineItems[i].ProductId, invoice.LineItems[i].ProductId);
            Assert.Equal(quote.LineItems[i].Subtotal, invoice.LineItems[i].Subtotal);
            // Deep copy: editing the invoice must not rewrite what the customer was shown.
            Assert.NotSame(quote.LineItems[i], invoice.LineItems[i]);
        }

        Assert.Equal(QuoteStatus.Converted, quote.Status);
        Assert.Equal(invoice.Id, quote.ConvertedInvoiceId);
        Assert.Single(data.Invoices);
    }

    [Fact]
    public void Convert_WhenItsCodesCantBeResolved_KeepsTheQuotesParts()
    {
        var data = new CompanyData();
        var quote = SampleQuote();
        quote.LineItems[0].TaxCodeId = "CA:gst-qst";
        quote.LineItems[1].TaxCodeId = "CA:zero";
        quote.TaxParts =
        [
            new RecordedTaxPart { PartId = "ca-gst", AgencyId = "ca-cra", Name = "GST", Percent = 5m, Amount = 47.50m, Taxable = 950m },
            new RecordedTaxPart { PartId = "ca-qst", AgencyId = "ca-rq", Name = "QST", Percent = 9.975m, Amount = 94.76m, Taxable = 950m }
        ];
        quote.PricesIncludeTax = true;
        quote.SupplyPlace = new SupplyPlace { Country = "CA", Region = "QC" };
        data.Quotes.Add(quote);

        // No rules are held, so the codes can't be worked out again and the quote's parts stand.
        var invoice = QuoteConversionService.Convert(quote, data, rules: ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.With())!;

        Assert.Equal("CA:gst-qst", invoice.LineItems[0].TaxCodeId);
        Assert.Equal("CA:zero", invoice.LineItems[1].TaxCodeId);
        Assert.Equal([47.50m, 94.76m], invoice.TaxParts.Select(p => p.Amount));
        Assert.Equal(["ca-cra", "ca-rq"], invoice.TaxParts.Select(p => p.AgencyId));
        Assert.NotSame(quote.TaxParts[0], invoice.TaxParts[0]);
        Assert.True(invoice.PricesIncludeTax);
        Assert.Equal("QC", invoice.SupplyPlace?.Region);
    }

    // The draft was added with no USD amount and not waiting for one, so it counted as 0 USD for
    // good and never converted (Rule 4).
    [Fact]
    public void Convert_StoresTheInvoicesUsdAmounts_OrQueuesThemWhileTheRateIsMissing()
    {
        var data = new CompanyData();
        var usdQuote = SampleQuote();
        usdQuote.OriginalCurrency = "USD";
        var foreignQuote = SampleQuote();
        foreignQuote.Id = "QUO-2026-00002";
        foreignQuote.OriginalCurrency = "XAF";
        data.Quotes.Add(usdQuote);
        data.Quotes.Add(foreignQuote);

        var usd = QuoteConversionService.Convert(usdQuote, data)!;
        var foreign = QuoteConversionService.Convert(foreignQuote, data)!;

        Assert.False(usd.IsPendingConversion);
        Assert.Equal(usd.Total, usd.TotalUSD);
        Assert.True(foreign.IsPendingConversion);
        var queued = Assert.Single(data.PendingConversions);
        Assert.Equal(UsdConversion.KeyOf(foreign), queued.Key);
        Assert.Equal(foreign.Total, queued.Total);
    }

    [Fact]
    public void Convert_CreatesNoRevenue()
    {
        var data = new CompanyData();
        var quote = SampleQuote();
        data.Quotes.Add(quote);

        QuoteConversionService.Convert(quote, data);

        Assert.Empty(data.Revenues);
        Assert.Empty(data.Payments);
        Assert.Empty(data.RecurringInvoices);
    }

    [Fact]
    public void Convert_AnAlreadyConvertedQuote_DoesNothing()
    {
        var data = new CompanyData();
        var quote = SampleQuote();
        data.Quotes.Add(quote);

        QuoteConversionService.Convert(quote, data);
        var second = QuoteConversionService.Convert(quote, data);

        Assert.Null(second);
        Assert.Single(data.Invoices);
    }

    #endregion

    #region Rendering

    private static CompanyData CompanyWithCustomer()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Acme Studio";
        data.Customers.Add(new Core.Models.Entities.Customer { Id = "CUS-001", Name = "Bright Ltd", Email = "hi@bright.test" });
        return data;
    }

    [Fact]
    public void RenderQuote_UsesQuoteWordingAndHidesTheAmountToPay()
    {
        var data = CompanyWithCustomer();
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var quote = SampleQuote();

        var html = new InvoiceHtmlRenderer().RenderQuote(quote, template, data);

        Assert.Contains("Quote #", html);
        Assert.Contains("Valid Until", html);
        Assert.DoesNotContain("Invoice #", html);
        Assert.DoesNotContain("Due Date", html);
        Assert.DoesNotContain("Amount to Pay", html);
        Assert.DoesNotContain("Payment Instructions", html);
        Assert.Contains(quote.QuoteNumber, html);
    }

    [Fact]
    public void RenderQuote_TakesTheTemplatesOwnCasingForTheHeading()
    {
        var data = CompanyWithCustomer();
        var quote = SampleQuote();
        var renderer = new InvoiceHtmlRenderer();

        var shouting = InvoiceTemplateFactory.CreateProfessionalTemplate();
        shouting.HeaderText = "INVOICE";
        Assert.Contains("QUOTE", renderer.RenderQuote(quote, shouting, data));

        var titleCase = InvoiceTemplateFactory.CreateProfessionalTemplate();
        titleCase.HeaderText = "Invoice";
        var html = renderer.RenderQuote(quote, titleCase, data);
        Assert.Contains("Quote", html);
        Assert.DoesNotContain("QUOTE", html);
    }

    [Fact]
    public void RenderInvoice_StillPrintsTheInvoiceWording()
    {
        var data = CompanyWithCustomer();
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var invoice = SampleQuote().ToRenderableInvoice();
        invoice.Balance = invoice.Total;

        var html = new InvoiceHtmlRenderer().RenderInvoice(invoice, template, data);

        Assert.Contains("Invoice #", html);
        Assert.Contains("Due Date", html);
        Assert.Contains("Amount to Pay", html);
        Assert.Contains("<title>Invoice ", html);
        Assert.DoesNotContain("Quote #", html);
        Assert.DoesNotContain("Valid Until", html);
    }

    [Fact]
    public void RenderQuote_LeavesNoUnfilledPlaceholdersInAnyTemplate()
    {
        var data = CompanyWithCustomer();
        var quote = SampleQuote();
        var renderer = new InvoiceHtmlRenderer();

        foreach (var template in InvoiceTemplateFactory.CreateDefaultTemplates())
        {
            var html = renderer.RenderQuote(quote, template, data);
            Assert.DoesNotContain("{{", html);
            Assert.DoesNotContain("Amount to Pay", html);
            Assert.DoesNotContain("AMOUNT TO PAY", html);
        }
    }

    [Fact]
    public void RenderQuote_EditablePaper_StillHidesThePaymentBlocks()
    {
        // The editor renders the same paper with the edit affordances switched on, which turns on
        // template branches the read-only render skips. The quote must still ask for no money.
        var data = CompanyWithCustomer();
        var quote = SampleQuote();
        var renderer = new InvoiceHtmlRenderer();

        foreach (var template in InvoiceTemplateFactory.CreateDefaultTemplates())
        {
            var html = renderer.RenderInvoice(
                quote.ToRenderableInvoice(), template, data, "$",
                editable: true, DocumentLabels.ForQuote(template.HeaderText));

            Assert.DoesNotContain("{{", html);
            Assert.DoesNotContain("Amount to Pay", html);
            Assert.DoesNotContain("AMOUNT TO PAY", html);
            Assert.DoesNotContain("Payment Instructions", html);
        }
    }

    [Fact]
    public void RenderInvoice_DefaultLabelsAreTheInvoiceLabels()
    {
        var data = CompanyWithCustomer();
        var invoice = SampleQuote().ToRenderableInvoice();

        var renderer = new InvoiceHtmlRenderer();
        foreach (var template in InvoiceTemplateFactory.CreateDefaultTemplates())
        {
            var implicitLabels = renderer.RenderInvoice(invoice, template, data);
            var explicitLabels = renderer.RenderInvoice(invoice, template, data, "$", false, DocumentLabels.Invoice);

            Assert.Equal(implicitLabels, explicitLabels);
        }
    }

    [Fact]
    public void RenderPlainText_ForAQuote_UsesQuoteWordingAndNoPaymentInstructions()
    {
        var data = CompanyWithCustomer();
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        template.ShowPaymentInstructions = true;
        template.PaymentInstructions = "Wire to account 12345.";

        var quote = SampleQuote();
        var text = new InvoiceHtmlRenderer().RenderPlainText(
            quote.ToRenderableInvoice(), template, data, "$", DocumentLabels.ForQuote(template.HeaderText));

        Assert.Contains("Quote #:", text);
        Assert.Contains("Valid Until:", text);
        Assert.DoesNotContain("PAYMENT INSTRUCTIONS:", text);

        var invoiceText = new InvoiceHtmlRenderer().RenderPlainText(quote.ToRenderableInvoice(), template, data);
        Assert.Contains("Invoice #:", invoiceText);
        Assert.Contains("Due Date:", invoiceText);
        Assert.Contains("PAYMENT INSTRUCTIONS:", invoiceText);
    }

    #endregion

    #region Expiry

    [Fact]
    public void IsExpired_OnlyAppliesToASentQuotePastItsDate()
    {
        var sentAndPast = SampleQuote();
        sentAndPast.ValidUntil = DateTime.Today.AddDays(-1);
        Assert.True(sentAndPast.IsExpired);

        var sentAndCurrent = SampleQuote();
        sentAndCurrent.ValidUntil = DateTime.Today;
        Assert.False(sentAndCurrent.IsExpired);

        var acceptedAndPast = SampleQuote();
        acceptedAndPast.Status = QuoteStatus.Accepted;
        acceptedAndPast.ValidUntil = DateTime.Today.AddDays(-1);
        Assert.False(acceptedAndPast.IsExpired);
    }

    #endregion
}

/// <summary>The quote editor saves each line's code and the parts they charge, and undo puts both back.</summary>
public class QuoteTaxCodeTests : ArgoBooks.Tests.ViewModels.ModalViewModelTestBase
{
    [Fact]
    public void SavingAQuote_KeepsLineCodesAndParts_AndUndoPutsThemBack()
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "ON";
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true, Frequency = SalesTaxFrequency.Quarterly
        });
        Company.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer { Id = "CUS-1", Name = "Acme", Address = new Address { Country = "Canada", State = "ON" } });
        var vm = new ArgoBooks.ViewModels.QuotesModalsViewModel(ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA"));

        vm.OpenEditor();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.LineItems[0].Description = "Design work";
        vm.LineItems[0].UnitPrice = 100m;
        vm.SaveAsDraftCommand.Execute(null);

        var quote = Assert.Single(Company.Quotes);
        Assert.Equal("CA:hst-on", Assert.Single(quote.LineItems).TaxCodeId);
        Assert.Equal(13.00m, Assert.Single(quote.TaxParts).Amount);
        Assert.Equal(113.00m, quote.Total);

        vm.OpenEditorFor(new ArgoBooks.ViewModels.QuoteDisplayItem { Id = quote.Id });
        vm.SelectTaxCodeForLine(0, "CA:zero");
        vm.SaveAsDraftCommand.Execute(null);
        Assert.Equal("CA:zero", Assert.Single(quote.LineItems).TaxCodeId);
        Assert.Empty(quote.TaxParts);
        Assert.Equal(100.00m, quote.Total);

        Undo();

        Assert.Equal("CA:hst-on", Assert.Single(quote.LineItems).TaxCodeId);
        Assert.Equal(13.00m, Assert.Single(quote.TaxParts).Amount);
        Assert.Equal(113.00m, quote.Total);
    }

    private ArgoBooks.ViewModels.QuotesModalsViewModel Editor(string province, string agencyId)
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = province;
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = agencyId, IsHome = true, Frequency = SalesTaxFrequency.Quarterly
        });
        Company.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer { Id = "CUS-1", Name = "Acme", Address = new Address { Country = "Canada", State = province } });
        return new ArgoBooks.ViewModels.QuotesModalsViewModel(ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA"));
    }

    [Fact]
    public void ARowWithNoDescription_IsNotTaxed_AndTheInvoiceKeepsTheQuotesFigures()
    {
        var vm = Editor("ON", "ca-cra");
        vm.OpenEditor();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.LineItems[0].Description = "Design";
        vm.LineItems[0].UnitPrice = 100m;
        vm.AddLineFromPaper();
        vm.LineItems[1].UnitPrice = 50m;
        Assert.Equal("CA:hst-on", vm.LineItems[1].TaxCodeId);

        vm.SaveAsDraftCommand.Execute(null);

        var quote = Assert.Single(Company.Quotes);
        Assert.Single(quote.LineItems);
        Assert.Equal(100.00m, quote.Subtotal);
        Assert.Equal(13.00m, quote.TaxAmount);
        var part = Assert.Single(quote.TaxParts);
        Assert.Equal(13.00m, part.Amount);
        Assert.Equal(100.00m, part.Taxable);
        Assert.Equal(113.00m, quote.Total);

        var invoice = QuoteConversionService.Convert(quote, Company)!;

        Assert.Equal(100.00m, invoice.Subtotal);
        Assert.Equal(13.00m, invoice.TaxAmount);
        Assert.Equal(13.00m, Assert.Single(invoice.TaxParts).Amount);
        Assert.Equal(100.00m, invoice.TaxParts[0].Taxable);
        Assert.Equal(113.00m, invoice.Total);
    }

    private Quote QuebecQuoteWithTypedTax() => new()
    {
        Id = "QUO-1", QuoteNumber = "#QUO-1", CustomerId = "CUS-1", Status = QuoteStatus.Draft,
        IssueDate = DateTime.Today, ValidUntil = DateTime.Today.AddDays(30), OriginalCurrency = "CAD",
        LineItems = [new LineItem { Description = "Work", Quantity = 1, UnitPrice = 100.00m, TaxCodeId = "CA:gst-qst" }],
        Subtotal = 100.00m, TaxRate = 13.01m, TaxAmount = 13.01m, Total = 113.01m,
        TaxParts =
        [
            new RecordedTaxPart { AgencyId = "ca-rq", PartId = "ca-gst", Name = "GST", Percent = 5m, Taxable = 100.00m, Amount = 4.34m },
            new RecordedTaxPart { AgencyId = "ca-rq", PartId = "ca-qst", Name = "QST", Percent = 9.975m, Taxable = 100.00m, Amount = 8.67m }
        ]
    };

    [Fact]
    public void ABlankRowAddedToASavedQuote_LeavesTheTaxTheEditorShowsAndSaves()
    {
        var vm = Editor("QC", "ca-rq");
        var quote = QuebecQuoteWithTypedTax();
        Company.Quotes.Add(quote);

        vm.OpenEditorFor(new ArgoBooks.ViewModels.QuoteDisplayItem { Id = "QUO-1" });
        vm.AddLineFromPaper();

        Assert.Equal(new[] { 4.34m, 8.67m }, vm.TaxParts.Select(p => p.Amount));
        vm.SaveAsDraftCommand.Execute(null);
        Assert.Equal(13.01m, quote.TaxAmount);
        Assert.Equal(new[] { 4.34m, 8.67m }, quote.TaxParts.Select(p => p.Amount));
        Assert.Equal(113.01m, quote.Total);
    }

    /// <summary>The paper leaves the blank row out of the tax the same way, so it shows the 13.01 the editor saves.</summary>
    [ArgoBooks.Tests.ViewModels.NodeFact]
    public void ABlankRowAddedToASavedQuote_LeavesThePapersTaxAlone()
    {
        var vm = Editor("QC", "ca-rq");
        Company.Quotes.Add(QuebecQuoteWithTypedTax());

        vm.OpenEditorFor(new ArgoBooks.ViewModels.QuoteDisplayItem { Id = "QUO-1" });
        vm.AddLineFromPaper();
        vm.LineItems[1].UnitPrice = 50m;

        var paper = ArgoBooks.Tests.ViewModels.PaperScriptRunner.Totals(vm.PaperTaxDataJson, [100.00m, 50.00m], 0m, "fixed", 0m, "fixed", 0m, 0m);

        Assert.Equal(new[] { 4.34m, 8.67m }, paper.Parts.Select(p => p.Amount));
        Assert.Equal(13.01m, paper.Tax);
        Assert.Equal(163.01m, paper.Total);
    }

    /// <summary>The paper reads each row's description as it is typed, so a row drawn blank is taxed once it has one, as the editor and the save tax it.</summary>
    [ArgoBooks.Tests.ViewModels.NodeFact]
    public void ARowDrawnBlank_IsTaxedOnThePaperOnceItHasADescription()
    {
        var vm = Editor("ON", "ca-cra");
        vm.OpenEditor();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        var drawn = vm.PaperTaxDataJson;
        Assert.Contains("\"kept\":[false]", drawn);

        vm.LineItems[0].Description = "Design";
        vm.LineItems[0].UnitPrice = 100m;
        var typed = ArgoBooks.Tests.ViewModels.PaperScriptRunner.Totals(drawn, [100.00m], 0m, "fixed", 0m, "fixed", 0m, 0m, [true]);
        var blank = ArgoBooks.Tests.ViewModels.PaperScriptRunner.Totals(drawn, [100.00m], 0m, "fixed", 0m, "fixed", 0m, 0m, [false]);

        Assert.Equal(13.00m, Assert.Single(vm.TaxParts).Amount);
        Assert.Equal(13.00m, typed.Tax);
        Assert.Equal(113.00m, typed.Total);
        Assert.Equal(0m, blank.Tax);
    }

    [Fact]
    public void ACodeOnlyOnARowTheSaveDrops_LeavesTheQuoteOnItsOwnRate()
    {
        var vm = Editor("ON", "ca-cra");
        vm.OpenEditor();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.LineItems[0].Description = "Design";
        vm.LineItems[0].UnitPrice = 100m;
        vm.LineItems[0].TaxCodeId = null;
        vm.AddLineFromPaper();
        Assert.Equal("CA:hst-on", vm.LineItems[1].TaxCodeId);
        vm.TaxRate = 10m;

        Assert.False(vm.HasLineTaxCodes);
        vm.SaveAsDraftCommand.Execute(null);

        var quote = Assert.Single(Company.Quotes);
        Assert.Equal(10.00m, quote.TaxAmount);
        Assert.Empty(quote.TaxParts);
        Assert.Equal(110.00m, quote.Total);
    }

    [Fact]
    public void ACodeOnlyOnARowTheSaveDrops_LeavesThePaperOnTheQuotesOwnRate()
    {
        var vm = Editor("ON", "ca-cra");
        vm.OpenEditor();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.LineItems[0].Description = "Design";
        vm.LineItems[0].UnitPrice = 100m;
        vm.LineItems[0].TaxCodeId = null;
        vm.AddLineFromPaper();
        vm.TaxRate = 10m;
        vm.SelectTaxCodeForLine(1, "CA:hst-on");

        Assert.False(vm.HasLineTaxCodes);
        Assert.Contains("data-total-mode=\"percent\"", vm.PreviewHtml);
        Assert.DoesNotContain("data-total-mode=\"amount\"", vm.PreviewHtml);
    }

    [Fact]
    public void TypingATaxOnAHealedQuote_RescalesItsSavedParts()
    {
        var vm = Editor("QC", "ca-rq");
        var quote = new Quote
        {
            Id = "QUO-1", QuoteNumber = "#QUO-1", CustomerId = "CUS-1", Status = QuoteStatus.Draft,
            IssueDate = DateTime.Today, ValidUntil = DateTime.Today.AddDays(30), OriginalCurrency = "CAD",
            LineItems = [new LineItem { Description = "Work", Quantity = 1, UnitPrice = 100.00m, TaxCodeId = "CA:gst-qst" }],
            Subtotal = 100.00m, TaxRate = 15m, TaxAmount = 15.00m, Total = 115.00m,
            TaxParts =
            [
                new RecordedTaxPart { AgencyId = "ca-rq", PartId = "ca-gst", Name = "GST", Percent = 5m, Taxable = 100.00m, Amount = 5.01m },
                new RecordedTaxPart { AgencyId = "ca-rq", PartId = "ca-qst", Name = "QST", Percent = 9.975m, Taxable = 100.00m, Amount = 9.99m }
            ]
        };
        Company.Quotes.Add(quote);

        vm.OpenEditorFor(new ArgoBooks.ViewModels.QuoteDisplayItem { Id = "QUO-1" });
        Assert.Equal(new[] { 5.01m, 9.99m }, vm.TaxParts.Select(p => p.Amount));
        vm.ApplyPaperEdit("taxAmountValue", null, "13.01");
        vm.SaveAsDraftCommand.Execute(null);

        // 13.01 x 5.01 / 15.00 = 4.3453 and 13.01 x 9.99 / 15.00 = 8.6647.
        Assert.Equal("CA:gst-qst", Assert.Single(quote.LineItems).TaxCodeId);
        Assert.Equal(new[] { 4.35m, 8.66m }, quote.TaxParts.Select(p => p.Amount));
        Assert.Equal(13.01m, quote.TaxAmount);
        Assert.Equal(113.01m, quote.Total);
    }

    [Fact]
    public void Convert_WorksTheTaxOutAgainAtTheInvoicesDate()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true });
        var quote = new Quote
        {
            Id = "QUO-2027-00001", QuoteNumber = "#QUO-2027-00001", CustomerId = "CUS-001",
            IssueDate = new DateTime(2027, 6, 15), ValidUntil = new DateTime(2027, 7, 15), OriginalCurrency = "EUR",
            LineItems = [new() { Description = "Design work", Quantity = 1m, UnitPrice = 100m, TaxCodeId = "ZZ:standard" }],
            Subtotal = 100m, TaxRate = 20m, TaxAmount = 20m, Total = 120m,
            TaxParts = [new RecordedTaxPart { AgencyId = "zz-tax", PartId = "zz-vat", Name = "VAT", Percent = 20m, Taxable = 100m, Amount = 20m, ClaimableShare = 1m }],
            Status = QuoteStatus.Accepted
        };
        data.Quotes.Add(quote);

        var invoice = QuoteConversionService.Convert(quote, data, new DateTime(2027, 7, 2), ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service())!;

        Assert.Equal(new DateTime(2027, 7, 2), invoice.IssueDate);
        Assert.Equal("ZZ:standard", Assert.Single(invoice.LineItems).TaxCodeId);
        var part = Assert.Single(invoice.TaxParts);
        Assert.Equal(21m, part.Percent);
        Assert.Equal(21.00m, part.Amount);
        Assert.Equal(21.00m, invoice.TaxAmount);
        Assert.Equal(121.00m, invoice.Total);
        Assert.Equal(121.00m, invoice.Balance);
        Assert.Equal(20.00m, quote.TaxAmount);
        Assert.Equal(20m, quote.TaxParts[0].Percent);
    }

    [Fact]
    public void Convert_AQuoteWhoseTaxWasTyped_KeepsTheTypedTax_WithItsPartsScaledToIt()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true });
        var quote = new Quote
        {
            Id = "QUO-2027-00001", QuoteNumber = "#QUO-2027-00001", CustomerId = "CUS-001",
            IssueDate = new DateTime(2027, 6, 15), ValidUntil = new DateTime(2027, 7, 15), OriginalCurrency = "EUR",
            LineItems = [new() { Description = "Design work", Quantity = 1m, UnitPrice = 100m, TaxCodeId = "ZZ:standard" }],
            Subtotal = 100m, TaxRate = 19m, TaxAmount = 19m, Total = 119m,
            TaxParts = [new RecordedTaxPart { AgencyId = "zz-tax", PartId = "zz-vat", Name = "VAT", Percent = 20m, Taxable = 100m, Amount = 19m, ClaimableShare = 1m }],
            Status = QuoteStatus.Accepted
        };
        data.Quotes.Add(quote);

        var invoice = QuoteConversionService.Convert(quote, data, new DateTime(2027, 7, 2), ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service())!;

        var part = Assert.Single(invoice.TaxParts);
        Assert.Equal(21m, part.Percent);
        Assert.Equal(19.00m, part.Amount);
        Assert.Equal(19.00m, invoice.TaxAmount);
        Assert.Equal(119.00m, invoice.Total);
        Assert.Equal(119.00m, invoice.Balance);
    }
}
