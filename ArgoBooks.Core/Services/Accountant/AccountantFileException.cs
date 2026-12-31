namespace ArgoBooks.Core.Services.Accountant;

/// <summary>Why an accountant's copy or changes file could not be made, opened or applied. The windows turn each into words for the person.</summary>
public enum AccountantFileError
{
    /// <summary>The file is not an accountant's copy or changes file of the kind expected.</summary>
    WrongKind,

    /// <summary>The password does not open the file.</summary>
    WrongPassword,

    /// <summary>The file was changed after it was made, so it is not opened.</summary>
    Tampered,

    /// <summary>The file was made by a newer Argo Books, which has to be installed first.</summary>
    TooNew,

    /// <summary>A copy's password is shorter than eight characters.</summary>
    PasswordTooShort,

    /// <summary>A copy is already out with the accountant, and making another was not confirmed.</summary>
    CopyAlreadyOut,

    /// <summary>The open company is itself an accountant's copy, or the sample company.</summary>
    CannotCopy,

    /// <summary>The changes file belongs to another company's books.</summary>
    OtherCompany,

    /// <summary>No copy is out with the accountant, or the changes are for a copy this company does not know.</summary>
    NoSuchCopy,

    /// <summary>The changes are for a copy the client took back.</summary>
    TakenBack,

    /// <summary>The changes are for a copy a newer one replaced.</summary>
    Replaced,

    /// <summary>The changes were accepted or turned down already.</summary>
    AlreadyAnswered,

    /// <summary>A change in the file is outside what a copy allows, so none of them are applied.</summary>
    ChangeNotAllowed,

    /// <summary>Some clashes between the two sides have no choice made yet.</summary>
    ClashesNotChosen,

    /// <summary>The backup taken before applying the changes could not be written, so nothing was applied.</summary>
    BackupFailed,

    /// <summary>Applying the changes failed part way, and every change was taken back out.</summary>
    ApplyFailed,

    /// <summary>The copy's changes were sent back already, so it no longer changes.</summary>
    SentBack
}

/// <summary>An accountant's copy or changes file that could not be made, opened or applied.</summary>
public sealed class AccountantFileException(AccountantFileError error, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public AccountantFileError Error { get; } = error;
}
