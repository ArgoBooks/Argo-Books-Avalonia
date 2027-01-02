using ArgoBooks.Mobile.UI.Platform;
using UIKit;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>Builds the iPhone versions of every phone service the UI asks for.</summary>
public static class IosPlatform
{
    public static SharedFileInbox? SharedFiles { get; private set; }

    public static PlatformServices Create()
    {
        var storage = new IosAppStorage();
        var preferences = new IosPreferences();
        var secureStore = new KeychainSecureStore();
        // iOS keeps keychain items after the app is deleted, so a fresh install clears what an earlier one left behind.
        if (storage.IsFreshInstall)
            secureStore.RemoveAll();
        SharedFiles = new SharedFileInbox(storage.DataPath, () => Avalonia.Application.Current is not null, Log.Warn);
        return new PlatformServices
        {
            DocumentScanner = new IosDocumentScanner(storage),
            QrScanner = new IosQrScanner(),
            Biometrics = new IosBiometricUnlock(),
            SecureStore = secureStore,
            Preferences = preferences,
            Connectivity = new IosConnectivity(),
            Haptics = new IosHaptics(),
            Launcher = new IosLauncher(),
            FilePicker = new IosFilePicker(storage),
            SharedFiles = SharedFiles,
            AppInfo = new IosAppInfo(storage),
            Storage = storage,
            AnimationsEnabled = !UIAccessibility.IsReduceMotionEnabled,
        };
    }
}
