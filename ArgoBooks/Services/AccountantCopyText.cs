using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>The words the accountant's copy windows show, for each reason a copy or changes file is refused.</summary>
public static class AccountantCopyText
{
    /// <summary>What went wrong with a changes file, in words the client can act on.</summary>
    public static string ChangesError(AccountantFileError error, string? accountant = null) => error switch
    {
        AccountantFileError.WrongKind => "This is not a changes file from an accountant.".Translate(),
        AccountantFileError.OtherCompany => "These changes are for another company's books. Open that company first, then open the changes again.".Translate(),
        AccountantFileError.TakenBack => "These changes are for books you took back, so they can no longer be accepted.".Translate(),
        AccountantFileError.Replaced => "These changes are for an older copy. You sent a newer one since, so they can no longer be accepted.".Translate(),
        AccountantFileError.AlreadyAnswered => "You answered these changes already.".Translate(),
        AccountantFileError.NoSuchCopy => "These changes are for a copy these books did not send.".Translate(),
        AccountantFileError.TooNew => "These changes come from a newer Argo Books. Update Argo Books, then open them again.".Translate(),
        AccountantFileError.ChangeNotAllowed => "Some of these changes are outside what an accountant's copy allows, so none of them can be accepted. Ask {0} for a new changes file."
            .TranslateFormat(accountant ?? "your accountant".Translate()),
        AccountantFileError.ClashesNotChosen => "Pick whose version to keep for each change you both made.".Translate(),
        AccountantFileError.BackupFailed => "Your books could not be backed up first, so no changes were made. Check the backup folder in Settings, then try again.".Translate(),
        AccountantFileError.ApplyFailed => "The changes could not be applied, so none of them were. Your books are as they were.".Translate(),
        _ => "This changes file was changed after it was made, so it can't be opened. Ask {0} to send it again."
            .TranslateFormat(accountant ?? "your accountant".Translate())
    };

    /// <summary>What went wrong opening a copy, in words the accountant can act on.</summary>
    public static string CopyError(AccountantFileError error, string owner) => error switch
    {
        AccountantFileError.WrongPassword => "That password does not open this copy. Check it with {0}.".TranslateFormat(owner),
        AccountantFileError.TooNew => "This copy comes from a newer Argo Books. Update Argo Books, then open it again.".Translate(),
        AccountantFileError.WrongKind => "This is not an accountant's copy.".Translate(),
        _ => "This copy was changed after it was made, so it can't be opened. Ask {0} for a new copy.".TranslateFormat(owner)
    };

    /// <summary>The accountant's name for the strip and windows, falling back to their firm or email.</summary>
    public static string Name(AccountantContact contact) =>
        new[] { contact.Name, contact.Firm, contact.Email }.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "Your accountant".Translate();

    /// <summary>The first letter of a name, for the round picture beside it.</summary>
    public static string Initial(string? name) => string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();

    /// <summary>The plan a copy's pass names, in words.</summary>
    public static string Plan(string? plan) => plan?.ToLowerInvariant() switch
    {
        "premium_payroll" or "premium-payroll" or "premium_payroll_ca" => "Premium with payroll".Translate(),
        _ => "Premium".Translate()
    };
}
