using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Tests.Mobile.V2;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.EInvoicing.EInvoicingKit;

namespace ArgoBooks.Tests.Services.EInvoicing;

/// <summary>An invoice sent from the phone goes through e-invoicing as one sent from the invoice window does, and elsewhere as before.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class PhoneEInvoiceTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly FakeInvoicePortal _portal = new();
    private readonly PhoneInvoiceHandler _handler;

    public PhoneEInvoiceTests() =>
        _handler = new PhoneInvoiceHandler(() => new InvoiceSendService(_portal, null), SalesTaxTestRules.Service());

    public void Dispose() => _scope.Dispose();

    private static InvoiceCreateData Payload() => new()
    {
        CustomerId = "CUS-1",
        IssueDate = DateOnly.FromDateTime(IssueDay),
        DueDate = DateOnly.FromDateTime(IssueDay.AddDays(14)),
        Lines = [new PhoneLine { Description = "Consulting", Quantity = 2, UnitPrice = 100m }],
        Send = true
    };

    private async Task<(Core.Models.Transactions.Invoice Invoice, PhoneOpResult Result)> CreateAndSend(CompanyData data)
    {
        var created = _handler.Create(data, PhoneInvoiceOps.Create("op-1"), Payload());
        var result = await _handler.SendAsync(data, created.RecordId!, null, null, reminder: false, CancellationToken.None);
        return (data.GetInvoice(created.RecordId!)!, result);
    }

    [Fact]
    public async Task APhoneInvoiceInPoland_IsNumberedAndQueuedForKsef()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland);

        var (invoice, result) = await CreateAndSend(data);

        Assert.Equal(PhoneOpStatus.Booked, result.Status);
        Assert.Contains("FV/2027/0001", result.Message);
        Assert.Equal(("FV/2027/0001", InvoiceStatus.Sent), (invoice.InvoiceNumber, invoice.Status));
        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice!.Status);
        Assert.Equal(EInvoiceOutboxAction.Send, Assert.Single(data.EInvoiceOutbox!).Action);
        Assert.Single(_portal.Published);
    }

    [Fact]
    public async Task APhoneInvoiceTheChecksStop_IsNotSent_AndKeepsItsProblems()
    {
        var module = _scope.Use(EInvoiceCountry.Poland);
        module.Problems.Add(Problem());
        var data = Company("Poland", EInvoiceCountry.Poland);

        var (invoice, result) = await CreateAndSend(data);

        Assert.Equal(PhoneOpCodes.SendFailed, result.Code);
        Assert.Contains("can't go to KSeF yet", result.Message);
        Assert.Equal(InvoiceStatus.Pending, invoice.Status);
        Assert.Null(invoice.Series);
        Assert.Equal((EInvoiceStatus.Rejected, "BR-CO-10"), (invoice.EInvoice!.Status, Assert.Single(invoice.EInvoice.Problems).Code));
        Assert.Empty(_portal.Published);
        Assert.Null(data.EInvoiceOutbox);
    }

    [Fact]
    public async Task APhoneInvoiceThePortalRefuses_GivesItsNumberBack()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland);
        _portal.Replies.Enqueue(new PortalPublishResponse { Success = false, Message = "The portal is down." });

        var (invoice, _) = await CreateAndSend(data);

        Assert.Equal((InvoiceStatus.Pending, (Core.Models.Invoices.SeriesNumber?)null, (EInvoiceRecord?)null), (invoice.Status, invoice.Series, invoice.EInvoice));
        Assert.Equal(IdGenerator.FormatInvoiceNumber(1), invoice.InvoiceNumber);
        Assert.Null(data.EInvoiceOutbox);
        Assert.Equal("FV/2027/0001", Core.EInvoicing.Issuing.EInvoiceIssuer.PeekNumber(data, null, IssueDay));
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    public async Task ElsewhereAPhoneInvoice_IsSentAsBefore(string country)
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = Plain(country);

        var (invoice, result) = await CreateAndSend(data);

        Assert.Equal(PhoneOpStatus.Booked, result.Status);
        Assert.Equal((IdGenerator.FormatInvoiceNumber(1), InvoiceStatus.Sent), (invoice.InvoiceNumber, invoice.Status));
        Assert.Null(invoice.EInvoice);
        Assert.Null(invoice.Series);
        Assert.Null(data.EInvoiceOutbox);
    }
}
