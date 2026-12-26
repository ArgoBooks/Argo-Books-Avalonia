using ArgoBooks.Mobile.UI.Platform;
using Foundation;
using PdfKit;
using UIKit;
using VisionKit;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>Apple's document scanner (VisionKit): it finds the page edges, crops, straightens and cleans each page.</summary>
public sealed class IosDocumentScanner(IAppStorage storage) : IDocumentScanner
{
    private const string CannotRunMessage = "This iPhone can't run the scanner. You can still import a photo.";
    private const string NoCameraMessage = "Argo Books can't use the camera. Allow it in Settings, or import a photo for now.";
    private const string SaveFailedMessage = "The scan couldn't be saved on this iPhone. Check there's free space, then try again.";

    private TaskCompletionSource<ScanResult>? _pending;

    // UIKit holds its delegates weakly, so the open screen's delegate is kept here until it closes.
    private NSObject? _delegate;

    public bool IsAvailable => VNDocumentCameraViewController.Supported || UIImagePickerController.IsSourceTypeAvailable(UIImagePickerControllerSourceType.Camera);

    public async Task<ScanResult> ScanAsync(ScanOptions options, CancellationToken ct = default)
    {
        if (_pending is not null)
            return new ScanResult(ScanOutcome.Failed, [], Message: "The scanner is already open.");
        if (!IsAvailable)
            return new ScanResult(ScanOutcome.Unavailable, [], Message: CannotRunMessage);
        if (!await Camera.EnsureAccessAsync())
            return new ScanResult(ScanOutcome.Unavailable, [], Message: NoCameraMessage);

        var pending = new TaskCompletionSource<ScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = pending;
        try
        {
            var shown = await MainThread.RunAsync(() =>
            {
                UIViewController controller;
                if (VNDocumentCameraViewController.Supported)
                {
                    var scanner = new VNDocumentCameraViewController();
                    var callbacks = new ScannerDelegate(this, options, pending);
                    _delegate = callbacks;
                    scanner.Delegate = callbacks;
                    controller = scanner;
                }
                else
                {
                    // Without the document scanner the camera still takes a plain photo, which the AI reads just the same.
                    var camera = new UIImagePickerController { SourceType = UIImagePickerControllerSourceType.Camera };
                    var callbacks = new PhotoDelegate(this, pending);
                    _delegate = callbacks;
                    camera.Delegate = callbacks;
                    controller = camera;
                }
                controller.ModalPresentationStyle = UIModalPresentationStyle.FullScreen;
                ct.Register(() => MainThread.Run(() =>
                {
                    if (pending.TrySetResult(ScanResult.Cancelled))
                        controller.DismissViewController(true, null);
                }));
                return Screens.Present(controller);
            });
            return shown ? await pending.Task : new ScanResult(ScanOutcome.Unavailable, []);
        }
        finally
        {
            _pending = null;
            _delegate = null;
        }
    }

    // The scanner runs inside the app, so a scan never finishes while the app is closed and there is nothing to recover.
    public IReadOnlyList<ScanResult> TakeRecoveredScans() => [];

    private ScanResult Save(IReadOnlyList<UIImage> pages, bool wantPdf)
    {
        if (pages.Count == 0)
            return ScanResult.Cancelled;
        try
        {
            var folder = IncomingFileRules.NewBatchFolder(storage.DataPath, "scans");
            var files = new List<string>();
            foreach (var page in pages)
            {
                var path = Path.Combine(folder, $"page-{files.Count + 1}.jpg");
                if (!IosIncomingFiles.SaveJpeg(page, path, 0.85f))
                    throw new IOException("A scanned page could not be written.");
                files.Add(path);
            }

            string? pdf = null;
            if (wantPdf)
            {
                using var document = new PdfDocument();
                foreach (var page in pages)
                {
                    if (new PdfPage(page) is { } pdfPage)
                        document.InsertPage(pdfPage, document.PageCount);
                }
                pdf = Path.Combine(folder, "scan.pdf");
                if (!document.Write(pdf))
                    pdf = null;
            }
            return new ScanResult(ScanOutcome.Scanned, files, pdf);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"A scan could not be saved: {ex.Message}");
            return new ScanResult(ScanOutcome.Failed, [], Message: SaveFailedMessage);
        }
    }

    private void Finish(UIViewController controller, TaskCompletionSource<ScanResult> pending, Func<ScanResult> result)
    {
        controller.DismissViewController(true, null);
        if (pending.Task.IsCompleted)
            return;
        // Writing large pages takes a moment, so it happens off the main thread once the scanner is closing.
        Task.Run(() => pending.TrySetResult(result()));
    }

    private sealed class ScannerDelegate(IosDocumentScanner owner, ScanOptions options, TaskCompletionSource<ScanResult> pending)
        : VNDocumentCameraViewControllerDelegate
    {
        public override void DidFinish(VNDocumentCameraViewController controller, VNDocumentCameraScan scan)
        {
            // Every page the person scanned is kept rather than cut off at the page limit, as on Android.
            var pages = new List<UIImage>();
            for (nuint i = 0; i < scan.PageCount; i++)
                pages.Add(scan.GetImage(i));
            owner.Finish(controller, pending, () => owner.Save(pages, options.WantPdf));
        }

        public override void DidCancel(VNDocumentCameraViewController controller)
        {
            controller.DismissViewController(true, null);
            pending.TrySetResult(ScanResult.Cancelled);
        }

        public override void DidFail(VNDocumentCameraViewController controller, NSError error)
        {
            Log.Warn($"The scanner stopped: {error.LocalizedDescription}");
            controller.DismissViewController(true, null);
            pending.TrySetResult(new ScanResult(ScanOutcome.Unavailable, [], Message: CannotRunMessage));
        }
    }

    private sealed class PhotoDelegate(IosDocumentScanner owner, TaskCompletionSource<ScanResult> pending) : UIImagePickerControllerDelegate
    {
        public override void FinishedPickingMedia(UIImagePickerController picker, NSDictionary info)
        {
            var photo = info[UIImagePickerController.OriginalImage] as UIImage;
            owner.Finish(picker, pending, () => photo is null ? ScanResult.Cancelled : owner.Save([photo], wantPdf: false));
        }

        public override void Canceled(UIImagePickerController picker)
        {
            picker.DismissViewController(true, null);
            pending.TrySetResult(ScanResult.Cancelled);
        }
    }
}
