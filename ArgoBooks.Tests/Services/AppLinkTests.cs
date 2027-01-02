using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class AppLinkTests
{
    [Theory]
    [InlineData("argobooks://shopify")]
    [InlineData("ARGOBOOKS://shopify/")]
    [InlineData("argobooks://shopify?x=1")]
    public void Parse_AcceptsShopifyForms(string value) =>
        Assert.Equal("shopify", AppLink.Parse(value)?.Target);

    [Theory]
    [InlineData("https://shopify")]
    [InlineData("argobooks://other")]
    [InlineData("")]
    [InlineData(null)]
    public void Parse_RejectsOtherSchemesAndTargets(string? value) =>
        Assert.Null(AppLink.Parse(value));

    [Fact]
    public async Task Forwarder_RoundTrip()
    {
        using var cts = new CancellationTokenSource();
        var pipe = $"ArgoBooks.Links.Test.{Guid.NewGuid():N}";
        var received = new TaskCompletionSource<AppLink>(TaskCreationOptions.RunContinuationsAsynchronously);
        AppLinkForwarder.Listen(link => received.TrySetResult(link), cts.Token, pipe);

        var forwarded = false;
        for (var i = 0; i < 10 && !forwarded; i++)
        {
            forwarded = AppLinkForwarder.TryForward("argobooks://shopify", pipe);
            if (!forwarded) await Task.Delay(100);
        }
        Assert.True(forwarded);

        var done = await Task.WhenAny(received.Task, Task.Delay(2000));
        Assert.Same(received.Task, done);
        Assert.Equal("shopify", (await received.Task).Target);
        cts.Cancel();
    }
}
