using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A person on the Registration tab: their role, whether they are an admin, how their sign-in stands, and the admin's buttons.</summary>
public sealed class BirAccessRow(string name, string role, string access, string status, bool isWarning, IRelayCommand? edit, IRelayCommand? remove, string removeTip)
{
    public string RemoveTip { get; } = removeTip;
    public string Name { get; } = name;
    public string Role { get; } = role;
    public string Access { get; } = access;
    public string Status { get; } = status;
    public bool IsWarning { get; } = isWarning;
    public bool IsNormal => !IsWarning;
    public IRelayCommand? EditCommand { get; } = edit;
    public IRelayCommand? RemoveCommand { get; } = remove;
    public bool CanEdit => EditCommand != null;
    public bool CanRemove => RemoveCommand != null;
}

/// <summary>The people who use the books, each with their own password, which an admin manages on the Registration tab.</summary>
public partial class BirCasModalViewModel
{
    private BirUser? _editingUser;
    private bool _firstAdmin;

    private DateTime NowUtc => AsOf is { } asOf ? asOf.ToUniversalTime() : DateTime.UtcNow;

    private static bool IsMe(BirUser user) => string.Equals(user.Name, BirSignIn.Current?.Name, StringComparison.OrdinalIgnoreCase);

    public ObservableCollection<BirAccessRow> AccessRows { get; } = [];

    [ObservableProperty]
    private string _accessText = string.Empty;

    [ObservableProperty]
    private bool _canManageUsers;

    [ObservableProperty]
    private bool _canChangeOwnPassword;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoUsers))]
    private int _userCount;

    public bool HasNoUsers => UserCount == 0;

    private void FillAccess(CompanyData data, BirCasRegistration cas)
    {
        // The editor belongs to this window, so a window closed under it, as when the company closes, doesn't bring it back next time.
        if (!IsOpen)
            IsUserEditorOpen = false;

        DateTime now = NowUtc;
        bool anyPasswords = cas.Users.Any(BirSignIn.HasPassword);
        CanManageUsers = BirSignIn.CanManage(data);
        CanChangeOwnPassword = anyPasswords && BirSignIn.Find(data, BirSignIn.Current?.Name) is { } me && BirSignIn.HasPassword(me);

        AccessRows.Clear();
        bool onlyOnePassword = cas.Users.Count(BirSignIn.HasPassword) == 1;
        foreach (BirUser user in cas.Users)
        {
            BirUser chosen = user;
            (string status, bool warning) = StatusOf(user, now);
            string access = user.Access is { IsAdmin: true } && BirSignIn.HasPassword(user) ? "Admin".Translate()
                : BirSignIn.HasPassword(user) ? "User".Translate() : "No password".Translate();
            IRelayCommand? edit = CanManageUsers ? new RelayCommand(() => OpenUserEditor(chosen)) : null;
            // The only person with a password may remove themselves, which turns signing in off again.
            bool removable = onlyOnePassword || (!IsMe(user) && !BirSignIn.IsLastAdmin(data, user));
            IRelayCommand? remove = CanManageUsers && removable ? new AsyncRelayCommand(() => RemoveUserAsync(chosen)) : null;
            string removeTip = removable ? "Remove".Translate()
                : IsMe(user) ? "You can't remove yourself while others have passwords.".Translate()
                : "Make someone else an admin first.".Translate();
            AccessRows.Add(new BirAccessRow(user.Name, user.Role, access, status, warning, edit, remove, removeTip));
        }
        UserCount = AccessRows.Count;

        if (!anyPasswords)
        {
            AccessText = "Give each person their own password, and Argo Books asks them to sign in whenever this company opens, as Annex B item 11 asks. The first person with a password is the admin who adds the others.".Translate();
            return;
        }

        AccessText = "Each person signs in with their own password when this company opens. Passwords are changed every {0} days, and {1} wrong passwords in a row lock a user until an admin sets a new one.".TranslateFormat(
            BirSignIn.PasswordDays, BirSignIn.MaxFailedSignIns);
        if (!CanManageUsers)
            AccessText += " " + "Only an admin can add people or set their passwords.".Translate();
        ThisComputerText = BirSignIn.Current is { } signedIn
            ? "You are signed in as {0}, so your changes and printouts carry that name.".TranslateFormat(signedIn.Name)
            : "Nobody is signed in. Close the company and open it again to sign in.".Translate();
    }

    private (string Status, bool Warning) StatusOf(BirUser user, DateTime now)
    {
        if (user.Access is not { PasswordHash.Length: > 0 } access)
            return ("Can't sign in until an admin sets a password".Translate(), false);
        if (BirSignIn.IsLocked(access, now))
            return ("Locked after {0} wrong passwords".TranslateFormat(BirSignIn.MaxFailedSignIns), true);
        if (access.Session is { } session)
            return (session.Id == BirSignIn.Current?.SessionId ? "Signed in here".Translate() : "Signed in on {0}".TranslateFormat(session.Computer), false);
        if (access.MustChangePassword)
            return ("Chooses a password at the next sign-in".Translate(), false);
        if (BirSignIn.PasswordDue(access, now))
            return ("Password due for a change".Translate(), false);
        return ("Password set {0}".TranslateFormat(LongDate(access.PasswordSetOn.ToLocalTime())), false);
    }

    private async Task RemoveUserAsync(BirUser user)
    {
        if (App.ConfirmationDialog is not { } dialog)
            return;
        bool lastPassword = BirSignIn.HasPassword(user) && BirSignIn.WithPasswords(Data).Count() == 1;
        ConfirmationResult answer = await dialog.ShowAsync(new ConfirmationDialogOptions
        {
            Title = "Remove {0}?".TranslateFormat(user.Name),
            Message = lastPassword
                ? "{0} is the only person with a password, so nobody signs in after this. Changes and printouts carry the name set on each computer instead.".TranslateFormat(user.Name)
                : "{0} can no longer sign in. The records they made keep their name.".TranslateFormat(user.Name),
            PrimaryButtonText = "Remove".Translate(),
            CancelButtonText = "Cancel".Translate(),
            IsPrimaryDestructive = true
        });
        if (answer != ConfirmationResult.Primary)
            return;
        App.AuditBirUser(AuditAction.Deleted, user.Name, $"Remove user '{user.Name}'");
        Change("Removed {0}.".TranslateFormat(user.Name), ph =>
        {
            ph.Cas?.Users.Remove(user);
            if (IsMe(user))
                BirSignIn.Current = null;
        });
    }

    #region User editor

    [ObservableProperty]
    private bool _isUserEditorOpen;

    [ObservableProperty]
    private string _userEditorTitle = string.Empty;

    [ObservableProperty]
    private string _userEditorNote = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsUserFields))]
    private bool _isOwnPassword;

    public bool ShowsUserFields => !IsOwnPassword;

    [ObservableProperty]
    private string _editName = string.Empty;

    [ObservableProperty]
    private string _editRole = string.Empty;

    [ObservableProperty]
    private bool _editIsAdmin;

    [ObservableProperty]
    private bool _canEditAdmin = true;

    [ObservableProperty]
    private string _editPasswordLabel = string.Empty;

    [ObservableProperty]
    private string _editCurrentPassword = string.Empty;

    [ObservableProperty]
    private string _editPassword = string.Empty;

    [ObservableProperty]
    private string _editConfirm = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditNameError))]
    private string _editNameError = string.Empty;

    public bool HasEditNameError => EditNameError.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditPasswordError))]
    private string _editPasswordError = string.Empty;

    public bool HasEditPasswordError => EditPasswordError.Length > 0;

    [ObservableProperty]
    private bool _isSavingUser;

    public string PasswordRules => "At least {0} characters, with letters and numbers.".TranslateFormat(BirSignIn.MinimumLength);

    [RelayCommand]
    private void AddUser() => OpenUserEditor(null);

    private void OpenUserEditor(BirUser? user)
    {
        if (Data is not { } data || !BirSignIn.CanManage(data))
            return;
        _editingUser = user;
        _firstAdmin = !BirSignIn.WithPasswords(data).Any();
        bool hasPassword = user != null && BirSignIn.HasPassword(user);
        IsOwnPassword = false;
        EditName = user?.Name ?? string.Empty;
        EditRole = user?.Role ?? string.Empty;
        EditIsAdmin = _firstAdmin || user?.Access is { IsAdmin: true };
        CanEditAdmin = !_firstAdmin && !(user != null && BirSignIn.IsLastAdmin(data, user));
        UserEditorTitle = user == null ? "Add a person".Translate() : "Edit {0}".TranslateFormat(user.Name);
        EditPasswordLabel = hasPassword ? "New password".Translate() : "Password".Translate();
        UserEditorNote = _firstAdmin
            ? "This is your own password. Once it is saved, everyone signs in when this company opens, and you are the admin who adds the others.".Translate()
            : user != null && IsMe(user) ? "Leave the password empty to keep the one you have.".Translate()
            : hasPassword ? "Leave the password empty to keep theirs. A new one also unlocks them, and they choose their own at their next sign-in.".Translate()
            : "Give them a first password. They choose their own the first time they sign in.".Translate();
        ClearEditorTyping();
        IsUserEditorOpen = true;
    }

    [RelayCommand]
    private void ChangeOwnPassword()
    {
        if (BirSignIn.Find(Data, BirSignIn.Current?.Name) is not { } me || !BirSignIn.HasPassword(me))
            return;
        _editingUser = me;
        _firstAdmin = false;
        IsOwnPassword = true;
        UserEditorTitle = "Change your password".Translate();
        UserEditorNote = "Your new password lasts {0} days.".TranslateFormat(BirSignIn.PasswordDays);
        EditPasswordLabel = "New password".Translate();
        ClearEditorTyping();
        IsUserEditorOpen = true;
    }

    private void ClearEditorTyping()
    {
        EditCurrentPassword = string.Empty;
        EditPassword = string.Empty;
        EditConfirm = string.Empty;
        EditNameError = string.Empty;
        EditPasswordError = string.Empty;
        IsSavingUser = false;
    }

    private bool EditorHasTyping =>
        EditPassword.Length > 0 || EditConfirm.Length > 0 || EditCurrentPassword.Length > 0
        || (!IsOwnPassword && (EditName.Trim() != (_editingUser?.Name ?? string.Empty) || EditRole.Trim() != (_editingUser?.Role ?? string.Empty)
                               || EditIsAdmin != (_firstAdmin || _editingUser?.Access is { IsAdmin: true })));

    [RelayCommand]
    private async Task CloseUserEditorAsync()
    {
        if (IsSavingUser)
            return;
        if (EditorHasTyping && !await (_editingUser == null ? ConfirmDiscardNewAsync() : ConfirmDiscardEditsAsync()))
            return;
        ClearEditorTyping();
        IsUserEditorOpen = false;
    }

    [RelayCommand]
    private async Task SaveUserAsync()
    {
        if (Data is not { } data || IsSavingUser)
            return;
        EditNameError = string.Empty;
        EditPasswordError = string.Empty;
        if (IsOwnPassword)
        {
            await SaveOwnPasswordAsync();
            return;
        }

        string name = EditName.Trim();
        if (name.Length == 0)
        {
            EditNameError = "Type the person's name.".Translate();
            return;
        }
        if (BirSignIn.Users(data).Any(u => u != _editingUser && string.Equals(u.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            EditNameError = "Someone on the list already has that name.".Translate();
            return;
        }

        bool settingPassword = _editingUser == null || EditPassword.Length > 0 || EditConfirm.Length > 0;
        if (settingPassword && !PasswordIsValid(EditPassword, EditConfirm, _editingUser == null ? "Type a password for them.".Translate() : "Type the new password.".Translate()))
            return;

        string password = EditPassword;
        IsSavingUser = true;
        BirPasswordHash? hash = settingPassword ? await Task.Run(() => BirSignIn.Hash(password)) : null;
        IsSavingUser = false;

        BirUser? target = _editingUser;
        bool self = target != null && IsMe(target);
        bool firstAdmin = _firstAdmin;
        bool isAdmin = firstAdmin || EditIsAdmin;
        string role = EditRole.Trim();
        DateTime now = NowUtc;
        ClearEditorTyping();
        IsUserEditorOpen = false;

        AuditUserEdit(target, name, role, isAdmin, hash != null);
        Change(target == null ? "Added {0}.".TranslateFormat(name) : "Saved {0}.".TranslateFormat(name), ph =>
        {
            BirCasRegistration cas = ph.Cas ??= new BirCasRegistration();
            BirUser user = target ?? new BirUser();
            if (target == null)
                cas.Users.Add(user);
            user.Name = name;
            user.Role = role;
            if (hash != null)
                BirSignIn.Apply(user, hash, now, temporary: !(firstAdmin || self));
            if (isAdmin || user.Access != null)
                (user.Access ??= new BirUserAccess()).IsAdmin = isAdmin;
            if (self && BirSignIn.Current is { } current)
                BirSignIn.Current = current with { Name = name };
            // Whoever sets the first password is that first admin, and is signed in as them from here on.
            if (firstAdmin && hash != null)
                BirSignIn.Current = BirSignIn.StartSession(user, Environment.MachineName, now);
        });
    }

    /// <summary>Puts the admin's change to a user on the audit trail, field by field, with a password shown only as set.</summary>
    private static void AuditUserEdit(BirUser? target, string name, string role, bool isAdmin, bool password)
    {
        if (target == null)
        {
            App.AuditBirUser(AuditAction.Added, name, $"Add user '{name}'", new Dictionary<string, FieldChange>
            {
                ["Role"] = new() { NewValue = role }, ["Admin"] = new() { NewValue = isAdmin ? "Yes" : "No" }, ["Password"] = new() { NewValue = password ? "Set" : "None" }
            });
            return;
        }

        var changes = new Dictionary<string, FieldChange>();
        if (target.Name != name)
            changes["Name"] = new() { OldValue = target.Name, NewValue = name };
        if (target.Role != role)
            changes["Role"] = new() { OldValue = target.Role, NewValue = role };
        bool wasAdmin = target.Access?.IsAdmin == true;
        if (wasAdmin != isAdmin)
            changes["Admin"] = new() { OldValue = wasAdmin ? "Yes" : "No", NewValue = isAdmin ? "Yes" : "No" };
        if (password)
            changes["Password"] = new() { OldValue = target.Access?.LockedOn != null ? "Locked" : null, NewValue = "Set by an admin" };
        if (changes.Count > 0)
            App.AuditBirUser(AuditAction.Modified, name, $"Edit user '{name}'", changes);
    }

    private bool PasswordIsValid(string password, string confirm, string missing)
    {
        if (password.Length == 0)
        {
            EditPasswordError = missing;
            return false;
        }
        BirPasswordProblem problem = BirSignIn.PasswordProblem(password);
        if (problem != BirPasswordProblem.None)
        {
            EditPasswordError = BirSignInModalViewModel.ProblemText(problem);
            return false;
        }
        if (password != confirm)
        {
            EditPasswordError = "The two passwords don't match.".Translate();
            return false;
        }
        return true;
    }

    private async Task SaveOwnPasswordAsync()
    {
        if (_editingUser is not { } me)
            return;
        if (EditCurrentPassword.Length == 0)
        {
            EditPasswordError = "Type your current password.".Translate();
            return;
        }
        if (!PasswordIsValid(EditPassword, EditConfirm, "Type the new password.".Translate()))
            return;

        (string current, string password) = (EditCurrentPassword, EditPassword);
        IsSavingUser = true;
        (bool currentRight, bool same, BirPasswordHash? hash) = await Task.Run(() =>
            !BirSignIn.Matches(me.Access, current) ? (false, false, null)
            : BirSignIn.Matches(me.Access, password) ? (true, true, null)
            : (true, false, (BirPasswordHash?)BirSignIn.Hash(password)));
        IsSavingUser = false;
        if (!currentRight)
        {
            EditPasswordError = "Your current password is wrong.".Translate();
            return;
        }
        if (same || hash == null)
        {
            EditPasswordError = BirSignInModalViewModel.ProblemText(BirPasswordProblem.SameAsBefore);
            return;
        }

        DateTime now = NowUtc;
        ClearEditorTyping();
        IsUserEditorOpen = false;
        App.AuditBirUser(AuditAction.Modified, me.Name, $"Change password of '{me.Name}'", new Dictionary<string, FieldChange> { ["Password"] = new() { NewValue = "Changed" } }, me.Name);
        Change("Changed your password.".Translate(), _ => BirSignIn.Apply(me, hash, now, temporary: false));
    }

    #endregion
}
