using System.Net;
using ArgoBooks.Core.Services.Sync;
using Xunit;

namespace ArgoBooks.Tests.Services.Sync;

/// <summary>Settings explains a failed phone upload in its own words, never in the server's or .NET's.</summary>
public class PhoneUploadProblemTests
{
    [Fact]
    public void NoConnection_SaysTheServerWasNotReached()
    {
        var offline = new HttpRequestException("No such host is known.");

        Assert.Equal("Argo Books couldn't reach the server. It tries again every few minutes.", App.UploadProblemText(offline));
        Assert.Equal(App.UploadProblemText(offline), App.UploadProblemText(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.")));
    }

    [Fact]
    public void ARefusal_SaysTheServerDidNotTakeIt()
    {
        var refused = new SyncRequestException("Snapshot rejected: bad envelope header.", HttpStatusCode.BadRequest, "INVALID_ENVELOPE");

        Assert.Equal("The server didn't take the update. Argo Books tries again every few minutes.", App.UploadProblemText(refused));
    }

    [Fact]
    public void AnythingElse_KeepsTheExceptionsOwnTextOut()
    {
        var text = App.UploadProblemText(new IOException("The process cannot access the file 'receipts.db'."));

        Assert.Equal("Argo Books tries again every few minutes.", text);
    }
}
