using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;

namespace ArgoBooks.Mobile.UI.Features.Onboarding;

/// <summary>The renderer's screens for onboarding, pairing and the lock screen.</summary>
internal static class OnboardingScreens
{
    // The engine's own words for a code that doesn't match, copied because the engine keeps them internal.
    internal const string CodeNotMatchedText = "That code doesn't match one on your computer, or it has expired. Check it, or make a new one on your computer.";

    internal static void Register()
    {
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            ScreenCatalog.Register($"onboarding-{i + 1}", ctx => ctx.Page(new OnboardingPage(new OnboardingViewModel(_ => { }) { Index = index })),
                $"Onboarding screen {i + 1} of 3");
        }

        ScreenCatalog.Register("pair-scan", ctx => ctx.Page(new PairingPage(new PairingViewModel(ctx.Hub, ctx.QrScanner))),
            "Pairing: scan the QR code on the computer, with the steps to show it");

        ScreenCatalog.Register("pair-scan-unavailable", ctx =>
        {
            ctx.QrScanner.NextResult = new QrResult(QrOutcome.Unavailable, null);
            var model = new PairingViewModel(ctx.Hub, ctx.QrScanner);
            model.ScanCommand.Execute(null);
            return ctx.Page(new PairingPage(model));
        }, "The camera can't scan, so pairing moves to typing the code");

        ScreenCatalog.Register("pair-code", ctx =>
        {
            var model = new PairingViewModel(ctx.Hub, ctx.QrScanner);
            model.EnterCodeCommand.Execute(null);
            return ctx.Page(new PairingPage(model));
        }, "Pairing: typing the code instead, empty");

        ScreenCatalog.Register("pair-code-filled", ctx =>
        {
            var model = new PairingViewModel(ctx.Hub, ctx.QrScanner);
            model.EnterCodeCommand.Execute(null);
            model.Code = "K7MX3Q";
            return ctx.Page(new PairingPage(model));
        }, "Pairing: six of the eight letters and numbers typed");

        ScreenCatalog.Register("pair-code-message", ctx =>
        {
            ctx.Hub.NextPairingOutcome = PairingOutcome.Fail(CodeNotMatchedText);
            var model = new PairingViewModel(ctx.Hub, ctx.QrScanner);
            model.EnterCodeCommand.Execute(null);
            model.Code = "K7MX3QPA";
            return ctx.Page(new PairingPage(model));
        }, "Pairing: the typed code didn't match one on the computer");

        ScreenCatalog.Register("pair-working", ctx =>
        {
            var model = new PairingViewModel(new WaitingHub(ctx.Hub), ctx.QrScanner);
            model.EnterCodeCommand.Execute(null);
            model.Code = "K7MX3QPA";
            return ctx.Page(new PairingPage(model));
        }, "Pairing: waiting for the computer to answer");

        ScreenCatalog.Register("pair-success", ctx =>
        {
            ctx.Hub.NextPairingOutcome = PairingOutcome.Ok("Sample Company");
            var model = new PairingViewModel(ctx.Hub, ctx.QrScanner);
            model.EnterCodeCommand.Execute(null);
            model.Code = "K7MX3QPA";
            return ctx.Page(new PairingPage(model));
        }, "Pairing done: the books are on their way");

        ScreenCatalog.Register("lock", ctx =>
        {
            ctx.Biometrics.NextOutcome = UnlockOutcome.Cancelled;
            return ctx.Shell(Routes.Home, nav => nav.Lock());
        }, "The lock screen over the books, waiting for a fingerprint");

        ScreenCatalog.Register("lock-pin", ctx =>
        {
            ctx.Biometrics.NextOutcome = UnlockOutcome.Cancelled;
            ctx.Biometrics.Availability = BiometricAvailability.NotEnrolled;
            return ctx.Shell(Routes.Home, nav => nav.Lock());
        }, "The lock screen on a phone with no fingerprint set up");

        ScreenCatalog.Register("lock-locked-out", ctx =>
        {
            ctx.Biometrics.NextOutcome = UnlockOutcome.LockedOut;
            var model = new LockViewModel(ctx.Biometrics, () => { });
            model.PromptAsync().GetAwaiter().GetResult();
            ctx.Biometrics.NextOutcome = UnlockOutcome.Cancelled;
            return ctx.Page(new LockPage(model));
        }, "The lock screen after too many tries");
    }

    /// <summary>A hub whose pairing never answers, to show the waiting state.</summary>
    private sealed class WaitingHub(IBooksHub inner) : IBooksHub
    {
        public IReadOnlyList<IBooks> Companies => inner.Companies;
        public IBooks? Current => inner.Current;
        public bool IsInitialized => inner.IsInitialized;

        public event EventHandler? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }

        public Task InitializeAsync(CancellationToken ct = default) => inner.InitializeAsync(ct);
        public Task SwitchToAsync(string companyUid, CancellationToken ct = default) => inner.SwitchToAsync(companyUid, ct);
        public Task<PairingOutcome> PairFromQrAsync(string qrPayload, string deviceLabel, CancellationToken ct = default) => new TaskCompletionSource<PairingOutcome>().Task;
        public Task<PairingOutcome> PairFromCodeAsync(string code, string deviceLabel, CancellationToken ct = default) => new TaskCompletionSource<PairingOutcome>().Task;
        public Task UnpairAsync(string companyUid, CancellationToken ct = default) => inner.UnpairAsync(companyUid, ct);
        public void OnForegrounded() => inner.OnForegrounded();
        public void OnBackgrounded() => inner.OnBackgrounded();
        public void OnConnectivityChanged(bool online) => inner.OnConnectivityChanged(online);
    }
}
