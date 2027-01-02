using System.Security.Cryptography;
using System.Text;

namespace ArgoBooks.Core.Services.Brazil;

/// <summary>The identifiers of the national NFS-e layout 1.02: the DPS id the app sends and the access key the Sefin Nacional returns.</summary>
public static class NfseKeys
{
    private const string KeyLetters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    /// <summary>The DPS id: "DPS", the city (7), 2 for a CNPJ (1), the CNPJ (14), the series (5) and the DPS number (15).</summary>
    public static string DpsId(string city, string cnpj, string series, long number) =>
        $"DPS{city}2{cnpj.PadLeft(14, '0')}{series.PadLeft(5, '0')}{number.ToString().PadLeft(15, '0')}";

    /// <summary>
    /// The 50-character access key: the city (7), the generating environment (1, 2 for the Sefin Nacional), 2 for a CNPJ (1), the CNPJ (14),
    /// the NFS-e number (13), the year and month (4), the DPS series (5), four random letters or digits and a modulo 11 check digit.
    /// </summary>
    public static string AccessKey(string city, string cnpj, long nfseNumber, DateTime issued, string series, string? seed = null)
    {
        var body = $"{city}22{cnpj.PadLeft(14, '0')}{nfseNumber.ToString().PadLeft(13, '0')}{issued:yyMM}{series.PadLeft(5, '0')}{Random4(seed)}";
        return body + CheckDigit(body);
    }

    /// <summary>The modulo 11 check digit over the key's 49 characters, weights 2 to 9 from the right; a letter counts as its code less 48.</summary>
    public static int CheckDigit(string body)
    {
        var sum = 0;
        var weight = 2;
        for (var i = body.Length - 1; i >= 0; i--)
        {
            sum += (body[i] - '0') * weight;
            weight = weight == 9 ? 2 : weight + 1;
        }
        var rest = sum % 11;
        return rest < 2 ? 0 : 11 - rest;
    }

    public static string PublicLookupUrl(string key) => "https://www.nfse.gov.br/ConsultaPublica/?tpc=1&chave=" + key;

    /// <summary>The key printed in groups of four, as a person reads it out.</summary>
    public static string Grouped(string key) => string.Join(' ', Enumerable.Range(0, (key.Length + 3) / 4).Select(i => key.Substring(i * 4, Math.Min(4, key.Length - i * 4))));

    private static string Random4(string? seed)
    {
        var bytes = seed == null ? RandomNumberGenerator.GetBytes(4) : SHA256.HashData(Encoding.UTF8.GetBytes(seed))[..4];
        return new string(bytes.Select(b => KeyLetters[b % KeyLetters.Length]).ToArray());
    }
}
