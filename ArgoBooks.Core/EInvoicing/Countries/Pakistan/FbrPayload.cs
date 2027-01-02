using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Pakistan;

namespace ArgoBooks.Core.EInvoicing.Pakistani;

/// <summary>The body postinvoicedata and validateinvoicedata take, in the fields and order of DI API v1.12, sections 3.3 and 3.4.</summary>
public static class FbrPayload
{
    /// <summary>The invoice, or the note against it, as FBR takes it; <paramref name="scenarioId"/> goes only to the sandbox.</summary>
    public static JsonObject For(CompanyData data, Invoice invoice, CorrectionNote? note, string? scenarioId)
    {
        var settings = FbrDigitalInvoicing.SettingsOf(data);
        var company = data.Settings.Company;
        var customer = data.GetCustomer(invoice.CustomerId);
        var buyer = FbrDigitalInvoicing.BuyerTypeOf(invoice, customer);
        var debitNote = IsDebitNote(note);
        var lines = note == null
            ? FbrDigitalInvoicing.Lines(invoice, buyer)
            : FbrDigitalInvoicing.Lines(invoice, buyer, FbrDigitalInvoicing.NoteLines(note, invoice));
        var pakistan = invoice.Pakistan;
        var sellerProvince = pakistan?.SellerProvince ?? settings?.Province ?? string.Empty;

        var body = new JsonObject
        {
            ["invoiceType"] = debitNote ? FbrDigitalInvoicing.DebitNoteType : FbrDigitalInvoicing.SaleInvoiceType,
            ["invoiceDate"] = (note?.Date ?? invoice.IssueDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["sellerNTNCNIC"] = FbrDigitalInvoicing.SellerNtn(data) ?? string.Empty,
            ["sellerBusinessName"] = settings?.RegisteredName ?? company.Name ?? string.Empty,
            ["sellerProvince"] = sellerProvince,
            ["sellerAddress"] = Join(company.Address, company.City),
            ["buyerNTNCNIC"] = FbrDigitalInvoicing.Digits(customer?.TaxNumber) ?? string.Empty,
            ["buyerBusinessName"] = customer == null ? string.Empty : string.IsNullOrWhiteSpace(customer.CompanyName) ? customer.Name : customer.CompanyName,
            ["buyerProvince"] = pakistan?.BuyerProvince ?? customer?.Pakistan?.Province ?? sellerProvince,
            ["buyerAddress"] = Join(customer?.Address.Street, customer?.Address.City),
            ["buyerRegistrationType"] = buyer == FbrBuyerType.Registered ? "Registered" : "Unregistered",
            ["invoiceRefNo"] = debitNote ? note!.OriginalSystemId ?? invoice.EInvoice?.Ids.FbrInvoiceNumber ?? string.Empty : string.Empty
        };
        // FBR refuses a debit note without its reason and remarks (errors 0027 and 0028), though v1.12 names no field, so they go under the error table's names.
        if (debitNote)
        {
            body["reason"] = note!.FbrReason ?? FbrDigitalInvoicing.NoteReasons[^1];
            body["reasonRemarks"] = note.ReasonText ?? string.Empty;
        }
        if (scenarioId != null)
            body["scenarioId"] = scenarioId;

        var items = new JsonArray();
        foreach (var line in lines)
        {
            items.Add(new JsonObject
            {
                ["hsCode"] = line.Item.HsnCode ?? string.Empty,
                ["productDescription"] = line.Item.Description,
                ["rate"] = line.RateText,
                ["uoM"] = line.Item.Unit,
                ["quantity"] = line.Item.Quantity,
                ["totalValues"] = line.Total,
                ["valueSalesExcludingST"] = line.Value,
                ["fixedNotifiedValueOrRetailPrice"] = line.RetailValue,
                ["salesTaxApplicable"] = line.SalesTax,
                ["salesTaxWithheldAtSource"] = line.Withheld,
                ["extraTax"] = 0m,
                ["furtherTax"] = line.FurtherTax,
                ["sroScheduleNo"] = FbrDigitalInvoicing.NeedsSro(pakistan?.SaleType) ? pakistan?.SroSchedule ?? string.Empty : string.Empty,
                ["fedPayable"] = 0m,
                ["discount"] = line.Item.Discount,
                ["saleType"] = pakistan?.SaleType ?? FbrDigitalInvoicing.StandardSaleType,
                ["sroItemSerialNo"] = FbrDigitalInvoicing.NeedsSro(pakistan?.SaleType) ? pakistan?.SroItem ?? string.Empty : string.Empty
            });
        }
        body["items"] = items;
        return body;
    }

    /// <summary>The sandbox scenario an invoice of this kind passes: SN026 to SN028 for a business registered as a retailer.</summary>
    public static string ScenarioFor(string? activity, string? saleType, FbrBuyerType buyer)
    {
        var retailer = activity == "Retailer";
        return saleType switch
        {
            FbrDigitalInvoicing.ReducedSaleType => retailer ? "SN028" : "SN005",
            FbrDigitalInvoicing.ThirdScheduleSaleType => retailer ? "SN027" : "SN008",
            FbrDigitalInvoicing.ExemptSaleType => "SN006",
            FbrDigitalInvoicing.ZeroRatedSaleType => "SN007",
            _ => retailer ? "SN026" : buyer == FbrBuyerType.Registered ? "SN001" : "SN002"
        };
    }

    /// <summary>Whether a note goes to FBR as a Debit Note, which takes value off the invoice; a note that charges more goes as a new Sale Invoice.</summary>
    public static bool IsDebitNote(CorrectionNote? note) => note != null && note.Kind != DocumentKind.DebitNote;

    private static string Join(params string?[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
}
