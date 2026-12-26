using ArgoBooks.Core.Data;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>Keeps every invoice op from the phone in the company file until a handler that can book it is plugged in.</summary>
public sealed class HeldPhoneInvoiceHandler : IPhoneInvoiceHandler
{
    public const string HeldMessage = "This version of Argo Books can't create or send invoices from your phone yet. It's kept and tried again after an update.";

    public PhoneOpResult Create(CompanyData data, PhoneOp op, InvoiceCreateData payload) => Held(op.OpId);

    public Task<PhoneOpResult> SendAsync(CompanyData data, string invoiceId, string? sendTo, string? message, bool reminder, CancellationToken ct, string? sendKey = null,
        string? shownTo = null) =>
        Task.FromResult(Held(string.Empty));

    private static PhoneOpResult Held(string opId) => new()
    {
        OpId = opId,
        Status = PhoneOpStatus.Held,
        Code = PhoneOpCodes.UnsupportedKind,
        Message = HeldMessage,
        At = DateTime.UtcNow
    };
}
