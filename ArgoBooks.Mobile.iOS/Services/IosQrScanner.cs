using ArgoBooks.Mobile.UI.Platform;
using AVFoundation;
using CoreFoundation;
using UIKit;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>A full-screen camera view that reads the pairing QR code the computer shows.</summary>
public sealed class IosQrScanner : IQrScanner
{
    public async Task<QrResult> ScanAsync(CancellationToken ct = default)
    {
        if (!await Camera.EnsureAccessAsync())
            return new QrResult(QrOutcome.Unavailable, null);

        var done = new TaskCompletionSource<QrResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = await MainThread.RunAsync(() =>
        {
            if (AVCaptureDevice.GetDefaultDevice(AVMediaTypes.Video) is not { } device)
                return false;
            var controller = new ScannerController(device, done);
            controller.ModalPresentationStyle = UIModalPresentationStyle.FullScreen;
            ct.Register(() => MainThread.Run(() => controller.Finish(new QrResult(QrOutcome.Cancelled, null))));
            return Screens.Present(controller);
        });
        return shown ? await done.Task : new QrResult(QrOutcome.Unavailable, null);
    }

    private sealed class ScannerController(AVCaptureDevice device, TaskCompletionSource<QrResult> done) : UIViewController
    {
        private readonly AVCaptureSession _session = new();
        private readonly DispatchQueue _sessionQueue = new("com.argorobots.argobooks.qr");
        private AVCaptureVideoPreviewLayer? _preview;
        private MetadataReader? _reader;

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            View!.BackgroundColor = UIColor.Black;

            var input = AVCaptureDeviceInput.FromDevice(device, out var error);
            var output = new AVCaptureMetadataOutput();
            if (input is null || error is not null || !_session.CanAddInput(input) || !_session.CanAddOutput(output))
            {
                Finish(new QrResult(QrOutcome.Unavailable, null));
                return;
            }
            _session.AddInput(input);
            _session.AddOutput(output);
            _reader = new MetadataReader(text => Finish(new QrResult(QrOutcome.Scanned, text)));
            output.SetDelegate(_reader, DispatchQueue.MainQueue);
            output.MetadataObjectTypes = AVMetadataObjectType.QRCode;

            _preview = new AVCaptureVideoPreviewLayer(_session) { VideoGravity = AVLayerVideoGravity.ResizeAspectFill };
            View.Layer.AddSublayer(_preview);

            var hint = new UILabel
            {
                Text = "Point the camera at the code on your computer",
                TextColor = UIColor.White,
                TextAlignment = UITextAlignment.Center,
                Lines = 0,
                Font = UIFont.PreferredBody,
                TranslatesAutoresizingMaskIntoConstraints = false,
            };
            var cancel = UIButton.FromType(UIButtonType.System);
            cancel.SetTitle("Cancel", UIControlState.Normal);
            cancel.SetTitleColor(UIColor.White, UIControlState.Normal);
            cancel.TitleLabel!.Font = UIFont.PreferredHeadline;
            cancel.TranslatesAutoresizingMaskIntoConstraints = false;
            cancel.TouchUpInside += (_, _) => Finish(new QrResult(QrOutcome.Cancelled, null));
            View.AddSubviews(hint, cancel);
            var guide = View.SafeAreaLayoutGuide;
            NSLayoutConstraint.ActivateConstraints(
            [
                hint.LeadingAnchor.ConstraintEqualTo(guide.LeadingAnchor, 24),
                hint.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor, -24),
                hint.TopAnchor.ConstraintEqualTo(guide.TopAnchor, 24),
                cancel.CenterXAnchor.ConstraintEqualTo(guide.CenterXAnchor),
                cancel.BottomAnchor.ConstraintEqualTo(guide.BottomAnchor, -24),
            ]);
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();
            if (_preview is not null)
                _preview.Frame = View!.Bounds;
        }

        public override void ViewWillAppear(bool animated)
        {
            base.ViewWillAppear(animated);
            // Starting the camera takes a moment and would hold up the screen, so it runs on its own queue.
            _sessionQueue.DispatchAsync(_session.StartRunning);
        }

        public override void ViewWillDisappear(bool animated)
        {
            base.ViewWillDisappear(animated);
            _sessionQueue.DispatchAsync(_session.StopRunning);
        }

        public void Finish(QrResult result)
        {
            if (!done.TrySetResult(result))
                return;
            if (result.Outcome == QrOutcome.Scanned)
                new UINotificationFeedbackGenerator().NotificationOccurred(UINotificationFeedbackType.Success);
            if (PresentingViewController is not null)
                DismissViewController(true, null);
        }
    }

    private sealed class MetadataReader(Action<string> found) : AVCaptureMetadataOutputObjectsDelegate
    {
        public override void DidOutputMetadataObjects(AVCaptureMetadataOutput captureOutput, AVMetadataObject[] metadataObjects, AVCaptureConnection connection)
        {
            var text = metadataObjects.OfType<AVMetadataMachineReadableCodeObject>().Select(o => o.StringValue).FirstOrDefault(s => !string.IsNullOrEmpty(s));
            if (text is not null)
                found(text);
        }
    }
}

/// <summary>Asks for the camera the first time, and reports whether the app may use it.</summary>
public static class Camera
{
    public static async Task<bool> EnsureAccessAsync()
    {
        return AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Video) switch
        {
            AVAuthorizationStatus.Authorized => true,
            AVAuthorizationStatus.NotDetermined => await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Video),
            _ => false,
        };
    }
}
