using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public enum BirSignInStep
{
    SignIn,
    OtherSession,
    NewPassword
}

/// <summary>The sign-in a company with BIR users asks for as it opens: each person's own name and password, a new password when one is due, and a way past a session left open on another computer.</summary>
public partial class BirSignInModalViewModel : ViewModelBase
{
    private CompanyData? _data;
    private string _companyName = string.Empty;
    private BirSignInResult? _pending;
    private bool _changed;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSignIn), nameof(ShowsOtherSession), nameof(ShowsNewPassword), nameof(StepIcon))]
    private BirSignInStep _step;

    public bool ShowsSignIn => Step == BirSignInStep.SignIn;

    public bool ShowsOtherSession => Step == BirSignInStep.OtherSession;

    public bool ShowsNewPassword => Step == BirSignInStep.NewPassword;

    public string StepIcon => Step switch
    {
        BirSignInStep.NewPassword => Icons.Key,
        BirSignInStep.OtherSession => Icons.Warning,
        _ => Icons.Lock
    };

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private string _detail = string.Empty;

    [ObservableProperty]
    private string _filePath = string.Empty;

    public ObservableCollection<string> UserNames { get; } = [];

    [ObservableProperty]
    private string? _selectedUser;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _newPassword = string.Empty;

    [ObservableProperty]
    private string _confirmPassword = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordVisibilityIcon))]
    private bool _isPasswordVisible;

    public string PasswordVisibilityIcon => IsPasswordVisible ? Icons.EyeOff : Icons.Eye;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    public bool HasError => ErrorMessage.Length > 0;

    [ObservableProperty]
    private bool _isBusy;

    public string Rules => "At least {0} characters, with letters and numbers.".TranslateFormat(BirSignIn.MinimumLength);

    /// <summary>The name of this computer, which another computer sees while this session lasts.</summary>
    public string Computer { get; set; } = Environment.MachineName;

    /// <summary>The moment the sign-in counts as now, in UTC.</summary>
    public DateTime? NowUtc { get; set; }

    private DateTime Now => NowUtc ?? DateTime.UtcNow;

    /// <summary>Raised when the password box should take the keyboard.</summary>
    public event EventHandler? FocusPasswordRequested;

    public void Open(CompanyData data, string companyName, string? filePath)
    {
        _data = data;
        _companyName = companyName;
        _pending = null;
        _changed = false;
        FilePath = filePath ?? string.Empty;
        UserNames.Clear();
        foreach (BirUser user in BirSignIn.WithPasswords(data))
            UserNames.Add(user.Name);
        string? onThisComputer = App.SettingsService?.GlobalSettings.BirUserName;
        SelectedUser = UserNames.FirstOrDefault(n => string.Equals(n, onThisComputer, StringComparison.OrdinalIgnoreCase))
                       ?? (UserNames.Count == 1 ? UserNames[0] : null);
        ClearTyping();
        ShowSignIn();
        IsOpen = true;
        FocusPasswordRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Closes the sign-in without closing the company, as when the company has already closed under it.</summary>
    public void Dismiss()
    {
        ClearTyping();
        _pending = null;
        _data = null;
        IsOpen = false;
    }

    public static string ProblemText(BirPasswordProblem problem) => problem switch
    {
        BirPasswordProblem.TooShort => "Use at least {0} characters.".TranslateFormat(BirSignIn.MinimumLength),
        BirPasswordProblem.NeedsLettersAndNumbers => "Use both letters and numbers.".Translate(),
        BirPasswordProblem.SameAsBefore => "Choose a password different from the one you have now.".Translate(),
        _ => string.Empty
    };

    private void ShowSignIn()
    {
        Step = BirSignInStep.SignIn;
        Title = "Sign in".Translate();
        Message = "{0} keeps its BIR books in Argo Books. Sign in with your own name and password.".TranslateFormat(_companyName);
        Detail = string.Empty;
    }

    private void ShowOtherSession(BirUser user, BirSession session)
    {
        Step = BirSignInStep.OtherSession;
        ErrorMessage = string.Empty;
        Title = "Already signed in".Translate();
        Message = "{0} has been signed in on {1} since {2}.".TranslateFormat(user.Name, session.Computer,
            session.Since.ToLocalTime().ToString("d MMMM yyyy, h:mm tt", CultureInfo.InvariantCulture));
        Detail = "Each person can be signed in on one computer at a time. If Argo Books is still open there, sign out there first. If it closed without signing out, end that session and sign in here.".Translate();
    }

    private void ShowNewPassword(BirUser user)
    {
        Step = BirSignInStep.NewPassword;
        ErrorMessage = string.Empty;
        Title = "Choose a new password".Translate();
        Message = user.Access is { MustChangePassword: true }
            ? "{0}, an admin set your password. Choose your own before you start.".TranslateFormat(user.Name)
            : "{0}, your password is {1} days old. BIR asks for a new one every {2} days.".TranslateFormat(user.Name, BirSignIn.DaysOld(user.Access!, Now), BirSignIn.PasswordDays);
        Detail = string.Empty;
        FocusPasswordRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ClearTyping()
    {
        Password = string.Empty;
        NewPassword = string.Empty;
        ConfirmPassword = string.Empty;
        ErrorMessage = string.Empty;
        IsPasswordVisible = false;
        IsBusy = false;
    }

    private void ShowError(string message)
    {
        ErrorMessage = message;
        FocusPasswordRequested?.Invoke(this, EventArgs.Empty);
    }

    private static string LockedText(BirUser user) =>
        user.Access is { IsAdmin: true, LockedOn: { } locked }
            ? "{0} is locked after {1} wrong passwords. Try again after {2}, or ask another admin to set a new password.".TranslateFormat(
                user.Name, BirSignIn.MaxFailedSignIns, (locked + BirSignIn.AdminLockout).ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture))
            : "{0} is locked after {1} wrong passwords. Ask an admin to set a new password.".TranslateFormat(user.Name, BirSignIn.MaxFailedSignIns);

    [RelayCommand]
    private Task SignInAsync() => TryAsync(endOtherSession: false);

    [RelayCommand]
    private Task EndOtherSessionAsync() => TryAsync(endOtherSession: true);

    private async Task TryAsync(bool endOtherSession)
    {
        if (_data is not { } data || IsBusy)
            return;
        if (string.IsNullOrEmpty(SelectedUser))
        {
            ShowError("Choose your name.".Translate());
            return;
        }
        if (string.IsNullOrEmpty(Password))
        {
            ShowError("Type your password.".Translate());
            return;
        }

        (string name, string password, string computer, DateTime now) = (SelectedUser, Password, Computer, Now);
        ErrorMessage = string.Empty;
        IsBusy = true;
        BirSignInResult result = await Task.Run(() => BirSignIn.SignIn(data, name, password, computer, now, endOtherSession));
        IsBusy = false;
        if (result.Outcome != BirSignInOutcome.NoSuchUser)
            _changed = true;

        switch (result.Outcome)
        {
            case BirSignInOutcome.NoSuchUser:
                ShowError("Choose your name.".Translate());
                break;
            case BirSignInOutcome.WrongPassword:
                ShowSignIn();
                Password = string.Empty;
                ShowError(result.TriesLeft == 1
                    ? "That password is wrong. One more wrong try locks {0}.".TranslateFormat(name)
                    : "That password is wrong. {0} more tries before {1} is locked.".TranslateFormat(result.TriesLeft, name));
                await App.SaveBirSignInAsync();
                break;
            case BirSignInOutcome.LockedOut:
                ShowSignIn();
                Password = string.Empty;
                ShowError(LockedText(result.User!));
                if (result.JustLocked)
                    App.AuditBirUser(AuditAction.Modified, name, $"Lock user '{name}' after {BirSignIn.MaxFailedSignIns} wrong passwords", by: "Argo Books");
                await App.SaveBirSignInAsync();
                break;
            case BirSignInOutcome.SignedInElsewhere:
                ShowOtherSession(result.User!, result.OtherSession!);
                break;
            default:
                if (result.NeedsNewPassword)
                {
                    _pending = result;
                    Password = string.Empty;
                    ShowNewPassword(result.User!);
                }
                else
                {
                    await FinishAsync(result);
                }
                break;
        }
    }

    [RelayCommand]
    private async Task SaveNewPasswordAsync()
    {
        if (_pending is not { User: { } user } pending || IsBusy)
            return;
        BirPasswordProblem problem = BirSignIn.PasswordProblem(NewPassword);
        if (problem != BirPasswordProblem.None)
        {
            ShowError(ProblemText(problem));
            return;
        }
        if (NewPassword != ConfirmPassword)
        {
            ShowError("The two passwords don't match.".Translate());
            return;
        }

        (string password, DateTime now) = (NewPassword, Now);
        ErrorMessage = string.Empty;
        IsBusy = true;
        problem = await Task.Run(() => BirSignIn.ChangePassword(user, password, now));
        IsBusy = false;
        if (problem != BirPasswordProblem.None)
        {
            ShowError(ProblemText(problem));
            return;
        }
        await FinishAsync(pending);
    }

    private async Task FinishAsync(BirSignInResult result)
    {
        BirSignIn.Current = new BirSignedInUser(result.User!.Name, result.SessionId!);
        ClearTyping();
        _pending = null;
        _data = null;
        IsOpen = false;
        await App.SaveBirSignInAsync();
    }

    [RelayCommand]
    private void Back()
    {
        Password = string.Empty;
        ErrorMessage = string.Empty;
        ShowSignIn();
        FocusPasswordRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void TogglePasswordVisibility() => IsPasswordVisible = !IsPasswordVisible;

    /// <summary>Closes the company, since it can't be used without signing in.</summary>
    [RelayCommand]
    private async Task CancelAsync()
    {
        if (IsBusy)
            return;
        if (_pending?.SessionId is { } sessionId)
            BirSignIn.SignOut(_data, sessionId);
        bool save = _changed;
        Dismiss();
        await App.CloseAfterBirSignInCancelledAsync(save);
    }
}
