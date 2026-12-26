using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace ArgoBooks.Shared.Mobile.V2.Storage;

// A file sealed by the vault that can't be opened: damaged, or sealed with a key this phone no longer has.
internal sealed class LocalVaultException(string message, bool otherKey, Exception? inner = null) : Exception(message, inner)
{
    public bool OtherKey { get; } = otherKey;
}

// Encrypts what the phone keeps on disk with a random key held in secure storage, so a copied file or backup shows nothing.
internal sealed class LocalVault
{
    public const string KeyName = "phone_local_key_v1";

    private static readonly byte[] Magic = "ABV1"u8.ToArray();
    private const int KeyIdSize = 4;
    private const int HeaderSize = 4 + KeyIdSize + 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const byte GzipFlag = 1;

    private readonly byte[] _key;
    private readonly byte[] _keyId;

    private LocalVault(byte[] key)
    {
        _key = key;
        _keyId = SHA256.HashData(key).AsSpan(0, KeyIdSize).ToArray();
    }

    internal static LocalVault FromKey(byte[] key) => new(key);

    // Reads the key, making one on first use; a secure store that throws stops here, so no new key ever hides the old files.
    public static async Task<LocalVault> OpenAsync(ISecureStore store)
    {
        var text = await store.GetAsync(KeyName).ConfigureAwait(false);
        if (TryDecode(text, out var key))
            return new LocalVault(key);

        key = RandomNumberGenerator.GetBytes(32);
        var encoded = Convert.ToBase64String(key);
        await store.SetAsync(KeyName, encoded).ConfigureAwait(false);
        var stored = await store.GetAsync(KeyName).ConfigureAwait(false);
        if (!string.Equals(stored, encoded, StringComparison.Ordinal))
            throw new InvalidOperationException("The phone's secure storage didn't keep the key for the books.");
        return new LocalVault(key);
    }

    public byte[] Seal(ReadOnlySpan<byte> plaintext, string purpose, bool gzip = false)
    {
        var body = gzip ? Gzip(plaintext) : plaintext.ToArray();
        var sealedBytes = new byte[HeaderSize + NonceSize + TagSize + body.Length];
        Magic.CopyTo(sealedBytes, 0);
        _keyId.CopyTo(sealedBytes, Magic.Length);
        sealedBytes[HeaderSize - 1] = gzip ? GzipFlag : (byte)0;
        var nonce = sealedBytes.AsSpan(HeaderSize, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, body, sealedBytes.AsSpan(HeaderSize + NonceSize + TagSize), sealedBytes.AsSpan(HeaderSize + NonceSize, TagSize),
            AssociatedData(sealedBytes.AsSpan(0, HeaderSize), purpose));
        return sealedBytes;
    }

    public byte[] Open(ReadOnlySpan<byte> sealedBytes, string purpose)
    {
        if (sealedBytes.Length < HeaderSize + NonceSize + TagSize || !sealedBytes[..Magic.Length].SequenceEqual(Magic))
            throw new LocalVaultException("The file isn't one this app wrote.", otherKey: false);
        if (!sealedBytes.Slice(Magic.Length, KeyIdSize).SequenceEqual(_keyId))
            throw new LocalVaultException("The file was sealed with a key this phone no longer has.", otherKey: true);

        var flags = sealedBytes[HeaderSize - 1];
        var cipher = sealedBytes[(HeaderSize + NonceSize + TagSize)..];
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(sealedBytes.Slice(HeaderSize, NonceSize), cipher, sealedBytes.Slice(HeaderSize + NonceSize, TagSize), plain,
                AssociatedData(sealedBytes[..HeaderSize], purpose));
        }
        catch (CryptographicException ex)
        {
            throw new LocalVaultException("The file is damaged.", otherKey: false, ex);
        }

        if ((flags & GzipFlag) == 0)
            return plain;
        try
        {
            using var input = new MemoryStream(plain);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return output.ToArray();
        }
        catch (InvalidDataException ex)
        {
            throw new LocalVaultException("The file is damaged.", otherKey: false, ex);
        }
    }

    // The purpose ties a file to what it holds, so one company's or op's file can't be read as another's.
    private static byte[] AssociatedData(ReadOnlySpan<byte> header, string purpose)
    {
        var purposeBytes = Encoding.UTF8.GetBytes(purpose);
        var data = new byte[header.Length + 4 + purposeBytes.Length];
        header.CopyTo(data);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(header.Length), purposeBytes.Length);
        purposeBytes.CopyTo(data, header.Length + 4);
        return data;
    }

    private static bool TryDecode(string? text, out byte[] key)
    {
        key = [];
        if (string.IsNullOrWhiteSpace(text))
            return false;
        try
        {
            key = Convert.FromBase64String(text);
            return key.Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Gzip(ReadOnlySpan<byte> plaintext)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(plaintext);
        return output.ToArray();
    }
}
