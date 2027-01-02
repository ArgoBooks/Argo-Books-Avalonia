using ArgoBooks.Core.Services.Sync;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>One company file on one computer gives one receiver key, however its path is written.</summary>
public class PhoneReceiverTests
{
    [Fact]
    public void TheInstallId_IsMadeOnceForEachUser_AndIsRandom()
    {
        var mine = Path.Combine(Path.GetTempPath(), "argo-receiver-" + Guid.NewGuid().ToString("N"));
        var theirs = Path.Combine(Path.GetTempPath(), "argo-receiver-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = PhoneReceiverInstall.Load(mine);

            Assert.Equal(first, PhoneReceiverInstall.Load(mine));
            Assert.NotEqual(first, PhoneReceiverInstall.Load(theirs));
            Assert.Matches("^[0-9a-f]{32}$", first);
        }
        finally
        {
            foreach (var folder in new[] { mine, theirs })
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AMappedDrive_IsTheShareItPointsAt()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string? Share(string drive) => drive.Equals("Z:", StringComparison.OrdinalIgnoreCase) ? @"\\nas\books" : null;

        Assert.Equal(PhoneReceiver.NormalizePath(@"\\NAS\Books\2026\Acme.argo", Share), PhoneReceiver.NormalizePath(@"z:\2026\acme.argo", Share));
        Assert.Equal(PhoneReceiver.NormalizePath(@"C:\Books\Acme.argo", Share), PhoneReceiver.NormalizePath(@"c:\books\.\ACME.argo", Share));
        Assert.NotEqual(PhoneReceiver.NormalizePath(@"C:\Books\Acme.argo", Share), PhoneReceiver.NormalizePath(@"D:\Books\Acme.argo", Share));
    }
}
