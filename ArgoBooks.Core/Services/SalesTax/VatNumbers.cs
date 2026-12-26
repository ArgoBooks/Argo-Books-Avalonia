namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A light check that a customer's tax number can be a VAT number issued in a bloc member country, so typed text such as "n/a" never zero-rates a sale (VAT Directive art. 138(1)(b) and art. 215).</summary>
public static class VatNumbers
{
    /// <summary>Whether the number, with spaces, dots and dashes ignored, carries the member's prefix or none, and then up to 12 letters and digits with at least 2 digits.</summary>
    public static bool CouldBeFrom(string? memberCountry, string? taxNumber)
    {
        if (string.IsNullOrWhiteSpace(taxNumber) || string.IsNullOrWhiteSpace(memberCountry))
        {
            return false;
        }

        string country = memberCountry.Trim().ToUpperInvariant();
        string plain = new string(taxNumber.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (plain.Length > 2 && char.IsLetter(plain[0]) && char.IsLetter(plain[1]))
        {
            string prefix = plain[..2];
            // Greek numbers use the prefix EL rather than the country's ISO code.
            bool own = prefix == country || (country == "GR" && prefix == "EL");
            if (!own)
            {
                return false;
            }

            plain = plain[2..];
        }

        return plain.Length <= 12 && plain.Count(char.IsDigit) >= 2;
    }
}
