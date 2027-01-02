using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.PurchaseOrders;
using ArgoBooks.ViewModels;
using QuestPDF.Fluent;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Tests that turn the line's release switch run one at a time, because every document rendered in the run reads it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class MadeWithLineReleaseCollection
{
    public const string Name = "MadeWithLineRelease";
}

/// <summary>Sets the line's release switch for one test and puts back what it was when disposed.</summary>
internal sealed class MadeWithLineScope : IDisposable
{
    private readonly bool _prior = MadeWithLineRelease.Ready;

    public MadeWithLineScope(bool ready) => MadeWithLineRelease.Ready = ready;

    public void Dispose() => MadeWithLineRelease.Ready = _prior;
}

/// <summary>
/// On the free plan every document a business sends carries a small grey "Made with Argo Books" link to the home
/// page, with one source for every document, and Premium prints none. Until the line is released, documents keep
/// the "Prepared in Argo Books" line with a source for each kind of document, exactly as before.
/// </summary>
[Collection(MadeWithLineReleaseCollection.Name)]
public class MadeWithArgoBooksTests
{
    private const string HomePageLink = "https://argorobots.com/?source=made-with-argo";

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Wren & Finch Print Studio";
        data.Customers.Add(new Core.Models.Entities.Customer { Id = "CUS-001", Name = "Northbound Coffee Roasters", Email = "priya@example.com" });
        return data;
    }

    private static Invoice SampleInvoice() => new()
    {
        Id = "INV-2026-00142", InvoiceNumber = "INV-2026-00142", CustomerId = "CUS-001",
        IssueDate = new DateTime(2026, 12, 14), DueDate = new DateTime(2027, 1, 13),
        LineItems =
        [
            new LineItem { Description = "Menu boards", Quantity = 3m, UnitPrice = 85m },
            new LineItem { Description = "Bag labels", Quantity = 4m, UnitPrice = 42.50m },
            new LineItem { Description = "Design hours", Quantity = 2.5m, UnitPrice = 60m }
        ],
        Subtotal = 575m, TaxAmount = 74.75m, Total = 649.75m, Balance = 649.75m, OriginalCurrency = "CAD"
    };

    private static Quote SampleQuote() => new()
    {
        Id = "QUO-2026-00031", QuoteNumber = "QUO-2026-00031", CustomerId = "CUS-001",
        IssueDate = new DateTime(2026, 12, 10), ValidUntil = new DateTime(2027, 1, 9),
        LineItems =
        [
            new LineItem { Description = "Window vinyl", Quantity = 2m, UnitPrice = 180m },
            new LineItem { Description = "Installation", Quantity = 1m, UnitPrice = 120m },
            new LineItem { Description = "Design hours", Quantity = 3m, UnitPrice = 60m }
        ],
        Subtotal = 660m, TaxAmount = 85.80m, Total = 745.80m, OriginalCurrency = "CAD"
    };

    private static PurchaseOrder SampleOrder() => new()
    {
        Id = "PO-2026-00018", PoNumber = "PO-2026-00018", OrderDate = new DateTime(2026, 12, 8), ExpectedDeliveryDate = new DateTime(2026, 12, 15),
        Subtotal = 437.50m, ShippingCost = 25m, Total = 462.50m, OriginalCurrency = "CAD"
    };

    private static string InvoiceHtml(bool freePlanLine, InvoiceTemplate? template = null) =>
        new InvoiceHtmlRenderer().RenderInvoice(SampleInvoice(), template ?? InvoiceTemplateFactory.CreateProfessionalTemplate(), Company(),
            freePlanLine: freePlanLine);

    private static string QuoteHtml(bool freePlanLine) =>
        new InvoiceHtmlRenderer().RenderQuote(SampleQuote(), InvoiceTemplateFactory.CreateProfessionalTemplate(), Company(), freePlanLine: freePlanLine);

    private static string PurchaseOrderPdf(bool freePlanLine)
    {
        var text = Encoding.Latin1.GetString(PurchaseOrderPdfRenderer.Render(SampleOrder(), Company(), freePlanLine));
        Assert.StartsWith("%PDF", text);
        return text;
    }

    private static int Count(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static byte[] PagesPdf(int pages)
    {
        QuestPdfSetup.Apply();
        return Document.Create(document =>
        {
            for (var i = 0; i < pages; i++)
                document.Page(page => page.Content().Text($"Page {i + 1}"));
        }).GeneratePdf();
    }

    #region Switched off

    [Fact]
    public void SwitchedOff_AnInvoiceOnTheFreePlan_KeepsThePreparedInLineExactly()
    {
        using var _ = new MadeWithLineScope(false);

        var html = InvoiceHtml(freePlanLine: true);

        Assert.Equal(PreparedInArgoBooks.AddTo(InvoiceHtml(freePlanLine: false), PreparedInArgoBooks.InvoiceSource), html);
        Assert.Contains("https://argorobots.com/downloads/?source=loop-invoice-pdf", html);
        Assert.DoesNotContain(MadeWithArgoBooks.Text, html);
        Assert.DoesNotContain(MadeWithArgoBooks.Source, html);
    }

    [Fact]
    public void SwitchedOff_AQuoteOnTheFreePlan_KeepsThePreparedInLineForQuotes()
    {
        using var _ = new MadeWithLineScope(false);

        var html = QuoteHtml(freePlanLine: true);

        Assert.Equal(PreparedInArgoBooks.AddTo(QuoteHtml(freePlanLine: false), PreparedInArgoBooks.QuoteSource), html);
        Assert.DoesNotContain("loop-invoice-pdf", html);
        Assert.DoesNotContain(MadeWithArgoBooks.Source, html);
    }

    [Fact]
    public void SwitchedOff_APurchaseOrderOnTheFreePlan_KeepsThePreparedInLink()
    {
        using var _ = new MadeWithLineScope(false);

        var pdf = PurchaseOrderPdf(freePlanLine: true);

        Assert.Contains("argorobots.com/downloads/?source=loop-po-pdf", pdf);
        Assert.DoesNotContain(MadeWithArgoBooks.Source, pdf);
    }

    [Fact]
    public async Task SwitchedOff_NothingOfTheLineAppearsAnywhere()
    {
        using var _ = new MadeWithLineScope(false);

        var page = InvoiceHtml(freePlanLine: false);
        Assert.Same(page, MadeWithArgoBooks.ForBrowser(page, freePlan: true));
        Assert.False(MadeWithArgoBooks.Prints(freePlan: true));
        Assert.DoesNotContain(UpgradeModalViewModel.MadeWithBenefit, PremiumBenefits());
        Assert.DoesNotContain("freePlan", await PublishedInvoiceAsync(freePlan: true));
        Assert.DoesNotContain("freePlan", await PublishedQuoteAsync(freePlan: true));
        Assert.DoesNotContain(MadeWithArgoBooks.Source, await StatementPdfAsync(freePlan: true));
    }

    #endregion

    #region Switched on

    [Fact]
    public void AnInvoiceOnTheFreePlan_EndsWithTheLinkOnce()
    {
        using var _ = new MadeWithLineScope(true);

        var html = InvoiceHtml(freePlanLine: true);

        var link = html.IndexOf(HomePageLink, StringComparison.Ordinal);
        Assert.True(link > html.LastIndexOf("</table>", StringComparison.OrdinalIgnoreCase));
        Assert.True(link < html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, Count(html, HomePageLink));
        Assert.Equal(1, Count(html, MadeWithArgoBooks.Text));
        Assert.DoesNotContain(PreparedInArgoBooks.Text, html);
        Assert.DoesNotContain("loop-invoice-pdf", html);
    }

    [Fact]
    public void AnInvoiceOnPremium_HasNoLine()
    {
        using var _ = new MadeWithLineScope(true);

        var html = InvoiceHtml(freePlanLine: false);

        Assert.DoesNotContain(MadeWithArgoBooks.Text, html);
        Assert.DoesNotContain(MadeWithArgoBooks.Source, html);
        Assert.DoesNotContain(PreparedInArgoBooks.Text, html);
    }

    [Fact]
    public void AQuoteOnTheFreePlan_EndsWithTheSameLinkOnce()
    {
        using var _ = new MadeWithLineScope(true);

        var html = QuoteHtml(freePlanLine: true);

        Assert.Equal(1, Count(html, HomePageLink));
        Assert.True(html.IndexOf(HomePageLink, StringComparison.Ordinal) < html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("loop-quote-pdf", html);
    }

    [Fact]
    public void AQuoteOnPremium_HasNoLine()
    {
        using var _ = new MadeWithLineScope(true);

        var html = QuoteHtml(freePlanLine: false);

        Assert.DoesNotContain(MadeWithArgoBooks.Text, html);
        Assert.DoesNotContain(MadeWithArgoBooks.Source, html);
    }

    [Fact]
    public void ASalesReceiptOnTheFreePlan_EndsWithTheLink()
    {
        using var _ = new MadeWithLineScope(true);

        var html = InvoiceHtml(freePlanLine: true, InvoiceTemplateFactory.CreateRibbonTemplate());

        Assert.Equal(1, Count(html, HomePageLink));
    }

    [Fact]
    public void APurchaseOrderOnTheFreePlan_LinksToTheHomePage()
    {
        using var _ = new MadeWithLineScope(true);

        var pdf = PurchaseOrderPdf(freePlanLine: true);

        Assert.Contains("argorobots.com/?source=made-with-argo", pdf);
        Assert.DoesNotContain("loop-po-pdf", pdf);
    }

    [Fact]
    public void APurchaseOrderOnPremium_HasNoLink()
    {
        using var _ = new MadeWithLineScope(true);

        Assert.DoesNotContain("argorobots.com", PurchaseOrderPdf(freePlanLine: false));
    }

    [Fact]
    public void TheLine_IsSmallGreyCentredTextUnderTheContent()
    {
        var html = MadeWithArgoBooks.Html();

        Assert.Equal(HomePageLink, MadeWithArgoBooks.Url);
        Assert.Contains("font-size: 8pt", html);
        Assert.Contains("color: #9ca3af", html);
        Assert.Contains("text-align: center", html);
        Assert.Contains("margin: 24px 0 0 0", html);
        Assert.Contains("font-family: Helvetica, Arial, sans-serif", html);
        Assert.Contains("text-decoration: none", html);
        Assert.Contains($">{MadeWithArgoBooks.Text}</a>", html);
    }

    [Fact]
    public void TheMarginLine_IsPlainTextAtTheFootOfEachPrintedPage()
    {
        var script = MadeWithArgoBooks.MoveToMarginScript;

        Assert.Contains("@bottom-center", script);
        Assert.Contains($"margin-bottom: {MadeWithArgoBooks.PageMarginBottom}; background: #fff;", script);
        Assert.Contains($"content: \"{MadeWithArgoBooks.Text}\"", script);
        Assert.Contains("s.media='print'", script);
        Assert.DoesNotContain("argorobots.com", script);
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, true)]
    [InlineData(1, 2, true)]
    public void TheLinkedLine_IsKeptUnlessItAddsAPage(int underContentPages, int inMarginPages, bool keepsUnderContent)
    {
        Assert.Equal(underContentPages, MadeWithArgoBooks.PageCount(PagesPdf(underContentPages)));
        Assert.Equal(keepsUnderContent, MadeWithArgoBooks.KeepsLineUnderContent(PagesPdf(underContentPages), PagesPdf(inMarginPages)));
    }

    [Fact]
    public void APageOpenedInTheBrowser_CarriesTheLineOnlyOnTheFreePlan()
    {
        using var _ = new MadeWithLineScope(true);
        var page = InvoiceHtml(freePlanLine: false);

        Assert.Equal(1, Count(MadeWithArgoBooks.ForBrowser(page, freePlan: true), HomePageLink));
        Assert.Same(page, MadeWithArgoBooks.ForBrowser(page, freePlan: false));
    }

    [Fact]
    public async Task ACustomerStatementOnTheFreePlan_LinksToTheHomePageOnEveryPage()
    {
        using var _ = new MadeWithLineScope(true);

        var pdf = await StatementPdfAsync(freePlan: true);

        Assert.Equal(MadeWithArgoBooks.PageCount(Encoding.Latin1.GetBytes(pdf)), Count(pdf, HomePageLink));
        Assert.DoesNotContain(HomePageLink, await StatementPdfAsync(freePlan: false));
    }

    [Fact]
    public async Task AnotherReportOnTheFreePlan_HasNoLine()
    {
        using var _ = new MadeWithLineScope(true);

        Assert.DoesNotContain(HomePageLink, await ReportPdfAsync(ReportTemplateFactory.TemplateNames.IncomeStatement, freePlan: true));
    }

    [Fact]
    public void TheUpgradeWindow_ListsTheLinesRemovalAmongPremiumsBenefits()
    {
        using var _ = new MadeWithLineScope(true);

        var benefits = PremiumBenefits();

        Assert.Equal(UpgradeModalViewModel.MadeWithBenefit, benefits[^2]);
        Assert.Equal("Priority support when you need it", benefits[^1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishingToThePortal_SendsThePlan(bool freePlan)
    {
        using var _ = new MadeWithLineScope(true);
        var flag = $"\"freePlan\":{(freePlan ? "true" : "false")}";

        Assert.Contains(flag, await PublishedInvoiceAsync(freePlan));
        Assert.Contains(flag, await PublishedQuoteAsync(freePlan));
    }

    #endregion

    private static List<string> PremiumBenefits()
    {
        var vm = new UpgradeModalViewModel();
        vm.ApplyPlansJson($$"""
            {"plans": {"premium": {"features": [
                {"label": "Unlimited invoices"},
                {"label": "Sign in with your fingerprint or face"},
                {"label": "{{UpgradeModalViewModel.MadeWithBenefit}}"},
                {"label": "Priority support when you need it"}
            ]} } }
            """);
        return [.. vm.PremiumPlanFeatures];
    }

    private static Task<string> StatementPdfAsync(bool freePlan) => ReportPdfAsync(ReportTemplateFactory.TemplateNames.CustomerStatement, freePlan);

    private static async Task<string> ReportPdfAsync(string templateName, bool freePlan)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pdf");
        try
        {
            using var renderer = new ReportRenderer(ReportTemplateFactory.CreateFromTemplate(templateName), Company()) { FreePlan = freePlan };
            Assert.True(await renderer.ExportToPdfAsync(path));
            return Encoding.Latin1.GetString(await File.ReadAllBytesAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<string> PublishedInvoiceAsync(bool freePlan) =>
        await PublishedAsync(freePlan, service => service.PublishInvoiceAsync(SampleInvoice(), Company()));

    private static async Task<string> PublishedQuoteAsync(bool freePlan) =>
        await PublishedAsync(freePlan, service => service.PublishQuoteAsync(SampleQuote(), Company(), sendEmail: false));

    /// <summary>Publishes through a stand-in for the portal and returns the body the app sent.</summary>
    private static async Task<string> PublishedAsync(bool freePlan, Func<PaymentPortalService, Task> publish)
    {
        var portal = new PortalStub();
        var hadKey = PortalSettings.IsConfigured;
        var priorKey = PortalSettings.ApiKey;
        PortalSettings.SetActiveApiKey("test-key");
        try
        {
            using var service = new PaymentPortalService(new HttpClient(portal)) { IsOnFreePlan = () => freePlan };
            await publish(service);
            return Assert.Single(portal.Bodies);
        }
        finally
        {
            if (hadKey)
                PortalSettings.SetActiveApiKey(priorKey);
            else
                PortalSettings.DeactivateApiKey();
        }
    }

    /// <summary>Answers every publish as done, keeping each request's body.</summary>
    private sealed class PortalStub : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"success":true}""") };
        }
    }
}
