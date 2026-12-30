using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ArgoBooks.Core.Services.India;

/// <summary>The JSON file GSTR-3B's Prepare Offline › Upload takes on the GST portal, with the field names the GSTN offline utility's files use, as GSTN publishes no schema for it.</summary>
public static class Gstr3bFile
{
    /// <summary>The return period as the portal names it, MMYYYY; a quarter is named by its last month.</summary>
    public static string Period(Gstr3bReturn ret) => ret.PeriodEnd.ToString("MMyyyy", CultureInfo.InvariantCulture);

    public static string FileName(Gstr3bReturn ret) => $"GSTR3B_{ret.Gstin}_{Period(ret)}.json";

    public static string Build(Gstr3bReturn ret)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("gstin", ret.Gstin);
            json.WriteString("ret_period", Period(ret));

            json.WriteStartObject("sup_details");
            Heads(json, "osup_det", ret.Outward, value: true);
            json.WriteStartObject("osup_zero");
            json.WriteNumber("txval", Amount(ret.ZeroRated.Taxable));
            json.WriteNumber("iamt", Amount(ret.ZeroRated.Tax.Igst));
            json.WriteNumber("csamt", Amount(ret.ZeroRated.Cess));
            json.WriteEndObject();
            Value(json, "osup_nil_exmp", ret.NilExempt.Taxable);
            Heads(json, "isup_rev", ret.ReverseCharge, value: true);
            Value(json, "osup_nongst", ret.NonGst.Taxable);
            json.WriteEndObject();

            // Argo Books records no sales through an e-commerce operator, so table 3.1.1 is always empty.
            json.WriteStartObject("eco_dtls");
            Heads(json, "eco_sup", Gstr3bRow.Empty, value: true);
            Value(json, "eco_reg_sup", 0m);
            json.WriteEndObject();

            json.WriteStartObject("inter_sup");
            Places(json, "unreg_details", ret.ToUnregistered);
            Places(json, "comp_details", ret.ToComposition);
            Places(json, "uin_details", ret.ToUin);
            json.WriteEndObject();

            json.WriteStartObject("itc_elg");
            json.WriteStartArray("itc_avl");
            Typed(json, "IMPG", ret.ImportGoods);
            Typed(json, "IMPS", ret.ImportServices);
            Typed(json, "ISRC", ret.ReverseChargeCredit);
            Typed(json, "ISD", ret.FromIsd);
            Typed(json, "OTH", ret.OtherCredit);
            json.WriteEndArray();
            json.WriteStartArray("itc_rev");
            Typed(json, "RUL", ret.Blocked);
            Typed(json, "OTH", ret.OtherReversed);
            json.WriteEndArray();
            json.WriteStartObject("itc_net");
            Taxes(json, ret.NetCredit, ret.NetCess);
            json.WriteEndObject();
            json.WriteStartArray("itc_inelg");
            Typed(json, "RUL", ret.Reclaimed);
            Typed(json, "OTH", ret.Ineligible);
            json.WriteEndArray();
            json.WriteEndObject();

            json.WriteStartObject("inward_sup");
            json.WriteStartArray("isup_details");
            Inward(json, "GST", ret.ExemptInterState, ret.ExemptIntraState);
            Inward(json, "NONGST", ret.NonGstInterState, ret.NonGstIntraState);
            json.WriteEndArray();
            json.WriteEndObject();

            // The portal works out interest and the late fee itself, so they go as zero.
            json.WriteStartObject("intr_ltfee");
            json.WriteStartObject("intr_details");
            Taxes(json, default, 0m);
            json.WriteEndObject();
            json.WriteEndObject();

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Heads(Utf8JsonWriter json, string name, Gstr3bRow row, bool value)
    {
        json.WriteStartObject(name);
        if (value)
        {
            json.WriteNumber("txval", Amount(row.Taxable));
        }

        Taxes(json, row.Tax, row.Cess);
        json.WriteEndObject();
    }

    private static void Taxes(Utf8JsonWriter json, GstHeads tax, decimal cess)
    {
        json.WriteNumber("iamt", Amount(tax.Igst));
        json.WriteNumber("camt", Amount(tax.Cgst));
        json.WriteNumber("samt", Amount(tax.Sgst));
        json.WriteNumber("csamt", Amount(cess));
    }

    private static void Value(Utf8JsonWriter json, string name, decimal taxable)
    {
        json.WriteStartObject(name);
        json.WriteNumber("txval", Amount(taxable));
        json.WriteEndObject();
    }

    private static void Typed(Utf8JsonWriter json, string type, Gstr3bRow row)
    {
        json.WriteStartObject();
        json.WriteString("ty", type);
        Taxes(json, row.Tax, row.Cess);
        json.WriteEndObject();
    }

    private static void Places(Utf8JsonWriter json, string name, IReadOnlyList<Gstr3bPlaceRow> rows)
    {
        json.WriteStartArray(name);
        foreach (var row in rows)
        {
            json.WriteStartObject();
            json.WriteString("pos", row.Place.Code);
            json.WriteNumber("txval", Amount(row.Taxable));
            json.WriteNumber("iamt", Amount(row.Igst));
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void Inward(Utf8JsonWriter json, string type, decimal inter, decimal intra)
    {
        json.WriteStartObject();
        json.WriteString("ty", type);
        json.WriteNumber("inter", Amount(inter));
        json.WriteNumber("intra", Amount(intra));
        json.WriteEndObject();
    }

    private static decimal Amount(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
