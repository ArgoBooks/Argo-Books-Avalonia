using ArgoBooks.Shared.Mobile;

namespace ArgoBooks.Mobile.UI.Platform;

/// <summary>Everything the phone itself provides, handed to <see cref="MobileApp.UsePlatform"/> once at start.</summary>
public sealed class PlatformServices
{
    public required IDocumentScanner DocumentScanner { get; init; }
    public required IQrScanner QrScanner { get; init; }
    public required IBiometricUnlock Biometrics { get; init; }
    public required ISecureStore SecureStore { get; init; }
    public required IPreferences Preferences { get; init; }
    public required IConnectivity Connectivity { get; init; }
    public required IHaptics Haptics { get; init; }
    public required IExternalLauncher Launcher { get; init; }
    public required IFilePicker FilePicker { get; init; }
    public required ISharedFileInbox SharedFiles { get; init; }
    public required IAppInfo AppInfo { get; init; }
    public required IAppStorage Storage { get; init; }

    /// <summary>False when the phone asks for reduced motion, which turns page and sheet animations off.</summary>
    public bool AnimationsEnabled { get; init; } = true;
}
