using ArgoBooks.Helpers;
using Xunit;

namespace ArgoBooks.Tests.Helpers;

/// <summary>A failure caused by the user's computer or connection is put in plain words, and any other keeps its message.</summary>
public class ErrorTextTests
{
    private static IOException Win32(int code) => new("system text") { HResult = unchecked((int)0x80070000) | code };

    [Fact]
    public void AFullDrive_SaysToFreeUpSpace() =>
        Assert.Equal("The drive is full. Free up some space, then try again.", ErrorText.For(Win32(0x70)));

    [Fact]
    public void AFileOpenElsewhere_SaysToCloseIt() =>
        Assert.Equal("The file is open in another program. Close it there, then try again.", ErrorText.For(Win32(0x20)));

    [Fact]
    public void ANoConnection_SaysToCheckTheConnection() =>
        Assert.Equal(
            "Argo Books couldn't reach the server. Check your internet connection, then try again.",
            ErrorText.For(new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known.")));

    [Fact]
    public void AFailureOfOurOwn_KeepsItsMessage() =>
        Assert.Equal("The template has no columns.", ErrorText.For(new InvalidOperationException("The template has no columns.")));

    [Fact]
    public void AWrappedCause_IsFound() =>
        Assert.Equal(
            "The drive is full. Free up some space, then try again.",
            ErrorText.For(new InvalidOperationException("Export failed", Win32(0x70))));
}
