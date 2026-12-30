using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Features.Onboarding;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>The settings page: app lock, theme, hide amounts, photos on mobile data, AI receipt reading this month, about, privacy and removing the phone.</summary>
public sealed partial class SettingsViewModel : BooksViewModel
{
    public static string NoScreenLockText => "Set a screen lock on this phone first, then turn this on.".Translate();
    public static string LockedOutText => "Too many tries. Wait a moment, then try again.".Translate();

    private readonly PhoneSettings _settings;
    private readonly IPreferences _preferences;
    private readonly IBiometricUnlock _biometrics;
    private readonly ISecureStore _secureStore;
    private readonly IClock _clock;
    private readonly DisplaySettings _display;
    private readonly IReadAllowance _allowance;
    private bool _readingDisplay;

    public SettingsViewModel(IBooksHub? hub = null, IPreferences? preferences = null, IBiometricUnlock? biometrics = null,
        ISecureStore? secureStore = null, IClock? clock = null, DisplaySettings? display = null, IAppInfo? appInfo = null,
        IReadAllowance? allowance = null)
        : base(hub)
    {
        _preferences = preferences ?? MobileApp.Preferences;
        _settings = new PhoneSettings(_preferences);
        _biometrics = biometrics ?? MobileApp.Biometrics;
        _secureStore = secureStore ?? MobileApp.SecureStore;
        _clock = clock ?? MobileApp.Clock;
        _display = display ?? DisplaySettings.Current;
        _allowance = allowance ?? new PhoneReadAllowance(_secureStore);
        var info = appInfo ?? MobileApp.AppInfo;
        VersionText = "Version {0} ({1})".TranslateFormat(info.VersionName, info.BuildNumber);
        ThemeChoices = ["System".Translate(), "Light".Translate(), "Dark".Translate()];

        LockEnabled = _settings.LockEnabled;
        LockAfterSeconds = _settings.LockAfterSeconds;
        PhotosOnMobileData = _settings.SendPhotosOnMobileData;
        ReadDisplay();
        _display.Changed += OnDisplayChanged;
        UpdateCompany();
        _ = LoadScanUsageAsync();
    }

    public IReadOnlyList<string> ThemeChoices { get; }

    public string VersionText { get; }

    public string LockSubtitle => UnlockWords.SettingSubtitle(_biometrics);

    public Geometry LockIcon => UnlockWords.Icon(_biometrics);

    [ObservableProperty]
    public partial bool LockEnabled { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LockAfterText))]
    public partial int LockAfterSeconds { get; private set; }

    public string LockAfterText => PhoneSettings.LockAfterText(LockAfterSeconds);

    /// <summary>Plain words when the lock couldn't be changed, such as no screen lock on the phone.</summary>
    [ObservableProperty]
    public partial string? LockMessage { get; private set; }

    [ObservableProperty]
    public partial bool IsChangingLock { get; private set; }

    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    [ObservableProperty]
    public partial bool HideAmounts { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhotosOnMobileDataText))]
    public partial bool PhotosOnMobileData { get; private set; }

    public string PhotosOnMobileDataText => PhotosOnMobileData ? "On: photos send right away".Translate() : "Off: photos wait for Wi-Fi".Translate();

    [ObservableProperty]
    public partial bool ScanUsageKnown { get; private set; }

    /// <summary>"3 of 10 used this month".</summary>
    [ObservableProperty]
    public partial string ScanUsedText { get; private set; } = string.Empty;

    /// <summary>"Resets 1 Jan".</summary>
    [ObservableProperty]
    public partial string ScanResetText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial double ScanFraction { get; private set; }

    [ObservableProperty]
    public partial bool HasCompany { get; private set; }

    [ObservableProperty]
    public partial string RemoveSubtitle { get; private set; } = string.Empty;

    public override void OnClosed()
    {
        _display.Changed -= OnDisplayChanged;
        base.OnClosed();
    }

    /// <summary>Asks for the phone's own lock first, so only the phone's owner can turn the lock on or off.</summary>
    [RelayCommand]
    private async Task ToggleLockAsync()
    {
        if (IsChangingLock)
            return;
        IsChangingLock = true;
        LockMessage = null;
        try
        {
            var turningOn = !LockEnabled;
            UnlockOutcome outcome;
            using (AppLock.Current?.Suspend())
                outcome = await _biometrics.AuthenticateAsync(turningOn ? "Turn on app lock".Translate() : "Turn off app lock".Translate(), UnlockWords.PromptSubtitle(_biometrics));
            switch (outcome)
            {
                case UnlockOutcome.Unlocked:
                    SetLockEnabled(turningOn);
                    break;
                case UnlockOutcome.NotAvailable when turningOn:
                    LockMessage = NoScreenLockText;
                    break;
                case UnlockOutcome.NotAvailable:
                    SetLockEnabled(false);
                    break;
                case UnlockOutcome.LockedOut:
                    LockMessage = LockedOutText;
                    break;
            }
        }
        finally
        {
            IsChangingLock = false;
        }
    }

    [RelayCommand]
    private async Task ChooseLockAfterAsync()
    {
        if (!LockEnabled)
            return;
        var choices = PhoneSettings.LockAfterChoices;
        var current = Math.Max(0, IndexOf(choices, LockAfterSeconds));
        var picked = await ChoiceSheet.PickIndexAsync("Lock after".Translate(), choices.Select(PhoneSettings.LockAfterText).ToList(), current);
        if (picked is { } index && index >= 0 && index < choices.Count)
            SetLockAfter(choices[index]);
    }

    public void SetLockAfter(int seconds)
    {
        _settings.LockAfterSeconds = seconds;
        LockAfterSeconds = _settings.LockAfterSeconds;
    }

    [RelayCommand]
    private void ToggleHideAmounts() => _display.HideAmounts = !_display.HideAmounts;

    public string LanguageText => PhoneLanguage.Chosen(_preferences) is { } iso ? PhoneLanguage.NativeName(iso) : "Phone language".Translate();

    [RelayCommand]
    private async Task ChooseLanguageAsync()
    {
        var codes = PhoneLanguage.Available;
        var names = new List<string> { "Phone language".Translate() };
        names.AddRange(codes.Select(PhoneLanguage.NativeName));
        var chosen = PhoneLanguage.Chosen(_preferences);
        var current = chosen is null ? 0 : codes.ToList().IndexOf(chosen) + 1;
        var picked = await ChoiceSheet.PickIndexAsync("Language".Translate(), names, current);
        if (picked is not { } index || index < 0 || index > codes.Count || index == current)
            return;
        PhoneLanguage.Choose(_preferences, index == 0 ? null : codes[index - 1]);
        OnPropertyChanged(nameof(LanguageText));
        if (MobileApp.HasPlatform)
            MobileApp.Snackbars.Show("Some screens change language the next time you open the app.".Translate());
    }

    [RelayCommand]
    private void TogglePhotosOnMobileData()
    {
        _settings.SendPhotosOnMobileData = !PhotosOnMobileData;
        PhotosOnMobileData = _settings.SendPhotosOnMobileData;
        // Photos held back on mobile data can go as soon as they are allowed.
        if (PhotosOnMobileData && MobileApp.HasPlatform && MobileApp.Connectivity.IsOnline)
            MobileApp.Hub?.OnConnectivityChanged(true);
    }

    [RelayCommand]
    private void Open(string route) => MobileApp.Navigator.Open(route);

    [RelayCommand]
    private async Task RemovePhoneAsync()
    {
        if (Hub is { } hub && Books is { } books)
            await CompanyRemoval.ConfirmAndRemoveAsync(hub, books);
    }

    protected override void OnBooksChanged() => UpdateCompany();

    partial void OnThemeIndexChanged(int value)
    {
        if (!_readingDisplay)
            _display.Theme = (ThemePreference)Math.Clamp(value, 0, 2);
    }

    /// <summary>Reads this month's AI receipt reads the way the scan screen counts them, off the page's first layout; a plan with no limit shows no meter.</summary>
    public async Task LoadScanUsageAsync()
    {
        int? remaining;
        try
        {
            remaining = await _allowance.RemainingAsync(Snapshot);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine($"Reading the receipt count: {ex.Message}");
            return;
        }

        if (remaining is not { } left)
        {
            ScanUsageKnown = false;
            return;
        }
        var limit = Math.Max(1, ScanQuota.FreeMonthlyLimit);
        var used = Math.Clamp(limit - left, 0, limit);
        var today = DateOnly.FromDateTime(_clock.Now.LocalDateTime);
        var resets = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        ScanUsedText = "{0} of {1} used this month".TranslateFormat(used, limit);
        ScanResetText = "Resets {0}".TranslateFormat(DateText.Short(resets, today));
        ScanFraction = Math.Clamp((double)used / limit, 0, 1);
        ScanUsageKnown = true;
    }

    private void SetLockEnabled(bool on)
    {
        _settings.LockEnabled = on;
        LockEnabled = on;
        if (on)
            AppLock.Current?.RecordUnlocked();
    }

    private void UpdateCompany()
    {
        HasCompany = Books is not null;
        RemoveSubtitle = Books is null ? string.Empty : "Removes {0} and its books from this phone".TranslateFormat(CompanyName);
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => UiThread.Post(ReadDisplay);

    private void ReadDisplay()
    {
        _readingDisplay = true;
        try
        {
            ThemeIndex = (int)_display.Theme;
            HideAmounts = _display.HideAmounts;
        }
        finally
        {
            _readingDisplay = false;
        }
    }

    private static int IndexOf(IReadOnlyList<int> list, int value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
                return i;
        }
        return -1;
    }
}
