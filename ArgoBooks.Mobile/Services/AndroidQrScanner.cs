using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Gms.Extensions;
using ArgoBooks.Mobile.UI.Platform;
using Xamarin.Google.MLKit.Vision.Barcode.Common;
using Xamarin.Google.MLKit.Vision.CodeScanner;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;

namespace ArgoBooks.Mobile.Services;

/// <summary>Google's ready-made code scanner, limited to QR codes because pairing only shows those.</summary>
public sealed class AndroidQrScanner : IQrScanner
{
    public async Task<QrResult> ScanAsync(CancellationToken ct = default)
    {
        var activity = MauiPlatform.CurrentActivity;
        if (activity is null)
            return new QrResult(QrOutcome.Unavailable, null);

        var options = new GmsBarcodeScannerOptions.Builder()
            .SetBarcodeFormats(Barcode.FormatQrCode)
            .AllowManualInput()
            .Build();
        var scanner = GmsBarcodeScanning.GetClient(activity, options);

        try
        {
            var barcode = await scanner.StartScan().AsAsync<Barcode>();
            return barcode?.RawValue is { Length: > 0 } text
                ? new QrResult(QrOutcome.Scanned, text)
                : new QrResult(QrOutcome.Cancelled, null);
        }
        catch (OperationCanceledException)
        {
            return new QrResult(QrOutcome.Cancelled, null);
        }
        catch (Java.Lang.Exception)
        {
            // Play services or its scanning module is missing, or the camera was refused.
            return new QrResult(QrOutcome.Unavailable, null);
        }
    }
}
