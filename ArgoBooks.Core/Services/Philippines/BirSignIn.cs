using System.Security.Cryptography;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;

namespace ArgoBooks.Core.Services.Philippines;

public enum BirSignInOutcome
{
    SignedIn,
    WrongPassword,
    LockedOut,
    SignedInElsewhere,
    NoSuchUser
}

/// <summary>What a sign-in came to: the user, how many tries are left after a wrong password, the other computer's session, and whether the password has to change first.</summary>
public sealed record BirSignInResult(
    BirSignInOutcome Outcome,
    BirUser? User = null,
    int TriesLeft = 0,
    BirSession? OtherSession = null,
    bool NeedsNewPassword = false,
    string? SessionId = null,
    bool JustLocked = false);

/// <summary>Why a new password is refused.</summary>
public enum BirPasswordProblem
{
    None,
    TooShort,
    NeedsLettersAndNumbers,
    SameAsBefore
}

/// <summary>The person signed in to the open company, whose name every change and printout carries.</summary>
public sealed record BirSignedInUser(string Name, string SessionId);

/// <summary>A salted password hash, all in Base64 but the rounds.</summary>
public sealed record BirPasswordHash(string Salt, string Hash, int Iterations);

/// <summary>A user per person with a password, for a company that keeps its BIR books in Argo Books, as Annex B item 11 of RMC 5-2021 asks.</summary>
public static class BirSignIn
{
    public const int MaxFailedSignIns = 5;

    public const int PasswordDays = 30;

    public const int MinimumLength = 8;

    /// <summary>PBKDF2-HMAC-SHA256 rounds, OWASP's figure for that function.</summary>
    public const int Iterations = 600_000;

    private const int SaltBytes = 16;

    private const int HashBytes = 32;

    /// <summary>How long a locked admin waits before signing in again, so a company whose admins are all locked still has a way in.</summary>
    public static readonly TimeSpan AdminLockout = TimeSpan.FromMinutes(30);

    /// <summary>Who is signed in to the open company, or null when nobody is or the company has no users with passwords.</summary>
    public static BirSignedInUser? Current { get; set; }

    public static List<BirUser> Users(CompanyData? data) => data?.Settings.Company.Philippines?.Cas?.Users ?? [];

    public static bool HasPassword(BirUser user) => user.Access is { PasswordHash.Length: > 0 };

    public static IEnumerable<BirUser> WithPasswords(CompanyData? data) => Users(data).Where(HasPassword);

    /// <summary>True when the company has to be signed in to: the Philippine pack is on and someone has a password.</summary>
    public static bool IsRequired(CompanyData? data) => BirPack.IsOn(data) && WithPasswords(data).Any();

    public static BirUser? Find(CompanyData? data, string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Users(data).FirstOrDefault(u => string.Equals(u.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The name changes and printouts carry: the signed-in user's when the company has users with passwords, otherwise the name set on this computer.</summary>
    public static string Who(CompanyData? data, string? nameOnThisComputer) =>
        IsRequired(data) && Current is { } signedIn ? signedIn.Name
        : nameOnThisComputer is { Length: > 0 } name ? name
        : Environment.UserName;

    /// <summary>The name every audit trail entry of a BIR company carries, or null outside one so the entry keeps the name on this computer.</summary>
    public static string? Stamp(CompanyData? data, string? nameOnThisComputer) => BirPack.IsOn(data) ? Who(data, nameOnThisComputer) : null;

    public static BirPasswordProblem PasswordProblem(string? password)
    {
        if (password == null || password.Length < MinimumLength)
            return BirPasswordProblem.TooShort;
        return password.Any(char.IsLetter) && password.Any(char.IsDigit) ? BirPasswordProblem.None : BirPasswordProblem.NeedsLettersAndNumbers;
    }

    /// <summary>Gives the user a new password, which an admin sets as a temporary one the user replaces at their next sign-in. It also lifts a lock.</summary>
    public static void SetPassword(BirUser user, string password, DateTime nowUtc, bool temporary) => Apply(user, Hash(password), nowUtc, temporary);

    /// <summary>Salts and hashes a password, which takes a noticeable moment by design, so the window calls it away from the screen's thread.</summary>
    public static BirPasswordHash Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
        return new BirPasswordHash(Convert.ToBase64String(salt), Convert.ToBase64String(hash), Iterations);
    }

    public static void Apply(BirUser user, BirPasswordHash hash, DateTime nowUtc, bool temporary)
    {
        BirUserAccess access = user.Access ??= new BirUserAccess();
        access.Salt = hash.Salt;
        access.PasswordHash = hash.Hash;
        access.Iterations = hash.Iterations;
        access.PasswordSetOn = nowUtc;
        access.MustChangePassword = temporary;
        access.FailedSignIns = 0;
        access.LockedOn = null;
    }

    public static bool Matches(BirUserAccess? access, string? password)
    {
        if (access is not { PasswordHash.Length: > 0, Iterations: > 0 } || string.IsNullOrEmpty(password))
            return false;
        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(access.Salt);
            expected = Convert.FromBase64String(access.PasswordHash);
        }
        catch (FormatException)
        {
            return false;
        }
        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, access.Iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public static bool IsLocked(BirUserAccess? access, DateTime nowUtc) =>
        access?.LockedOn is { } locked && !(access.IsAdmin && nowUtc >= locked + AdminLockout);

    /// <summary>True when the password was set by an admin or is 30 days old.</summary>
    public static bool PasswordDue(BirUserAccess access, DateTime nowUtc) =>
        access.MustChangePassword || nowUtc >= access.PasswordSetOn.AddDays(PasswordDays);

    public static int DaysOld(BirUserAccess access, DateTime nowUtc) => Math.Max(0, (int)(nowUtc - access.PasswordSetOn).TotalDays);

    /// <summary>Checks the password and starts a session on this computer, unless the user is locked or signed in on another computer and the person hasn't chosen to end that session.</summary>
    public static BirSignInResult SignIn(CompanyData data, string name, string password, string computer, DateTime nowUtc, bool endOtherSession = false)
    {
        if (Find(data, name) is not { Access: { PasswordHash.Length: > 0 } access } user)
            return new BirSignInResult(BirSignInOutcome.NoSuchUser);

        if (access.LockedOn != null)
        {
            if (IsLocked(access, nowUtc))
                return new BirSignInResult(BirSignInOutcome.LockedOut, user);
            access.LockedOn = null;
            access.FailedSignIns = 0;
        }

        if (!Matches(access, password))
        {
            access.FailedSignIns++;
            if (access.FailedSignIns < MaxFailedSignIns)
                return new BirSignInResult(BirSignInOutcome.WrongPassword, user, MaxFailedSignIns - access.FailedSignIns);
            access.LockedOn = nowUtc;
            return new BirSignInResult(BirSignInOutcome.LockedOut, user, JustLocked: true);
        }

        access.FailedSignIns = 0;
        // A session from this same computer is one that closed without signing out, because a second copy of Argo Books here can't open the file while the first has it.
        if (access.Session is { } other && !string.Equals(other.Computer, computer, StringComparison.OrdinalIgnoreCase) && !endOtherSession)
            return new BirSignInResult(BirSignInOutcome.SignedInElsewhere, user, OtherSession: other);

        BirSignedInUser signedIn = StartSession(user, computer, nowUtc);
        return new BirSignInResult(BirSignInOutcome.SignedIn, user, NeedsNewPassword: PasswordDue(access, nowUtc), SessionId: signedIn.SessionId);
    }

    /// <summary>Records the user as signed in on this computer, replacing any session they had.</summary>
    public static BirSignedInUser StartSession(BirUser user, string computer, DateTime nowUtc)
    {
        BirUserAccess access = user.Access ??= new BirUserAccess();
        var session = new BirSession { Id = Guid.NewGuid().ToString("N"), Computer = computer, Since = nowUtc };
        access.Session = session;
        access.LastSignedInOn = nowUtc;
        return new BirSignedInUser(user.Name, session.Id);
    }

    /// <summary>Replaces a user's password with one they chose, which must follow the rules and differ from the one it replaces.</summary>
    public static BirPasswordProblem ChangePassword(BirUser user, string newPassword, DateTime nowUtc)
    {
        BirPasswordProblem problem = PasswordProblem(newPassword);
        if (problem != BirPasswordProblem.None)
            return problem;
        if (Matches(user.Access, newPassword))
            return BirPasswordProblem.SameAsBefore;
        SetPassword(user, newPassword, nowUtc, temporary: false);
        return BirPasswordProblem.None;
    }

    /// <summary>Ends the session with this ID, returning false when no user holds it.</summary>
    public static bool SignOut(CompanyData? data, string sessionId)
    {
        foreach (BirUser user in Users(data))
        {
            if (user.Access?.Session?.Id == sessionId)
            {
                user.Access.Session = null;
                return true;
            }
        }
        return false;
    }

    /// <summary>True when the person here may add and change users: anyone before the first password is set, then only a signed-in admin.</summary>
    public static bool CanManage(CompanyData? data) =>
        !WithPasswords(data).Any() || (Current is { } signedIn && Find(data, signedIn.Name)?.Access?.IsAdmin == true);

    public static bool IsLastAdmin(CompanyData? data, BirUser user) =>
        user.Access?.IsAdmin == true && !WithPasswords(data).Any(u => u != user && u.Access!.IsAdmin);

    /// <summary>Part IV's note in the system description, on who uses the books and how they get in.</summary>
    public static string SystemDescriptionNote(BirCasRegistration cas) =>
        cas.Users.Any(HasPassword)
            ? "Each person signs in with their own user name and password after the company file's own password. An admin adds people, sets their role and first password, and removes them when they leave. Every record and printout carries the name of the person signed in."
            : "The company file opens only with its password. Each computer that opens it is set to the name of the person who uses it, and every record and printout carries that name.";

    /// <summary>Part VII's answer to Annex B item 11, on the system's security.</summary>
    public static (string Label, string Answer) SystemDescriptionAccess(BirCasRegistration cas) =>
        ("User access (Annex B item 11)", cas.Users.Any(HasPassword)
            ? $"One user name per person, with a password of at least {MinimumLength} characters mixing letters and numbers, kept only as a salted PBKDF2-SHA256 hash. " +
              $"A user name is signed in on one computer at a time. {MaxFailedSignIns} wrong passwords in a row lock it, a user's until an admin sets a new password and an admin's for {AdminLockout.TotalMinutes:0} minutes. " +
              $"Passwords are changed every {PasswordDays} days. Only admins add, change or remove users."
            : "The company file opens only with its password, and each computer is set to the name of the person who uses it.");
}
