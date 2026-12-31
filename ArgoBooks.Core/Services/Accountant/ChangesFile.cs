using System.IO.Compression;
using System.Security.Cryptography;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Security;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>Writes and reads the .argochanges file: the steps as gzipped JSON, encrypted with a random key that the copy's password wraps, and the company file footer with a clear header.</summary>
public static class ChangesFile
{
    private static readonly FooterService Footers = new();

    /// <summary>Writes <paramref name="payload"/> to <paramref name="filePath"/>, locked with <paramref name="password"/>, replacing any file there only once the new one is whole.</summary>
    public static async Task WriteAsync(string filePath, ChangesPayload payload, string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        byte[] compressed;
        using (var buffer = new MemoryStream())
        {
            await using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
                await JsonSerializer.SerializeAsync(gzip, payload, FileService.JsonOptions, cancellationToken);
            compressed = buffer.ToArray();
        }

        var salt = KeyDerivation.GenerateSalt();
        var nonce = KeyDerivation.GenerateIv();
        var wrapNonce = KeyEnvelope.GenerateWrapNonce();
        KeyDerivation.DeriveKeyAndHash(password, salt, out var kek, out var verifyHash);
        var dataKey = KeyEnvelope.GenerateDataKey();
        byte[] encrypted;
        FileFooter footer;
        try
        {
            encrypted = new EncryptionService().EncryptWithKey(compressed, dataKey, nonce);
            var counts = ChangeTracker.Count(payload.Steps);
            footer = new FileFooter
            {
                Version = AppInfo.VersionNumber,
                FormatVersion = FileFormatConstants.FormatVersion,
                IsEncrypted = true,
                Salt = Convert.ToBase64String(salt),
                Iv = Convert.ToBase64String(nonce),
                PasswordHash = Convert.ToBase64String(verifyHash),
                WrappedKey = Convert.ToBase64String(KeyEnvelope.Wrap(dataKey, kek, wrapNonce)),
                KeyWrapNonce = Convert.ToBase64String(wrapNonce),
                CompanyName = payload.CompanyName,
                ModifiedAt = DateTime.UtcNow,
                AccountantChanges = new ChangesHeader
                {
                    CopyId = payload.CopyId,
                    CompanyId = payload.CompanyId,
                    CompanyName = payload.CompanyName,
                    DividingDate = payload.DividingDate,
                    AccountantName = payload.Accountant.Name,
                    AccountantFirm = payload.Accountant.Firm,
                    SentAt = payload.SentAt,
                    Added = counts.Sum(c => c.Added),
                    Changed = counts.Sum(c => c.Changed),
                    Removed = counts.Sum(c => c.Removed),
                    AppVersion = payload.AppVersion
                }
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(verifyHash);
            CryptographicOperations.ZeroMemory(dataKey);
        }

        var tempPath = AtomicFile.TempPathFor(filePath);
        var replacing = File.Exists(filePath);
        try
        {
            await using (var stream = FileAccessHelper.Create(tempPath, useAsync: true))
            {
                await stream.WriteAsync(encrypted, cancellationToken);
                await Footers.WriteFooterAsync(stream, footer, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }
            await AtomicFile.ReplaceAsync(tempPath, filePath, overwrite: true, cancellationToken);
        }
        catch
        {
            AtomicFile.TryDeleteTemp(tempPath, filePath, replacing);
            throw;
        }
    }

    /// <summary>The clear header of a changes file, read without the password.</summary>
    /// <exception cref="AccountantFileException">The file is not a changes file, or a newer Argo Books wrote it.</exception>
    public static async Task<ChangesHeader> ReadHeaderAsync(string filePath, CancellationToken cancellationToken = default) =>
        (await ReadFooterAsync(filePath, cancellationToken)).AccountantChanges!;

    /// <summary>Opens a changes file with the copy's password and checks it against its header.</summary>
    /// <exception cref="AccountantFileException">The file is not a changes file, the password is wrong, the file was changed, or a newer Argo Books wrote it.</exception>
    public static async Task<ChangesPayload> ReadAsync(string filePath, string password, CancellationToken cancellationToken = default)
    {
        var footer = await ReadFooterAsync(filePath, cancellationToken);
        var header = footer.AccountantChanges!;
        if (string.IsNullOrEmpty(footer.Salt) || string.IsNullOrEmpty(footer.Iv) || string.IsNullOrEmpty(footer.PasswordHash)
            || string.IsNullOrEmpty(footer.WrappedKey) || string.IsNullOrEmpty(footer.KeyWrapNonce))
            throw Tampered();
        if (string.IsNullOrEmpty(password))
            throw new AccountantFileException(AccountantFileError.WrongPassword, "The password does not open this file.");

        byte[] salt, expected, wrapped, wrapNonce, nonce;
        try
        {
            salt = Convert.FromBase64String(footer.Salt);
            expected = Convert.FromBase64String(footer.PasswordHash);
            wrapped = Convert.FromBase64String(footer.WrappedKey);
            wrapNonce = Convert.FromBase64String(footer.KeyWrapNonce);
            nonce = Convert.FromBase64String(footer.Iv);
        }
        catch (FormatException ex)
        {
            throw Tampered(ex);
        }

        KeyDerivation.DeriveKeyAndHash(password, salt, out var kek, out var verifyHash);
        byte[]? dataKey = null;
        byte[] compressed;
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(verifyHash, expected))
                throw new AccountantFileException(AccountantFileError.WrongPassword, "The password does not open this file.");

            await using var content = await Footers.ReadContentAsync(filePath, cancellationToken);
            dataKey = KeyEnvelope.Unwrap(wrapped, kek, wrapNonce);
            compressed = new EncryptionService().DecryptWithKey(content.ToArray(), dataKey, nonce);
        }
        catch (CryptographicException ex)
        {
            throw Tampered(ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(verifyHash);
            if (dataKey != null)
                CryptographicOperations.ZeroMemory(dataKey);
        }

        ChangesPayload payload;
        try
        {
            await using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
            payload = await JsonSerializer.DeserializeAsync<ChangesPayload>(gzip, FileService.JsonOptions, cancellationToken)
                ?? throw Tampered();
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            throw Tampered(ex);
        }

        if (payload.Format > ChangesPayload.CurrentFormat)
            throw TooNew(payload.AppVersion);

        var counts = ChangeTracker.Count(payload.Steps);
        if (payload.CopyId != header.CopyId || payload.CompanyId != header.CompanyId || payload.DividingDate != header.DividingDate
            || counts.Sum(c => c.Added) != header.Added || counts.Sum(c => c.Changed) != header.Changed || counts.Sum(c => c.Removed) != header.Removed)
            throw Tampered();
        return payload;
    }

    private static async Task<FileFooter> ReadFooterAsync(string filePath, CancellationToken cancellationToken)
    {
        FileFooter? footer;
        try
        {
            footer = await Footers.ReadFooterAsync(filePath, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            throw new AccountantFileException(AccountantFileError.WrongKind, "This is not a changes file from an accountant.", ex);
        }
        if (footer?.AccountantChanges == null)
            throw new AccountantFileException(AccountantFileError.WrongKind, "This is not a changes file from an accountant.");
        if (footer.FormatVersion > FileFormatConstants.FormatVersion)
            throw TooNew(footer.Version);
        try
        {
            FileService.ValidateAppVersion(footer.Version);
        }
        catch (CompanyFileTooNewException ex)
        {
            throw TooNew(footer.Version, ex);
        }
        return footer;
    }

    private static AccountantFileException Tampered(Exception? inner = null) =>
        new(AccountantFileError.Tampered, "This file was changed after it was made, so it cannot be opened.", inner);

    internal static AccountantFileException TooNew(string version, Exception? inner = null) =>
        new(AccountantFileError.TooNew, $"This file was made by Argo Books {version}. Update Argo Books to open it.", inner);
}
