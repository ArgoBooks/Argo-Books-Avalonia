using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>Stands in for the payment portal: answers each publish with the reply a test queued, else as a published and emailed invoice, and keeps what each publish carried.</summary>
internal sealed class FakeInvoicePortal : IInvoicePortal
{
    public bool IsConfigured { get; set; } = true;

    public Queue<PortalPublishResponse> Replies { get; } = new();

    public List<Publish> Published { get; } = [];

    /// <summary>The emails the portal sent, which a repeated key does not add to.</summary>
    public int Emails { get; private set; }

    private readonly Dictionary<string, PortalPublishResponse> _byKey = [];

    public Task<PortalPublishResponse> PublishInvoiceAsync(
        Invoice invoice, CompanyData companyData, InvoiceTemplate? template, string currencySymbol, string? recipientEmail, CancellationToken cancellationToken,
        string? emailKey = null, bool emailRepeatOnly = false)
    {
        Published.Add(new Publish(invoice.Id, recipientEmail, invoice.Status, template?.Id, emailKey, emailRepeatOnly));
        if (emailRepeatOnly)
        {
            var sent = emailKey != null && _byKey.TryGetValue(emailKey, out var known) && known.EmailSent;
            return Task.FromResult(new PortalPublishResponse { Success = true, EmailSent = sent, EmailRepeat = sent });
        }
        if (emailKey != null && _byKey.TryGetValue(emailKey, out var first))
            return Task.FromResult(new PortalPublishResponse { Success = true, EmailSent = first.EmailSent, EmailRepeat = true });

        var reply = Replies.Count > 0 ? Replies.Dequeue() : new PortalPublishResponse { Success = true, EmailSent = true };
        if (reply.Success && reply.EmailSent)
            Emails++;
        if (emailKey != null && reply.Success)
            _byKey[emailKey] = reply;
        return Task.FromResult(reply);
    }

    /// <summary>Makes the website remember an email it sent for the key, as one whose reply never reached the computer.</summary>
    public void AlreadyEmailed(string emailKey) => _byKey[emailKey] = new PortalPublishResponse { Success = true, EmailSent = true };

    public sealed record Publish(string InvoiceId, string? Recipient, InvoiceStatus Status, string? TemplateId, string? EmailKey = null, bool RepeatOnly = false);
}

/// <summary>The free plan's monthly send limit, with sends left or used up, counting each send made.</summary>
internal sealed class FakeSendLimit(bool allowed) : IUsageLimitService
{
    public int Counted { get; private set; }

    public Task<UsageCheckResult> CheckUsageAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new UsageCheckResult { Allowed = allowed, MonthlyLimit = 25, Used = allowed ? 3 : 25 });

    public Task<UsageIncrementResult> IncrementUsageAsync(CancellationToken cancellationToken = default)
    {
        Counted++;
        return Task.FromResult(new UsageIncrementResult { Success = true });
    }

    public void InvalidateCache()
    {
    }

    public void Dispose()
    {
    }
}

internal static class PhoneInvoiceOps
{
    public static PhoneOp Create(string opId) => new()
    {
        OpId = opId,
        Kind = PhoneOpKinds.InvoiceCreate,
        CreatedAt = new DateTime(2026, 3, 10, 9, 0, 0, DateTimeKind.Utc),
        DeviceId = "phone-1",
        AppVersion = "2.0.0"
    };
}
