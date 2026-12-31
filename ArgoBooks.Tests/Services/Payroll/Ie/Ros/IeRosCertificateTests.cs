using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Ros;

/// <summary>Opening the ROS certificate file with the password Revenue's integration guide derives (Appendix A), and the dates the renewal reminder needs.</summary>
public class IeRosCertificateTests
{
    [Fact]
    public void ThePasswordIsTheBase64OfTheMd5OfTheTypedPasswordAsTheGuideWorksItThrough()
    {
        Assert.Equal("QvdJref54ZW/R183pEyvyw==", IeRosCertificate.PasswordFor("Password123"));
    }

    [Fact]
    public void TheHashIsTakenOverTheLatinOneBytesTheGuideLists()
    {
        Assert.Equal(new byte[] { 80, 97, 115, 115, 119, 111, 114, 100, 49, 50, 51 }, Encoding.Latin1.GetBytes("Password123"));
        sbyte[] md5 = [66, -9, 73, -83, -25, -7, -31, -107, -65, 71, 95, 55, -92, 76, -81, -53];
        Assert.Equal(Convert.ToBase64String(md5.Select(b => (byte)b).ToArray()), IeRosCertificate.PasswordFor("Password123"));
    }

    [Fact]
    public void AFadaInThePasswordIsOneLatinOneByteNotTwoUtf8Bytes()
    {
        string expected = Convert.ToBase64String(MD5.HashData(new byte[] { 0x53, 0xE1, 0x6E }));

        Assert.Equal(expected, IeRosCertificate.PasswordFor("Sán"));
    }

    [Fact]
    public void TheFileOpensWithTheTypedPassword()
    {
        using IeRosCertificate certificate = IeRosCertificate.Open(IeRosTestKit.RosFile, IeRosTestKit.Password);

        Assert.True(certificate.Certificate.HasPrivateKey);
        Assert.Contains("OU=999900001", certificate.Certificate.Subject);
        Assert.Equal(Convert.ToBase64String(certificate.Certificate.RawData), certificate.KeyId);
    }

    [Fact]
    public void AFileLockedWithThePasswordItselfIsNotAnRosFile()
    {
        var problem = Assert.Throws<IeRosCertificateException>(() => IeRosCertificate.Open(IeRosTestKit.PlainPasswordFile, IeRosTestKit.Password));

        Assert.Equal(IeRosCertificateProblem.Unreadable, problem.Problem);
    }

    [Fact]
    public void AWrongPasswordCantOpenIt()
    {
        var problem = Assert.Throws<IeRosCertificateException>(() => IeRosCertificate.Open(IeRosTestKit.RosFile, "Password124"));

        Assert.Equal(IeRosCertificateProblem.Unreadable, problem.Problem);
    }

    [Fact]
    public void AFileWithoutThePrivateKeyCantSign()
    {
        var problem = Assert.Throws<IeRosCertificateException>(() => IeRosCertificate.Open(IeRosTestKit.CertificateOnlyFile, IeRosTestKit.Password));

        Assert.Equal(IeRosCertificateProblem.NoPrivateKey, problem.Problem);
    }

    [Fact]
    public void RevenuesBacFileOpensFromItsPath()
    {
        string folder = Path.Combine(Path.GetTempPath(), "argo-ros-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "999900001.p12.bac");
        try
        {
            File.WriteAllBytes(path, IeRosTestKit.RosFile);

            using IeRosCertificate certificate = IeRosCertificate.Open(path, IeRosTestKit.Password);

            Assert.True(certificate.Certificate.HasPrivateKey);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AMissingFileSaysSo()
    {
        string path = Path.Combine(Path.GetTempPath(), "argo-ros-" + Guid.NewGuid().ToString("N"), "gone.p12");

        var problem = Assert.Throws<IeRosCertificateException>(() => IeRosCertificate.Open(path, IeRosTestKit.Password));

        Assert.Equal(IeRosCertificateProblem.Missing, problem.Problem);
    }

    [Fact]
    public void TheRenewalReminderIsThirtyDaysBeforeTheCertificateExpires()
    {
        using IeRosCertificate certificate = IeRosTestKit.Certificate();

        Assert.Equal(new DateTime(2028, 6, 30), certificate.ExpiresOn.Date);
        Assert.Equal(new DateTime(2028, 5, 31), certificate.RenewFrom);
        Assert.Equal(30, IeRosCertificate.RenewDaysBefore);
        Assert.False(certificate.IsExpired(new DateTime(2028, 6, 29)));
        Assert.True(certificate.IsExpired(new DateTime(2028, 7, 1)));
    }

    [Fact]
    public void TheSignatureIsRsaWithSha512AndTheCertificatesOwnKey()
    {
        using IeRosCertificate certificate = IeRosTestKit.Certificate();
        byte[] data = Encoding.UTF8.GetBytes("host: www.ros.ie");

        byte[] signature = certificate.Sign(data);

        using RSA key = certificate.Certificate.GetRSAPublicKey()!;
        Assert.True(key.VerifyData(data, signature, HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public void TheSessionKeepsTheOpenedCertificateSoThePasswordIsAskedOnce()
    {
        string folder = Path.Combine(Path.GetTempPath(), "argo-ros-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "999900001.p12");
        try
        {
            File.WriteAllBytes(path, IeRosTestKit.RosFile);
            using var session = new IeRosSession();
            Assert.Null(session.CertificateFor(path));

            IeRosCertificate opened = session.Unlock(path, IeRosTestKit.Password);

            Assert.Same(opened, session.CertificateFor(path));
            Assert.Null(session.CertificateFor(Path.Combine(folder, "other.p12")));
            session.Lock();
            Assert.Null(session.CertificateFor(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AFailedUnlockKeepsTheCertificateAlreadyOpen()
    {
        string folder = Path.Combine(Path.GetTempPath(), "argo-ros-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "999900001.p12");
        try
        {
            File.WriteAllBytes(path, IeRosTestKit.RosFile);
            using var session = new IeRosSession();
            IeRosCertificate opened = session.Unlock(path, IeRosTestKit.Password);

            Assert.Throws<IeRosCertificateException>(() => session.Unlock(path, "wrong"));

            Assert.Same(opened, session.CertificateFor(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
