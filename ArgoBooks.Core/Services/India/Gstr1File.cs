using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;

namespace ArgoBooks.Core.Services.India;

/// <summary>One upload file: its name and its JSON.</summary>
public sealed record Gstr1FilePart(string FileName, string Json);

/// <summary>What an earlier download of the same return left in a folder: parts a new download writes over beside its first file, and files it no longer writes, whose figures are out of date.</summary>
public sealed record Gstr1EarlierFiles(IReadOnlyList<string> Replaced, IReadOnlyList<string> Stale)
{
    public bool Any => Replaced.Count > 0 || Stale.Count > 0;
}

/// <summary>
/// The file the GST portal's "Prepare offline" upload takes for GSTR-1 or the IFF, laid out as GSTN's offline tool writes it,
/// split into several files when it would be over the portal's 5 MB.
/// </summary>
public static class Gstr1File
{
    /// <summary>The largest file the portal takes.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>The tables whose documents the file lists one by one; table 7 and table 8 are totals.</summary>
    private static readonly Gstr1Table[] Listed =
    [
        Gstr1Table.B2b, Gstr1Table.B2bReverseCharge, Gstr1Table.Sez, Gstr1Table.B2cl, Gstr1Table.Exports,
        Gstr1Table.NotesRegistered, Gstr1Table.NotesUnregistered
    ];

    /// <summary>The return period as the file gives it: the month, or a quarter's last month, as MMYYYY.</summary>
    public static string Period(Gstr1Return ret) => ret.PeriodEnd.ToString("MMyyyy", CultureInfo.InvariantCulture);

    public static string FileName(Gstr1Return ret) => $"{(ret.IsIff ? "IFF" : "GSTR1")}_{ret.Gstin}_{Period(ret)}.json";

    /// <summary>
    /// The files in a folder, by name, that an earlier download of the return left and that saving <paramref name="parts"/> there,
    /// the first under <paramref name="chosenName"/>, writes over or leaves out of date. The save dialog asks about the first file itself.
    /// </summary>
    public static Gstr1EarlierFiles EarlierFiles(Gstr1Return ret, IReadOnlyList<Gstr1FilePart> parts, string chosenName, IEnumerable<string> namesInFolder)
    {
        string stem = Path.GetFileNameWithoutExtension(FileName(ret));
        var besideFirst = parts.Skip(1).Select(p => p.FileName).Where(n => !n.Equals(chosenName, StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = namesInFolder.Where(n => IsDownloadOf(n, stem) && !n.Equals(chosenName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Length).ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new Gstr1EarlierFiles(names.Where(besideFirst.Contains).ToList(), names.Where(n => !besideFirst.Contains(n)).ToList());
    }

    // A download is the return in one file, GSTR1_<gstin>_<MMyyyy>.json, or split into numbered parts, GSTR1_<gstin>_<MMyyyy>_<n>.json.
    private static bool IsDownloadOf(string name, string stem)
    {
        if (!name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return false;
        string rest = name[stem.Length..^".json".Length];
        return rest.Length == 0 || (rest.Length > 1 && rest[0] == '_' && rest[1..].All(char.IsAsciiDigit));
    }

    /// <summary>The whole return as one file.</summary>
    public static string Build(Gstr1Return ret) => Write(ret, ListedDocuments(ret), summaries: true);

    /// <summary>The return as files of at most <paramref name="maxBytes"/> each: the documents shared out in order, and the totals, HSN summary and documents issued in the first.</summary>
    public static IReadOnlyList<Gstr1FilePart> Parts(Gstr1Return ret, int maxBytes = MaxBytes)
    {
        string whole = Build(ret);
        if (Encoding.UTF8.GetByteCount(whole) <= maxBytes)
        {
            return [new Gstr1FilePart(FileName(ret), whole)];
        }

        var documents = ListedDocuments(ret);
        for (int count = 2; count <= Math.Max(2, documents.Count); count++)
        {
            int size = (documents.Count + count - 1) / count;
            var files = Enumerable.Range(0, count)
                .Select(i => Write(ret, documents.Skip(i * size).Take(size).ToList(), summaries: i == 0))
                .ToList();
            if (files.All(f => Encoding.UTF8.GetByteCount(f) <= maxBytes))
            {
                string stem = Path.GetFileNameWithoutExtension(FileName(ret));
                return files.Select((f, i) => new Gstr1FilePart($"{stem}_{i + 1}.json", f)).ToList();
            }
        }

        return [new Gstr1FilePart(FileName(ret), whole)];
    }

    private static List<Gstr1Document> ListedDocuments(Gstr1Return ret) => ret.Documents.Where(d => Listed.Contains(d.Table)).ToList();

    private static string Write(Gstr1Return ret, IReadOnlyList<Gstr1Document> documents, bool summaries)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("gstin", ret.Gstin);
            json.WriteString("fp", Period(ret));
            WriteB2b(json, documents.Where(d => d.Table is Gstr1Table.B2b or Gstr1Table.B2bReverseCharge or Gstr1Table.Sez).ToList());
            WriteB2cl(json, documents.Where(d => d.Table == Gstr1Table.B2cl).ToList());
            WriteExports(json, documents.Where(d => d.Table == Gstr1Table.Exports).ToList());
            WriteCdnr(json, documents.Where(d => d.Table == Gstr1Table.NotesRegistered).ToList());
            WriteCdnur(json, documents.Where(d => d.Table == Gstr1Table.NotesUnregistered).ToList());
            if (summaries && !ret.IsIff)
            {
                WriteB2cs(json, ret.B2cs);
                WriteNil(json, ret.Nil);
                WriteHsn(json, ret);
                WriteDocuments(json, ret.DocumentsIssued);
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteB2b(Utf8JsonWriter json, List<Gstr1Document> documents)
    {
        if (documents.Count == 0) return;
        json.WriteStartArray("b2b");
        foreach (var buyer in documents.GroupBy(d => d.Gstin!))
        {
            json.WriteStartObject();
            json.WriteString("ctin", buyer.Key);
            json.WriteStartArray("inv");
            foreach (Gstr1Document doc in buyer)
            {
                json.WriteStartObject();
                json.WriteString("inum", doc.Number);
                json.WriteString("idt", Date(doc.Date));
                Money(json, "val", doc.Value);
                json.WriteString("pos", doc.PlaceOfSupply.Code);
                json.WriteString("rchrg", doc.ReverseCharge ? "Y" : "N");
                json.WriteString("inv_typ", doc.InvoiceType);
                WriteItems(json, doc, nested: true);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteB2cl(Utf8JsonWriter json, List<Gstr1Document> documents)
    {
        if (documents.Count == 0) return;
        json.WriteStartArray("b2cl");
        foreach (var place in documents.GroupBy(d => d.PlaceOfSupply.Code))
        {
            json.WriteStartObject();
            json.WriteString("pos", place.Key);
            json.WriteStartArray("inv");
            foreach (Gstr1Document doc in place)
            {
                json.WriteStartObject();
                json.WriteString("inum", doc.Number);
                json.WriteString("idt", Date(doc.Date));
                Money(json, "val", doc.Value);
                WriteItems(json, doc, nested: true);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteExports(Utf8JsonWriter json, List<Gstr1Document> documents)
    {
        if (documents.Count == 0) return;
        json.WriteStartArray("exp");
        foreach (var kind in documents.GroupBy(d => d.ExportType ?? "WOPAY"))
        {
            json.WriteStartObject();
            json.WriteString("exp_typ", kind.Key);
            json.WriteStartArray("inv");
            foreach (Gstr1Document doc in kind)
            {
                json.WriteStartObject();
                json.WriteString("inum", doc.Number);
                json.WriteString("idt", Date(doc.Date));
                Money(json, "val", doc.Value);
                if (doc.PortCode != null) json.WriteString("sbpcode", doc.PortCode);
                if (doc.ShippingBillNumber != null) json.WriteString("sbnum", doc.ShippingBillNumber);
                if (doc.ShippingBillDate is { } shipped) json.WriteString("sbdt", Date(shipped));
                WriteItems(json, doc, nested: false);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteCdnr(Utf8JsonWriter json, List<Gstr1Document> notes)
    {
        if (notes.Count == 0) return;
        json.WriteStartArray("cdnr");
        foreach (var buyer in notes.GroupBy(d => d.Gstin!))
        {
            json.WriteStartObject();
            json.WriteString("ctin", buyer.Key);
            json.WriteStartArray("nt");
            foreach (Gstr1Document note in buyer)
            {
                json.WriteStartObject();
                json.WriteString("ntty", note.Source == Gstr1Source.CreditNote ? "C" : "D");
                json.WriteString("nt_num", note.Number);
                json.WriteString("nt_dt", Date(note.Date));
                Money(json, "val", Math.Abs(note.Value));
                json.WriteString("pos", note.PlaceOfSupply.Code);
                json.WriteString("rchrg", note.ReverseCharge ? "Y" : "N");
                json.WriteString("inv_typ", note.InvoiceType);
                WriteItems(json, note, nested: true);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteCdnur(Utf8JsonWriter json, List<Gstr1Document> notes)
    {
        if (notes.Count == 0) return;
        json.WriteStartArray("cdnur");
        foreach (Gstr1Document note in notes)
        {
            json.WriteStartObject();
            string type = UnregisteredNoteType(note);
            json.WriteString("typ", type);
            json.WriteString("ntty", note.Source == Gstr1Source.CreditNote ? "C" : "D");
            json.WriteString("nt_num", note.Number);
            json.WriteString("nt_dt", Date(note.Date));
            Money(json, "val", Math.Abs(note.Value));
            if (type == "B2CL") json.WriteString("pos", note.PlaceOfSupply.Code);
            WriteItems(json, note, nested: true);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    /// <summary>What the portal calls a note to a consumer: B2CL for a sale in table 5, EXPWP or EXPWOP for an export with or without IGST.</summary>
    public static string UnregisteredNoteType(Gstr1Document note) => note.ExportType switch
    {
        "WPAY" => "EXPWP",
        "WOPAY" => "EXPWOP",
        _ => "B2CL"
    };

    // Notes go in the file as positive amounts, with ntty saying whether they credit or debit.
    private static void WriteItems(Utf8JsonWriter json, Gstr1Document doc, bool nested)
    {
        decimal Out(decimal amount) => doc.IsNote ? Math.Abs(amount) : amount;
        json.WriteStartArray("itms");
        int number = 1;
        foreach (Gstr1Item item in doc.Items)
        {
            json.WriteStartObject();
            if (nested)
            {
                json.WriteNumber("num", number++);
                json.WriteStartObject("itm_det");
            }

            json.WriteNumber("rt", Amount(item.Rate));
            Money(json, "txval", Out(item.Taxable));
            WriteHeads(json, new GstHeads(Out(item.Tax.Igst), Out(item.Tax.Cgst), Out(item.Tax.Sgst)), doc.InterState || item.Tax.Igst != 0);
            Money(json, "csamt", Out(item.Cess));
            if (nested)
            {
                json.WriteEndObject();
            }

            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteHeads(Utf8JsonWriter json, GstHeads tax, bool igst)
    {
        if (igst)
        {
            Money(json, "iamt", tax.Igst);
        }
        else
        {
            Money(json, "camt", tax.Cgst);
            Money(json, "samt", tax.Sgst);
        }
    }

    private static void WriteB2cs(Utf8JsonWriter json, IReadOnlyList<Gstr1B2csRow> rows)
    {
        if (rows.Count == 0) return;
        json.WriteStartArray("b2cs");
        foreach (Gstr1B2csRow row in rows)
        {
            json.WriteStartObject();
            json.WriteString("sply_ty", row.InterState ? "INTER" : "INTRA");
            json.WriteString("pos", row.Place.Code);
            json.WriteString("typ", "OE");
            json.WriteNumber("rt", Amount(row.Rate));
            Money(json, "txval", row.Taxable);
            WriteHeads(json, row.Tax, row.InterState);
            Money(json, "csamt", 0m);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteNil(Utf8JsonWriter json, IReadOnlyList<Gstr1NilRow> rows)
    {
        if (rows.Count == 0) return;
        json.WriteStartObject("nil");
        json.WriteStartArray("inv");
        foreach (Gstr1NilRow row in rows)
        {
            json.WriteStartObject();
            json.WriteString("sply_ty", row.SupplyType);
            Money(json, "nil_amt", row.Amounts.Nil);
            Money(json, "expt_amt", row.Amounts.Exempt);
            Money(json, "ngsup_amt", row.Amounts.NonGst);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteHsn(Utf8JsonWriter json, Gstr1Return ret)
    {
        if (ret.HsnBusinesses.Count == 0 && ret.HsnConsumers.Count == 0) return;
        json.WriteStartObject("hsn");
        WriteHsnRows(json, "hsn_b2b", ret.HsnBusinesses);
        WriteHsnRows(json, "hsn_b2c", ret.HsnConsumers);
        json.WriteEndObject();
    }

    private static void WriteHsnRows(Utf8JsonWriter json, string name, IReadOnlyList<Gstr1HsnRow> rows)
    {
        if (rows.Count == 0) return;
        json.WriteStartArray(name);
        int number = 1;
        foreach (Gstr1HsnRow row in rows)
        {
            json.WriteStartObject();
            json.WriteNumber("num", number++);
            json.WriteString("hsn_sc", row.Hsn);
            json.WriteString("desc", row.Description);
            json.WriteString("uqc", row.Unit);
            json.WriteNumber("qty", Amount(row.Quantity));
            json.WriteNumber("rt", Amount(row.Rate));
            Money(json, "txval", row.Taxable);
            Money(json, "iamt", row.Tax.Igst);
            Money(json, "camt", row.Tax.Cgst);
            Money(json, "samt", row.Tax.Sgst);
            Money(json, "csamt", 0m);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteDocuments(Utf8JsonWriter json, IReadOnlyList<Gstr1DocumentRange> ranges)
    {
        if (ranges.Count == 0) return;
        json.WriteStartObject("doc_issue");
        json.WriteStartArray("doc_det");
        foreach (var nature in ranges.GroupBy(r => r.Nature))
        {
            json.WriteStartObject();
            json.WriteNumber("doc_num", nature.Key);
            json.WriteStartArray("docs");
            int number = 1;
            foreach (Gstr1DocumentRange range in nature)
            {
                json.WriteStartObject();
                json.WriteNumber("num", number++);
                json.WriteString("from", range.From);
                json.WriteString("to", range.To);
                json.WriteNumber("totnum", range.Total);
                json.WriteNumber("cancel", range.Cancelled);
                json.WriteNumber("net_issue", range.Issued);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static string Date(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    private static void Money(Utf8JsonWriter json, string name, decimal amount) => json.WriteNumber(name, Amount(amount));

    // Amounts go out with no more than two decimals and no trailing zeros, as the offline tool writes them.
    private static decimal Amount(decimal amount) =>
        decimal.Parse(Math.Round(amount, 2, MidpointRounding.AwayFromZero).ToString("0.##", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
