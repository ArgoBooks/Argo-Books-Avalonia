using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services.India;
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
    /// <summary>Razorpay accounts are open only to Indian businesses, so the row shows only for an Indian company.</summary>
    [ObservableProperty]
    private bool _showRazorpay;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRazorpayNotConnected))]
    [NotifyPropertyChangedFor(nameof(IsRazorpayConnecting))]
    [NotifyPropertyChangedFor(nameof(IsRazorpayConnected))]
    [NotifyPropertyChangedFor(nameof(IsRazorpayFailed))]
    private RazorpayConnectionState _razorpayState;

    /// <summary>The business name on the connected Razorpay account.</summary>
    [ObservableProperty]
    private string? _razorpayAccountName;

    [ObservableProperty]
    private string? _razorpayError;

    public bool IsRazorpayNotConnected => RazorpayState == RazorpayConnectionState.NotConnected;

    public bool IsRazorpayConnecting => RazorpayState == RazorpayConnectionState.Connecting;

    public bool IsRazorpayConnected => RazorpayState == RazorpayConnectionState.Connected;

    public bool IsRazorpayFailed => RazorpayState == RazorpayConnectionState.Failed;

    partial void OnRazorpayStateChanged(RazorpayConnectionState value) => NotifyProviderConnectionChanged();

    private void LoadRazorpayState()
    {
        ShowRazorpay = IndiaCompany.Is(App.CompanyManager?.CompanyData);
        RazorpayState = RazorpayConnectionState.NotConnected;
        RazorpayAccountName = null;
        RazorpayError = null;
    }

    /// <summary>The line shown under Razorpay when connecting fails, for the error code Razorpay sends back to the portal.</summary>
    public static string RazorpayErrorMessage(string? code) => code switch
    {
        "access_denied" => "Razorpay wasn't given access. Click Try Again and choose Authorize.".Translate(),
        "merchant_rejected" => "Your Razorpay account isn't activated for payments yet. Finish activation in your Razorpay dashboard, then try again.".Translate(),
        _ => "Razorpay didn't finish connecting. Please try again.".Translate()
    };

    [RelayCommand]
    private void ConnectRazorpay()
    {
        if (!CanConnectProvider) return;
        RazorpayError = null;
        RazorpayState = RazorpayConnectionState.Connecting;
    }

    [RelayCommand]
    private void CancelRazorpayConnect() => RazorpayState = RazorpayConnectionState.NotConnected;

    [RelayCommand]
    private async Task DisconnectRazorpayAsync()
    {
        if (App.ConfirmationDialog is { } dialog)
        {
            var result = await dialog.ShowAsync(new ConfirmationDialogOptions
            {
                Title = "Disconnect Provider".Translate(),
                Message = "Are you sure you want to disconnect this payment provider? Customers will no longer be able to pay using this method.".Translate(),
                PrimaryButtonText = "Disconnect".Translate(),
                CancelButtonText = "Cancel".Translate()
            });
            if (result != ConfirmationResult.Primary) return;
        }

        RazorpayAccountName = null;
        RazorpayState = RazorpayConnectionState.NotConnected;
    }
}
