using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Shopify import preview's subtitle writes its day in the company's chosen date format.</summary>
public class ShopifyImportPreviewSubtitleTests : ModalViewModelTestBase
{
    [Theory]
    [InlineData("YYYY-MM-DD", "2026-12-19")]
    [InlineData("DD/MM/YYYY", "19/12/2026")]
    [InlineData("MMM D, YYYY", "Dec 19, 2026")]
    public void LastSync_IsWrittenInTheChosenDateFormat(string format, string day)
    {
        Company.Settings.Localization.DateFormat = format;
        var shopify = new ShopifyIntegrationSettings { LastSyncTime = new DateTime(2026, 12, 19, 15, 30, 0) };

        Assert.Equal($"Since your last sync on {day}. Nothing is saved until you choose Import.",
            ShopifyImportPreviewViewModel.SubtitleFor(shopify));
    }

    [Fact]
    public void FirstSync_IsWrittenInTheChosenDateFormat()
    {
        Company.Settings.Localization.DateFormat = "YYYY-MM-DD";
        var shopify = new ShopifyIntegrationSettings { ImportFrom = new DateTime(2026, 1, 1) };

        Assert.Equal("Since 2026-01-01. Nothing is saved until you choose Import.", ShopifyImportPreviewViewModel.SubtitleFor(shopify));
    }
}
