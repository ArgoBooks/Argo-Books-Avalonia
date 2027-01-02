using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using ArgoBooks.Core.Models.India;

namespace ArgoBooks.Core.Services.India;

/// <summary>Why a chosen file couldn't be read as GSTR-2B.</summary>
public enum Gstr2bReadError
{
    None,

    /// <summary>The file is GSTR-2A, which GSTR-3B doesn't use.</summary>
    IsGstr2a,

    NotGstr2b
}

/// <summary>A GSTR-2B read from a file, or why it couldn't be.</summary>
public sealed record Gstr2bReadResult(Gstr2bStatement? Statement, Gstr2bReadError Error)
{
    public bool IsRead => Statement != null;
}

/// <summary>Reads the GSTR-2B JSON the GST portal gives under Returns Dashboard › GSTR-2B › Download › Generate JSON file to download, on its own or in a .zip.</summary>
public static class Gstr2bReader
{
    // The portal's download wraps the return in "data"; GSTR-2A and GSTR-1 files carry their period as "fp" at the top.
    private static readonly string[] Gstr1OnlyKeys = ["b2cs", "b2cl", "hsn", "doc_issue", "nil", "exp", "at", "txpd", "cdnur"];
    private static readonly string[] Gstr2aSections = ["b2b", "b2ba", "cdn", "cdna", "isd", "isda", "impg", "impgsez", "tds", "tcs", "ecom", "ecoma", "amdhist"];

    public static Gstr2bReadResult Read(string path) => Read(File.ReadAllBytes(path), Path.GetFileName(path));

    public static Gstr2bReadResult Read(byte[] bytes, string fileName)
    {
        if (bytes.Length >= 4 && bytes[0] == 'P' && bytes[1] == 'K' && bytes[2] == 3 && bytes[3] == 4)
            return ReadZip(bytes, fileName);

        var result = ReadJson(bytes);
        if (result.Statement != null)
            result.Statement.FileName = fileName;
        return result;
    }

    // The download can be a .zip holding several JSON files, each with part of the documents.
    private static Gstr2bReadResult ReadZip(byte[] bytes, string fileName)
    {
        Gstr2bStatement? merged = null;
        var error = Gstr2bReadError.NotGstr2b;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            foreach (var entry in zip.Entries.Where(e => e.Name.Length > 0).OrderBy(e => e.FullName, StringComparer.Ordinal))
            {
                using var stream = entry.Open();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                var part = ReadJson(copy.ToArray());
                if (part.Statement is not { } read)
                {
                    if (part.Error == Gstr2bReadError.IsGstr2a)
                        error = part.Error;
                    continue;
                }

                if (merged == null)
                {
                    merged = read;
                }
                else if (string.Equals(merged.Gstin, read.Gstin, StringComparison.OrdinalIgnoreCase) && merged.ReturnPeriod == read.ReturnPeriod)
                {
                    merged.Documents.AddRange(read.Documents);
                    merged.Rejected.AddRange(read.Rejected);
                }
            }
        }
        catch (InvalidDataException)
        {
            return new Gstr2bReadResult(null, Gstr2bReadError.NotGstr2b);
        }

        if (merged == null)
            return new Gstr2bReadResult(null, error);
        merged.FileName = fileName;
        return new Gstr2bReadResult(merged, Gstr2bReadError.None);
    }

    private static Gstr2bReadResult ReadJson(byte[] bytes)
    {
        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try
        {
            using var json = JsonDocument.Parse(bytes.AsMemory(start), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new Gstr2bReadResult(null, Gstr2bReadError.NotGstr2b);

            var data = root.TryGetProperty("data", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object ? wrapped : root;
            if (data.TryGetProperty("rtnprd", out _) || data.TryGetProperty("docdata", out _))
                return Statement(data);

            return new Gstr2bReadResult(null, IsGstr2a(root) ? Gstr2bReadError.IsGstr2a : Gstr2bReadError.NotGstr2b);
        }
        catch (JsonException)
        {
            return new Gstr2bReadResult(null, Gstr2bReadError.NotGstr2b);
        }
    }

    private static bool IsGstr2a(JsonElement root)
    {
        if (!root.TryGetProperty("fp", out _) || Gstr1OnlyKeys.Any(key => root.TryGetProperty(key, out _)))
            return false;

        // GSTR-1 shares the b2b table with GSTR-2A, but only GSTR-2A gives each supplier's filing status.
        foreach (var section in Gstr2aSections)
        {
            if (!root.TryGetProperty(section, out var rows) || rows.ValueKind != JsonValueKind.Array)
                continue;
            if (section is not ("b2b" or "b2ba"))
                return true;
            if (rows.EnumerateArray().Any(r => r.ValueKind == JsonValueKind.Object && (r.TryGetProperty("cfs", out _) || r.TryGetProperty("cfs3b", out _))))
                return true;
        }

        return false;
    }

    private static Gstr2bReadResult Statement(JsonElement data)
    {
        var period = Text(data, "rtnprd");
        if (!TryPeriod(period, out _))
            return new Gstr2bReadResult(null, Gstr2bReadError.NotGstr2b);

        var statement = new Gstr2bStatement
        {
            Gstin = Text(data, "gstin").ToUpperInvariant(),
            ReturnPeriod = period,
            GeneratedOn = Date(data, "gendt"),
        };
        if (data.TryGetProperty("docdata", out var documents) && documents.ValueKind == JsonValueKind.Object)
            statement.Documents.AddRange(Documents(documents));
        if (data.TryGetProperty("docRejdata", out var rejected) && rejected.ValueKind == JsonValueKind.Object)
            statement.Rejected.AddRange(Documents(rejected));
        return new Gstr2bReadResult(statement, Gstr2bReadError.None);
    }

    /// <summary>The first day of the month a GSTR-2B period such as 122026 stands for.</summary>
    public static bool TryPeriod(string? period, out DateTime month)
    {
        month = default;
        if (period is not { Length: 6 }
            || !int.TryParse(period.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m) || m is < 1 or > 12
            || !int.TryParse(period.AsSpan(2, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) || y is < 2017 or > 2100)
            return false;
        month = new DateTime(y, m, 1);
        return true;
    }

    private static IEnumerable<Gstr2bDocument> Documents(JsonElement docdata)
    {
        foreach (var section in docdata.EnumerateObject())
        {
            if (section.Value.ValueKind != JsonValueKind.Array)
                continue;
            var name = section.Name.ToLowerInvariant();
            foreach (var row in section.Value.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object))
            {
                var documents = name switch
                {
                    "b2b" or "b2ba" or "ecom" or "ecoma" => SupplierRows(row, "inv", name, Invoice),
                    "cdnr" or "cdnra" => SupplierRows(row, "nt", name, Note),
                    "isd" or "isda" => SupplierRows(row, "doclist", name, Isd),
                    "impgsez" => SupplierRows(row, "boe", name, BillOfEntry),
                    "impg" => [BillOfEntry(row, name, "", "")],
                    _ => []
                };
                foreach (var document in documents)
                    yield return document;
            }
        }
    }

    private static IEnumerable<Gstr2bDocument> SupplierRows(JsonElement supplier, string listName, string section,
        Func<JsonElement, string, string, string, Gstr2bDocument> read)
    {
        if (!supplier.TryGetProperty(listName, out var list) || list.ValueKind != JsonValueKind.Array)
            yield break;

        var gstin = Text(supplier, "ctin").ToUpperInvariant();
        var name = Text(supplier, "trdnm");
        var period = NullIfEmpty(Text(supplier, "supprd"));
        var filedOn = Date(supplier, "supfildt");
        foreach (var row in list.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object))
            yield return read(row, section, gstin, name) with { SupplierPeriod = period, SupplierFiledOn = filedOn };
    }

    private static Gstr2bDocument Invoice(JsonElement row, string section, string gstin, string name) =>
        Amounts(row) with
        {
            Section = section,
            Kind = Gstr2bDocumentKind.Invoice,
            SupplierGstin = gstin,
            SupplierName = name,
            Number = Text(row, "inum"),
            OriginalNumber = NullIfEmpty(Text(row, "oinum")),
            Date = Date(row, "dt") ?? default,
            Value = Number(row, "val"),
            PlaceOfSupply = NullIfEmpty(Text(row, "pos")),
            ReverseCharge = Text(row, "rev") == "Y",
            CreditAvailable = Text(row, "itcavl") != "N",
            NoCreditReason = NullIfEmpty(Text(row, "rsn")),
        };

    private static Gstr2bDocument Note(JsonElement row, string section, string gstin, string name) =>
        Invoice(row, section, gstin, name) with
        {
            Kind = Text(row, "typ") == "D" ? Gstr2bDocumentKind.DebitNote : Gstr2bDocumentKind.CreditNote,
            Number = Text(row, "ntnum"),
            OriginalNumber = NullIfEmpty(Text(row, "ontnum")),
        };

    private static Gstr2bDocument Isd(JsonElement row, string section, string gstin, string name) =>
        Amounts(row) with
        {
            Section = section,
            Kind = Text(row, "doctyp") == "ISDC" ? Gstr2bDocumentKind.IsdCreditNote : Gstr2bDocumentKind.IsdInvoice,
            SupplierGstin = gstin,
            SupplierName = name,
            Number = Text(row, "docnum"),
            OriginalNumber = NullIfEmpty(Text(row, "odocnum")),
            Date = Date(row, "docdt") ?? default,
            CreditAvailable = Text(row, "itcelg") != "N",
        };

    private static Gstr2bDocument BillOfEntry(JsonElement row, string section, string gstin, string name) =>
        Amounts(row) with
        {
            Section = section,
            Kind = Gstr2bDocumentKind.BillOfEntry,
            SupplierGstin = gstin,
            SupplierName = name,
            Number = Text(row, "boenum"),
            Date = Date(row, "boedt") ?? default,
            PlaceOfSupply = NullIfEmpty(Text(row, "portcode")),
        };

    // Before IMS, each document listed its amounts by rate under "items"; since October 2024 they sit on the document.
    private static Gstr2bDocument Amounts(JsonElement row)
    {
        if (row.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            var lines = items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).ToList();
            return new Gstr2bDocument
            {
                Taxable = lines.Sum(i => Number(i, "txval")),
                Igst = lines.Sum(i => Number(i, "igst")),
                Cgst = lines.Sum(i => Number(i, "cgst")),
                Sgst = lines.Sum(i => Number(i, "sgst")),
                Cess = lines.Sum(i => Number(i, "cess")),
            };
        }

        return new Gstr2bDocument
        {
            Taxable = Number(row, "txval"),
            Igst = Number(row, "igst"),
            Cgst = Number(row, "cgst"),
            Sgst = Number(row, "sgst"),
            Cess = Number(row, "cess"),
        };
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString()?.Trim() ?? "",
                JsonValueKind.Number => value.GetRawText(),
                _ => ""
            }
            : "";

    private static string? NullIfEmpty(string text) => text.Length > 0 ? text : null;

    private static decimal Number(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
            return 0m;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
            return number;
        return value.ValueKind == JsonValueKind.String
            && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0m;
    }

    private static DateTime? Date(JsonElement element, string name) =>
        DateTime.TryParseExact(Text(element, name), "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
}
