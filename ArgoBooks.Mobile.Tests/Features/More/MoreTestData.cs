using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.Tests.Features.More;

internal static class MoreTestData
{
    public static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 41, 0, TimeSpan.Zero);

    public static PhoneSnapshot Books(string uid = "co-1", string name = "Maple Bakery") => new()
    {
        LineageId = "lineage-" + uid,
        Revision = 3,
        GeneratedAt = Now.UtcDateTime,
        Today = new DateOnly(2026, 12, 23),
        Company = new SnapCompany { Uid = uid, Name = name }
    };

    public static PendingItem Item(string id, PendingState state, string kind = PhoneOpKinds.ExpenseAdd, PhoneOp? op = null,
        PhoneOpResult? result = null, bool stillWaiting = false, string? error = null, string? code = null, string title = "Staples") => new()
    {
        Id = id,
        CompanyUid = "co-1",
        Kind = kind,
        State = state,
        CreatedAt = Now.UtcDateTime.AddMinutes(-30),
        UpdatedAt = Now.UtcDateTime.AddMinutes(-10),
        SentAt = state is PendingState.Sent or PendingState.Booked ? Now.UtcDateTime.AddMinutes(-20) : null,
        BookedAt = state == PendingState.Booked ? Now.UtcDateTime.AddMinutes(-5) : null,
        Op = op,
        Result = result,
        StillWaiting = stillWaiting,
        Error = error,
        Code = code,
        Title = title,
        Amount = 42.18m
    };

    public static PhoneOp Op<T>(string kind, T data, string id)
    {
        var op = new FakeBooks(Books()).CreateOp(kind, data);
        op.OpId = id;
        return op;
    }
}
