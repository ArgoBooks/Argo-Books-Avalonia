using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using Xunit;
using static ArgoBooks.Tests.Services.EInvoicing.EInvoicingKit;

namespace ArgoBooks.Tests.Services.EInvoicing;

/// <summary>An invoice leaving Draft in an e-invoicing country: checked, numbered, written and queued, or stopped with its problems.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class EInvoiceIssuerTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void Issuing_ClaimsTheNumber_WritesTheFile_AndQueuesItToSend()
    {
        var module = _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.False(issue.Stopped);
        Assert.Equal("FV/2027/0001", invoice.InvoiceNumber);
        Assert.Equal((DocumentKind.Invoice, 2027, 1), (invoice.Series!.Kind, invoice.Series.Year, invoice.Series.Number));
        Assert.Equal("INV-2027-00001", invoice.Id);
        Assert.Equal("FV/2027/0001", Assert.Single(module.Written).Number);
        Assert.Equal((EInvoiceStatus.WaitingToSend, 1, EInvoiceRouteKind.Direct), (issue.Record!.Status, issue.Record.FileCount, issue.Record.Route));
        Assert.NotNull(issue.Record.File);
        Assert.Null(data.EInvoiceOutbox);

        invoice.Status = Core.Enums.InvoiceStatus.Sent;
        data.Invoices.Add(invoice);
        issue.Complete();

        Assert.Same(issue.Record, invoice.EInvoice);
        var item = Assert.Single(data.EInvoiceOutbox!);
        Assert.Equal((EInvoiceDocumentKind.Invoice, invoice.Id, EInvoiceOutboxAction.Send), (item.DocumentKind, item.DocumentId, item.Action));
    }

    [Fact]
    public void AnInvoiceThatDidNotGoOut_GivesItsNumberBack()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;
        issue.Attach();
        issue.Abandon();

        Assert.Equal(("#INV-2027-00001", (SeriesNumber?)null, (EInvoiceRecord?)null), (invoice.InvoiceNumber, invoice.Series, invoice.EInvoice));
        Assert.Equal("FV/2027/0001", EInvoiceIssuer.Begin(data, Invoice(data, id: "INV-2027-00002"))!.Invoice.InvoiceNumber);
    }

    [Fact]
    public void TheCountrysRuleSet_RunsOnTheBuiltDocument()
    {
        var module = _scope.Use(EInvoiceCountry.Poland);
        module.Profile = Core.EInvoicing.Checks.EInvoiceProfile.En16931;
        var data = Company("Poland", EInvoiceCountry.Poland);

        var issue = EInvoiceIssuer.Begin(data, Invoice(data))!;

        Assert.True(issue.Stopped);
        Assert.All(issue.Problems, p => Assert.Equal(EInvoiceProblemSource.Check, p.Source));
        Assert.Contains(issue.Problems, p => p.Code.StartsWith("BR-", StringComparison.Ordinal));
        Assert.Empty(module.Written);
    }

    [Fact]
    public void ChecksThatFail_StopIt_WithNoNumberTaken_AndKeepTheProblems()
    {
        var module = _scope.Use(EInvoiceCountry.Poland);
        module.Problems.Add(Problem());
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.True(issue.Stopped);
        Assert.Equal("BR-CO-10", Assert.Single(issue.Problems).Code);
        Assert.Equal(("#INV-2027-00001", (SeriesNumber?)null), (invoice.InvoiceNumber, invoice.Series));
        Assert.Empty(module.Written);

        issue.KeepProblems();

        Assert.Equal(EInvoiceStatus.Rejected, invoice.EInvoice!.Status);
        Assert.Equal(EInvoiceProblemSource.Check, Assert.Single(invoice.EInvoice.Problems).Source);
        Assert.Null(data.EInvoiceOutbox);
        Assert.Throws<InvalidOperationException>(issue.Complete);
        Assert.Equal("FV/2027/0001", EInvoiceIssuer.PeekNumber(data, null, IssueDay));
    }

    [Fact]
    public void ADraftStoppedByTheChecks_CanBeIssuedOnceFixed()
    {
        var module = _scope.Use(EInvoiceCountry.Poland);
        module.Problems.Add(Problem());
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);
        EInvoiceIssuer.Begin(data, invoice)!.KeepProblems();

        module.Problems.Clear();
        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.False(issue.Stopped);
        Assert.Equal("FV/2027/0001", invoice.InvoiceNumber);
    }

    [Fact]
    public void Numbers_RunInTheCalendarYear()
    {
        _scope.Use(EInvoiceCountry.Germany);
        var data = Company("Germany", EInvoiceCountry.Germany);

        var december = Invoice(data, new DateTime(2027, 12, 30), id: "INV-1");
        var january = Invoice(data, new DateTime(2028, 1, 2), id: "INV-2");
        EInvoiceIssuer.Begin(data, december);
        EInvoiceIssuer.Begin(data, january);

        Assert.Equal(("RE-2027-0001", "RE-2028-0001"), (december.InvoiceNumber, january.InvoiceNumber));
    }

    [Fact]
    public void BeforeTheStartDate_AnInvoiceKeepsTodaysBehaviour()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland, start: new DateTime(2027, 4, 1));
        var invoice = Invoice(data);

        Assert.Null(EInvoiceIssuer.Begin(data, invoice));
        Assert.Equal(("#INV-2027-00001", (EInvoiceRecord?)null), (invoice.InvoiceNumber, invoice.EInvoice));
        Assert.NotNull(EInvoiceIssuer.Begin(data, Invoice(data, new DateTime(2027, 4, 1))));
    }

    [Fact]
    public void ACountryNotYetReleased_KeepsTodaysBehaviour()
    {
        _scope.Use(EInvoiceCountry.Hungary);
        EInvoicingRelease.Set(EInvoiceCountry.Hungary, false);
        var data = Company("Hungary", EInvoiceCountry.Hungary);

        Assert.Null(EInvoiceIssuer.Begin(data, Invoice(data)));
        Assert.Null(EInvoiceIssuer.PeekNumber(data, null, IssueDay));
    }

    [Fact]
    public void AGermanFile_IsDoneWhenMade_AndLocksTheInvoice()
    {
        _scope.Use(EInvoiceCountry.Germany);
        var data = Company("Germany", EInvoiceCountry.Germany);
        var invoice = Invoice(data);

        var issue = Issue(data, invoice);

        Assert.Equal((EInvoiceStatus.Accepted, EInvoiceRouteKind.FileExport), (issue.Record!.Status, issue.Record.Route));
        Assert.NotNull(issue.Record.DecidedAt);
        Assert.Null(data.EInvoiceOutbox);
        Assert.True(EInvoiceLock.IsLocked(invoice));
    }

    [Fact]
    public void AnItalianFileForUpload_IsExported_AndNotLocked()
    {
        _scope.Use(EInvoiceCountry.Italy);
        var data = Company("Italy", EInvoiceCountry.Italy);
        var invoice = Invoice(data);

        Issue(data, invoice);

        Assert.Equal((EInvoiceStatus.Exported, "FT/2027/0001"), (invoice.EInvoice!.Status, invoice.InvoiceNumber));
        Assert.Null(data.EInvoiceOutbox);
        Assert.False(EInvoiceLock.IsLocked(invoice));
    }

    [Fact]
    public void AnItalianHealthInvoiceToAPatient_IsNotSent()
    {
        var module = _scope.Use(EInvoiceCountry.Italy);
        var data = Company("Italy", EInvoiceCountry.Italy);
        var invoice = Invoice(data);
        invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { ItalyHealthToPatient = true };

        Issue(data, invoice);

        Assert.Equal((EInvoiceStatus.NotNeeded, 0), (invoice.EInvoice!.Status, invoice.EInvoice.FileCount));
        Assert.Empty(module.Written);
        Assert.Equal("FT/2027/0001", invoice.InvoiceNumber);
    }

    [Fact]
    public void ARomanianInvoice_HasFiveWorkingDaysToReachSpv()
    {
        _scope.Use(EInvoiceCountry.Romania);
        var data = Company("Romania", EInvoiceCountry.Romania);
        var invoice = Invoice(data, new DateTime(2027, 3, 12));

        Issue(data, invoice);

        Assert.Equal(EInvoiceStatus.Exported, invoice.EInvoice!.Status);
        Assert.Equal(new DateTime(2027, 3, 19).AddDays(1).AddTicks(-1), invoice.EInvoice.Deadline);
    }

    [Fact]
    public void ARejectedInvoice_GoesAgainUnderItsOwnNumber()
    {
        var module = _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);
        Issue(data, invoice);
        data.EInvoiceOutbox!.Clear();
        invoice.EInvoice!.Status = EInvoiceStatus.Rejected;
        invoice.EInvoice.Problems = [Problem("KSeF 450")];
        Assert.True(EInvoiceLock.ReopensForEditing(invoice));

        var issue = EInvoiceIssuer.Resubmit(data, invoice)!;

        Assert.False(issue.Stopped);
        Assert.Equal(("FV/2027/0001", 1), (invoice.InvoiceNumber, invoice.Series!.Number));
        Assert.Equal((EInvoiceStatus.WaitingToSend, 2), (invoice.EInvoice.Status, invoice.EInvoice.FileCount));
        Assert.Contains(invoice.EInvoice.History, h => h.Text == EInvoiceResults.SentAgain);
        Assert.Single(data.EInvoiceOutbox);
        Assert.Equal(2, module.Written.Count);
        Assert.Equal("FV/2027/0002", EInvoiceIssuer.PeekNumber(data, null, IssueDay));
    }

    [Fact]
    public void ACroatianInvoice_TakesItsThreePartNumber_FromThePremisesAndDevice()
    {
        _scope.Use(EInvoiceCountry.Croatia);
        var data = Company("Croatia", EInvoiceCountry.Croatia);
        var settings = (CroatiaEInvoiceSettings)data.Settings.EInvoicing!.Ensure(EInvoiceCountry.Croatia);
        settings.CurrentPremises = "POSL1";
        settings.CurrentDevice = "2";

        var first = Invoice(data, id: "INV-1");
        var second = Invoice(data, id: "INV-2");
        Issue(data, first);
        Issue(data, second);

        Assert.Equal(("1/POSL1/2", "2/POSL1/2"), (first.InvoiceNumber, second.InvoiceNumber));
        Assert.Equal(("POSL1", "2"), (first.EInvoiceDetails!.CroatiaPremises, first.EInvoiceDetails.CroatiaDevice));
        Assert.NotNull(first.EInvoiceDetails.IssueTime);

        settings.CurrentDevice = "3";
        Assert.Equal("1/POSL1/3", EInvoiceIssuer.PeekNumber(data, null, IssueDay));
    }

    [Fact]
    public void ACroatianInvoice_WithNoPremises_IsStopped()
    {
        _scope.Use(EInvoiceCountry.Croatia);
        var data = Company("Croatia", EInvoiceCountry.Croatia);
        var invoice = Invoice(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.True(issue.Stopped);
        Assert.Equal(EInvoiceIssuer.NoPremisesMeaning, Assert.Single(issue.Problems).Meaning);
        Assert.Null(invoice.Series);
    }

    [Fact]
    public async Task AnAnswerThatHasToBePrinted_IsWaitedFor()
    {
        var module = _scope.Use(EInvoiceCountry.Croatia, new AnsweringModule(EInvoiceCountry.Croatia));
        module.Route.OnSend = (_, _) => Task.FromResult(new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Accepted, Ids = new EInvoiceIdentifiers { Jir = "6f2b-jir" }
        });
        var data = CroatianCompany();
        var invoice = Invoice(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;
        Assert.True(issue.NeedsAnswerBeforePrinting);
        await issue.SendBeforePrintingAsync(TimeSpan.FromSeconds(5));
        issue.Complete();

        Assert.Equal((EInvoiceStatus.Accepted, "6f2b-jir", false), (invoice.EInvoice!.Status, invoice.EInvoice.Ids.Jir, invoice.EInvoice.Offline));
        Assert.Null(data.EInvoiceOutbox);
    }

    [Fact]
    public async Task NoAnswerInTime_IssuesItOffline_WithTheCatchUpLimit()
    {
        var module = _scope.Use(EInvoiceCountry.Croatia, new AnsweringModule(EInvoiceCountry.Croatia));
        module.Route.OnSend = async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted };
        };
        var data = CroatianCompany();
        var invoice = Invoice(data, new DateTime(2027, 3, 12));

        var issue = EInvoiceIssuer.Begin(data, invoice)!;
        await issue.SendBeforePrintingAsync(TimeSpan.FromMilliseconds(50));
        issue.Complete();

        Assert.Equal((EInvoiceStatus.WaitingToSend, true), (invoice.EInvoice!.Status, invoice.EInvoice.Offline));
        Assert.Equal(new DateTime(2027, 3, 19).AddDays(1).AddTicks(-1), invoice.EInvoice.Deadline);
        Assert.Contains(invoice.EInvoice.History, h => h.Text == EInvoiceResults.IssuedOffline);
        Assert.Single(data.EInvoiceOutbox!);
    }

    [Fact]
    public void Withdrawing_TakesItOutOfTheOutbox_AndUndoPutsItBack()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);
        Issue(data, invoice);

        var putBack = EInvoiceLock.Withdraw(data, invoice, DateTime.UtcNow);

        Assert.Equal(EInvoiceStatus.NotNeeded, invoice.EInvoice!.Status);
        Assert.Empty(data.EInvoiceOutbox!);
        Assert.Contains(invoice.EInvoice.History, h => h.Text == EInvoiceResults.Withdrawn);

        putBack();

        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice.Status);
        Assert.Single(data.EInvoiceOutbox!);
        Assert.DoesNotContain(invoice.EInvoice.History, h => h.Text == EInvoiceResults.Withdrawn);
    }

    [Theory]
    [InlineData(EInvoiceStatus.WaitingToSend, false)]
    [InlineData(EInvoiceStatus.Exported, false)]
    [InlineData(EInvoiceStatus.Rejected, false)]
    [InlineData(EInvoiceStatus.NotNeeded, false)]
    [InlineData(EInvoiceStatus.Sending, true)]
    [InlineData(EInvoiceStatus.Accepted, true)]
    [InlineData(EInvoiceStatus.AcceptedNotDelivered, true)]
    [InlineData(EInvoiceStatus.RejectedByCustomer, true)]
    public void TheLock_FollowsTheStatus(EInvoiceStatus status, bool locked)
    {
        var invoice = Invoice(Company("Poland", EInvoiceCountry.Poland));
        invoice.Series = new SeriesNumber { Kind = DocumentKind.Invoice, Year = 2027, Number = 1 };
        invoice.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Poland, Status = status };

        Assert.Equal(locked, EInvoiceLock.IsLocked(invoice));
        Assert.Equal(status == EInvoiceStatus.Rejected, EInvoiceLock.ReopensForEditing(invoice));
    }

    [Fact]
    public void ARefundOnALockedInvoice_AsksForACreditNote_UntilOneIsIssued()
    {
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);
        invoice.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Poland, Status = EInvoiceStatus.Accepted };
        data.Invoices.Add(invoice);

        Assert.True(EInvoiceLock.RefundNeedsCreditNote(data, invoice));

        data.CorrectionNotes = [new CorrectionNote { Id = "FV/2027/0002", InvoiceId = invoice.Id, Kind = DocumentKind.CreditNote, Status = CorrectionNoteStatus.Issued }];

        Assert.False(EInvoiceLock.RefundNeedsCreditNote(data, invoice));
    }

    private static Core.Data.CompanyData CroatianCompany()
    {
        var data = Company("Croatia", EInvoiceCountry.Croatia);
        var settings = (CroatiaEInvoiceSettings)data.Settings.EInvoicing!.Ensure(EInvoiceCountry.Croatia);
        settings.CurrentPremises = "POSL1";
        settings.CurrentDevice = "1";
        return data;
    }
}
