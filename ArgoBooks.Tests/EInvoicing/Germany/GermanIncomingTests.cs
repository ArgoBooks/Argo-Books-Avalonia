using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Core.EInvoicing.Transport;
using ArgoBooks.Tests.EInvoicing.Italian;
using ArgoBooks.Tests.Services.EInvoicing;
using MimeKit;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.German;

public class GermanIncomingTests
{
    private static readonly DateTime Received = new(2027, 3, 10, 8, 0, 0, DateTimeKind.Utc);

    internal static byte[] XRechnungUbl => File.ReadAllBytes(EInvoiceTestData.Fixture("XRechnung", "01.01a-INVOICE_ubl.xml"));

    internal static byte[] XRechnungCii => File.ReadAllBytes(EInvoiceTestData.Fixture("XRechnung", "01.01a-INVOICE_uncefact.xml"));

    // The KoSIT sample's seller has the test company's own VAT ID, so the mailbox copy names another supplier's.
    internal static byte[] SupplierUbl => System.Text.Encoding.UTF8.GetBytes(
        System.Text.Encoding.UTF8.GetString(XRechnungUbl).Replace("<cbc:CompanyID>DE 123456789</cbc:CompanyID>", "<cbc:CompanyID>DE 811 907 980</cbc:CompanyID>"));

    /// <summary>A supplier's ZUGFeRD invoice to the test company.</summary>
    internal static byte[] SupplierZugferd()
    {
        using var test = new GermanTestData();
        var document = test.Document();
        (document.Seller, document.Buyer) = (document.Buyer, document.Seller);
        document.Seller.Name = "Holzhandel Weber GmbH";
        return ZugferdPdf.Create(document, CiiWriter.Write(document, EInvoiceProfile.ZugferdEn16931), GermanyModule.LookFor(test.Data, document));
    }

    /// <summary>The test company's own invoice, as a copy of a sent one would sit in its mailbox.</summary>
    internal static byte[] OwnXRechnung()
    {
        using var test = new GermanTestData();
        return CiiWriter.Write(test.Document(), EInvoiceProfile.XRechnung);
    }

    internal static byte[] PlainPdf()
    {
        using var test = new GermanTestData();
        var document = test.Document();
        return GermanInvoicePdf.Render(document, GermanyModule.LookFor(test.Data, document), pdfA: false);
    }

    [Theory]
    [InlineData("01.01a-INVOICE_ubl.xml", EInvoiceSourceFormat.Ubl)]
    [InlineData("01.01a-INVOICE_uncefact.xml", EInvoiceSourceFormat.Cii)]
    public void XRechnungFile_BecomesAnIncomingInvoice(string name, EInvoiceSourceFormat format)
    {
        var content = File.ReadAllBytes(EInvoiceTestData.Fixture("XRechnung", name));
        var document = EInvoiceModules.TryRead(content, name)!;

        var item = GermanIncoming.FromFile(content, name, IncomingEInvoiceSource.File, Received)!;

        Assert.Equal(EInvoiceCountry.Germany, item.Country);
        Assert.Equal(format, item.Format);
        Assert.Equal(EInvoiceProfiles.XRechnungId, item.Profile);
        Assert.Equal(document.Number, item.Number);
        Assert.Equal(document.Seller.Name, item.SupplierName);
        Assert.Equal(document.Seller.VatId, item.SupplierTaxId);
        Assert.Equal(document.Totals.Payable, item.Total);
        Assert.Equal(IncomingEInvoiceStatus.New, item.Status);
        Assert.Equal(content, item.File);
    }

    [Fact]
    public void ZugferdPdf_BecomesAnIncomingInvoice_KeepingThePdf()
    {
        var pdf = SupplierZugferd();

        var item = GermanIncoming.FromFile(pdf, "Rechnung.pdf", IncomingEInvoiceSource.File, Received)!;

        Assert.Equal(EInvoiceSourceFormat.Zugferd, item.Format);
        Assert.Equal(EInvoiceProfiles.En16931Id, item.Profile);
        Assert.Equal("Holzhandel Weber GmbH", item.SupplierName);
        Assert.Equal("DE987654321", item.SupplierTaxId);
        Assert.Equal(pdf, item.File);
        Assert.True(item.Total > 0);
    }

    [Fact]
    public void PlainPdf_DroppedIn_NeedsALook_ButFromTheMailboxIsLeftOut()
    {
        var pdf = PlainPdf();

        var dropped = GermanIncoming.FromFile(pdf, "Scan.pdf", IncomingEInvoiceSource.File, Received)!;

        Assert.Equal(IncomingEInvoiceStatus.NeedsALook, dropped.Status);
        Assert.Equal(GermanIncoming.PlainPdfNote, dropped.Note);
        Assert.Equal("Scan.pdf", dropped.Number);
        Assert.Null(GermanIncoming.FromFile(pdf, "Scan.pdf", IncomingEInvoiceSource.Email, Received));
        Assert.Null(GermanIncoming.FromFile("hello"u8.ToArray(), "notes.txt", IncomingEInvoiceSource.File, Received));
    }

    [Fact]
    public void AddingFiles_SkipsTheSameFileAndTheSameSuppliersNumber()
    {
        using var test = new GermanTestData();
        var reformatted = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(XRechnungUbl).Replace("\n", "\r\n"));

        var result = GermanIncoming.AddFiles(test.Data,
            [("a.xml", XRechnungUbl), ("b.xml", XRechnungUbl), ("c.xml", reformatted), ("cii.xml", XRechnungCii), ("Scan.pdf", PlainPdf()), ("notes.txt", "x"u8.ToArray())],
            Received);

        Assert.Equal(new GermanIncoming.AddResult(Added: 2, AlreadyThere: 3, NotInvoices: 1), result);
        Assert.Equal(["a.xml", "Scan.pdf"], test.Data.IncomingEInvoices!.Select(i => i.FileName));
    }

    private static MimeMessage Mail(string from, params (string Name, string Type, byte[] Content)[] files)
    {
        var body = new Multipart("mixed") { new TextPart("plain") { Text = "Anbei unsere Rechnung." } };
        foreach (var (name, type, content) in files)
        {
            body.Add(new MimePart(type)
            {
                Content = new MimeContent(new MemoryStream(content)),
                ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                ContentTransferEncoding = ContentEncoding.Base64,
                FileName = name
            });
        }
        var message = new MimeMessage { Subject = "Rechnung", Body = body, Date = Received };
        message.From.Add(MailboxAddress.Parse(from));
        message.To.Add(MailboxAddress.Parse("eingang@nordwind.example"));
        return message;
    }

    /// <summary>The test company watching a fake mailbox of its own, with the files a supplier and the company itself sent.</summary>
    private static (GermanTestData Test, EInvoiceRouteContext Context, FakeMailServer Server) Mailbox()
    {
        var test = new GermanTestData();
        var login = $"eingang-{Guid.NewGuid():N}@nordwind.example";
        test.Settings.WatchMailbox = true;
        test.Settings.MailboxAddress = login;
        test.Settings.ImapHost = "imap.nordwind.example";
        test.Data.Settings.EInvoicing!.Credentials.MailboxPassword = "Postfach-2027!";
        var server = new FakeMailServer { User = login, Password = "Postfach-2027!" };
        server.Inbox.Add(Mail("rechnung@holzhandel-weber.example",
            ("Rechnung 4711.pdf", "application/pdf", SupplierZugferd()),
            ("logo.png", "image/png", [0x89, 0x50, 0x4E, 0x47])));
        server.Inbox.Add(Mail("faktura@lieferant.example", ("xrechnung.xml", "application/xml", SupplierUbl)));
        server.Inbox.Add(Mail("newsletter@example.com", ("Prospekt.pdf", "application/pdf", PlainPdf())));
        server.Inbox.Add(Mail("rechnung@nordwind.example", ("Kopie.xml", "text/xml", OwnXRechnung())));
        var context = EInvoiceRouteContext.For(test.Data, EInvoiceCountry.Germany, new HttpClient());
        return (test, context, server);
    }

    [Fact]
    public async Task Mailbox_ReadsSupplierEInvoices_AndLeavesTheRest()
    {
        var (test, context, server) = Mailbox();
        using var _ = test;
        var route = new GermanMailboxRoute(context, server.Connect);

        var found = await route.FetchIncomingAsync(Received.AddDays(-1), CancellationToken.None);

        Assert.Equal([EInvoiceSourceFormat.Zugferd, EInvoiceSourceFormat.Ubl], found.Select(f => f.Format));
        Assert.All(found, f => Assert.Equal(IncomingEInvoiceSource.Email, f.Source));
        Assert.Equal("Holzhandel Weber GmbH", found[0].SupplierName);
        Assert.Equal("Rechnung 4711.pdf", found[0].FileName);
        Assert.Contains(("imap.nordwind.example", 993), server.Connections);

        test.Data.IncomingEInvoices = [.. found];
        Assert.Empty(await route.FetchIncomingAsync(Received.AddDays(-1), CancellationToken.None));
    }

    [Fact]
    public async Task Mailbox_TestConnection_SaysWhenTheLoginIsRefused()
    {
        var (test, context, server) = Mailbox();
        using var _ = test;

        Assert.True((await new GermanMailboxRoute(context, server.Connect).TestConnectionAsync(CancellationToken.None)).Ok);

        server.Password = "something else";
        var refused = await new GermanMailboxRoute(context, server.Connect).TestConnectionAsync(CancellationToken.None);
        Assert.False(refused.Ok);
        Assert.Equal(GermanMailboxRoute.LoginRefusedText, refused.Summary);

        test.Settings.ImapHost = null;
        var notSetUp = await new GermanMailboxRoute(context, server.Connect).TestConnectionAsync(CancellationToken.None);
        Assert.Equal(GermanMailboxRoute.NotSetUpText, notSetUp.Summary);
    }

    [Collection(EInvoicingStaticsCollection.Name)]
    public class Watching
    {
        [Fact]
        public void TheMailboxIsWatched_OnlyWhenTurnedOnAndThePlanAllowsIt()
        {
            var (test, context, server) = Mailbox();
            using var _ = test;
            var module = new GermanyModule(server.Connect);
            var unlocked = GermanyModule.MailboxUnlocked;
            try
            {
                GermanyModule.MailboxUnlocked = null;
                Assert.Null(module.CreateRoute(context));

                GermanyModule.MailboxUnlocked = () => false;
                Assert.Null(module.CreateRoute(context));

                GermanyModule.MailboxUnlocked = () => true;
                Assert.IsType<GermanMailboxRoute>(module.CreateRoute(context));

                test.Settings.WatchMailbox = false;
                Assert.Null(module.CreateRoute(context));
            }
            finally
            {
                GermanyModule.MailboxUnlocked = unlocked;
            }
        }

        [Fact]
        public async Task TheOutbox_FetchesFromTheWatchedMailbox()
        {
            using var scope = new EInvoicingScope();
            var (test, _, server) = Mailbox();
            using var __ = test;
            var unlocked = GermanyModule.MailboxUnlocked;
            EInvoiceModules.Override(EInvoiceCountry.Germany, new GermanyModule(server.Connect));
            GermanyModule.MailboxUnlocked = () => true;
            try
            {
                var pass = await new EInvoiceOutboxService(scope.Clock).RunAsync(test.Data, fetchNow: true);

                Assert.Equal(2, pass.IncomingAdded);
                Assert.Equal(2, test.Data.IncomingEInvoices!.Count);
                Assert.NotNull(test.Settings.LastFetchedAt);

                var again = await new EInvoiceOutboxService(scope.Clock).RunAsync(test.Data, fetchNow: true);
                Assert.Equal(0, again.IncomingAdded);
            }
            finally
            {
                GermanyModule.MailboxUnlocked = unlocked;
                EInvoiceModules.Override(EInvoiceCountry.Germany, null);
            }
        }
    }
}
