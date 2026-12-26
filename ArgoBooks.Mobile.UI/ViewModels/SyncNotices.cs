using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.ViewModels;

public enum SyncNoticeKind { Revoked, NeedsPairing, AppNeedsUpdate, OlderCopy, CopyReplaced, ComputerNeedsUpdate, Problem, FirstSync, Stale, NotCollected }

/// <summary>One banner about the books' sync, with the same words on every screen; ActionText is null when there is nothing to do.</summary>
public sealed record SyncNotice(SyncNoticeKind Kind, string Text, PillKind Tone, string? ActionText)
{
    public Geometry Icon => Kind switch
    {
        SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing => Icons.Link,
        SyncNoticeKind.AppNeedsUpdate => Icons.Smartphone,
        SyncNoticeKind.ComputerNeedsUpdate => Icons.Computer,
        SyncNoticeKind.OlderCopy => Icons.History,
        SyncNoticeKind.FirstSync or SyncNoticeKind.Stale => Icons.Schedule,
        _ => Icons.InfoOutline
    };

    /// <summary>Notices the user may close: the stale one for the day, the copy notice for good (call IBooks.DismissNoticeAsync).</summary>
    public bool CanDismiss => Kind is SyncNoticeKind.Stale or SyncNoticeKind.CopyReplaced;
}

/// <summary>Turns the engine's SyncStatus into banners, showing SyncStatus.Problem word for word.</summary>
public static class SyncNotices
{
    /// <summary>The day the stale banner was closed, shared so closing it on one tab closes it on all of them.</summary>
    public const string StaleDismissedKey = "sync.stale_dismissed_day";

    /// <summary>The most important notice for a status, or null when there is nothing to say.</summary>
    public static SyncNotice? For(SyncStatus status, DateTime? nowUtc = null) => All(status, nowUtc).FirstOrDefault();

    /// <summary>Every notice that applies, most important first.</summary>
    public static IReadOnlyList<SyncNotice> All(SyncStatus status, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        var now = nowUtc ?? MobileApp.Clock.Now.UtcDateTime;
        var problem = string.IsNullOrWhiteSpace(status.Problem) ? null : status.Problem;
        var notices = new List<SyncNotice>();

        // The engine words pairing and update problems itself in Problem, so its words lead whenever they are there.
        // Nothing else can change until the phone pairs again, so that is the only thing said.
        if (status.Revoked)
            return [new(SyncNoticeKind.Revoked, problem ?? "This phone was disconnected from the company on your computer. Pair it again to keep sending.", PillKind.Warning, "Pair again")];
        if (status.NeedsPairing)
            return [new(SyncNoticeKind.NeedsPairing, problem ?? "Pair this phone again to read the latest books.", PillKind.Warning, "Pair again")];
        if (status.AppNeedsUpdate)
            notices.Add(new(SyncNoticeKind.AppNeedsUpdate, problem ?? "Update Argo Books on this phone to see the latest books.", PillKind.Warning, "Update"));
        else if (problem is not null)
            notices.Add(new(SyncNoticeKind.Problem, problem, PillKind.Warning, "Try again"));

        if (status.OlderCopy)
            notices.Add(new(SyncNoticeKind.OlderCopy, OlderCopyText(status), PillKind.Warning, "Use this copy"));
        if (status.CopyReplaced)
            notices.Add(new(SyncNoticeKind.CopyReplaced, "Your books now come from a different copy of the company file on your computer.", PillKind.Info, null));
        if (status.NotCollected is { } notCollected)
            notices.Add(new(SyncNoticeKind.NotCollected, notCollected, PillKind.Warning, null));
        if (status.ComputerNeedsUpdate && (status.KindsNeedingUpdate.Count > 0 || problem is null))
            notices.Add(new(SyncNoticeKind.ComputerNeedsUpdate, ComputerUpdateText(status.KindsNeedingUpdate), PillKind.Warning, null));
        if (status.WaitingForFirstSync)
            notices.Add(new(SyncNoticeKind.FirstSync, "Your books are on their way. Keep Argo Books open on your computer for a moment.", PillKind.Info, null));
        else if ((status.Stale || status.IsStaleAt(now)) && status.BooksUpdatedAt is { } updated)
            notices.Add(new(SyncNoticeKind.Stale, $"Your computer last sent updates {OnDay(LocalDay(updated))}.", PillKind.Warning, null));
        return notices;
    }

    /// <summary>The snackbar after a refresh with no connection: "You're offline. Showing your books from 9:41."</summary>
    public static string OfflineText(SyncStatus status)
    {
        if (status.BooksUpdatedAt is not { } updated)
            return "You're offline. Your books update when you're back online.";
        var local = new DateTimeOffset(DateTime.SpecifyKind(updated, DateTimeKind.Utc)).ToLocalTime();
        var day = DateOnly.FromDateTime(local.DateTime);
        var when = day == DateText.Today ? DateText.Time(local) : Lower(DateText.Day(day));
        return $"You're offline. Showing your books from {when}.";
    }

    private static string OlderCopyText(SyncStatus status) =>
        status.OlderCopyGeneratedAt is { } built
            ? $"Your computer sent an older copy of your books, from {Lower(DateText.Day(LocalDay(built)))}. You're still seeing the newer one."
            : "Your computer sent an older copy of your books. You're still seeing the newer one.";

    private static string ComputerUpdateText(IReadOnlyList<string> kinds)
    {
        var names = kinds.Select(KindPlural).Distinct().ToList();
        if (names.Count == 0)
            return "Update Argo Books on your computer so it can sync with this phone.";
        var list = names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
        return $"Update Argo Books on your computer so it can add {list} from this phone. They wait here until then.";
    }

    private static string KindPlural(string kind) => kind switch
    {
        PhoneOpKinds.ExpenseAdd => "expenses",
        PhoneOpKinds.RevenueAdd => "revenue",
        PhoneOpKinds.TripAdd => "trips",
        PhoneOpKinds.ReceiptAttach => "receipts",
        PhoneOpKinds.PaymentRecord => "payments",
        PhoneOpKinds.InvoiceCreate => "new invoices",
        PhoneOpKinds.InvoiceRemind => "invoice reminders",
        _ => "items"
    };

    private static DateOnly LocalDay(DateTime utc) =>
        DateOnly.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime());

    private static string OnDay(DateOnly day)
    {
        var text = DateText.Day(day);
        return text is "Today" or "Yesterday" ? text.ToLowerInvariant() : "on " + text;
    }

    private static string Lower(string dayText) =>
        dayText is "Today" or "Yesterday" or "Tomorrow" ? dayText.ToLowerInvariant() : dayText;
}
