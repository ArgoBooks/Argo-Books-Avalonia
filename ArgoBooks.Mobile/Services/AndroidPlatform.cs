using Android.Content;
using Android.Provider;
using ArgoBooks.Mobile.UI.Platform;

namespace ArgoBooks.Mobile.Services;

/// <summary>Builds the Android versions of every phone service the UI asks for.</summary>
public static class AndroidPlatform
{
    public static AndroidDocumentScanner? DocumentScanner { get; private set; }

    public static SharedFileInbox? SharedFiles { get; private set; }

    public static AndroidFilePicker? FilePicker { get; private set; }

    public static PlatformServices Create(Context context)
    {
        var storage = new AndroidAppStorage();
        var preferences = new AndroidPreferences();
        DocumentScanner = new AndroidDocumentScanner(storage, preferences);
        SharedFiles = new SharedFileInbox(storage.DataPath,
            () => MainApplication.Current?.AvaloniaStarted == true,
            message => Android.Util.Log.Warn("ArgoBooks", message));
        FilePicker = new AndroidFilePicker(storage, SharedFiles);
        return new PlatformServices
        {
            DocumentScanner = DocumentScanner,
            QrScanner = new AndroidQrScanner(),
            Biometrics = new AndroidBiometricUnlock(),
            SecureStore = new MauiSecureStore(),
            Preferences = preferences,
            Connectivity = new AndroidConnectivity(),
            Haptics = new AndroidHaptics(),
            Launcher = new AndroidLauncher(),
            FilePicker = FilePicker,
            SharedFiles = SharedFiles,
            AppInfo = new AndroidAppInfo(context, preferences),
            Storage = storage,
            // Turning animations off in developer options or accessibility sets this scale to zero.
            AnimationsEnabled = Settings.Global.GetFloat(context.ContentResolver, Settings.Global.AnimatorDurationScale, 1f) > 0f,
        };
    }
}
