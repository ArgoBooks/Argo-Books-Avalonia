using System.Globalization;
using ArgoBooks.Controls;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>The words accountant mode shows, in the user's language.</summary>
public static class AccountantText
{
    /// <summary>A day as the client list writes it, such as 12 Jan.</summary>
    public static string Day(DateTime date) => date.ToString("d MMM", CultureInfo.InvariantCulture);

    /// <summary>Earnings are paid in Canadian dollars, so they are always written as such.</summary>
    public static string Cad(decimal amount) =>
        "CA$" + amount.ToString(amount % 1 == 0 ? "#,0" : "#,0.00", CultureInfo.InvariantCulture);

    public static string Show(StoredText? text)
    {
        if (text == null)
            return string.Empty;
        if (text.Literal)
            return text.Text;

        var translated = text.Text.Translate();
        return text.Args is not { Count: > 0 } args ? translated : string.Format(translated, args.Select(object (a) => Show(a)).ToArray());
    }

    public static string KeptBy(ClientBooksKeeper keeper) => keeper == ClientBooksKeeper.Accountant ? "You".Translate() : "Client".Translate();

    public static string Holder(ClientBooksHolder holder) => holder switch
    {
        ClientBooksHolder.WithYou => "With you".Translate(),
        ClientBooksHolder.WaitingForClient => "Waiting for client".Translate(),
        ClientBooksHolder.WithClient => "With the client".Translate(),
        ClientBooksHolder.OnThisComputer => "On this computer".Translate(),
        _ => "Invited".Translate()
    };

    public static BadgeVariant HolderVariant(ClientBooksHolder holder) => holder switch
    {
        ClientBooksHolder.WithYou => BadgeVariant.Primary,
        ClientBooksHolder.WaitingForClient => BadgeVariant.Warning,
        ClientBooksHolder.Invited => BadgeVariant.Info,
        _ => BadgeVariant.Neutral
    };

    /// <summary>The line under who has the books, such as "Sent back 8 Jan, waiting for Mei Lin".</summary>
    public static string HolderDetail(AccountantClient row)
    {
        var since = row.HolderSince is { } date ? Day(date) : null;
        return row.Holder switch
        {
            ClientBooksHolder.WithYou when row.DividingDate is { } dividing && since != null =>
                "Since {0}, up to {1}".TranslateFormat(since, Day(dividing)),
            ClientBooksHolder.WithYou when since != null => "Since {0}".TranslateFormat(since),
            ClientBooksHolder.WaitingForClient when since != null && !string.IsNullOrWhiteSpace(row.Owner) =>
                "Sent back {0}, waiting for {1}".TranslateFormat(since, row.Owner),
            ClientBooksHolder.WaitingForClient when since != null => "Sent back {0}".TranslateFormat(since),
            ClientBooksHolder.WithClient when since != null => "Changes accepted {0}".TranslateFormat(since),
            ClientBooksHolder.OnThisComputer => "You keep the books".Translate(),
            ClientBooksHolder.Invited when since != null => "Invited {0}, no books yet".TranslateFormat(since),
            ClientBooksHolder.Invited => "No books yet".Translate(),
            _ => string.Empty
        };
    }

    /// <summary>Who made the last change: the accountant, the client by name, or the client.</summary>
    public static string LastChangeBy(AccountantClient row) =>
        row.LastChange == null ? string.Empty
        : row.LastChangeByYou ? "By you".Translate()
        : !string.IsNullOrWhiteSpace(row.LastChangeBy) ? "By {0}".TranslateFormat(row.LastChangeBy)
        : "By the client".Translate();

    public static string Level(AccountantLevel level) => level switch
    {
        AccountantLevel.Gold => "Gold".Translate(),
        AccountantLevel.Silver => "Silver".Translate(),
        _ => "Verified".Translate()
    };

    /// <summary>How far the accountant is from the next level, such as "3 more paying clients to reach Gold".</summary>
    public static string LevelProgress(int payingClients)
    {
        var level = AccountantStandings.LevelFor(payingClients);
        if (AccountantStandings.NextLevelClients(level) is not { } next)
            return "Gold: listed first in Find an Argo accountant".Translate();

        var more = next - payingClients;
        var nextName = Level(level == AccountantLevel.Verified ? AccountantLevel.Silver : AccountantLevel.Gold);
        return more == 1
            ? "1 more paying client to reach {0}".TranslateFormat(nextName)
            : "{0} more paying clients to reach {1}".TranslateFormat(more, nextName);
    }

    /// <summary>How many of the licence's computers are in use, such as "This computer and one more, 2 of 3 in use".</summary>
    public static string Computers(int inUse, int limit)
    {
        inUse = Math.Max(1, inUse);
        return inUse switch
        {
            1 => "This computer only, 1 of {0} in use".TranslateFormat(limit),
            2 => "This computer and one more, 2 of {0} in use".TranslateFormat(limit),
            _ => "This computer and {0} more, {1} of {2} in use".TranslateFormat(inUse - 1, inUse, limit)
        };
    }

    /// <summary>The message for a key turned away because it is in use on too many computers, with the count the licence check gave.</summary>
    public static string WrongComputerMessage(PlanTier storedTier, int? computersInUse = null, int? computerLimit = null)
    {
        var limit = computerLimit ?? PlanTiers.ComputerLimit(storedTier);
        if (limit <= 1)
            return "Your license key has been activated on a different device. Premium features have been deactivated on this device. You can re-enter your key in the Upgrade menu to reactivate.".Translate();
        return computersInUse is { } inUse and > 0
            ? "Your accountant licence is in use on {0} other computers, and it allows {1}. Sign out on one of them in the accountant dashboard, then enter your key again in the Upgrade menu.".TranslateFormat(inUse, limit)
            : "Your accountant licence is in use on as many computers as it allows. Sign out on one of them in the accountant dashboard, then enter your key again in the Upgrade menu.".Translate();
    }

    public static string Standing(AccountantStanding standing) => standing switch
    {
        AccountantStanding.Verified => "Verified accountant".Translate(),
        AccountantStanding.Declined => "Membership not confirmed".Translate(),
        _ => "Membership check in progress".Translate()
    };

    /// <summary>The line under the standing: who they are, or what happens next.</summary>
    public static string StandingDetail(AccountantProfile profile, AccountantStanding standing)
    {
        if (standing == AccountantStanding.Pending)
            return "We check your membership by hand, usually within 2 working days. You can open clients' copies straight away.".Translate();
        if (standing == AccountantStanding.Declined)
            return "We could not confirm your membership. You can still send work back to your clients for 30 days.".Translate();

        var body = string.IsNullOrWhiteSpace(profile.Body) ? null : profile.Body;
        return profile.VerifiedOn is { } on
            ? body != null
                ? "{0} member, verified {1}".TranslateFormat(body, DateFormatService.Format(on))
                : "Verified {0}".TranslateFormat(DateFormatService.Format(on))
            : body ?? string.Empty;
    }

    /// <summary>The name and firm, such as "Mei Lin Shah, Shah &amp; Co".</summary>
    public static string Who(AccountantProfile profile) =>
        string.Join(", ", new[] { profile.Name, profile.Firm }.Where(s => !string.IsNullOrWhiteSpace(s)));
}
