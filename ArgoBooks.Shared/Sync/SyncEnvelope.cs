using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Services.Sync;

namespace ArgoBooks.Shared.Sync;

/// <summary>What an envelope carries; the strings the header's kind takes.</summary>
public static class EnvelopeKinds
{
    public const string Snapshot = "snapshot";
    public const string Op = "op";
    public const string Receiver = "receiver";
}

/// <summary>The labels sealed with a payload: what it is, its id, the company it belongs to, and whether it was gzipped first.</summary>
public sealed record EnvelopeHeader(string Kind, string Id, string CompanyUid, bool Gzip);

/// <summary>What the reader requires of an envelope; a null <see cref="Id"/> accepts any id.</summary>
public sealed record EnvelopeExpectation(string Kind, string CompanyUid, string? Id = null);

/// <summary>An envelope that could not be opened, with a <see cref="Code"/> saying why.</summary>
public sealed class EnvelopeException(string code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>The envelope was sealed with a different sync key.</summary>
    public const string KeyMismatch = "KEY_MISMATCH";

    /// <summary>The bytes or the header were changed after sealing, or a v1 payload does not open with this key.</summary>
    public const string Tampered = "TAMPERED";

    public const string WrongKind = "WRONG_KIND";
    public const string WrongCompany = "WRONG_COMPANY";
    public const string WrongId = "WRONG_ID";

    /// <summary>The text is not an envelope this version can read.</summary>
    public const string Malformed = "MALFORMED";

    public string Code { get; } = code;
}

/// <summary>Sync v2 encryption: AES-256-GCM with the header as authenticated data, so a ciphertext can't be moved to another kind, id or company.</summary>
public static class SyncEnvelope
{
    public const string Prefix = "v2.";

    private const int HeaderVersion = 2;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const string GzipMarker = "gzip";
    private static readonly byte[] EncryptionInfo = "argo-sync/v2/enc"u8.ToArray();

    public static bool IsV2(string text) => text.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The 8 hex characters that name the key an envelope was sealed with, without revealing it.</summary>
    public static string KeyId(string syncKeyBase64)
    {
        var key = DeriveEncryptionKey(syncKeyBase64);
        try
        {
            return KeyIdOf(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Encrypts <paramref name="plaintext"/>, gzipping it first when the header asks, into "v2." and base64.</summary>
    public static string Seal(ReadOnlySpan<byte> plaintext, string syncKeyBase64, EnvelopeHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentException.ThrowIfNullOrEmpty(header.Kind);
        ArgumentException.ThrowIfNullOrEmpty(header.CompanyUid);
        ArgumentNullException.ThrowIfNull(header.Id);

        var key = DeriveEncryptionKey(syncKeyBase64);
        try
        {
            var headerBytes = WriteHeader(KeyIdOf(key), header);
            if (headerBytes.Length > ushort.MaxValue)
                throw new ArgumentException("The envelope header is longer than 65535 bytes.", nameof(header));

            var zipped = header.Gzip ? Gzip(plaintext) : null;
            ReadOnlySpan<byte> body = zipped is null ? plaintext : zipped;

            var bytes = new byte[2 + headerBytes.Length + NonceSize + body.Length + TagSize];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)headerBytes.Length);
            headerBytes.CopyTo(bytes, 2);
            var nonceAt = 2 + headerBytes.Length;
            var nonce = bytes.AsSpan(nonceAt, NonceSize);
            RandomNumberGenerator.Fill(nonce);

            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Encrypt(nonce, body, bytes.AsSpan(nonceAt + NonceSize, body.Length), bytes.AsSpan(bytes.Length - TagSize), headerBytes);
            }

            return Prefix + Convert.ToBase64String(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Decrypts a v2 envelope and checks it is the one expected; text without the prefix is v1, which has no header to check.</summary>
    /// <exception cref="EnvelopeException">The envelope can't be opened or isn't the one expected.</exception>
    public static byte[] Open(string text, string syncKeyBase64, EnvelopeExpectation expect)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(expect);

        if (!IsV2(text))
            return OpenV1(text, syncKeyBase64);

        var bytes = DecodeBody(text);
        var headerLength = BinaryPrimitives.ReadUInt16BigEndian(bytes);
        if (bytes.Length < 2 + headerLength + NonceSize + TagSize)
            throw new EnvelopeException(EnvelopeException.Malformed, "The envelope is shorter than its header says.");

        var headerBytes = bytes.AsSpan(2, headerLength);
        var header = ReadHeader(headerBytes);

        byte[] plaintext;
        var key = DeriveEncryptionKey(syncKeyBase64);
        try
        {
            if (!string.Equals(header.KeyId, KeyIdOf(key), StringComparison.Ordinal))
                throw new EnvelopeException(EnvelopeException.KeyMismatch, "The envelope was sealed with a different sync key.");

            var nonceAt = 2 + headerLength;
            var cipherLength = bytes.Length - nonceAt - NonceSize - TagSize;
            plaintext = new byte[cipherLength];
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(bytes.AsSpan(nonceAt, NonceSize), bytes.AsSpan(nonceAt + NonceSize, cipherLength),
                    bytes.AsSpan(bytes.Length - TagSize), plaintext, headerBytes);
            }
            catch (CryptographicException ex)
            {
                throw new EnvelopeException(EnvelopeException.Tampered, "The envelope does not match its seal.", ex);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        // Checked after decrypting, so a mismatch is known to be a genuine envelope in the wrong place rather than damage.
        if (!string.Equals(header.Kind, expect.Kind, StringComparison.Ordinal))
            throw new EnvelopeException(EnvelopeException.WrongKind, $"Expected a {expect.Kind} envelope but this is a {header.Kind}.");
        if (!string.Equals(header.CompanyUid, expect.CompanyUid, StringComparison.Ordinal))
            throw new EnvelopeException(EnvelopeException.WrongCompany, "The envelope belongs to another company.");
        if (expect.Id != null && !string.Equals(header.Id, expect.Id, StringComparison.Ordinal))
            throw new EnvelopeException(EnvelopeException.WrongId, "The envelope's id is not the one expected.");

        return header.Gzip ? Gunzip(plaintext) : plaintext;
    }

    /// <summary>Reads a v2 envelope's header without the key, or null for v1 or unreadable text; nothing in it is verified until <see cref="Open"/> succeeds.</summary>
    public static EnvelopeHeader? PeekHeader(string text)
    {
        if (!IsV2(text))
            return null;
        try
        {
            var bytes = DecodeBody(text);
            var headerLength = BinaryPrimitives.ReadUInt16BigEndian(bytes);
            if (bytes.Length < 2 + headerLength)
                return null;
            var header = ReadHeader(bytes.AsSpan(2, headerLength));
            return new EnvelopeHeader(header.Kind, header.Id, header.CompanyUid, header.Gzip);
        }
        catch (EnvelopeException)
        {
            return null;
        }
    }

    private sealed record ParsedHeader(string KeyId, string Kind, string Id, string CompanyUid, bool Gzip);

    private static byte[] OpenV1(string text, string syncKeyBase64)
    {
        try
        {
            return SyncCrypto.Decrypt(text, syncKeyBase64);
        }
        catch (CryptographicException ex)
        {
            throw new EnvelopeException(EnvelopeException.Tampered, "The payload does not open with this sync key.", ex);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            throw new EnvelopeException(EnvelopeException.Malformed, "The payload is not a sync payload.", ex);
        }
    }

    private static byte[] DecodeBody(string text)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(text[Prefix.Length..]);
        }
        catch (FormatException ex)
        {
            throw new EnvelopeException(EnvelopeException.Malformed, "The envelope is not valid base64.", ex);
        }

        if (bytes.Length < 2)
            throw new EnvelopeException(EnvelopeException.Malformed, "The envelope is too short.");
        return bytes;
    }

    private static byte[] DeriveEncryptionKey(string syncKeyBase64)
    {
        ArgumentException.ThrowIfNullOrEmpty(syncKeyBase64);
        byte[] syncKey;
        try
        {
            syncKey = Convert.FromBase64String(syncKeyBase64);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("The sync key is not valid base64.", nameof(syncKeyBase64), ex);
        }

        try
        {
            if (syncKey.Length != 32)
                throw new ArgumentException("The sync key must be 32 bytes.", nameof(syncKeyBase64));
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, syncKey, 32, salt: null, info: EncryptionInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(syncKey);
        }
    }

    private static string KeyIdOf(byte[] encryptionKey) =>
        Convert.ToHexString(SHA256.HashData(encryptionKey).AsSpan(0, 4)).ToLowerInvariant();

    private static byte[] WriteHeader(string keyId, EnvelopeHeader header)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", HeaderVersion);
            writer.WriteString("kid", keyId);
            writer.WriteString("kind", header.Kind);
            writer.WriteString("id", header.Id);
            writer.WriteString("cu", header.CompanyUid);
            if (header.Gzip)
                writer.WriteString("z", GzipMarker);
            writer.WriteEndObject();
        }
        return buffer.ToArray();
    }

    private static ParsedHeader ReadHeader(ReadOnlySpan<byte> headerBytes)
    {
        try
        {
            var reader = new Utf8JsonReader(headerBytes);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("v", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var v) || v != HeaderVersion)
                throw new EnvelopeException(EnvelopeException.Malformed, "The envelope header has no version this app reads.");

            var gzip = false;
            if (root.TryGetProperty("z", out var z))
            {
                // An unknown compression must fail rather than hand back bytes nobody can read.
                if (z.ValueKind != JsonValueKind.String || z.GetString() != GzipMarker)
                    throw new EnvelopeException(EnvelopeException.Malformed, "The envelope uses a compression this app can't read.");
                gzip = true;
            }

            return new ParsedHeader(RequiredString(root, "kid"), RequiredString(root, "kind"), RequiredString(root, "id", allowEmpty: true),
                RequiredString(root, "cu"), gzip);
        }
        catch (JsonException ex)
        {
            throw new EnvelopeException(EnvelopeException.Malformed, "The envelope header is not JSON.", ex);
        }
    }

    private static string RequiredString(JsonElement root, string name, bool allowEmpty = false)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
            || value.GetString() is not { } text || (!allowEmpty && text.Length == 0))
            throw new EnvelopeException(EnvelopeException.Malformed, $"The envelope header has no {name}.");
        return text;
    }

    private static byte[] Gzip(ReadOnlySpan<byte> plaintext)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(plaintext);
        }
        return output.ToArray();
    }

    private static byte[] Gunzip(byte[] compressed)
    {
        try
        {
            using var input = new MemoryStream(compressed);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return output.ToArray();
        }
        catch (InvalidDataException ex)
        {
            throw new EnvelopeException(EnvelopeException.Malformed, "The envelope's compressed payload can't be read.", ex);
        }
    }
}
