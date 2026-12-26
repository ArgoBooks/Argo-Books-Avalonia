using ArgoBooks.Mobile.UI.Features.SampleBooks;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Onboarding;

public enum PairingStage { Scan, Code, Working, Done }

/// <summary>One box of the typed code; the active one shows where the next letter goes.</summary>
public sealed record CodeCell(string Text, bool IsActive, bool IsFilled);

/// <summary>Pairing with the computer: scan its QR code, or type the short code, then wait for the books.</summary>
public sealed partial class PairingViewModel : ObservableObject, INavigationAware, IBackAware
{
    public const int CodeLength = 8;
    public static string ScanUnavailableText => "This phone can't scan codes right now. Enter the code from your computer instead.".Translate();

    private readonly IBooksHub? _hub;
    private readonly IQrScanner _scanner;
    private readonly string _deviceLabel;
    private CancellationTokenSource? _cts;
    private PairingStage _returnStage = PairingStage.Scan;

    public PairingViewModel(IBooksHub? hub = null, IQrScanner? scanner = null, IAppInfo? appInfo = null)
    {
        _hub = hub ?? MobileApp.Hub;
        _scanner = scanner ?? MobileApp.QrScanner;
        _deviceLabel = (appInfo ?? MobileApp.AppInfo).DeviceName;
        UpdateCells();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScan), nameof(IsCode), nameof(IsWorking), nameof(IsDone), nameof(Title), nameof(ShowExplore))]
    public partial PairingStage Stage { get; private set; }

    /// <summary>With no company paired yet, the sample books are offered beside pairing.</summary>
    public bool ShowExplore => IsScan && SampleBooksActions.CanExplore;

    public string ExploreText => SampleBooksText.Explore;

    public bool IsScan => Stage == PairingStage.Scan;

    public bool IsCode => Stage == PairingStage.Code;

    public bool IsWorking => Stage == PairingStage.Working;

    public bool IsDone => Stage == PairingStage.Done;

    public string Title => Stage switch
    {
        PairingStage.Code => "Enter the code".Translate(),
        PairingStage.Done => "You're paired".Translate(),
        _ => "Pair with your computer".Translate()
    };

    /// <summary>The typed code with everything outside the code's letters and numbers left out.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial string Code { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<CodeCell> Cells { get; private set; } = [];

    public bool CanSubmit => Code.Length == CodeLength;

    /// <summary>What happened, in plain words from the engine, such as an expired code.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial string WorkingText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string WorkingHint { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DoneText))]
    public partial string CompanyName { get; private set; } = string.Empty;

    public string DoneText => "The books for {0} are on their way to this phone. Keep Argo Books open on your computer for a moment.".TranslateFormat(CompanyName);

    public void OnNavigatedTo(RouteRequest request)
    {
        if (request.Get("mode") == "code")
            Stage = PairingStage.Code;
    }

    public void OnNavigatedFrom()
    {
    }

    public void OnClosed() => _cts?.Cancel();

    public bool OnBackRequested()
    {
        switch (Stage)
        {
            case PairingStage.Working:
                Cancel();
                return true;
            case PairingStage.Code:
                Message = null;
                Stage = PairingStage.Scan;
                return true;
            default:
                return false;
        }
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        Message = null;
        var result = await _scanner.ScanAsync();
        switch (result.Outcome)
        {
            case QrOutcome.Scanned when !string.IsNullOrWhiteSpace(result.Text):
                var payload = result.Text.Trim();
                await RunAsync(PairingStage.Scan, "Connecting to your computer".Translate(), "This takes a few seconds.".Translate(),
                    (hub, ct) => hub.PairFromQrAsync(payload, _deviceLabel, ct));
                break;
            case QrOutcome.Unavailable:
                Message = ScanUnavailableText;
                Stage = PairingStage.Code;
                break;
        }
    }

    [RelayCommand]
    private void EnterCode()
    {
        Message = null;
        Stage = PairingStage.Code;
    }

    [RelayCommand]
    private async Task SubmitCodeAsync()
    {
        if (!CanSubmit || Stage == PairingStage.Working)
            return;
        var code = PairingCode.Format(Code);
        await RunAsync(PairingStage.Code, "Waiting for your computer".Translate(), "Keep Argo Books open on your computer with the pairing screen showing.".Translate(),
            (hub, ct) => hub.PairFromCodeAsync(code, _deviceLabel, ct));
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
    }

    [RelayCommand]
    private Task ExploreAsync() => SampleBooksActions.ExploreAsync();

    [RelayCommand]
    private void OpenBooks()
    {
        if (MobileApp.HasRoot)
            MobileApp.Navigator.ShowShell(Routes.Home);
    }

    partial void OnCodeChanged(string value)
    {
        var clean = PairingCode.Normalize(value ?? string.Empty);
        if (clean.Length > CodeLength)
            clean = clean[..CodeLength];
        if (clean != value)
        {
            Code = clean;
            return;
        }
        Message = null;
        UpdateCells();
        if (clean.Length == CodeLength && Stage == PairingStage.Code)
            _ = SubmitCodeAsync();
    }

    private async Task RunAsync(PairingStage from, string working, string hint, Func<IBooksHub, CancellationToken, Task<PairingOutcome>> pair)
    {
        if (_hub is null)
            return;
        _returnStage = from;
        WorkingText = working;
        WorkingHint = hint;
        Message = null;
        Stage = PairingStage.Working;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        string? message = null;
        try
        {
            var outcome = await pair(_hub, _cts.Token);
            if (outcome.Success)
            {
                CompanyName = string.IsNullOrWhiteSpace(outcome.CompanyLabel) ? "your company".Translate() : outcome.CompanyLabel;
                Stage = PairingStage.Done;
                return;
            }
            message = outcome.Error ?? "That didn't go through. Try again.".Translate();
        }
        catch (OperationCanceledException)
        {
        }
        Stage = _returnStage;
        Message = message;
    }

    private void UpdateCells()
    {
        var code = Code;
        Cells = Enumerable.Range(0, CodeLength)
            .Select(i => new CodeCell(i < code.Length ? code[i].ToString() : string.Empty, i == Math.Min(code.Length, CodeLength - 1) && code.Length < CodeLength, i < code.Length))
            .ToList();
    }
}
