using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.France.FrenchKit;

namespace ArgoBooks.Tests.EInvoicing.France;

/// <summary>The French route against a stand-in platform: sending FA-2027-0305, its statuses, the Encaissée, the supplier statuses and e-reporting.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class FranceRouteTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly FakePlatform _platform = new();
    private readonly CompanyData _data = Company();

    public FranceRouteTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.France, true);
        FrenchPlatformApis.Override = _ => _platform;
        _scope.Clock.Now = new DateTimeOffset(2027, 10, 20, 12, 0, 0, TimeSpan.Zero);
    }

    public void Dispose()
    {
        FrenchPlatformApis.Override = null;
        _scope.Dispose();
    }

    private FranceRoute Route() => new(EInvoiceRouteContext.For(_data, EInvoiceCountry.France, clock: _scope.Clock));

    private EInvoiceSubmission Submission(EInvoiceRecord record)
    {
        var invoice = _data.Invoices.Single(i => i.Id == InvoiceId);
        var document = EInvoiceBuilder.FromInvoice(_data, invoice);
        new FranceModule().Prepare(_data, document);
        return new EInvoiceSubmission
        {
            Kind = EInvoiceDocumentKind.Invoice, DocumentId = invoice.Id, Record = record, Document = document,
            File = new EInvoiceFile { Content = [1, 2, 3], FileName = "Facture FA-2027-0305.pdf", Format = EInvoiceFormat.FacturX, MediaType = "application/pdf" }
        };
    }

    private static FrenchPlatformEvent Event(string id, int code, DateTime at, string? reason = null, string? note = null) =>
        new(id, PlatformInvoiceId, "fr:" + code, code, at, null, reason, note, null, null);

    [Fact]
    public async Task TheFileGoesToThePlatform_AndItsStatusesMakeItAccepted()
    {
        var record = new EInvoiceRecord { Country = EInvoiceCountry.France, Environment = EInvoiceEnvironment.Production };

        var sent = await Route().SendAsync(Submission(record), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, sent.Status);
        Assert.Equal((PlatformInvoiceId, "0225:534072194"), (record.France!.PlatformInvoiceId, record.France.RecipientAddress));
        Assert.StartsWith("argo-FA-2027-0305-", Assert.Single(_platform.SentTags));
        Assert.True(_platform.Calls.IndexOf(nameof(FakePlatform.FindSentAsync)) < _platform.Calls.IndexOf(nameof(FakePlatform.SendInvoiceAsync)));

        var at = new DateTime(2027, 10, 20, 12, 1, 0, DateTimeKind.Utc);
        _platform.Feed.AddRange([Event("e1", 200, at), Event("e2", 201, at.AddSeconds(20)), Event("e3", 202, at.AddMinutes(1)), Event("e4", 203, at.AddMinutes(2))]);
        var polled = await Route().PollAsync(Submission(record), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, polled.Status);
        Assert.Equal([200, 201, 202, 203], record.France.Events.Select(e => e.Code));
    }

    [Fact]
    public async Task ALostAnswer_IsFoundByItsTag_SoTheFileNeverGoesTwice()
    {
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.France, Environment = EInvoiceEnvironment.Production,
            France = new FrenchInvoiceTrack { SendTriedAt = new DateTime(2027, 10, 20, 11, 58, 0, DateTimeKind.Utc) }
        };
        _platform.Found = FrenchCall<FrenchPlatformInvoice?>.Done(new FrenchPlatformInvoice(PlatformInvoiceId, "argo", DateTime.UtcNow, "B2B",
            [Event("e1", 200, new DateTime(2027, 10, 20, 11, 58, 30, DateTimeKind.Utc))]));

        var result = await Route().SendAsync(Submission(record), CancellationToken.None);

        Assert.Empty(_platform.SentTags);
        Assert.Equal((EInvoiceStatus.Accepted, PlatformInvoiceId), (result.Status, record.France.PlatformInvoiceId));
    }

    [Fact]
    public async Task AFirstSend_AlsoAsksFirst_SoAFileWhoseAnswerWasNeverSavedGoesOnce()
    {
        var record = new EInvoiceRecord { Country = EInvoiceCountry.France, Environment = EInvoiceEnvironment.Production };
        _platform.Found = FrenchCall<FrenchPlatformInvoice?>.Done(new FrenchPlatformInvoice(PlatformInvoiceId, "argo", DateTime.UtcNow, "B2B", []));

        await Route().SendAsync(Submission(record), CancellationToken.None);

        Assert.Empty(_platform.SentTags);
        Assert.Equal(PlatformInvoiceId, record.France!.PlatformInvoiceId);
    }

    [Fact]
    public async Task WhenThePlatformCantSayWhetherTheFileArrived_NothingIsSent()
    {
        var record = new EInvoiceRecord { Country = EInvoiceCountry.France, Environment = EInvoiceEnvironment.Production };
        _platform.Found = new FrenchCall<FrenchPlatformInvoice?>(FrenchCallOutcome.Unreachable);

        var result = await Route().SendAsync(Submission(record), CancellationToken.None);

        Assert.True(result.TryAgain);
        Assert.Empty(_platform.SentTags);
    }

    [Fact]
    public async Task WhenTheDirectoryCantBeRead_NoAddressIsRegistered_AndTheNextPassTriesAgain()
    {
        _platform.Receiving = FrenchCall<IReadOnlyList<FrenchReceivingAddress>>.Done([]);
        _platform.Directory = new FrenchCall<IReadOnlyList<FrenchDirectoryEntry>>(FrenchCallOutcome.Unreachable);

        var connected = await Route().TestConnectionAsync(CancellationToken.None);

        Assert.Equal(FrenchPlatformMessages.ReceivingNotChecked, connected.Summary);
        Assert.DoesNotContain(nameof(FakePlatform.RegisterReceivingAddressAsync), _platform.Calls);
        Assert.Null(Settings(_data).ReceivingAddress);

        _platform.Directory = FrenchCall<IReadOnlyList<FrenchDirectoryEntry>>.Done([]);
        await Route().RunAsync(new EInvoiceOutboxPass(), now: true, CancellationToken.None);

        Assert.Contains(nameof(FakePlatform.RegisterReceivingAddressAsync), _platform.Calls);
        Assert.Equal("0225:912345675", Settings(_data).ReceivingAddress);
    }

    [Fact]
    public async Task AFileThePlatformRefuses_IsRejectedWithItsOwnWords()
    {
        var record = new EInvoiceRecord { Country = EInvoiceCountry.France, Environment = EInvoiceEnvironment.Production };
        _platform.Send = (_, _) => new FrenchCall<FrenchPlatformInvoice>(FrenchCallOutcome.Refused, null, "BR-FR-12: the buyer's SIREN is missing", 400);

        var result = await Route().SendAsync(Submission(record), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(("400", FrenchPlatformMessages.FileRefused), (problem.Code, problem.Meaning));
        Assert.Contains("BR-FR-12", problem.SystemText);
        Assert.Equal(FrenchStatuses.Rejected, Assert.Single(record.France!.Events).Code);
    }

    [Fact]
    public async Task ASandboxAccount_NeverCarriesALiveInvoice()
    {
        var record = new EInvoiceRecord { Country = EInvoiceCountry.France, Environment = EInvoiceEnvironment.Production };
        _platform.Account = FrenchCall<FrenchPlatformAccount>.Done(new FrenchPlatformAccount("PLOMBERIE FOURVIERE", "912345675", EInvoiceEnvironment.Test,
            FrenchVerification.Verified, false, null, false));

        var result = await Route().SendAsync(Submission(record), CancellationToken.None);

        Assert.True(result.TryAgain);
        Assert.Equal(FrenchPlatformMessages.EnvironmentDoesNotMatch, result.HistoryText);
        Assert.Empty(_platform.SentTags);
    }

    [Fact]
    public async Task ARefusalReadFromTheFeed_EndsTheAcceptedInvoice_WithTheOfficialReason()
    {
        var record = Delivered(_data);
        _platform.Feed.Add(Event("e9", 210, new DateTime(2027, 10, 19, 15, 4, 0, DateTimeKind.Utc), "DOUBLON", "Déjà reçue sous FA-2027-0298"));
        var pass = new EInvoiceOutboxPass();

        await Route().RunAsync(pass, now: true, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.RejectedByCustomer, record.Status);
        var refusal = record.France!.Events.Single(e => e.Code == FrenchStatuses.Refused);
        Assert.Equal(("DOUBLON", "Facture en doublon (déjà émise / réçue)", "Déjà reçue sous FA-2027-0298"), (refusal.ReasonCode, refusal.Reason, refusal.Note));
        Assert.Equal(InvoiceId, Assert.Single(pass.Rejections).DocumentId);
        Assert.Equal("e9", Settings(_data).LastEventId);
    }

    [Fact]
    public async Task EachRecordedPayment_SendsItsEncaissee_OnlyOnce()
    {
        var record = Delivered(_data);
        Pay(_data, 2000m, new DateTime(2027, 10, 15), "PAY-1");

        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);
        Pay(_data, 2116m, new DateTime(2027, 10, 19), "PAY-2");
        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);
        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);

        Assert.Equal([2000m, 2116m], _platform.Statuses.Select(s => s.Status.Amount!.Value));
        Assert.All(_platform.Statuses, s => Assert.Equal((PlatformInvoiceId, FrenchStatuses.Cashed, "EUR"), (s.InvoiceId, s.Status.Code, s.Currency)));
        var second = _platform.Statuses[1].Status;
        Assert.Equal((new DateOnly(2027, 10, 19), 20m, 2116m), (DateOnly.FromDateTime(second.At), Assert.Single(second.ByRate!).Rate, second.ByRate![0].Amount));
        Assert.Equal(4116m, FrenchStatuses.CashedSoFar(record.France!));
    }

    [Fact]
    public async Task ARefundAfterTheEncaissee_SendsANegativeOne_AndSaysSoInTheHistory()
    {
        var record = Delivered(_data);
        Pay(_data, 4116m, new DateTime(2027, 10, 15), "PAY-1");
        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);

        var refund = Pay(_data, -1000m, new DateTime(2027, 10, 19), "PAY-2");
        refund.IsRefund = true;
        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);
        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);

        Assert.Equal([4116m, -1000m], _platform.Statuses.Select(s => s.Status.Amount!.Value));
        Assert.Equal(new DateOnly(2027, 10, 19), DateOnly.FromDateTime(_platform.Statuses[1].Status.At));
        Assert.Equal(3116m, FrenchStatuses.CashedSoFar(record.France!));
        Assert.Equal(FrenchPlatformMessages.CashedTakenBack, record.History.Last().Text);
    }

    [Fact]
    public async Task AnEncaisseeSentByHand_IsNotSentAgainForThePaymentItCovers()
    {
        var record = Delivered(_data);
        record.France!.Events.Add(new FrenchStatusEvent { Code = FrenchStatuses.Cashed, At = new DateTime(2027, 10, 15, 10, 0, 0), Amount = 4116m, By = FrenchStatusParty.Seller });
        Pay(_data, 4116m, new DateTime(2027, 10, 15), "PAY-1");

        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);

        Assert.Empty(_platform.Statuses);
    }

    [Fact]
    public async Task ASupplierInvoiceAddedAsAnExpense_IsTakenOn_ThenPaid()
    {
        _data.Expenses.Add(new Expense { Id = "EXP-1", SupplierId = "SUP-1", Total = 546m, Date = new DateTime(2027, 10, 12), DueDate = new DateTime(2027, 11, 12), PaidDate = new DateTime(2027, 10, 18) });
        var item = new IncomingEInvoice
        {
            Country = EInvoiceCountry.France, Source = IncomingEInvoiceSource.TaxSystem, SupplierName = "Distrisanit", Number = "DS-27-10482", Total = 546m,
            SystemId = "77310", Status = IncomingEInvoiceStatus.AddedAsExpense, ExpenseId = "EXP-1",
            France = new FrenchInvoiceTrack { PlatformInvoiceId = "77310", Events = [new FrenchStatusEvent { Code = FrenchStatuses.MadeAvailable, At = new DateTime(2027, 10, 12) }] }
        };
        _data.IncomingEInvoices = [item];

        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);
        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);
        await Route().RunAsync(new EInvoiceOutboxPass(), now: false, CancellationToken.None);

        Assert.Equal([FrenchStatuses.TakenOn, FrenchStatuses.PaymentSent], _platform.Statuses.Select(s => s.Status.Code));
        Assert.Equal(546m, _platform.Statuses[1].Status.Amount);
        Assert.Equal(new DateOnly(2027, 10, 18), DateOnly.FromDateTime(_platform.Statuses[1].Status.At));
    }

    [Fact]
    public async Task APeriodOfSales_IsHandedOverOnItsOpeningDay_AndNotAgain()
    {
        _scope.Clock.Now = new DateTimeOffset(2027, 9, 11, 12, 0, 0, TimeSpan.Zero);
        _platform.Declared = FrenchCall<FrenchDeclaration?>.Done(new FrenchDeclaration("ert_1", FrenchReportKind.Transactions,
            new DateOnly(2027, 9, 1), new DateOnly(2027, 9, 10), FrenchReportState.Sent, null));

        await Route().RunAsync(new EInvoiceOutboxPass(), now: true, CancellationToken.None);
        await Route().RunAsync(new EInvoiceOutboxPass(), now: true, CancellationToken.None);

        var handed = Assert.Single(_platform.Transactions);
        Assert.Equal((new DateOnly(2027, 9, 1), new DateOnly(2027, 9, 10)), (handed.Period.From, handed.Period.To));
        Assert.Empty(_platform.Payments);
        var submission = Assert.Single(Settings(_data).Reports);
        Assert.Equal((FrenchReportState.Sent, "ert_1"), (submission.State, submission.PlatformId));
    }

    [Fact]
    public async Task APeriodThePlatformTakesWithoutADeclaration_StaysSent_UntilTheTaxAdministrationAnswers()
    {
        _scope.Clock.Now = new DateTimeOffset(2027, 9, 11, 12, 0, 0, TimeSpan.Zero);

        await Route().RunAsync(new EInvoiceOutboxPass(), now: true, CancellationToken.None);

        var submission = Assert.Single(Settings(_data).Reports);
        Assert.Equal((FrenchReportState.Sent, null, null), (submission.State, submission.AnsweredAt, submission.PlatformId));
    }

    [Fact]
    public async Task UnderTheDebitsOption_NoPaymentsPeriodIsHandedOver()
    {
        Settings(_data).VatOnDebits = true;
        _scope.Clock.Now = new DateTimeOffset(2027, 10, 11, 12, 0, 0, TimeSpan.Zero);

        await Route().RunAsync(new EInvoiceOutboxPass(), now: true, CancellationToken.None);

        Assert.NotEmpty(_platform.Transactions);
        Assert.Empty(_platform.Payments);
        Assert.All(Settings(_data).Reports, r => Assert.Equal(FrenchReportKind.Transactions, r.Kind));
    }

    [Fact]
    public async Task AStatusFromTheWindows_NeedsTheInvoiceOnThePlatform_AndSaysWhenItCantGo()
    {
        var track = new FrenchInvoiceTrack();
        var status = new FrenchStatusEvent { Code = FrenchStatuses.Approved, At = new DateTime(2027, 10, 20, 12, 0, 0), By = FrenchStatusParty.Buyer };

        Assert.Equal(FrenchPlatformMessages.NotOnPlatformYet, await FrenchPlatformActions.SendStatusAsync(_data, track, status, "EUR"));

        track.PlatformInvoiceId = "77310";
        _platform.StatusAnswer = new FrenchCall<FrenchPlatformEvent>(FrenchCallOutcome.Unreachable);
        Assert.Equal(FrenchPlatformMessages.StatusNotSent, await FrenchPlatformActions.SendStatusAsync(_data, track, status, "EUR"));

        _platform.StatusAnswer = null;
        Assert.Null(await FrenchPlatformActions.SendStatusAsync(_data, track, status, "EUR"));
        Assert.Equal("s2", status.PlatformEventId);
    }

    [Fact]
    public async Task WithTheSwitchOff_NothingFrenchShows_AndThePlatformIsNeverCalled()
    {
        var settings = new SettingsModalViewModel();
        settings.LoadEInvoicingSettings(_data);
        Assert.True(settings.IsEInvoicingTabVisible);

        EInvoicingRelease.Set(EInvoiceCountry.France, false);
        settings.LoadEInvoicingSettings(_data);
        Delivered(_data);
        Pay(_data, 4116m, new DateTime(2027, 10, 15), "PAY-1");

        Assert.False(settings.IsEInvoicingTabVisible);
        Assert.Null(EInvoiceCountries.For(_data));
        Assert.Null(EInvoiceIssuer.CountryFor(_data, new DateTime(2027, 10, 20)));
        Assert.False(EInvoiceOutboxService.HasWork(_data));
        await new EInvoiceOutboxService(_scope.Clock).RunAsync(_data, fetchNow: true);

        Assert.Empty(_platform.Calls);
    }
}
