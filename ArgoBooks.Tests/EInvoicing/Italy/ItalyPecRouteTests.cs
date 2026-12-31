using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Transport;
using ArgoBooks.Tests.Services.EInvoicing;
using MimeKit;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Italian;

[Collection(EInvoicingStaticsCollection.Name)]
public class ItalyPecRouteTests
{
    private const string FileName = "IT01234567897_00041.xml";
    private const string SdiAddress = "sdi23@pec.fatturapa.it";
    private static readonly byte[] FileContent = Encoding.UTF8.GetBytes("<p:FatturaElettronica/>");

    public ItalyPecRouteTests() => EInvoiceMailbox.ForgetAll();

    private static (CompanyData Data, ItalyPecRoute Route, FakeMailServer Server) Setup(TimeProvider? clock = null)
    {
        var (data, _) = ItalyTestData.Company();
        ItalyTestData.Settings(data).Route = EInvoiceRouteChoice.Live;
        var server = new FakeMailServer();
        var context = EInvoiceRouteContext.For(data, EInvoiceCountry.Italy, new HttpClient(), clock);
        return (data, new ItalyPecRoute(context, server.Connect), server);
    }

    private static EInvoiceSubmission Submission(DateTime? sentAt = null) => new()
    {
        Kind = EInvoiceDocumentKind.Invoice,
        DocumentId = "INV-41",
        Record = new EInvoiceRecord { Country = EInvoiceCountry.Italy, Status = EInvoiceStatus.Sending, FileName = FileName, File = FileContent, SentAt = sentAt ?? DateTime.UtcNow },
        Document = new EInvoiceDocument(),
        File = new EInvoiceFile { Content = FileContent, FileName = FileName, Format = EInvoiceFormat.FatturaPa }
    };

    private static MimePart Attachment(string name, byte[] content) => new("application", "xml")
    {
        Content = new MimeContent(new MemoryStream(content)),
        ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
        ContentTransferEncoding = ContentEncoding.Base64,
        FileName = name
    };

    /// <summary>A PEC envelope from the provider carrying SdI's message, as postacert.eml, with SdI's files attached.</summary>
    internal static MimeMessage FromSdi(string subject, params (string Name, byte[] Content)[] files)
    {
        var inner = new MimeMessage();
        inner.From.Add(MailboxAddress.Parse(SdiAddress));
        inner.To.Add(MailboxAddress.Parse("fatture@pec.rossidesign.it"));
        inner.Subject = subject;
        var innerBody = new Multipart("mixed") { new TextPart("plain") { Text = "Messaggio dal Sistema di Interscambio" } };
        foreach (var (name, content) in files)
            innerBody.Add(Attachment(name, content));
        inner.Body = innerBody;

        var outer = new MimeMessage();
        outer.From.Add(new MailboxAddress("Per conto di: " + SdiAddress, "posta-certificata@pec.provider.example"));
        outer.ReplyTo.Add(MailboxAddress.Parse(SdiAddress));
        outer.Subject = "POSTA CERTIFICATA: " + subject;
        outer.Headers.Add("X-Trasporto", "posta-certificata");
        outer.Body = new Multipart("mixed")
        {
            new TextPart("plain") { Text = "Messaggio di posta certificata" },
            Attachment("daticert.xml", Encoding.UTF8.GetBytes("<postacert tipo=\"posta-certificata\"/>")),
            new MessagePart { Message = inner, ContentDisposition = new ContentDisposition(ContentDisposition.Attachment) { FileName = "postacert.eml" } }
        };
        return outer;
    }

    private static MimeMessage ProviderReceipt(string kind, string subjectPrefix)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("posta-certificata@pec.provider.example"));
        message.To.Add(MailboxAddress.Parse("fatture@pec.rossidesign.it"));
        message.Subject = subjectPrefix + FileName;
        message.MessageId = $"{kind}.{Guid.NewGuid():N}@pec.provider.example";
        message.Headers.Add("X-Ricevuta", kind);
        message.Body = new Multipart("mixed")
        {
            new TextPart("plain") { Text = "Ricevuta" },
            Attachment("daticert.xml", Encoding.UTF8.GetBytes($"<postacert tipo=\"{kind}\"/>"))
        };
        return message;
    }

    [Fact]
    public async Task TestConnection_LogsInToBothServers()
    {
        var (_, route, server) = Setup();

        var result = await route.TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok, result.Summary);
        Assert.Equal(ItalyPecRoute.ConnectedText, result.Summary);
        Assert.Contains(("smtps.pec.example", 465), server.Connections);
        Assert.Contains(("imaps.pec.example", 993), server.Connections);
        Assert.Contains("IMAP LOGIN", server.Commands);
    }

    [Fact]
    public async Task TestConnection_ReportsAWrongPasswordOrMissingServer()
    {
        var (data, route, server) = Setup();
        server.Password = "something else";

        var refused = await route.TestConnectionAsync(CancellationToken.None);
        ItalyTestData.Settings(data).ImapHost = null;
        server.Password = "Pec-Pass.2027";
        var notSetUp = await route.TestConnectionAsync(CancellationToken.None);

        Assert.False(refused.Ok);
        Assert.Equal(ItalyPecRoute.LoginRefusedSmtpText, refused.Summary);
        Assert.False(notSetUp.Ok);
        Assert.Equal(ItalyPecRoute.NotSetUpText, notSetUp.Summary);
    }

    [Fact]
    public async Task Send_GoesToSdi01FirstThenToTheAddressSdiAssigned()
    {
        var (data, route, server) = Setup();

        var first = await route.SendAsync(Submission(), CancellationToken.None);
        ItalyTestData.Settings(data).SdiAddress = SdiAddress;
        await route.SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, first.Status);
        Assert.Equal(ItalyPecRoute.CheckEvery, first.CheckAgainAfter);
        Assert.Equal("Sent from fatture@pec.rossidesign.it", first.HistoryText);
        Assert.Equal(ItalyPecRoute.FirstSdiAddress, first.Ids!.SdiPecAddress);
        Assert.Equal(2, server.Sent.Count);
        Assert.Equal([ItalyPecRoute.FirstSdiAddress], server.Sent[0].To);
        Assert.Equal([SdiAddress], server.Sent[1].To);
        var message = server.Sent[0].Message;
        Assert.Equal("fatture@pec.rossidesign.it", message.From.Mailboxes.Single().Address);
        var attachment = Assert.Single(message.Attachments.OfType<MimePart>());
        Assert.Equal(FileName, attachment.FileName);
        using var content = new MemoryStream();
        attachment.Content!.DecodeTo(content);
        Assert.Equal(FileContent, content.ToArray());
    }

    [Fact]
    public async Task Send_WithAWrongPassword_TriesAgainLater()
    {
        var (_, route, server) = Setup();
        server.Password = "changed";

        var result = await route.SendAsync(Submission(), CancellationToken.None);

        Assert.True(result.TryAgain);
        Assert.Equal(ItalyPecRoute.LoginRefusedSmtpText, result.Error);
        Assert.Empty(server.Sent);
    }

    [Fact]
    public async Task Poll_ReadsTheProviderReceiptsThenSdisDeliveryReceipt()
    {
        var (data, route, server) = Setup();
        server.Inbox.Add(ProviderReceipt("accettazione", "ACCETTAZIONE: "));
        server.Inbox.Add(ProviderReceipt("avvenuta-consegna", "CONSEGNA: "));
        var submission = Submission();

        var waiting = await route.PollAsync(submission, CancellationToken.None);
        server.Inbox.Add(FromSdi("Consegna file", ("IT01234567897_00041_RC_001.xml", SdiReceiptTests.Receipt("RC", FileName))));
        var answered = await route.PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, waiting.Status);
        Assert.Equal(ItalyPecRoute.WaitingText, waiting.HistoryText);
        Assert.Equal([ItalyPecRoute.ProviderAcceptedText, ItalyPecRoute.DeliveredToSdiText], submission.Record.History.Select(h => h.Text));
        Assert.Equal(2, submission.Record.Receipts.Count);
        Assert.Equal(EInvoiceStatus.Accepted, answered.Status);
        Assert.Equal("724999", answered.Ids!.SdiIdentifier);
        Assert.Equal("IT01234567897_00041_RC_001.xml", Assert.Single(answered.Receipts).FileName);
        Assert.Equal(SdiAddress, ItalyTestData.Settings(data).SdiAddress);
        Assert.NotNull(ItalyTestData.Settings(data).LastReceiptAt);
        Assert.Equal(2, submission.Record.History.Count);
    }

    [Fact]
    public async Task Poll_RejectionInsideAP7m_GivesThePlainProblem()
    {
        var (_, route, server) = Setup();
        server.Inbox.Add(FromSdi("Notifica di scarto", ("IT01234567897_00041_NS_001.xml.p7m", SdiReceiptTests.P7m(SdiReceiptTests.Receipt("NS", FileName)))));

        var result = await route.PollAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal("00002", Assert.Single(result.Problems).Code);
        Assert.Equal("Rejected by SdI (notice NS, code 00002)", result.HistoryText);
    }

    [Fact]
    public async Task Poll_IgnoresReceiptsForOtherFilesAndNotDeliveredIsAccepted()
    {
        var (_, route, server) = Setup();
        server.Inbox.Add(FromSdi("Notifica di scarto", ("IT01234567897_00040_NS_001.xml", SdiReceiptTests.Receipt("NS", "IT01234567897_00040.xml"))));
        server.Inbox.Add(FromSdi("Impossibilita di recapito", ("IT01234567897_00041_MC_001.xml", SdiReceiptTests.Receipt("MC", FileName))));

        var result = await route.PollAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.AcceptedNotDelivered, result.Status);
        Assert.Equal(SdiReceipts.NotDeliveredText, result.HistoryText);
    }

    [Fact]
    public async Task Poll_ProviderFailure_SendsAgain()
    {
        var (_, route, server) = Setup();
        server.Inbox.Add(ProviderReceipt("errore-consegna", "AVVISO DI MANCATA CONSEGNA: "));
        var submission = Submission();

        var result = await route.PollAsync(submission, CancellationToken.None);
        await route.PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, result.Status);
        Assert.Single(server.Sent);
        Assert.Equal(ItalyPecRoute.ProviderFailedText, Assert.Single(submission.Record.History).Text);
    }

    [Fact]
    public async Task WaitingTwice_LogsOneLine()
    {
        var (_, route, _) = Setup();
        var submission = Submission();
        var now = DateTime.UtcNow;

        EInvoiceResults.Apply(submission.Record, await route.PollAsync(submission, CancellationToken.None), now, now);
        EInvoiceResults.Apply(submission.Record, await route.PollAsync(submission, CancellationToken.None), now.AddMinutes(10), now);

        Assert.Equal(ItalyPecRoute.WaitingText, Assert.Single(submission.Record.History).Text);
    }

    [Fact]
    public async Task FetchIncoming_ReturnsSupplierInvoicesWithSdisIdentifier()
    {
        var (_, route, server) = Setup();
        var invoice = ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00023.xml");
        var metadata = Encoding.UTF8.GetBytes(File.ReadAllText(ItalyTestData.Fixture("ITHVQWPH73P42H501Y_00022_MT_001.xml"))
            .Replace("ITHVQWPH73P42H501Y_00022.xml", "ITHVQWPH73P42H501Y_00023.xml"));
        server.Inbox.Add(FromSdi("Invio file 724999", ("ITHVQWPH73P42H501Y_00023.xml", invoice), ("ITHVQWPH73P42H501Y_00023_MT_001.xml", metadata)));
        server.Inbox.Add(FromSdi("Consegna file", ("IT01234567897_00041_RC_001.xml", SdiReceiptTests.Receipt("RC", FileName))));

        var found = await route.FetchIncomingAsync(DateTime.UtcNow.AddDays(-1), CancellationToken.None);

        var incoming = Assert.Single(found);
        Assert.Equal(IncomingEInvoiceSource.TaxSystem, incoming.Source);
        Assert.Equal("724999", incoming.SystemId);
        Assert.Equal(921.10m, incoming.Total);
        Assert.Equal(EInvoiceSourceFormat.FatturaPa, incoming.Format);
        Assert.Equal("ITHVQWPH73P42H501Y_00023.xml", incoming.FileName);
        Assert.Equal(invoice, incoming.File);
        Assert.False(string.IsNullOrWhiteSpace(incoming.SupplierName));
    }

    [Fact]
    public async Task Outbox_SendsThroughThePecMailboxAndReadsTheReceipt()
    {
        using var scope = new EInvoicingScope();
        var pecWasOn = EInvoicingRelease.ItalyPec;
        EInvoicingRelease.ItalyPec = true;
        var server = new FakeMailServer();
        EInvoiceModules.Override(EInvoiceCountry.Italy, ItalyTestData.Module(server.Connect));
        try
        {
            var (data, invoice) = ItalyTestData.Company();
            data.Invoices.Clear();
            ItalyTestData.Settings(data).Route = EInvoiceRouteChoice.Live;
            invoice.IssueDate = EInvoicingKit.IssueDay;
            invoice.DueDate = EInvoicingKit.IssueDay.AddDays(30);
            var record = EInvoicingKit.Issue(data, invoice).Record!;
            var outbox = new EInvoiceOutboxService(scope.Clock);

            await outbox.RunAsync(data);
            Assert.Equal(EInvoiceStatus.Sending, record.Status);
            Assert.Equal(ItalyPecRoute.FirstSdiAddress, record.Ids.SdiPecAddress);
            Assert.Equal(record.FileName, server.Sent.Single().Message.Subject);

            server.Inbox.Add(FromSdi("Consegna file", (record.FileName!.Replace(".xml", "_RC_001.xml"), SdiReceiptTests.Receipt("RC", record.FileName!))));
            await ItalyPecRoute.CheckMailboxNowAsync(data, outbox);

            Assert.Equal(EInvoiceStatus.Accepted, record.Status);
            Assert.Equal("724999", record.Ids.SdiIdentifier);
            Assert.Empty(data.EInvoiceOutbox ?? []);
        }
        finally
        {
            EInvoicingRelease.ItalyPec = pecWasOn;
            EInvoiceModules.Override(EInvoiceCountry.Italy, null);
        }
    }
}
