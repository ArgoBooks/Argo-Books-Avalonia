using System.Security.Cryptography;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services.Philippines;

/// <summary>Tests that turn the Singapore and Philippines switch run one at a time, because every test in the run reads it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class BirUsersReleaseSwitchCollection
{
    public const string Name = "BirUsersReleaseSwitch";
}

/// <summary>The BIR users' passwords, lockout, 30-day change, one session per person and the name the audit trail carries.</summary>
[Collection(BirUsersReleaseSwitchCollection.Name)]
public class BirSignInTests : IDisposable
{
    private const string Here = "STUDIO-PC";
    private const string Elsewhere = "FRONT-DESK";
    private static readonly DateTime Now = new(2027, 1, 4, 1, 0, 0, DateTimeKind.Utc);

    private readonly bool _ready = SgPhRelease.Ready;
    private readonly BirSignedInUser? _current = BirSignIn.Current;

    public BirSignInTests()
    {
        SgPhRelease.Ready = true;
        BirSignIn.Current = null;
    }

    public void Dispose()
    {
        SgPhRelease.Ready = _ready;
        BirSignIn.Current = _current;
    }

    private static CompanyData Company(params BirUser[] users)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Philippines";
        data.Settings.Company.Philippines = new CompanyPhilippines { Cas = new BirCasRegistration { Users = [.. users] } };
        return data;
    }

    private static BirUser User(string name, string? password, bool admin = false, bool temporary = false, DateTime? setOn = null)
    {
        var user = new BirUser { Name = name, Role = "Bookkeeper" };
        if (password != null)
        {
            BirSignIn.SetPassword(user, password, setOn ?? Now, temporary);
            user.Access!.IsAdmin = admin;
        }
        return user;
    }

    [Fact]
    public void Password_IsKeptOnlyAsASaltedHash()
    {
        BirUser a = User("Maria Santos", "Studio2027");
        BirUser b = User("Jun Dela Cruz", "Studio2027");

        string json = JsonSerializer.Serialize(a);
        Assert.DoesNotContain("Studio2027", json);
        Assert.Equal(BirSignIn.Iterations, a.Access!.Iterations);
        Assert.Equal(32, Convert.FromBase64String(a.Access.PasswordHash).Length);
        Assert.NotEqual(a.Access.Salt, b.Access!.Salt);
        Assert.NotEqual(a.Access.PasswordHash, b.Access.PasswordHash);
    }

    [Fact]
    public void Matches_AcceptsOnlyTheRightPassword()
    {
        BirUser user = User("Maria Santos", "Studio2027");

        Assert.True(BirSignIn.Matches(user.Access, "Studio2027"));
        Assert.False(BirSignIn.Matches(user.Access, "studio2027"));
        Assert.False(BirSignIn.Matches(user.Access, ""));
        Assert.False(BirSignIn.Matches(null, "Studio2027"));
    }

    [Fact]
    public void Matches_UsesTheRoundsStoredWithTheHash()
    {
        BirUser user = User("Maria Santos", null);
        byte[] salt = new byte[16];
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2("Studio2027", salt, 1000, HashAlgorithmName.SHA256, 32);
        BirSignIn.Apply(user, new BirPasswordHash(Convert.ToBase64String(salt), Convert.ToBase64String(hash), 1000), Now, temporary: false);

        Assert.True(BirSignIn.Matches(user.Access, "Studio2027"));
    }

    [Theory]
    [InlineData("short1", BirPasswordProblem.TooShort)]
    [InlineData("lettersonly", BirPasswordProblem.NeedsLettersAndNumbers)]
    [InlineData("12345678", BirPasswordProblem.NeedsLettersAndNumbers)]
    [InlineData("Studio2027", BirPasswordProblem.None)]
    public void PasswordProblem_AsksForEightLettersAndNumbers(string password, BirPasswordProblem expected) =>
        Assert.Equal(expected, BirSignIn.PasswordProblem(password));

    [Fact]
    public void SignIn_WithTheRightPassword_StartsASession()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));

        BirSignInResult result = BirSignIn.SignIn(data, "maria santos", "Studio2027", Here, Now);

        Assert.Equal(BirSignInOutcome.SignedIn, result.Outcome);
        Assert.False(result.NeedsNewPassword);
        BirSession session = Assert.IsType<BirSession>(result.User!.Access!.Session);
        Assert.Equal(result.SessionId, session.Id);
        Assert.Equal(Here, session.Computer);
        Assert.Equal(Now, result.User.Access.LastSignedInOn);
    }

    [Fact]
    public void SignIn_LocksTheUserAfterFiveWrongPasswords()
    {
        CompanyData data = Company(User("Jun Dela Cruz", "Books2027"));

        for (int i = 1; i < BirSignIn.MaxFailedSignIns; i++)
        {
            BirSignInResult wrong = BirSignIn.SignIn(data, "Jun Dela Cruz", "guess" + i, Here, Now);
            Assert.Equal(BirSignInOutcome.WrongPassword, wrong.Outcome);
            Assert.Equal(BirSignIn.MaxFailedSignIns - i, wrong.TriesLeft);
        }
        BirSignInResult fifth = BirSignIn.SignIn(data, "Jun Dela Cruz", "guess5", Here, Now);
        BirSignInResult rightButLocked = BirSignIn.SignIn(data, "Jun Dela Cruz", "Books2027", Here, Now.AddDays(1));

        Assert.Equal(BirSignInOutcome.LockedOut, fifth.Outcome);
        Assert.Equal(BirSignInOutcome.LockedOut, rightButLocked.Outcome);
        Assert.Null(rightButLocked.User!.Access!.Session);
    }

    [Fact]
    public void SignIn_RightPasswordResetsTheCount()
    {
        CompanyData data = Company(User("Jun Dela Cruz", "Books2027"));
        BirSignIn.SignIn(data, "Jun Dela Cruz", "guess1", Here, Now);
        BirSignIn.SignIn(data, "Jun Dela Cruz", "guess2", Here, Now);

        BirSignInResult result = BirSignIn.SignIn(data, "Jun Dela Cruz", "Books2027", Here, Now);

        Assert.Equal(BirSignInOutcome.SignedIn, result.Outcome);
        Assert.Equal(0, result.User!.Access!.FailedSignIns);
    }

    [Fact]
    public void NewPasswordFromAnAdmin_UnlocksTheUser()
    {
        BirUser jun = User("Jun Dela Cruz", "Books2027");
        CompanyData data = Company(jun);
        for (int i = 0; i < BirSignIn.MaxFailedSignIns; i++)
            BirSignIn.SignIn(data, "Jun Dela Cruz", "guess" + i, Here, Now);

        BirSignIn.SetPassword(jun, "Reset2027", Now, temporary: true);
        BirSignInResult result = BirSignIn.SignIn(data, "Jun Dela Cruz", "Reset2027", Here, Now);

        Assert.Equal(BirSignInOutcome.SignedIn, result.Outcome);
        Assert.True(result.NeedsNewPassword);
    }

    [Fact]
    public void LockedAdmin_CanSignInAgainAfterThirtyMinutes()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        for (int i = 0; i < BirSignIn.MaxFailedSignIns; i++)
            BirSignIn.SignIn(data, "Maria Santos", "guess" + i, Here, Now);

        BirSignInResult tooSoon = BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Here, Now.AddMinutes(29));
        BirSignInResult later = BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Here, Now + BirSignIn.AdminLockout);

        Assert.Equal(BirSignInOutcome.LockedOut, tooSoon.Outcome);
        Assert.Equal(BirSignInOutcome.SignedIn, later.Outcome);
        Assert.Null(later.User!.Access!.LockedOn);
    }

    [Fact]
    public void Password_IsDueAfterThirtyDays()
    {
        CompanyData data = Company(User("Jun Dela Cruz", "Books2027", setOn: Now.AddDays(-BirSignIn.PasswordDays)));
        CompanyData fresh = Company(User("Jun Dela Cruz", "Books2027", setOn: Now.AddDays(-BirSignIn.PasswordDays + 1)));

        Assert.True(BirSignIn.SignIn(data, "Jun Dela Cruz", "Books2027", Here, Now).NeedsNewPassword);
        Assert.False(BirSignIn.SignIn(fresh, "Jun Dela Cruz", "Books2027", Here, Now).NeedsNewPassword);
    }

    [Fact]
    public void PasswordSetByAnAdmin_IsChangedAtTheFirstSignIn()
    {
        CompanyData data = Company(User("Jun Dela Cruz", "Temp2027", temporary: true));

        Assert.True(BirSignIn.SignIn(data, "Jun Dela Cruz", "Temp2027", Here, Now).NeedsNewPassword);
    }

    [Fact]
    public void ChangePassword_RefusesTheSamePasswordAndStartsThirtyNewDays()
    {
        BirUser jun = User("Jun Dela Cruz", "Books2027", temporary: true, setOn: Now.AddDays(-40));
        DateTime later = Now.AddHours(1);

        Assert.Equal(BirPasswordProblem.SameAsBefore, BirSignIn.ChangePassword(jun, "Books2027", later));
        Assert.Equal(BirPasswordProblem.TooShort, BirSignIn.ChangePassword(jun, "new1", later));
        Assert.Equal(BirPasswordProblem.None, BirSignIn.ChangePassword(jun, "Fresh2027", later));
        Assert.False(BirSignIn.PasswordDue(jun.Access!, later));
        Assert.False(jun.Access!.MustChangePassword);
        Assert.True(BirSignIn.Matches(jun.Access, "Fresh2027"));
    }

    [Fact]
    public void SignIn_IsRefusedWhileSignedInOnAnotherComputer()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Elsewhere, Now);

        BirSignInResult result = BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Here, Now);

        Assert.Equal(BirSignInOutcome.SignedInElsewhere, result.Outcome);
        Assert.Equal(Elsewhere, result.OtherSession!.Computer);
        Assert.Equal(Elsewhere, result.User!.Access!.Session!.Computer);
    }

    [Fact]
    public void SignIn_WrongPasswordNeverRevealsTheOtherSession()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Elsewhere, Now);

        BirSignInResult result = BirSignIn.SignIn(data, "Maria Santos", "guess", Here, Now);

        Assert.Equal(BirSignInOutcome.WrongPassword, result.Outcome);
        Assert.Null(result.OtherSession);
    }

    [Fact]
    public void SignIn_CanEndTheOtherComputersSession()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        string first = BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Elsewhere, Now).SessionId!;

        BirSignInResult result = BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Here, Now, endOtherSession: true);

        Assert.Equal(BirSignInOutcome.SignedIn, result.Outcome);
        Assert.Equal(Here, result.User!.Access!.Session!.Computer);
        Assert.False(BirSignIn.SignOut(data, first));
    }

    [Fact]
    public void SignIn_ReplacesASessionLeftOpenOnThisComputer()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        string first = BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Here, Now).SessionId!;

        BirSignInResult result = BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Here.ToLowerInvariant(), Now.AddHours(2));

        Assert.Equal(BirSignInOutcome.SignedIn, result.Outcome);
        Assert.NotEqual(first, result.SessionId);
    }

    [Fact]
    public void SignOut_ClearsTheSession()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        BirSignInResult result = BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Here, Now);

        Assert.True(BirSignIn.SignOut(data, result.SessionId!));
        Assert.Null(result.User!.Access!.Session);
        Assert.Equal(BirSignInOutcome.SignedIn, BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Elsewhere, Now).Outcome);
    }

    [Fact]
    public void Who_IsTheSignedInUserWhenThereAreUsers()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true), User("Jun Dela Cruz", "Books2027"));
        BirSignIn.Current = new BirSignedInUser("Jun Dela Cruz", "s1");

        Assert.Equal("Jun Dela Cruz", BirSignIn.Who(data, "Front desk"));
        Assert.Equal("Jun Dela Cruz", BirSignIn.Stamp(data, "Front desk"));
    }

    [Fact]
    public void Who_IsThisComputersNameWithoutPasswords()
    {
        CompanyData data = Company(User("Maria Santos", null), User("Jun Dela Cruz", null));
        BirSignIn.Current = new BirSignedInUser("Jun Dela Cruz", "s1");

        Assert.False(BirSignIn.IsRequired(data));
        Assert.Equal("Front desk", BirSignIn.Who(data, "Front desk"));
        Assert.Equal("Front desk", BirSignIn.Stamp(data, "Front desk"));
    }

    [Fact]
    public void Voids_AreRemovalsOnlyForBirInvoicesAndExpenses()
    {
        var log = new EventLogService { VoidsAreDeletions = () => true };
        Assert.Equal(AuditAction.Deleted, log.RecordFromAction(new DelegateAction("Void invoice SI-000146", () => { }, () => { })).Action);
        Assert.Equal(AuditAction.Deleted, log.RecordFromAction(new DelegateAction("Void expense MPD-202612", () => { }, () => { })).Action);
        Assert.Equal(AuditAction.Modified, log.RecordFromAction(new DelegateAction("Void pay run PR-2027-01", () => { }, () => { })).Action);

        log.VoidsAreDeletions = () => false;
        Assert.Equal(AuditAction.Modified, log.RecordFromAction(new DelegateAction("Void invoice INV-1", () => { }, () => { })).Action);
    }

    [Fact]
    public void AuditTrail_CarriesTheSignedInUser()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        var log = new EventLogService { Author = () => BirSignIn.Stamp(data, "Front desk") };
        BirSignIn.Current = new BirSignedInUser("Maria Santos", "s1");

        AuditEvent signedIn = log.RecordEvent(new DelegateAction("Add", () => { }, () => { }), "Added invoice", AuditAction.Added);
        SgPhRelease.Ready = false;
        AuditEvent switchOff = log.RecordEvent(new DelegateAction("Add", () => { }, () => { }), "Added invoice", AuditAction.Added);

        Assert.Equal("Maria Santos", signedIn.By);
        Assert.Null(switchOff.By);
    }

    [Fact]
    public void SwitchOff_MeansNoSignIn()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        Assert.True(BirSignIn.IsRequired(data));

        SgPhRelease.Ready = false;
        BirSignIn.Current = new BirSignedInUser("Maria Santos", "s1");

        Assert.False(BirSignIn.IsRequired(data));
        Assert.Equal("Front desk", BirSignIn.Who(data, "Front desk"));
    }

    [Fact]
    public void OtherCountries_NeverSignIn()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        data.Settings.Company.Country = "Singapore";

        Assert.False(BirSignIn.IsRequired(data));
        Assert.False(BirSignIn.IsRequired(new CompanyData()));
    }

    [Fact]
    public void CanManage_IsAnyoneBeforeTheFirstPasswordThenOnlyAnAdmin()
    {
        BirUser maria = User("Maria Santos", null);
        CompanyData data = Company(maria, User("Jun Dela Cruz", null));
        Assert.True(BirSignIn.CanManage(data));

        BirSignIn.SetPassword(maria, "Studio2027", Now, temporary: false);
        maria.Access!.IsAdmin = true;
        Assert.False(BirSignIn.CanManage(data));

        BirSignIn.Current = new BirSignedInUser("Jun Dela Cruz", "s1");
        Assert.False(BirSignIn.CanManage(data));

        BirSignIn.Current = new BirSignedInUser("Maria Santos", "s2");
        Assert.True(BirSignIn.CanManage(data));
        Assert.True(BirSignIn.IsLastAdmin(data, maria));
    }

    [Fact]
    public void Access_IsSavedAndReloadedWithTheCompany()
    {
        CompanyData data = Company(User("Maria Santos", "Studio2027", admin: true));
        BirSignIn.SignIn(data, "Maria Santos", "Studio2027", Here, Now);

        string json = JsonSerializer.Serialize(data.Settings.Company.Philippines);
        CompanyPhilippines back = JsonSerializer.Deserialize<CompanyPhilippines>(json)!;
        BirUserAccess access = back.Cas!.Users[0].Access!;

        Assert.True(access.IsAdmin);
        Assert.Equal(Here, access.Session!.Computer);
        Assert.Equal(Now, access.PasswordSetOn);
        Assert.True(BirSignIn.Matches(access, "Studio2027"));
    }

    [Fact]
    public void SystemDescription_AnswersAnnexBItem11()
    {
        var withPasswords = new BirCasRegistration { Users = [User("Maria Santos", "Studio2027", admin: true)] };
        var without = new BirCasRegistration { Users = [User("Maria Santos", null)] };

        (string label, string answer) = BirSignIn.SystemDescriptionAccess(withPasswords);
        Assert.Contains("item 11", label);
        Assert.Contains("30 days", answer);
        Assert.Contains("5 wrong passwords", answer);
        Assert.Contains("one computer at a time", answer);
        Assert.DoesNotContain("PBKDF2", BirSignIn.SystemDescriptionAccess(without).Answer);
    }
}
