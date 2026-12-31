using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>SdI's file names (IT, the sender's partita IVA, an underscore and a 5-character progressive) and Italian tax numbers.</summary>
public static class ItalyFiles
{
    private const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>The progressive in base 36, padded to 5 characters, so 99,999 files are not the limit.</summary>
    public static string Progressive(int value)
    {
        if (value <= 0)
            return "00000";

        var chars = new Stack<char>();
        for (var rest = value; rest > 0; rest /= 36)
            chars.Push(Digits[rest % 36]);
        return new string([.. chars]).PadLeft(5, '0');
    }

    public static string FileName(EInvoiceDocument document, string progressive) =>
        $"IT{SenderId(document)}_{progressive}.xml";

    /// <summary>The name the next file will get, which the rejected-invoice window shows before it is sent again.</summary>
    public static string NextFileName(CompanyData data)
    {
        var home = SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.IsHome && !r.IsOss && !string.IsNullOrWhiteSpace(r.Number));
        var id = FatturaPaWriter.SplitVat(home?.Number, "IT").Code;
        return $"IT{id}_{Progressive((data.Settings.EInvoicing?.Italy?.LastProgressive ?? 0) + 1)}.xml";
    }

    /// <summary>The partita IVA of whoever sends the file: the seller, or the buyer on a self-invoice for a purchase from abroad.</summary>
    public static string SenderId(EInvoiceDocument document)
    {
        var selfBilled = document.Country.Italy?.DocumentType is "TD17" or "TD18" or "TD19";
        var party = selfBilled ? document.Buyer : document.Seller;
        return FatturaPaWriter.SplitVat(party.VatId, "IT").Code;
    }

    /// <summary>A partita IVA of 11 digits whose last digit is the check digit.</summary>
    public static bool IsPartitaIva(string? value)
    {
        if (value is not { Length: 11 } || !value.All(char.IsAsciiDigit))
            return false;

        var sum = 0;
        for (var i = 0; i < 10; i++)
        {
            var digit = value[i] - '0';
            if (i % 2 == 1)
            {
                digit *= 2;
                if (digit > 9)
                    digit -= 9;
            }
            sum += digit;
        }
        return (10 - sum % 10) % 10 == value[10] - '0';
    }

    /// <summary>The value cleaned to a codice fiscale's form, 16 letters and digits for a person or 11 digits for a company, or null.</summary>
    public static string? CodiceFiscale(string? value)
    {
        var clean = value?.Replace(" ", "").Trim().ToUpperInvariant();
        if (clean is { Length: 13 } && clean.StartsWith("IT", StringComparison.Ordinal) && clean[2..].All(char.IsAsciiDigit))
            clean = clean[2..];
        return clean switch
        {
            { Length: 16 } when clean.All(char.IsAsciiLetterOrDigit) => clean,
            { Length: 11 } when clean.All(char.IsAsciiDigit) => clean,
            _ => null
        };
    }
}
