using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Pakistan;

/// <summary>A sandbox scenario FBR asks a business to pass before it gets its production token (DI API v1.12, section 9).</summary>
public sealed record FbrScenario(string Id, string Description, string SaleType);

/// <summary>One of FBR's sales error codes (DI API v1.12, section 7), with what it means for the business and what to change.</summary>
public sealed record FbrError(string Code, string FbrText, string Meaning, IReadOnlyList<string> WhatToDo, EInvoiceFieldTarget Target, string Field);

/// <summary>One invoice line as FBR takes it: the value before tax and each tax on it.</summary>
public sealed record FbrLine(LineItem Item, decimal Value, decimal Rate, decimal SalesTax, decimal FurtherTax, decimal Withheld)
{
    public decimal Total => Value + SalesTax + FurtherTax;
}

/// <summary>FBR Digital Invoicing through PRAL: its lists, limits and figures, as the DI API v1.12 and the Sales Tax Rules set them.</summary>
public static class FbrDigitalInvoicing
{
    public const string StandardSaleType = "Goods at standard rate (default)";
    public const string SandboxPostUrl = "https://gw.fbr.gov.pk/di_data/v1/di/postinvoicedata_sb";
    public const string ProductionPostUrl = "https://gw.fbr.gov.pk/di_data/v1/di/postinvoicedata";
    public const string SaleInvoiceType = "Sale Invoice";
    public const string DebitNoteType = "Debit Note";

    /// <summary>Section 3(1) of the Sales Tax Act 1990.</summary>
    public const decimal StandardRate = 18m;

    /// <summary>Section 3(1A): charged on top when the buyer is unregistered or not an active taxpayer.</summary>
    public const decimal FurtherTaxRate = 4m;

    /// <summary>STGO 01 of 2026: a posted invoice can be cancelled or edited in IRIS for 72 hours, then only with the Commissioner's approval.</summary>
    public static readonly TimeSpan CancelWindow = TimeSpan.FromHours(72);

    /// <summary>Rule 22(4) and FBR error 0034: a note must follow the supply within 180 days.</summary>
    public const int NoteDays = 180;

    /// <summary>The provinces as FBR's provinces list names them.</summary>
    public static IReadOnlyList<string> Provinces { get; } =
        ["PUNJAB", "SINDH", "KHYBER PAKHTUNKHWA", "BALOCHISTAN", "CAPITAL TERRITORY", "GILGIT BALTISTAN", "AZAD JAMMU AND KASHMIR"];

    public static IReadOnlyList<string> SaleTypes { get; } =
        [StandardSaleType, "Goods at Reduced Rate", "3rd Schedule Goods", "Exempt goods", "Goods at zero-rate"];

    public static IReadOnlyList<string> Activities { get; } =
        ["Manufacturer", "Importer", "Distributor", "Wholesaler", "Exporter", "Retailer", "Service Provider", "Other"];

    public static IReadOnlyList<string> Sectors { get; } = ["All Other Sectors", "Textile", "Wholesale / Retails"];

    /// <summary>The reasons FBR asks for on a debit note; "Others" needs remarks (errors 0027 and 0028).</summary>
    public static IReadOnlyList<string> NoteReasons { get; } = ["Goods returned", "Price reduced", "Others"];

    private static readonly Dictionary<string, FbrScenario> AllScenarios = new FbrScenario[]
    {
        new("SN001", "Goods at standard rate to registered buyers", "Goods at Standard Rate (default)"),
        new("SN002", "Goods at standard rate to unregistered buyers", "Goods at Standard Rate (default)"),
        new("SN005", "Reduced rate sale", "Goods at Reduced Rate"),
        new("SN006", "Exempt goods sale", "Exempt Goods"),
        new("SN007", "Zero rated sale", "Goods at zero-rate"),
        new("SN008", "Sale of 3rd schedule goods", "3rd Schedule Goods"),
        new("SN009", "Cotton spinners' purchase from cotton ginners", "Cotton Ginners"),
        new("SN026", "Sale to end consumer by retailers", "Goods at Standard Rate (default)"),
        new("SN027", "Sale to end consumer by retailers", "3rd Schedule Goods"),
        new("SN028", "Sale to end consumer by retailers", "Goods at Reduced Rate"),
    }.ToDictionary(s => s.Id);

    /// <summary>
    /// The scenarios a business of this activity and sector must pass (DI API v1.12, section 10). SN026 to SN028 count only for a
    /// business registered as a retailer.
    /// </summary>
    public static IReadOnlyList<FbrScenario> ScenariosFor(string? activity, string? sector)
    {
        string[] ids = (activity, sector) switch
        {
            ("Wholesaler" or "Distributor", "Wholesale / Retails") => ["SN001", "SN002", "SN008"],
            ("Wholesaler" or "Distributor" or "Retailer", "Textile") => ["SN009", "SN008"],
            ("Retailer", _) => ["SN026", "SN027", "SN028", "SN008"],
            ("Manufacturer" or "Importer" or "Exporter", "Textile") => ["SN001", "SN002", "SN005", "SN006", "SN007", "SN009"],
            _ => ["SN001", "SN002", "SN005", "SN006", "SN007", "SN008"]
        };
        return ids.Select(id => AllScenarios[id]).ToList();
    }

    /// <summary>The business's settings, or null when FBR Digital Invoicing isn't set up for it.</summary>
    public static PakistanEInvoiceSettings? SettingsOf(CompanyData data) => data.Settings.EInvoicing?.Pakistan;

    public static bool Is(CompanyData? data) => EInvoiceCountries.Of(data) == EInvoiceCountry.Pakistan;

    /// <summary>Province names in the case people write them, such as Khyber Pakhtunkhwa.</summary>
    public static string ProvinceName(string? province) => string.IsNullOrWhiteSpace(province)
        ? string.Empty
        : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(province.ToLowerInvariant());

    /// <summary>The buyer type an invoice goes out with: the one saved on it, else the customer's.</summary>
    public static FbrBuyerType BuyerTypeOf(Invoice invoice, Customer? customer) =>
        invoice.Pakistan?.BuyerType ?? customer?.Pakistan?.BuyerType ?? FbrBuyerType.Registered;

    /// <summary>Each line's value and taxes, with further tax only for an unregistered buyer.</summary>
    public static IReadOnlyList<FbrLine> Lines(Invoice invoice, FbrBuyerType buyer, IEnumerable<LineItem>? lines = null) =>
        (lines ?? invoice.LineItems).Select(l =>
        {
            var value = Math.Round(l.Quantity * l.UnitPrice - l.Discount, 2, MidpointRounding.AwayFromZero);
            var tax = Math.Round(value * StandardRate / 100m, 2, MidpointRounding.AwayFromZero);
            var further = buyer == FbrBuyerType.Unregistered ? Math.Round(value * FurtherTaxRate / 100m, 2, MidpointRounding.AwayFromZero) : 0m;
            return new FbrLine(l, value, StandardRate, tax, further, 0m);
        }).ToList();

    /// <summary>
    /// The number FBR gives an invoice: the seller's NTN, DI, and the time FBR received it in milliseconds since 1970, as in the DI API's
    /// samples, where 7000007DI1747119701593 was received at 12:01:41 Pakistan time on 13 May 2025.
    /// </summary>
    public static string InvoiceNumber(string ntn, DateTime receivedInPakistan) =>
        ntn + "DI" + new DateTimeOffset(receivedInPakistan, TimeSpan.FromHours(5)).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>Until when the business can still cancel a posted invoice in IRIS without the Commissioner.</summary>
    public static DateTime? CancelBy(EInvoiceRecord record) =>
        record is { Status: EInvoiceStatus.Accepted, DecidedAt: { } posted, Ids.FbrCancelledInIrisAt: null } ? posted + CancelWindow : null;

    /// <summary>The last day a debit note on the invoice can be posted.</summary>
    public static DateTime NoteBy(Invoice invoice) => invoice.IssueDate.Date.AddDays(NoteDays);

    /// <summary>The day by which the month's invoices must be in Annex-C, the tax paid and the return filed (rule 18(3) and 18(9)).</summary>
    public static (DateTime AnnexC, DateTime Pay, DateTime File) ReturnDates(DateTime periodStart)
    {
        var next = new DateTime(periodStart.Year, periodStart.Month, 1).AddMonths(1);
        return (next.AddDays(9), next.AddDays(14), next.AddDays(17));
    }

    private static readonly Dictionary<string, FbrError> Errors = new FbrError[]
    {
        new("0002", "Invalid Buyer Registration No or NTN",
            "The buyer's NTN or CNIC isn't in the shape FBR takes.",
            ["Type the NTN as 7 digits, or the CNIC as 13 digits with no dashes, on the customer.", "Post the invoice again. It keeps its number."],
            EInvoiceFieldTarget.Customer, "TaxNumber"),
        new("0008", "ST withheld at source should either be zero or same as sales tax/fed in st mode.",
            "The sales tax the buyer withholds must be nil or the whole sales tax on the invoice.",
            ["Set what the buyer withholds to nil or to the full sales tax, then post again."],
            EInvoiceFieldTarget.Invoice, "Withheld"),
        new("0034", "Debit Note only allowed within 180 days of invoice date of the original invoice",
            "FBR takes a debit note only within 180 days of the invoice it corrects.",
            ["Ask your Commissioner Inland Revenue to extend the time, as rule 22(4) allows, before posting the note."],
            EInvoiceFieldTarget.Invoice, "IssueDate"),
        new("0052", "Please provide valid HS Code against invoice no:",
            "FBR doesn't take this HS code with the sale type chosen.",
            ["Check the product's HS code against the customs tariff, or pick the sale type the goods fall under."],
            EInvoiceFieldTarget.Product, "HsCode"),
        new("0057", "Reference Invoice does not exist.",
            "FBR can't find the invoice this note points to.",
            ["Post the original invoice first, then the note."],
            EInvoiceFieldTarget.Invoice, "Reference"),
        new("0067", "Sales Tax of Debit Note invoice is greater than Sales Tax of original invoice.",
            "A debit note can't take off more sales tax than the invoice charged.",
            ["Lower the quantities or prices on the note so it stays within the invoice."],
            EInvoiceFieldTarget.Line, "Quantity"),
        new("0099", "Provide uom.",
            "The unit doesn't match the one FBR expects for this HS code.",
            ["Choose the unit FBR lists for the HS code on the product, then post again."],
            EInvoiceFieldTarget.Product, "Unit"),
        new("0106", "The Buyer is not registered for sales tax. Please provide a valid registration/NTN.",
            "The invoice says the buyer is registered, but FBR has no sales tax registration for their NTN.",
            [
                "If the NTN was typed wrong, correct it on the customer and post again.",
                "If they aren't registered, mark them Unregistered. The invoice then adds 4% further tax, so check the total with them before you post it again."
            ],
            EInvoiceFieldTarget.Customer, "BuyerType"),
        new("0401", "The provided seller NTN/CNIC does not have a valid or authorized access token",
            "FBR didn't accept the token for your NTN.",
            ["Check the NTN in Settings, and that the token pasted there is the production token IRIS shows for it."],
            EInvoiceFieldTarget.Settings, "Token"),
    }.ToDictionary(e => e.Code);

    public static FbrError? Error(string? code) => code != null && Errors.TryGetValue(code, out var error) ? error : null;
}
