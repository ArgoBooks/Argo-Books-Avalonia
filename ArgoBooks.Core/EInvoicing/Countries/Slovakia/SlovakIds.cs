using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ArgoBooks.Core.EInvoicing.Slovak;

/// <summary>The Slovak identifiers an e-invoice carries: the DIČ, the IČ DPH and the invoice's UUID.</summary>
public static class SlovakIds
{
    /// <summary>The Peppol participant scheme for a Slovak DIČ, which every Slovak seller and buyer is addressed by.</summary>
    public const string DicScheme = "0245";

    /// <summary>The fixed namespace of the invoice UUID in the Slovak Solution Architecture v1.2.2, section 9.2.3 (ID-BDID-01).</summary>
    public static readonly Guid InvoiceNamespace = new("e0bc4ac8-b025-46e5-a76d-0c893fc3027e");

    /// <summary>The ten-digit DIČ in a DIČ or an IČ DPH, whose ten digits are the DIČ, or null when it isn't one.</summary>
    public static string? Dic(string? value)
    {
        var text = Compact(value);
        if (text.StartsWith("SK", StringComparison.OrdinalIgnoreCase))
            text = text[2..];
        return text.Length == 10 && text.All(char.IsAsciiDigit) ? text : null;
    }

    /// <summary>An IČ DPH as SK and ten digits, or null when it isn't one.</summary>
    public static string? IcDph(string? value)
    {
        var text = Compact(value);
        return text.Length == 12 && text.StartsWith("SK", StringComparison.OrdinalIgnoreCase) && text[2] != '0' && text[2..].All(char.IsAsciiDigit)
            ? "SK" + text[2..]
            : null;
    }

    /// <summary>The invoice's UUID version 5, from BT-34's scheme and value, BT-3, BT-1 and BT-2 joined with single spaces.</summary>
    public static Guid InvoiceUuid(string scheme, string seller, string typeCode, string number, DateOnly issueDate)
    {
        var name = string.Join(' ', scheme.Trim(), seller.Trim(), typeCode.Trim(), number.Trim(), issueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return Version5(InvoiceNamespace, name);
    }

    /// <summary>A name-based UUID version 5 (RFC 9562, section 5.5): SHA-1 of the namespace and the UTF-8 name.</summary>
    public static Guid Version5(Guid space, string name)
    {
        var input = new byte[16 + Encoding.UTF8.GetByteCount(name)];
        space.TryWriteBytes(input, bigEndian: true, out _);
        Encoding.UTF8.GetBytes(name, input.AsSpan(16));
        var hash = SHA1.HashData(input);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    private static string Compact(string? value) =>
        value == null ? string.Empty : new string(value.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '/')).ToArray());
}
