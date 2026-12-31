using System.Globalization;
using System.Text;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>The corporation the file is for, which the tax software shows on import.</summary>
public sealed record GifiCompany(string Name, string Address, string City, string Province, string PostalCode, string Contact);

/// <summary>A statement as the standard ASCII GIFI file (.gfi) T2 software imports, with the header Caseware writes since CRA no longer publishes one.</summary>
public static class GifiFile
{
    public const string Extension = ".gfi";

    public static string Write(GifiStatement statement, GifiCompany company, DateTime yearEnd, DateTime createdAt, string appVersion)
    {
        var header = new[]
        {
            "GIFI01", "0001", "ASCII", "-", "L", "Argo Books", "", "", "", "", "Argo Books", appVersion, "02", "",
            company.Name, "", company.Address, company.City, company.Province, company.PostalCode, company.Contact,
            yearEnd.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "0900",
            createdAt.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture), ""
        };

        var text = new StringBuilder();
        text.Append(string.Join(",", header.Select(Quote))).Append(",\r\n");
        foreach (var line in statement.Lines)
            text.Append(Quote(line.Code)).Append(',').Append(line.Amount.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        return text.ToString();
    }

    public static byte[] Encode(string text) => Encoding.ASCII.GetBytes(text);

    private static string Quote(string value) => "\"" + ToAscii(value) + "\"";

    /// <summary>Accented letters lose their accents and anything else outside plain ASCII is dropped, as are quotes, which would end the field.</summary>
    public static string ToAscii(string value)
    {
        var text = new StringBuilder();
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (c is >= ' ' and <= '~' and not '"')
                text.Append(c);
            else if (char.IsWhiteSpace(c))
                text.Append(' ');
        }
        return text.ToString().Trim();
    }
}
