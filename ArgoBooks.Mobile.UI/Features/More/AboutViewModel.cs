using ArgoBooks.Mobile.UI.Features.Onboarding;
using ArgoBooks.Mobile.UI.Platform;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>The About and Privacy pages: the app's version and links to the website.</summary>
public sealed partial class AboutViewModel
{
    private readonly IExternalLauncher? _launcher;
    private readonly IBiometricUnlock? _biometrics;

    public AboutViewModel(IAppInfo? appInfo = null, IExternalLauncher? launcher = null, IBiometricUnlock? biometrics = null)
    {
        var info = appInfo ?? MobileApp.AppInfo;
        _launcher = launcher;
        _biometrics = biometrics;
        VersionText = "Version {0} ({1})".TranslateFormat(info.VersionName, info.BuildNumber);
    }

    public string VersionText { get; }

    public string PhoneLockNote => UnlockWords.PrivacyNote(_biometrics ?? MobileApp.Biometrics);

    public string CopyrightText => $"\u00a9 {MobileApp.Clock.Now.Year} Argo Robots";

    [RelayCommand]
    private async Task OpenUrlAsync(string url) => await (_launcher ?? MobileApp.Launcher).OpenUrlAsync(url);
}
