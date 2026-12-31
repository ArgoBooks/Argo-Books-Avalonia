using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Greek;

/// <summary>Writes a Greek invoice as a GOBL bill/invoice in the EL regime with the gr-mydata-v1 addon, which Invopop's IAPR workflow sends to myDATA.</summary>
public static class GoblWriter
{
    public const string Schema = "https://gobl.org/draft-0/bill/invoice";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static byte[] Write(EInvoiceDocument document, GreekInvoice greek, string uuid) =>
        JsonSerializer.SerializeToUtf8Bytes(Build(document, greek, uuid), Indented);

    public static JsonObject Build(EInvoiceDocument document, GreekInvoice greek, string uuid)
    {
        var type = greek.InvoiceType;
        var invoice = new JsonObject
        {
            ["$schema"] = Schema,
            ["$regime"] = "EL",
            ["$addons"] = new JsonArray("gr-mydata-v1")
        };
        if (Tags(type) is { Length: > 0 } tags)
            invoice["$tags"] = new JsonArray(tags.Select(t => (JsonNode)t).ToArray());
        invoice["uuid"] = uuid;
        invoice["type"] = GoblType(type);
        invoice["series"] = greek.Series;
        invoice["code"] = greek.Aa;
        invoice["issue_date"] = Day(document.IssueDate);
        invoice["currency"] = document.Currency;
        if (document.Currency != "EUR" && document.TaxCurrency == "EUR" && document.TaxCurrencyRate is { } rate)
            invoice["exchange_rates"] = new JsonArray(new JsonObject { ["from"] = document.Currency, ["to"] = "EUR", ["amount"] = Number(rate) });

        if (greek.CorrelatedMark is { } mark)
        {
            var original = document.PrecedingInvoices.FirstOrDefault();
            var (series, code) = GreekInvoice.SplitNumber(original?.Number ?? string.Empty, null);
            var preceding = new JsonObject { ["type"] = "standard" };
            if (original?.IssueDate is { } issued)
                preceding["issue_date"] = Day(issued);
            preceding["series"] = series;
            preceding["code"] = code;
            preceding["stamps"] = new JsonArray(new JsonObject { ["prv"] = "iapr-mark", ["val"] = mark });
            invoice["preceding"] = new JsonArray(preceding);
        }

        invoice["tax"] = new JsonObject { ["ext"] = new JsonObject { ["gr-mydata-invoice-type"] = type } };
        invoice["supplier"] = Party(document.Seller, greek.Branch);
        if (GreekCodes.NeedsCounterpart(type))
            invoice["customer"] = Party(document.Buyer, 0);

        var lines = new JsonArray();
        foreach (var line in greek.Lines)
            lines.Add(Line(line));
        invoice["lines"] = lines;

        var instructions = new JsonObject
        {
            ["key"] = greek.PaymentKey,
            ["ext"] = new JsonObject { ["gr-mydata-payment-means"] = greek.PaymentType.ToString(CultureInfo.InvariantCulture) }
        };
        var transfer = document.PaymentInstructions.SelectMany(p => p.CreditTransfers).FirstOrDefault(t => t.AccountId.Length > 0);
        if (transfer != null && greek.PaymentType is 1 or 2)
        {
            var account = new JsonObject { ["iban"] = transfer.AccountId };
            if (!string.IsNullOrWhiteSpace(transfer.AccountName))
                account["name"] = transfer.AccountName;
            instructions["credit_transfer"] = new JsonArray(account);
        }
        var payment = new JsonObject { ["instructions"] = instructions };
        if (document.DueDate is { } due && type is not ("5.1" or "11.4"))
            payment["terms"] = new JsonObject { ["due_dates"] = new JsonArray(new JsonObject { ["date"] = Day(due), ["percent"] = "100%" }) };
        invoice["payment"] = payment;
        return invoice;
    }

    /// <summary>The GOBL tags that make the addon's scenarios pick the same myDATA type Argo sets.</summary>
    private static string[] Tags(string type) => type switch
    {
        "1.1" => ["goods"],
        "1.2" => ["goods", "export", "eu"],
        "1.3" => ["goods", "export"],
        "2.1" => ["services"],
        "2.2" => ["services", "export", "eu"],
        "2.3" => ["services", "export"],
        "11.1" => ["goods", "simplified"],
        "11.2" => ["services", "simplified"],
        "11.3" or "11.4" => ["simplified"],
        _ => []
    };

    // Types without a GOBL scenario, such as the supplementary 1.6 and 2.4, go as "other" with the myDATA type set by hand.
    private static string GoblType(string type) => type switch
    {
        "5.1" or "11.4" => "credit-note",
        "1.1" or "1.2" or "1.3" or "2.1" or "2.2" or "2.3" or "11.1" or "11.2" or "11.3" => "standard",
        _ => "other"
    };

    private static JsonObject Party(EInvoiceParty party, int branch)
    {
        var country = string.IsNullOrEmpty(party.Address.CountryCode) ? "GR" : party.Address.CountryCode.ToUpperInvariant();
        var json = new JsonObject { ["name"] = party.Name };
        var taxId = new JsonObject { ["country"] = country == "GR" ? "EL" : country };
        if (TaxCode(party, country) is { } code)
            taxId["code"] = code;
        json["tax_id"] = taxId;
        if (branch > 0)
            json["ext"] = new JsonObject { ["gr-mydata-branch"] = branch.ToString(CultureInfo.InvariantCulture) };

        var address = new JsonObject();
        if (!string.IsNullOrWhiteSpace(party.Address.Line1))
            address["street"] = party.Address.Line1;
        if (!string.IsNullOrWhiteSpace(party.Address.City))
            address["locality"] = party.Address.City;
        if (!string.IsNullOrWhiteSpace(party.Address.PostCode))
            address["code"] = party.Address.PostCode;
        address["country"] = country;
        json["addresses"] = new JsonArray(address);
        if (!string.IsNullOrWhiteSpace(party.Contact?.Email))
            json["emails"] = new JsonArray(new JsonObject { ["addr"] = party.Contact!.Email });
        return json;
    }

    /// <summary>The tax number without its country prefix: the ΑΦΜ for a Greek party, the VAT number for anyone else.</summary>
    internal static string? TaxCode(EInvoiceParty party, string country)
    {
        if (country == "GR")
            return GreekTaxNumber.Clean(party.VatId) ?? GreekTaxNumber.Clean(party.TaxRegistrationId);
        var value = party.VatId ?? party.TaxRegistrationId;
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var clean = new string(value.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        return clean.Length > 2 && char.IsAsciiLetter(clean[0]) && char.IsAsciiLetter(clean[1]) ? clean[2..] : clean;
    }

    private static JsonObject Line(GreekLine line)
    {
        var item = new JsonObject { ["name"] = line.Name, ["price"] = Number(line.Price) };
        if (Unit(line.UnitCode) is { } unit)
            item["unit"] = unit;
        item["ext"] = new JsonObject { ["gr-mydata-income-cat"] = line.IncomeCategory, ["gr-mydata-income-type"] = line.IncomeType };

        var json = new JsonObject { ["i"] = line.Number, ["quantity"] = Number(line.Quantity), ["item"] = item };
        if (line.Discount > 0)
            json["discounts"] = new JsonArray(new JsonObject { ["amount"] = Number(line.Discount) });

        var vat = new JsonObject { ["cat"] = "VAT" };
        var ext = new JsonObject { ["gr-mydata-vat-rate"] = line.VatCategory.ToString(CultureInfo.InvariantCulture) };
        if (line.VatCategory == 7)
        {
            if (line.Exemption is { } exemption)
                ext["gr-mydata-exemption"] = exemption.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            vat["key"] = "standard";
            vat["percent"] = (line.Percent ?? 0m).ToString("0.####", CultureInfo.InvariantCulture) + "%";
        }
        vat["ext"] = ext;
        json["taxes"] = new JsonArray(vat);
        return json;
    }

    // GOBL's own unit keys for the UN/ECE codes it names; other units are left out, as myDATA's unit is optional.
    private static string? Unit(string? code) => code switch
    {
        "KGM" => "kg",
        "LTR" => "l",
        "MTR" => "m",
        "MTK" => "m2",
        "MTQ" => "m3",
        "HUR" => "h",
        "DAY" => "day",
        _ => null
    };

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string Number(decimal value) => value.ToString("0.00####", CultureInfo.InvariantCulture);
}
