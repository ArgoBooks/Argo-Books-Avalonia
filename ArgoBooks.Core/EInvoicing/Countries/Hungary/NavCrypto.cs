using System.Security.Cryptography;
using System.Text;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>The hashes and the token decryption NAV's interface specification (section 1.5) asks for.</summary>
public static class NavCrypto
{
    /// <summary>The passwordHash element: SHA-512 of the technical user's password, in upper-case hex.</summary>
    public static string PasswordHash(string password) =>
        Convert.ToHexString(SHA512.HashData(Encoding.UTF8.GetBytes(password)));

    /// <summary>SHA3-512 of a UTF-8 string, in upper-case hex.</summary>
    public static string Sha3(string text) => Convert.ToHexString(Sha3_512.Hash(Encoding.UTF8.GetBytes(text)));

    /// <summary>The timestamp NAV signs: the request's UTC time as yyyyMMddHHmmss.</summary>
    public static string MaskedTimestamp(DateTime utc) => utc.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The requestSignature: SHA3-512 of request ID, masked timestamp, signing key and, in index order, each operation's own hash.</summary>
    public static string RequestSignature(string requestId, DateTime timestampUtc, string signingKey, IEnumerable<(string Operation, string Base64Data)>? operations = null)
    {
        var text = new StringBuilder(requestId).Append(MaskedTimestamp(timestampUtc)).Append(signingKey);
        foreach (var (operation, data) in operations ?? [])
            text.Append(Sha3(operation + data));
        return Sha3(text.ToString());
    }

    /// <summary>The exchange token tokenExchange returns, decrypted with AES-128 in ECB mode using the exchange key.</summary>
    public static string DecryptToken(string encodedToken, string exchangeKey)
    {
        using var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(exchangeKey);
        var plain = aes.DecryptEcb(Convert.FromBase64String(encodedToken), PaddingMode.PKCS7);
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>The reverse of <see cref="DecryptToken"/>, which tests use to make tokens the way NAV does.</summary>
    public static string EncryptToken(string token, string exchangeKey)
    {
        using var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(exchangeKey);
        return Convert.ToBase64String(aes.EncryptEcb(Encoding.UTF8.GetBytes(token), PaddingMode.PKCS7));
    }
}

/// <summary>SHA3-512 (FIPS 202) written out in full, because .NET only offers it where the operating system does and macOS does not.</summary>
public static class Sha3_512
{
    private const int Rate = 72;

    private static readonly ulong[] RoundConstants =
    [
        0x0000000000000001, 0x0000000000008082, 0x800000000000808A, 0x8000000080008000,
        0x000000000000808B, 0x0000000080000001, 0x8000000080008081, 0x8000000000008009,
        0x000000000000008A, 0x0000000000000088, 0x0000000080008009, 0x000000008000000A,
        0x000000008000808B, 0x800000000000008B, 0x8000000000008089, 0x8000000000008003,
        0x8000000000008002, 0x8000000000000080, 0x000000000000800A, 0x800000008000000A,
        0x8000000080008081, 0x8000000000008080, 0x0000000080000001, 0x8000000080008008
    ];

    private static readonly int[] Rotations =
    [
        0, 1, 62, 28, 27,
        36, 44, 6, 55, 20,
        3, 10, 43, 25, 39,
        41, 45, 15, 21, 8,
        18, 2, 61, 56, 14
    ];

    public static byte[] Hash(ReadOnlySpan<byte> data)
    {
        var state = new ulong[25];
        var block = new byte[Rate];
        var offset = 0;
        while (data.Length - offset >= Rate)
        {
            Absorb(state, data.Slice(offset, Rate));
            offset += Rate;
        }

        var rest = data[offset..];
        rest.CopyTo(block);
        block[rest.Length] = 0x06;
        block[Rate - 1] |= 0x80;
        Absorb(state, block);

        var output = new byte[64];
        for (var i = 0; i < 8; i++)
            BitConverter.TryWriteBytes(output.AsSpan(i * 8, 8), BitConverter.IsLittleEndian ? state[i] : System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(state[i]));
        return output;
    }

    private static void Absorb(ulong[] state, ReadOnlySpan<byte> block)
    {
        for (var i = 0; i < Rate / 8; i++)
            state[i] ^= System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(block.Slice(i * 8, 8));
        Permute(state);
    }

    private static void Permute(ulong[] a)
    {
        Span<ulong> c = stackalloc ulong[5];
        Span<ulong> b = stackalloc ulong[25];
        for (var round = 0; round < 24; round++)
        {
            for (var x = 0; x < 5; x++)
                c[x] = a[x] ^ a[x + 5] ^ a[x + 10] ^ a[x + 15] ^ a[x + 20];
            for (var x = 0; x < 5; x++)
            {
                var d = c[(x + 4) % 5] ^ ulong.RotateLeft(c[(x + 1) % 5], 1);
                for (var y = 0; y < 25; y += 5)
                    a[y + x] ^= d;
            }

            for (var x = 0; x < 5; x++)
            {
                for (var y = 0; y < 5; y++)
                    b[y + 5 * ((2 * x + 3 * y) % 5)] = ulong.RotateLeft(a[x + 5 * y], Rotations[x + 5 * y]);
            }

            for (var y = 0; y < 25; y += 5)
            {
                for (var x = 0; x < 5; x++)
                    a[y + x] = b[y + x] ^ (~b[y + (x + 1) % 5] & b[y + (x + 2) % 5]);
            }

            a[0] ^= RoundConstants[round];
        }
    }
}
