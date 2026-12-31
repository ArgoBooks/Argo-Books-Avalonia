using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using ArgoBooks.Tests.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>A connected Razorpay account counts as a way to pay online, like the other providers.</summary>
public class RazorpayProviderCountTests : ModalViewModelTestBase
{
    [Fact]
    public void A_connected_Razorpay_account_is_listed()
    {
        Company.Settings.PaymentPortal.ConnectedAccounts.RazorpayConnected = true;

        Assert.Equal(new[] { PaymentProviders.Razorpay }, PaymentProviderService.GetConnectedMethods());
    }

    [Fact]
    public void The_portals_payment_methods_connect_and_disconnect_Razorpay()
    {
        var accounts = Company.Settings.PaymentPortal.ConnectedAccounts;
        accounts.RazorpayAccountId = "acc_Hq7Lw3n0abcd12";

        PaymentProviderService.UpdateFromPaymentMethods(["razorpay"]);
        Assert.True(accounts.RazorpayConnected);
        Assert.Equal("acc_Hq7Lw3n0abcd12", accounts.RazorpayAccountId);

        PaymentProviderService.UpdateFromPaymentMethods([]);
        Assert.False(accounts.RazorpayConnected);
        Assert.Null(accounts.RazorpayAccountId);
    }
}
