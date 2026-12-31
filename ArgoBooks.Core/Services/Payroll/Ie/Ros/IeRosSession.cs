namespace ArgoBooks.Core.Services.Payroll.Ie.Ros;

/// <summary>Holds the opened ROS certificate until the app closes, so the password is asked once a session and never stored (design 6.6).</summary>
public sealed class IeRosSession : IDisposable
{
    private IeRosCertificate? _certificate;
    private string? _path;

    /// <summary>The certificate opened this session from the file at the path, or null when the password is still needed.</summary>
    public IeRosCertificate? CertificateFor(string path) =>
        _certificate != null && string.Equals(_path, Path.GetFullPath(path), PathComparison) ? _certificate : null;

    /// <summary>Opens the file with the typed password and keeps it for the session in place of any certificate opened before.</summary>
    /// <exception cref="IeRosCertificateException">The file is missing, the password is wrong, or it can't sign; the certificate already open stays.</exception>
    public IeRosCertificate Unlock(string path, string password)
    {
        IeRosCertificate opened = IeRosCertificate.Open(path, password);
        Lock();
        _certificate = opened;
        _path = Path.GetFullPath(path);
        return opened;
    }

    /// <summary>Forgets the opened certificate, so the next call asks for the password again.</summary>
    public void Lock()
    {
        _certificate?.Dispose();
        _certificate = null;
        _path = null;
    }

    public void Dispose() => Lock();

    private static StringComparison PathComparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
}
