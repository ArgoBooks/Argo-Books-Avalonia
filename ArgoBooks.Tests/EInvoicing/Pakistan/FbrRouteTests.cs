using System.Net;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Pakistani;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Pakistan.PakistanTestKit;

namespace ArgoBooks.Tests.EInvoicing.Pakistan;

/// <summary>Invoices going to FBR through a stand-in for PRAL's gateway, with each kind of answer the DI API documents.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class FbrRouteTests : IDisposable
{
    private readonly PakistanScope _scope = new();
    private readonly FakePral _pral = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task AnInvoice_IsValidatedThenPosted_AndKeepsFbrsNumbers()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 4000));

        await IssueAsync(data, invoice, _pral);

        Assert.Equal([FbrDigitalInvoicing.ProductionValidateUrl, FbrDigitalInvoicing.ProductionPostUrl], _pral.Calls.Select(c => c.Url));
        Assert.All(_pral.Calls, c => Assert.Equal("production-test", c.Token));
        var record = invoice.EInvoice!;
        Assert.Equal("STI-2027-0001", invoice.InvoiceNumber);
        Assert.Equal((EInvoiceStatus.Accepted, FakePral.Number, false), (record.Status, record.Ids.FbrInvoiceNumber, record.Offline));
        Assert.Equal([FakePral.Number + "-1"], record.Ids.FbrItemNumbers);
        Assert.Equal(FbrRoute.Accepted, record.History.Last().Text);
        Assert.Equal(System.Text.Encoding.UTF8.GetString(record.File!), _pral.Posts.Single().Body);
        Assert.Empty(data.EInvoiceOutbox ?? []);
    }

    [Fact]
    public async Task ASandboxInvoice_GoesToTheSandbox_WithItsScenario_AndPassesIt()
    {
        var data = Company(production: false);
        var invoice = Draft(data, Bilal, IssueDay, Line(data, Lawn, 300));

        await IssueAsync(data, invoice, _pral);

        var post = _pral.Posts.Single();
        Assert.Equal((FbrDigitalInvoicing.SandboxPostUrl, "sandbox-test"), (post.Url, post.Token));
        Assert.Contains("\"scenarioId\": \"SN002\"", post.Body);
        Assert.Equal((EInvoiceStatus.Accepted, FbrRoute.AcceptedSandbox), (invoice.EInvoice!.Status, invoice.EInvoice.History.Last().Text));
        Assert.True(data.Settings.EInvoicing!.Pakistan!.ScenariosPassed.ContainsKey("SN002"));
    }

    [Fact]
    public async Task AnItemFbrRefuses_RejectsTheInvoice_WithFbrsCodeOnItsLine_AndNothingIsPosted()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 4000));
        _pral.Overrides.Enqueue(() => FakePral.Json(FakePral.ItemRefused("0052", "Provide proper HS Code with invoice no. null")));

        await IssueAsync(data, invoice, _pral);

        Assert.Empty(_pral.Posts);
        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.Rejected, FbrRoute.RefusedByFbr), (record.Status, record.History.Last().Text));
        var problem = Assert.Single(record.Problems);
        Assert.Equal(("0052", "Provide proper HS Code with invoice no. null", EInvoiceFieldTarget.Product, (int?)0),
            (problem.Code, problem.SystemText, problem.Field!.Target, problem.Field.LineIndex));
    }

    [Fact]
    public async Task ARefusalOfTheInvoice_Gives0106sMeaningAndSteps()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        _pral.Overrides.Enqueue(() => FakePral.Json(FakePral.HeaderRefused("0106", "The Buyer is not registered for sales tax.")));

        await IssueAsync(data, invoice, _pral);

        var problem = Assert.Single(invoice.EInvoice!.Problems);
        Assert.Equal(("0106", FbrErrors.Meaning("0106"), 2), (problem.Code, problem.Meaning, problem.WhatToDo.Count));
    }

    [Fact]
    public async Task ATokenFbrRefuses_IsRejected_SayingWhatToCheck()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        _pral.Overrides.Enqueue(() => FakePral.Json("", HttpStatusCode.Unauthorized));

        await IssueAsync(data, invoice, _pral);

        var problem = Assert.Single(invoice.EInvoice!.Problems);
        Assert.Equal((EInvoiceStatus.Rejected, "0401", EInvoiceFieldTarget.Settings, "Token"),
            (invoice.EInvoice.Status, problem.Code, problem.Field!.Target, problem.Field.Name));
    }

    [Fact]
    public async Task WhenPralCannotBeReached_TheInvoiceIsIssuedOffline_AndPostedWhenItIsBack()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 4000));
        _pral.Overrides.Enqueue(() => throw new HttpRequestException("No such host is known."));

        await IssueAsync(data, invoice, _pral);

        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.WaitingToSend, true), (record.Status, record.Offline));
        Assert.Equal(new DateTime(2027, 2, 7), record.Deadline!.Value.Date);
        Assert.Contains("ISSUED IN OFFLINE MODE", FbrInvoiceHtml.Render(data, invoice));
        Assert.Single(data.EInvoiceOutbox!);

        _scope.Clock.Advance(TimeSpan.FromHours(2));
        await new EInvoiceOutboxService(_scope.Clock, new HttpClient(_pral)).RunAsync(data);

        Assert.Equal((EInvoiceStatus.Accepted, false, FakePral.Number), (record.Status, record.Offline, record.Ids.FbrInvoiceNumber));
        Assert.DoesNotContain("ISSUED IN OFFLINE MODE", FbrInvoiceHtml.Render(data, invoice));
    }

    [Fact]
    public async Task AnOutageAtPral_IsTriedAgainLater()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        _pral.Overrides.Enqueue(() => FakePral.Json("", HttpStatusCode.InternalServerError));

        await IssueAsync(data, invoice, _pral);

        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice!.Status);
        Assert.Empty(_pral.Posts);
    }

    public static TheoryData<string> Unanswered => ["dropped", "502", "not FBR's"];

    [Theory]
    [MemberData(nameof(Unanswered))]
    public async Task APostFbrDoesNotAnswer_IsHeldForTheOwner_AndNeverPostedAgainByItself(string answer)
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        _pral.Overrides.Enqueue(() => FakePral.Json(FakePral.Valid(null, 1)));
        _pral.Overrides.Enqueue(answer switch
        {
            "dropped" => () => throw new HttpRequestException("The response ended prematurely."),
            "502" => () => FakePral.Json("", HttpStatusCode.BadGateway),
            _ => () => FakePral.Json("<html><body>Gateway</body></html>")
        });

        await IssueAsync(data, invoice, _pral);
        _scope.Clock.Advance(TimeSpan.FromHours(3));
        await new EInvoiceOutboxService(_scope.Clock, new HttpClient(_pral)).RunAsync(data);

        var record = invoice.EInvoice!;
        Assert.Single(_pral.Posts);
        Assert.Equal((EInvoiceStatus.Sending, true, false), (record.Status, record.AwaitsOwner, record.Offline));
        Assert.Equal(FbrRoute.NoAnswerToPost, record.History.Last().Text);
        Assert.Empty(data.EInvoiceOutbox ?? []);
        Assert.True(record.IsLocked);
        Assert.Contains("POSTED TO FBR", FbrInvoiceHtml.Render(data, invoice));
    }

    [Fact]
    public async Task APostPralDoesNotAnswerInTime_IsHeld_WhileAShortWaitBeforePrintingNeverCutsItOff()
    {
        var data = Company();
        var slow = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        _pral.PostDelay = TimeSpan.FromMilliseconds(300);

        var issue = EInvoiceIssuer.Begin(data, slow)!;
        data.Invoices.Add(slow);
        await issue.SendBeforePrintingAsync(TimeSpan.FromMilliseconds(50), new HttpClient(_pral));
        issue.Complete();

        Assert.Equal((EInvoiceStatus.Accepted, FakePral.Number), (slow.EInvoice!.Status, slow.EInvoice.Ids.FbrInvoiceNumber));

        FbrRoute.PostTimeout = TimeSpan.FromMilliseconds(100);
        var lost = Draft(data, Seaview, IssueDay, Line(data, Drill, 200));
        await IssueAsync(data, lost, _pral);
        await new EInvoiceOutboxService(_scope.Clock, new HttpClient(_pral)).RunAsync(data);

        Assert.Equal((EInvoiceStatus.Sending, true), (lost.EInvoice!.Status, lost.EInvoice.AwaitsOwner));
        Assert.Equal(2, _pral.Posts.Count());
    }

    [Fact]
    public async Task PostAgain_PostsTheHeldInvoiceOnce_WhenIrisDoesNotListIt()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        _pral.Overrides.Enqueue(() => FakePral.Json(FakePral.Valid(null, 1)));
        _pral.Overrides.Enqueue(() => throw new HttpRequestException("The response ended prematurely."));
        await IssueAsync(data, invoice, _pral);

        Assert.True(FbrNoAnswer.PostAgain(data, EInvoiceDocumentKind.Invoice, invoice.Id, invoice.EInvoice!, _scope.Clock.GetUtcNow().UtcDateTime));
        await new EInvoiceOutboxService(_scope.Clock, new HttpClient(_pral)).RunAsync(data);

        Assert.Equal(2, _pral.Posts.Count());
        Assert.Equal((EInvoiceStatus.Accepted, false, FakePral.Number), (invoice.EInvoice!.Status, invoice.EInvoice.AwaitsOwner, invoice.EInvoice.Ids.FbrInvoiceNumber));
        Assert.Contains(invoice.EInvoice.History, h => h.Text == FbrRoute.PostingAgain);
    }

    [Fact]
    public async Task TheNumberFromIris_StandsForFbrsAnswer_AndTheCancelWindowRunsFromThePost()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        _pral.Overrides.Enqueue(() => FakePral.Json(FakePral.Valid(null, 1)));
        _pral.Overrides.Enqueue(() => FakePral.Json("", HttpStatusCode.GatewayTimeout));
        await IssueAsync(data, invoice, _pral);
        var record = invoice.EInvoice!;
        var postedAt = record.History.Last(h => h.Text == FbrRoute.PostedProduction).At;
        _scope.Clock.Advance(TimeSpan.FromHours(5));

        Assert.False(FbrNoAnswer.EnterNumber(record, "STI-2027-0001", _scope.Clock.GetUtcNow().UtcDateTime));
        Assert.True(FbrNoAnswer.EnterNumber(record, " " + FakePral.Number.ToLowerInvariant() + " ", _scope.Clock.GetUtcNow().UtcDateTime));

        Assert.Equal((EInvoiceStatus.Accepted, false, FakePral.Number), (record.Status, record.AwaitsOwner, record.Ids.FbrInvoiceNumber));
        Assert.Equal(postedAt + FbrDigitalInvoicing.CancelWindow, FbrDigitalInvoicing.CancelBy(record));
        Assert.Equal(FbrRoute.NumberFromIris, record.History.Last().Text);
        Assert.Contains(FakePral.Number, FbrInvoiceHtml.Render(data, invoice));
        Assert.Single(_pral.Posts);
    }

    [Fact]
    public async Task TestConnection_OnTheUnsavedSetup_MakesTheScenarioInvoicesFromTheCompanysOwnData()
    {
        var data = Company(production: false);
        var eInvoicing = data.Settings.EInvoicing!;

        var scratch = Core.EInvoicing.Settings.EInvoiceSettingsDraft.ForTest(data, eInvoicing.Pakistan!, eInvoicing.Credentials,
            new Core.EInvoicing.Details.CompanyEInvoiceIdentity(), null);
        await new FbrRoute(Context(scratch, _pral, _scope.Clock)).TestConnectionAsync(CancellationToken.None);

        Assert.Equal(["SN001", "SN002"], scratch.Settings.EInvoicing!.Pakistan!.ScenariosPassed.Keys.Order());
        Assert.Equal(3, scratch.Settings.EInvoicing.Pakistan.HsUnits.Count);
        Assert.Empty(eInvoicing.Pakistan!.ScenariosPassed);
    }

    [Fact]
    public async Task TestConnection_ReadsFbrsUnits_AndTheUnitsEachHsCodeTakes()
    {
        var data = Company();

        var result = await new FbrRoute(Context(data, _pral, _scope.Clock)).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((true, EInvoiceEnvironment.Production, FbrRoute.ConnectedProduction), (result.Ok, result.Environment, result.Summary));
        var settings = data.Settings.EInvoicing!.Pakistan!;
        Assert.Equal(["Square Metre", "KG", "Meter"], settings.Units);
        Assert.Equal(["5208.3100", "5209.3200", "5513.1100"], settings.HsUnits.Keys.Order());
        Assert.All(settings.HsUnits.Values, units => Assert.Equal(["Meter"], units));
        Assert.Contains(_pral.Calls, c => c.Url == FbrClient.HsUnitsUrl("5209.3200"));
    }

    [Fact]
    public async Task TestConnection_WithOnlyTheSandboxToken_PostsTheScenariosItCan()
    {
        var data = Company(production: false);

        var result = await new FbrRoute(Context(data, _pral, _scope.Clock)).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((true, EInvoiceEnvironment.Test), (result.Ok, result.Environment));
        var passed = data.Settings.EInvoicing!.Pakistan!.ScenariosPassed;
        Assert.Equal(["SN001", "SN002"], passed.Keys.Order());
        Assert.All(_pral.Posts, p => Assert.Equal(FbrDigitalInvoicing.SandboxPostUrl, p.Url));
        Assert.Equal(FbrRoute.ScenariosPosted, result.Summary);
    }

    [Fact]
    public async Task TestConnection_WithATokenFbrRefuses_SaysSo()
    {
        var data = Company();
        _pral.Overrides.Enqueue(() => FakePral.Json("", HttpStatusCode.Unauthorized));

        var result = await new FbrRoute(Context(data, _pral, _scope.Clock)).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((false, FbrRoute.TokenRefused), (result.Ok, result.Summary));
    }

    [Fact]
    public async Task CheckWithFbr_AsksForTheRegistrationAndTheActiveTaxpayersList()
    {
        var data = Company();

        var check = await FbrRoute.CheckBuyerAsync(Context(data, _pral, _scope.Clock), "5172460", IssueDay, CancellationToken.None);

        Assert.Equal(new FbrBuyerCheck(true, true, true, null), check);
        Assert.Contains("\"Registration_No\":\"5172460\"", _pral.Calls[0].Body);
        Assert.Contains("\"date\":\"2027-02-06\"", _pral.Calls[1].Body);
    }

    [Fact]
    public async Task CheckWithFbr_RefusesANumberOfTheWrongShape_WithoutAsking()
    {
        var check = await FbrRoute.CheckBuyerAsync(Context(Company(), _pral, _scope.Clock), "12345", IssueDay, CancellationToken.None);

        Assert.Equal((false, FbrErrors.Meaning("0002")), (check.Answered, check.Problem));
        Assert.Empty(_pral.Calls);
    }
}
