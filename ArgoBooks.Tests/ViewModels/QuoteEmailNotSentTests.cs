using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The portal publishes a quote even when its email fails, and says so, so the app must not tell
/// the user the customer was emailed.
/// </summary>
public class QuoteEmailNotSentTests : ModalViewModelTestBase
{
    [Fact]
    public void APublishWhoseEmailFailed_SaysTheEmailWasNotSent()
    {
        var quote = new Quote { Id = "QUO-1", QuoteNumber = "QUO-1", Status = QuoteStatus.Draft };
        Company.Quotes.Add(quote);
        var vm = new QuotesModalsViewModel();

        ApplySendResult(vm, quote, new PortalQuotePublishResponse { Success = true, Status = "sent", EmailSent = false });

        Assert.Equal(QuoteStatus.Sent, quote.Status);
        Assert.Equal("Email Not Sent", vm.SendSuccessTitle);
        Assert.Contains("could not be sent", quote.History.Last().Details);
    }

    [Fact]
    public void APublishWhoseEmailWentOut_SaysItWasSent()
    {
        var quote = new Quote { Id = "QUO-1", QuoteNumber = "QUO-1", Status = QuoteStatus.Draft };
        Company.Quotes.Add(quote);
        var vm = new QuotesModalsViewModel();

        ApplySendResult(vm, quote, new PortalQuotePublishResponse { Success = true, Status = "sent", EmailSent = true });

        Assert.Equal("Quote sent.", vm.SendSuccessTitle);
        Assert.Equal("Quote sent to ann@example.com", quote.History.Last().Details);
    }

    private void ApplySendResult(QuotesModalsViewModel vm, Quote quote, PortalQuotePublishResponse response) =>
        typeof(QuotesModalsViewModel)
            .GetMethod("ApplySendResult", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(vm, [quote, Company, "ann@example.com", response]);
}
