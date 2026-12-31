using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Where the Razorpay row in the payment portal settings stands.</summary>
public enum RazorpayConnectionState
{
    NotConnected,
    Connecting,
    Connected,
    Failed
}

public partial class SettingsModalViewModel
{
    /// <summary>Razorpay accounts are open only to Indian businesses, so the row shows only for an Indian company, and only once Razorpay is switched on.</summary>
    [ObservableProperty]
    private bool _showRazorpay;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRazorpayNotConnected))]
    [NotifyPropertyChangedFor(nameof(IsRazorpayConnecting))]
    [NotifyPropertyChangedFor(nameof(IsRazorpayConnected))]
    [NotifyPropertyChangedFor(nameof(IsRazorpayFailed))]
    private RazorpayConnectionState _razorpayState;

    /// <summary>The connected Razorpay account's id, the only thing Razorpay tells the portal about the account.</summary>
    [ObservableProperty]
    private string? _razorpayAccountId;

    [ObservableProperty]
    private string? _razorpayError;

    private string? _razorpayErrorCode;

    // The browser step of a Razorpay connect, kept so Cancel can stop its status checks and reopening Settings can keep waiting.
    private CancellationTokenSource? _razorpayWait;
    private CompanyData? _razorpayWaitCompany;

    public bool IsRazorpayNotConnected => RazorpayState == RazorpayConnectionState.NotConnected;

    public bool IsRazorpayConnecting => RazorpayState == RazorpayConnectionState.Connecting;

    public bool IsRazorpayConnected => RazorpayState == RazorpayConnectionState.Connected;

    public bool IsRazorpayFailed => RazorpayState == RazorpayConnectionState.Failed;

    partial void OnRazorpayStateChanged(RazorpayConnectionState value) => NotifyProviderConnectionChanged();

    private void LoadRazorpayState()
    {
        var data = App.CompanyManager?.CompanyData;
        ShowRazorpay = RazorpayRelease.IsOfferedTo(data);
        if (!ReferenceEquals(_razorpayWaitCompany, data))
            StopRazorpayWait();
        ApplyRazorpayStatus(data?.Settings.PaymentPortal.ConnectedAccounts);
    }

    /// <summary>The row's state for what the portal reports, given whether the browser step of a connect is still open.</summary>
    public static RazorpayConnectionState RazorpayStateFor(bool connected, string? errorCode, bool waiting) =>
        connected ? RazorpayConnectionState.Connected
        : waiting ? RazorpayConnectionState.Connecting
        : !string.IsNullOrEmpty(errorCode) ? RazorpayConnectionState.Failed
        : RazorpayConnectionState.NotConnected;

    /// <summary>Puts the row in the state the portal reports, where null means Razorpay is not connected.</summary>
    /// <param name="endWait">True when the report is the answer to the browser step, so the row stops waiting for it.</param>
    private void ApplyRazorpayStatus(ConnectedPaymentAccounts? accounts, bool endWait = false)
    {
        if (endWait) StopRazorpayWait();
        var connected = accounts?.RazorpayConnected == true;
        _razorpayErrorCode = connected ? null : accounts?.RazorpayError;
        RazorpayAccountId = connected ? accounts!.RazorpayAccountId : null;
        RazorpayState = RazorpayStateFor(connected, _razorpayErrorCode, _razorpayWait != null);
        RazorpayError = IsRazorpayFailed ? RazorpayErrorMessage(_razorpayErrorCode) : null;
    }

    private void SaveRazorpayAccount(ConnectedPaymentAccounts accounts)
    {
        accounts.RazorpayConnected = IsRazorpayConnected;
        accounts.RazorpayAccountId = RazorpayAccountId;
        accounts.RazorpayError = _razorpayErrorCode;
    }

    private void StopRazorpayWait()
    {
        _razorpayWait?.Cancel();
        _razorpayWait = null;
        _razorpayWaitCompany = null;
    }

    /// <summary>The line shown under Razorpay when connecting fails, for the error code Razorpay sends back to the portal.</summary>
    public static string RazorpayErrorMessage(string? code) => code switch
    {
        "access_denied" => "Razorpay wasn't given access. Click Try Again and choose Authorize.".Translate(),
        "merchant_rejected" => "Your Razorpay account isn't activated for payments yet. Finish activation in your Razorpay dashboard, then try again.".Translate(),
        "disconnected" => "Razorpay ended the connection. Click Try Again to keep taking payments.".Translate(),
        _ => "Razorpay didn't finish connecting. Please try again.".Translate()
    };

    [RelayCommand]
    private async Task ConnectRazorpayAsync()
    {
        if (!CanConnectProvider || !ShowRazorpay) return;
        if (!await EnsurePortalAuthenticatedAsync()) return;

        StopRazorpayWait();
        var wait = new CancellationTokenSource();
        _razorpayWait = wait;
        _razorpayWaitCompany = App.CompanyManager?.CompanyData;
        ApplyRazorpayStatus(null);

        if (await ConnectProviderAsync(PaymentProviders.Razorpay, wait.Token) is { } statusChecks)
            await statusChecks;

        // The status checks have stopped, so a wait still open here gets no answer; one they found is put on screen after this and wins.
        if (ReferenceEquals(_razorpayWait, wait))
        {
            _razorpayWait = null;
            _razorpayWaitCompany = null;
            RazorpayState = RazorpayConnectionState.NotConnected;
        }
    }

    [RelayCommand]
    private void CancelRazorpayConnect()
    {
        StopRazorpayWait();
        RazorpayState = RazorpayConnectionState.NotConnected;
    }

    [RelayCommand]
    private async Task DisconnectRazorpayAsync()
    {
        if (!await EnsurePortalAuthenticatedAsync()) return;
        await DisconnectProviderAsync(PaymentProviders.Razorpay);
    }
}
