using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Shared.Mobile.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.More;

public class DiscardWordsTests
{
    [Theory]
    [InlineData(PendingState.Ready)]
    [InlineData(PendingState.Sent)]
    [InlineData(PendingState.Held)]
    public void Discarding_says_the_computer_drops_it_and_never_that_it_never_arrives(PendingState state)
    {
        var words = ActivityViewModel.DiscardMessage(state);

        Assert.DoesNotContain("never reaches", words);
        Assert.DoesNotContain("still adds it", words);
        Assert.Contains("won't add it", words);
    }
}
