using System;
using Android.App;
using Android.Content;
using Android.Service.QuickSettings;

namespace ArgoBooks.Mobile;

/// <summary>The "Scan receipt" tile in Quick Settings, which opens the app straight on the scanner.</summary>
[Service(
    Name = "com.argorobots.argobooks.ScanTileService",
    Label = "@string/tile_scan",
    Icon = "@drawable/ic_tile_scan",
    Permission = "android.permission.BIND_QUICK_SETTINGS_TILE",
    Exported = true)]
[IntentFilter(new[] { "android.service.quicksettings.action.QS_TILE" })]
[MetaData("android.service.quicksettings.TOGGLEABLE_TILE", Value = "false")]
public class ScanTileService : TileService
{
    public override void OnStartListening()
    {
        base.OnStartListening();
        if (QsTile is { } tile)
        {
            tile.State = TileState.Inactive;
            tile.UpdateTile();
        }
    }

    public override void OnClick()
    {
        base.OnClick();
        // A locked phone asks for the PIN or fingerprint first, so the books never open over the lock screen.
        if (IsLocked)
            UnlockAndRun(new Java.Lang.Runnable(OpenScanner));
        else
            OpenScanner();
    }

    private void OpenScanner()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
            StartActivityAndCollapse(AppLinks.PendingIntent(this, AppLinks.Scan, 100));
        else
#pragma warning disable CA1422
            StartActivityAndCollapse(AppLinks.Intent(this, AppLinks.Scan));
#pragma warning restore CA1422
    }
}
