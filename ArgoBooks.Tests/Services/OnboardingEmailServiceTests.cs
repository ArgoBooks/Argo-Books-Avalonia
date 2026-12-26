using System.Net;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class OnboardingEmailServiceTests
{
    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-address")]
    public async Task SendAsync_BlankOrMalformedEmail_SendsNothing(string? email)
    {
        var handler = new CountingHandler();
        using var http = new HttpClient(handler);

        var sent = await OnboardingEmailService.SendAsync(email, "Canada", "en", httpClient: http);

        Assert.False(sent);
        Assert.Equal(0, handler.Requests);
    }
}
