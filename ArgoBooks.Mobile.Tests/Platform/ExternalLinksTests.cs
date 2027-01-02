using ArgoBooks.Mobile.UI.Platform;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Platform;

public class ExternalLinksTests
{
    [Theory]
    [InlineData("argobooks://capture/scan", ExternalLinks.Scan)]
    [InlineData("ARGOBOOKS://Home/", ExternalLinks.Home)]
    [InlineData("argobooks://transaction/new?kind=revenue", ExternalLinks.NewRevenue)]
    [InlineData("https://argorobots.com/app/capture/scan", ExternalLinks.Scan)]
    [InlineData("https://www.argorobots.com/app/invoice/new", ExternalLinks.NewInvoice)]
    [InlineData("https://argorobots.com/app/transaction/new?kind=expense", ExternalLinks.NewExpense)]
    public void Links_to_the_shortcut_screens_open_them(string link, string expected)
    {
        Assert.Equal(new Uri(expected), ExternalLinks.ToAppLink(new Uri(link)));
    }

    [Theory]
    [InlineData("argobooks://invoice/42")]
    [InlineData("argobooks://more/settings")]
    [InlineData("argobooks://transaction/new?kind=expense&amount=5")]
    [InlineData("https://argorobots.com/pricing")]
    [InlineData("https://evil.example/app/capture/scan")]
    [InlineData("http://argorobots.com/app/capture/scan")]
    [InlineData("file:///tmp/receipt.pdf")]
    public void Any_other_link_opens_nothing(string link)
    {
        Assert.Null(ExternalLinks.ToAppLink(new Uri(link)));
    }

    [Theory]
    [InlineData("argobooks://capture/scan", ExternalLinks.Scan)]
    [InlineData("argobooks://settings/pair", null)]
    [InlineData("argobooks://invoice/42/remind", null)]
    [InlineData("https://argorobots.com/app/capture/scan", null)]
    [InlineData("not a link", null)]
    [InlineData(null, null)]
    public void Android_opens_only_the_shortcut_screens(string? link, string? expected)
    {
        Assert.Equal(expected is null ? null : new Uri(expected), ExternalLinks.FromAndroidIntent(link));
    }
}
