using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class SettingsRazorpayTests
{
    [Fact]
    public void Declined_access_points_at_the_authorize_button()
    {
        Assert.Equal("Razorpay wasn't given access. Click Try Again and choose Authorize.",
            SettingsModalViewModel.RazorpayErrorMessage("access_denied"));
    }

    [Fact]
    public void Account_not_yet_activated_says_to_finish_activation()
    {
        Assert.Contains("isn't activated", SettingsModalViewModel.RazorpayErrorMessage("merchant_rejected"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("server_error")]
    public void Any_other_code_asks_to_try_again(string? code)
    {
        Assert.Equal("Razorpay didn't finish connecting. Please try again.",
            SettingsModalViewModel.RazorpayErrorMessage(code));
    }
}
