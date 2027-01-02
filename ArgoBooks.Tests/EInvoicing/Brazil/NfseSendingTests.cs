using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Brazilian;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Brazil.BrazilTestKit;

namespace ArgoBooks.Tests.EInvoicing.Brazil;

/// <summary>Issuing an invoice as an NFS-e: the checks, the signed DPS, the Sefin Nacional's answers, cancelling and replacing.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class NfseSendingTests : IDisposable
{
    private readonly BrazilScope _scope = new();

    public NfseSendingTests() => _scope.Clock.Now = new DateTimeOffset(2027, 4, 14, 12, 12, 0, TimeSpan.Zero);

    public void Dispose() => _scope.Dispose();

    /// <summary>A draft the way the invoice window leaves it, issued as it goes out.</summary>
    private static (Invoice Invoice, EInvoiceIssue Issue) Issue(CompanyData data, DateTime issued, decimal amount = 4_800m)
    {
        var invoice = Invoice(data, string.Empty, Padaria, issued, amount);
        invoice.Status = InvoiceStatus.Draft;
        var issue = EInvoiceIssuer.Begin(data, invoice) ?? throw new InvalidOperationException("NFS-e did not apply.");
        return (invoice, issue);
    }

    private static EInvoiceSubmission Submission(Invoice invoice, EInvoiceIssue issue) => new()
    {
        Kind = EInvoiceDocumentKind.Invoice, DocumentId = invoice.Id, Record = issue.Record!, Document = issue.Document!,
        File = issue.File!
    };

    private static EInvoiceRouteResult Apply(EInvoiceRecord record, EInvoiceRouteResult result)
    {
        EInvoiceResults.Apply(record, result, DateTime.UtcNow, IssueDay);
        return result;
    }

    [Fact]
    public void Issuing_SignsADpsThatFollowsTheSchema()
    {
        var data = Company();
        var (invoice, issue) = Issue(data, IssueDay);

        Assert.False(issue.Stopped, string.Join(", ", issue.Problems.Select(p => p.Code + " " + p.Meaning)));
        var xml = Encoding.UTF8.GetString(issue.Record!.File!);
        Assert.Equal(EInvoiceFormat.NfseNacional, issue.Record.Format);
        Assert.Empty(SchemaErrors(xml, "DPS_v1.02.xsd"));
        Assert.True(NfseSigning.Verify(xml));
        Assert.Equal(invoice.InvoiceNumber, Value(xml, "nDPS"));
        Assert.Equal(45, issue.Record.Ids.DpsId!.Length);
        Assert.True(issue.NeedsAnswerBeforePrinting);
    }

    [Fact]
    public void AnInvoiceDatedAfterToday_IsStoppedBeforeItGoes_AsTheSefinNacionalWouldRefuseIt()
    {
        var data = Company();
        var (_, issue) = Issue(data, new DateTime(2027, 5, 3));

        Assert.True(issue.Stopped);
        Assert.Contains(issue.Problems, p => p.Code == "ARGO-BR-DATE" && p.Meaning == NfseMessages.CompetenceAfterIssue);
    }

    [Fact]
    public void ACompanyOutsideTheSimples_InSaoPaulo_IsToldTheCityIssuesItsNotes()
    {
        var data = Company(BrazilSimplesOption.NotOptant);
        var (_, issue) = Issue(data, IssueDay);

        Assert.True(issue.Stopped);
        Assert.Contains(issue.Problems, p => p.Code == "ARGO-BR-REGIME" && p.Meaning == BrazilModule.SaoPauloOwnSystem);
    }

    [Fact]
    public void ACustomerWithACnpjButNoNeighbourhood_IsStopped()
    {
        var data = Company();
        data.GetCustomer(Padaria)!.Address.Street = "Rua Harmonia, 412";
        var (_, issue) = Issue(data, IssueDay);

        Assert.Contains(issue.Problems, p => p.Code == "ARGO-BR-ADDRESS");
    }

    [Fact]
    public async Task TheSefinNacionalIssuesTheNote_AndTheRecordKeepsItsKeyNumberAndXml()
    {
        var data = Company();
        var (invoice, issue) = Issue(data, IssueDay);
        var fake = new FakeSefin();
        var route = new NfseRoute(Context(data, fake, _scope.Clock));

        var result = Apply(issue.Record!, await route.SendAsync(Submission(invoice, issue), CancellationToken.None));

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        var record = issue.Record!;
        Assert.Equal("22", record.Ids.NfseNumber);
        Assert.Equal(50, record.Ids.NfseKey!.Length);
        Assert.Equal(NfseKeys.PublicLookupUrl(record.Ids.NfseKey), record.Ids.QrUrl);
        Assert.StartsWith("NFSe_", record.FileName);
        Assert.Contains("<nNFSe>22</nNFSe>", Encoding.UTF8.GetString(record.File!));
        Assert.Contains(record.Receipts, r => r.Kind == NfseRoute.DpsReceipt);
        var post = Assert.Single(fake.Calls);
        Assert.EndsWith("/SefinNacional/nfse", post.Path);
        Assert.True(NfseSigning.Verify(post.Document!));
    }

    [Fact]
    public async Task ARefusal_ComesBackWithTheRuleInPlainWords()
    {
        var data = Company();
        var (invoice, issue) = Issue(data, IssueDay);
        var fake = new FakeSefin();
        fake.Refusals.Enqueue(("E0015", "A data de competência informada na DPS não pode ser posterior à data de emissão (dhEmi) da DPS."));
        var route = new NfseRoute(Context(data, fake, _scope.Clock));

        var result = Apply(issue.Record!, await route.SendAsync(Submission(invoice, issue), CancellationToken.None));

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(issue.Record!.Problems);
        Assert.Equal("E0015", problem.Code);
        Assert.Equal(NfseMessages.CompetenceAfterIssue, problem.Meaning);
        Assert.Equal(EInvoiceFieldTarget.Invoice, problem.Field!.Target);
        Assert.Null(issue.Record.Ids.NfseKey);
    }

    [Fact]
    public async Task ASendThatTimesOut_IsLookedUpByItsDpsId_AndNeverMakesTwoNotes()
    {
        var data = Company();
        var (invoice, issue) = Issue(data, IssueDay);
        var fake = new FakeSefin { Timeouts = 1 };
        var route = new NfseRoute(Context(data, fake, _scope.Clock));
        var submission = Submission(invoice, issue);

        var first = Apply(issue.Record!, await route.SendAsync(submission, CancellationToken.None));
        Assert.Equal(EInvoiceStatus.Sending, first.Status);
        Assert.NotNull(issue.Record!.SentAt);

        var second = Apply(issue.Record, await route.PollAsync(submission, CancellationToken.None));

        Assert.Equal(EInvoiceStatus.Accepted, second.Status);
        Assert.Equal("22", issue.Record.Ids.NfseNumber);
        Assert.Single(fake.Issued);
        Assert.Equal(1, fake.Calls.Count(c => c.Method == HttpMethod.Post));
        Assert.Contains(fake.Calls, c => c.Path.Contains("/dps/" + issue.Record.Ids.DpsId![3..], StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(NfseMessages.AlreadyIssued)]
    [InlineData(NfseMessages.IdAlreadyUsed)]
    public async Task ADpsAlreadyUsed_FetchesTheNoteItMade(string code)
    {
        var data = Company();
        var (invoice, issue) = Issue(data, IssueDay);
        var fake = new FakeSefin { Timeouts = 1 };
        var route = new NfseRoute(Context(data, fake, _scope.Clock));
        await route.SendAsync(Submission(invoice, issue), CancellationToken.None);
        fake.Refusals.Enqueue((code, NfseMessages.OfficialText(code) ?? code));

        var result = Apply(issue.Record!, await route.SendAsync(Submission(invoice, issue), CancellationToken.None));

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal("22", issue.Record!.Ids.NfseNumber);
    }

    [Fact]
    public async Task ALookupTheSefinNacionalRefuses_ShowsItsErrors_InsteadOfWaiting()
    {
        var data = Company();
        var (invoice, issue) = Issue(data, IssueDay);
        var fake = new FakeSefin { Timeouts = 1 };
        var route = new NfseRoute(Context(data, fake, _scope.Clock));
        var submission = Submission(invoice, issue);
        Apply(issue.Record!, await route.SendAsync(submission, CancellationToken.None));
        fake.LookupRefusals.Enqueue(("E0812", NfseMessages.OfficialText("E0812") ?? "E0812"));

        var result = Apply(issue.Record!, await route.PollAsync(submission, CancellationToken.None));

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal(NfseMessages.CertificateNotTheCompany, Assert.Single(issue.Record!.Problems).Meaning);
    }

    /// <summary>An issued invoice and the signed request that cancels its NFS-e.</summary>
    private static async Task<(Invoice Invoice, EInvoiceIssue Cancel, EInvoiceSubmission Submission)> Cancellation(CompanyData data, NfseRoute route)
    {
        var (invoice, issue) = Issue(data, IssueDay);
        Apply(issue.Record!, await route.SendAsync(Submission(invoice, issue), CancellationToken.None));
        issue.Complete();
        invoice.Status = InvoiceStatus.Sent;
        var note = new CorrectionNote
        {
            Id = "CN-1", InvoiceId = invoice.Id, CustomerId = Padaria, Date = IssueDay, Correction = CorrectionKind.CancelInFull, NfseMotive = "2",
            ReasonText = "Ensaio adiado pela cliente; a nova data ainda não foi marcada.", Kind = DocumentKind.CreditNote
        };
        (data.CorrectionNotes ??= []).Add(note);
        var cancel = EInvoiceIssuer.BeginCorrection(data, invoice, note)!;
        Assert.False(cancel.Stopped, string.Join(", ", cancel.Problems.Select(p => p.Code + " " + p.Meaning)));
        return (invoice, cancel, new EInvoiceSubmission
        {
            Kind = EInvoiceDocumentKind.CorrectionNote, DocumentId = note.Id, Record = cancel.Record!, Document = cancel.Document!, File = cancel.File!
        });
    }

    [Fact]
    public async Task Cancelling_SendsTheEventToTheNotesKey_AndMarksTheNoteCancelled()
    {
        var data = Company();
        var fake = new FakeSefin();
        var route = new NfseRoute(Context(data, fake, _scope.Clock));
        var (invoice, cancel, submission) = await Cancellation(data, route);
        var key = invoice.EInvoice!.Ids.NfseKey!;
        Assert.False(cancel.NeedsAnswerBeforePrinting);
        Assert.Empty(SchemaErrors(Encoding.UTF8.GetString(cancel.Record!.File!), "pedRegEvento_v1.02.xsd"));

        var result = Apply(cancel.Record, await route.SendAsync(submission, CancellationToken.None));

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Contains(fake.Calls, c => c.Path.EndsWith($"/nfse/{key}/eventos", StringComparison.Ordinal));
        Assert.NotNull(invoice.EInvoice.Ids.NfseCancelledAt);
    }

    [Fact]
    public async Task ACancellationThatTimesOut_IsLookedUpBeforeItGoesAgain()
    {
        var data = Company();
        var fake = new FakeSefin { EventTimeouts = 1 };
        var route = new NfseRoute(Context(data, fake, _scope.Clock));
        var (invoice, cancel, submission) = await Cancellation(data, route);

        Assert.Equal(EInvoiceStatus.Sending, Apply(cancel.Record!, await route.SendAsync(submission, CancellationToken.None)).Status);
        var result = Apply(cancel.Record!, await route.PollAsync(submission, CancellationToken.None));

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Single(fake.Calls, c => c.Method == HttpMethod.Post && c.Path.EndsWith("/eventos", StringComparison.Ordinal));
        Assert.Contains(fake.Calls, c => c.Path.EndsWith("/eventos/" + NfseXml.CancellationEvent, StringComparison.Ordinal));
        Assert.NotNull(invoice.EInvoice!.Ids.NfseCancelledAt);
    }

    [Theory]
    [InlineData(NfseMessages.EventAlreadyLinked)]
    [InlineData(NfseMessages.IdAlreadyUsed)]
    public async Task ACancellationRefusedAsAlreadyThere_IsRecordedOnceTheEventIsFound(string code)
    {
        var data = Company();
        var fake = new FakeSefin();
        var route = new NfseRoute(Context(data, fake, _scope.Clock));
        var (invoice, cancel, submission) = await Cancellation(data, route);
        fake.Cancelled.Add(invoice.EInvoice!.Ids.NfseKey!);
        fake.EventRefusals.Enqueue((code, NfseMessages.OfficialText(code) ?? code));

        var result = Apply(cancel.Record!, await route.SendAsync(submission, CancellationToken.None));

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.NotNull(invoice.EInvoice.Ids.NfseCancelledAt);
    }

    [Fact]
    public async Task TestConnection_ReadsTheCitysAgreementWithTheCertificate()
    {
        var data = Company();
        var fake = new FakeSefin();
        var route = new NfseRoute(Context(data, fake, _scope.Clock));

        var result = await route.TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok, result.Summary);
        Assert.Equal(NfseRoute.ConnectedTest, result.Summary);
        Assert.Contains(fake.Calls, c => c.Path.EndsWith($"/parametros_municipais/{BrazilCities.SaoPaulo}/convenio", StringComparison.Ordinal));
    }

    [Fact]
    public void TheNfseXmlIsAttachedToTheInvoiceEmail_OnceIssued()
    {
        var data = Company();
        var invoice = Invoice(data, "198", Padaria, IssueDay, 4_800m);
        Assert.Null(DanfseHtml.EmailFiles(data, invoice));

        invoice.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Brazil, Status = EInvoiceStatus.Accepted, File = Encoding.UTF8.GetBytes("<NFSe />"), FileName = "NFSe_1.xml"
        };
        var files = DanfseHtml.EmailFiles(data, invoice)!;
        Assert.Equal("NFSe_1.xml", files.XmlName);
    }
}
