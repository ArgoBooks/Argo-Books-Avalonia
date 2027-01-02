using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Features.Onboarding;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Onboarding;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class OnboardingViewModelTests
{
    [Fact]
    public void StepsThroughTheScreensThenOpensPairing()
    {
        var opened = new List<string>();
        var model = new OnboardingViewModel(opened.Add);

        Assert.Equal("Next", model.NextText);
        model.NextCommand.Execute(null);
        model.NextCommand.Execute(null);
        Assert.True(model.IsLast);
        Assert.Equal("Pair with your computer", model.NextText);
        Assert.Equal([false, false, true], model.Dots);

        model.NextCommand.Execute(null);
        Assert.Equal([MoreRoutes.Pair], opened);
    }

    [Fact]
    public void BackGoesToTheScreenBeforeUntilTheFirst()
    {
        var model = new OnboardingViewModel(_ => { }) { Index = 1 };
        Assert.True(model.OnBackRequested());
        Assert.Equal(0, model.Index);
        Assert.False(model.OnBackRequested());
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class PairingViewModelTests
{
    private readonly FakeBooksHub _hub = new();
    private readonly FakeQrScanner _scanner = new();

    private PairingViewModel Model() => new(_hub, _scanner, new FakeAppInfo());

    [Fact]
    public void KeepsOnlyTheCodesLettersAndNumbers()
    {
        var model = Model();
        model.EnterCodeCommand.Execute(null);

        model.Code = "k7m-x 3";

        Assert.Equal("K7MX3", model.Code);
        Assert.Equal(["K", "7", "M", "X", "3", "", "", ""], model.Cells.Select(c => c.Text));
        Assert.True(model.Cells[5].IsActive);
        Assert.False(model.CanSubmit);
    }

    [Fact]
    public void PairsAsSoonAsTheLastLetterIsTyped()
    {
        _hub.NextPairingOutcome = PairingOutcome.Ok("Maple Bakery");
        var model = Model();
        model.EnterCodeCommand.Execute(null);

        model.Code = "K7MX3QPA";

        Assert.True(model.IsDone);
        Assert.Equal("Maple Bakery", model.CompanyName);
    }

    [Fact]
    public void ShowsTheEnginesWordsAndKeepsTheCodeWhenItDoesntMatch()
    {
        _hub.NextPairingOutcome = PairingOutcome.Fail("That code doesn't match one on your computer, or it has expired.");
        var model = Model();
        model.EnterCodeCommand.Execute(null);

        model.Code = "K7MX3QPA";

        Assert.True(model.IsCode);
        Assert.Equal("K7MX3QPA", model.Code);
        Assert.Equal("That code doesn't match one on your computer, or it has expired.", model.Message);
    }

    [Fact]
    public async Task PairsFromAScannedCode()
    {
        _scanner.NextResult = new QrResult(QrOutcome.Scanned, "argobooks://pair?t=abc");
        var model = Model();

        await model.ScanCommand.ExecuteAsync(null);

        Assert.True(model.IsDone);
        Assert.Single(_hub.Companies);
    }

    [Fact]
    public async Task StaysPutWithoutAMessageWhenTheScanIsClosed()
    {
        _scanner.NextResult = new QrResult(QrOutcome.Cancelled, null);
        var model = Model();

        await model.ScanCommand.ExecuteAsync(null);

        Assert.True(model.IsScan);
        Assert.Null(model.Message);
    }

    [Fact]
    public async Task MovesToTypingWhenThePhoneCantScan()
    {
        _scanner.NextResult = new QrResult(QrOutcome.Unavailable, null);
        var model = Model();

        await model.ScanCommand.ExecuteAsync(null);

        Assert.True(model.IsCode);
        Assert.Equal(PairingViewModel.ScanUnavailableText, model.Message);
    }

    [Fact]
    public void OpensOnTypingWhenAskedAndBackReturnsToScanning()
    {
        var model = Model();
        model.OnNavigatedTo(RouteRequest.Parse(MoreRoutes.PairWithCode));
        Assert.True(model.IsCode);

        Assert.True(model.OnBackRequested());
        Assert.True(model.IsScan);
        Assert.False(model.OnBackRequested());
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class LockViewModelTests
{
    private readonly FakeBiometricUnlock _biometrics = new();
    private int _unlocks;

    private LockViewModel Model() => new(_biometrics, () => _unlocks++);

    [Fact]
    public async Task UnlocksWithTheFingerprint()
    {
        await Model().PromptAsync();
        Assert.Equal(1, _unlocks);
    }

    [Fact]
    public async Task StaysLockedQuietlyWhenTheUserCloses()
    {
        _biometrics.NextOutcome = UnlockOutcome.Cancelled;
        var model = Model();
        await model.PromptAsync();

        Assert.Equal(0, _unlocks);
        Assert.Null(model.Message);
    }

    [Fact]
    public async Task AsksToWaitAfterTooManyTries()
    {
        _biometrics.NextOutcome = UnlockOutcome.LockedOut;
        var model = Model();
        await model.UnlockCommand.ExecuteAsync(null);

        Assert.Equal(0, _unlocks);
        Assert.Equal(LockViewModel.LockedOutText, model.Message);
    }

    [Fact]
    public async Task OpensAPhoneWithNoScreenLock()
    {
        _biometrics.NextOutcome = UnlockOutcome.NotAvailable;
        await Model().PromptAsync();
        Assert.Equal(1, _unlocks);
    }

    [Fact]
    public void OffersThePinWithoutAFingerprint()
    {
        Assert.Equal("Unlock with your fingerprint", Model().UnlockText);
        _biometrics.Availability = BiometricAvailability.NotEnrolled;
        Assert.Equal("Unlock with your phone's PIN", Model().UnlockText);
    }

    [Fact]
    public void NamesFaceIdTouchIdOrThePasscodeOnAnIphone()
    {
        _biometrics.Kind = UnlockKind.FaceId;
        Assert.Equal("Unlock with Face ID", Model().UnlockText);
        _biometrics.Kind = UnlockKind.TouchId;
        Assert.Equal("Unlock with Touch ID", Model().UnlockText);
        _biometrics.Kind = UnlockKind.Passcode;
        Assert.Equal("Unlock with your passcode", Model().UnlockText);
    }
}
