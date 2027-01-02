using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;

namespace ArgoBooks.NonprofitScreens;

/// <summary>Answers the run's receipt emails itself as the email service would, so a batch can be shown going out while nothing leaves the machine.</summary>
internal sealed class SampleEmail : HttpMessageHandler
{
    private const string Sent = """{"success":true,"message":"Email sent successfully.","messageId":"sample"}""";

    public static void Use()
    {
        var http = new HttpClient(new SampleEmail());
        Func<ArgoEmailClient> client = () => new ArgoEmailClient(http, () => ("sample-screens", null));
        typeof(NonprofitReceiptFiles).GetProperty("NewClient", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, client);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Sent, Encoding.UTF8, "application/json") });
}
