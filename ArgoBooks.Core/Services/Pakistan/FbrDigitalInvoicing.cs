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

/// <summary>One invoice line as FBR takes it: the value before tax and each tax on it.</summary>
public sealed record FbrLine(LineItem Item, decimal Value, decimal Rate, decimal SalesTax, decimal FurtherTax, decimal Withheld)
{
    public decimal Total => Value + SalesTax + FurtherTax;

    /// <summary>The rate as FBR writes it in rate: 18%, 0% or Exempt.</summary>
    public string RateText { get; init; } = Rate.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    /// <summary>The retail price of the quantity sold, on which Third Schedule goods are taxed; nil for other goods.</summary>
    public decimal RetailValue { get; init; }
}

/// <summary>FBR Digital Invoicing through PRAL: its lists, limits and figures, as the DI API v1.12 and the Sales Tax Rules set them.</summary>
public static class FbrDigitalInvoicing
{
    public const string StandardSaleType = "Goods at standard rate (default)";
    public const string ReducedSaleType = "Goods at Reduced Rate";
    public const string ThirdScheduleSaleType = "3rd Schedule Goods";
    public const string ExemptSaleType = "Exempt Goods";
    public const string ZeroRatedSaleType = "Goods at zero-rate";
    public const string SandboxPostUrl = "https://gw.fbr.gov.pk/di_data/v1/di/postinvoicedata_sb";
    public const string ProductionPostUrl = "https://gw.fbr.gov.pk/di_data/v1/di/postinvoicedata";
    public const string SandboxValidateUrl = "https://gw.fbr.gov.pk/di_data/v1/di/validateinvoicedata_sb";
    public const string ProductionValidateUrl = "https://gw.fbr.gov.pk/di_data/v1/di/validateinvoicedata";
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

    /// <summary>The number the Board gives Argo Books' software under rule 150R(13)(c), printed on each invoice once it is issued.</summary>
    public static string? SoftwareRegistrationNumber { get; internal set; }

    /// <summary>The provinces as FBR's provinces list names them.</summary>
    public static IReadOnlyList<string> Provinces { get; } =
        ["PUNJAB", "SINDH", "KHYBER PAKHTUNKHWA", "BALOCHISTAN", "CAPITAL TERRITORY", "GILGIT BALTISTAN", "AZAD JAMMU AND KASHMIR"];

    public static IReadOnlyList<string> SaleTypes { get; } =
        [StandardSaleType, ReducedSaleType, ThirdScheduleSaleType, ExemptSaleType, ZeroRatedSaleType];

    /// <summary>The units the DI API's own samples name, offered until Test connection reads FBR's full list from PRAL's uom API.</summary>
    public static IReadOnlyList<string> Units { get; } = ["Meter", "KG", "Numbers, pieces, units", "Square Metre"];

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

    /// <summary>The scenarios a business of this activity and sector must pass (DI API v1.12, section 10); SN026 to SN028 only for retailers.</summary>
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

    /// <summary>
    /// Each line's value and taxes for the invoice's sale type: Third Schedule goods are taxed on their retail price, exempt and
    /// zero-rated goods carry none, further tax goes on only for an unregistered buyer, and withholding takes all the sales tax or none.
    /// </summary>
    public static IReadOnlyList<FbrLine> Lines(Invoice invoice, FbrBuyerType buyer, IEnumerable<LineItem>? lines = null)
    {
        var pakistan = invoice.Pakistan;
        var saleType = pakistan?.SaleType ?? StandardSaleType;
        var rate = RateOf(pakistan);
        var withholds = pakistan is { Withheld: > 0 };
        var furtherTaxed = buyer == FbrBuyerType.Unregistered && saleType is StandardSaleType or ReducedSaleType;
        return (lines ?? invoice.LineItems).Select(l =>
        {
            var value = Cents(l.Quantity * l.UnitPrice - l.Discount);
            var retail = saleType == ThirdScheduleSaleType ? Cents(l.Quantity * (l.RetailPrice ?? 0m)) : 0m;
            var tax = Cents((saleType == ThirdScheduleSaleType ? retail : value) * rate / 100m);
            var further = furtherTaxed ? Cents(value * FurtherTaxRate / 100m) : 0m;
            return new FbrLine(l, value, rate, tax, further, withholds ? tax : 0m)
            {
                RateText = saleType == ExemptSaleType ? "Exempt" : rate.ToString("0.##", CultureInfo.InvariantCulture) + "%",
                RetailValue = retail
            };
        }).ToList();
    }

    /// <summary>
    /// What a note changes on each line, figured as the books figure it: the difference in each line's subtotal against the books'
    /// after lines, which are none when the note takes the whole invoice back. Positive for what comes off on an FBR debit note, or
    /// goes on for the new sales tax invoice that charges more; the quantity is the one that moved, else the line's own.
    /// </summary>
    public static List<LineItem> NoteLines(CorrectionNote note, Invoice original)
    {
        var before = note.Before ?? original.LineItems;
        var after = CorrectionNotes.AfterOf(note);
        var sign = note.Kind == DocumentKind.CreditNote ? -1m : 1m;
        var lines = new List<LineItem>();
        for (var i = 0; i < Math.Max(before.Count, after.Count); i++)
        {
            var was = i < before.Count ? before[i] : null;
            var now = i < after.Count ? after[i] : null;
            var value = sign * ((now?.Subtotal ?? 0m) - (was?.Subtotal ?? 0m));
            if (value == 0)
                continue;
            var line = (now ?? was)!.Clone();
            var moved = Math.Abs((now?.Quantity ?? 0m) - (was?.Quantity ?? 0m));
            line.Quantity = moved != 0 ? moved : line.Quantity != 0 ? Math.Abs(line.Quantity) : 1m;
            line.UnitPrice = value / line.Quantity;
            line.Discount = 0m;
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>The sales tax rate in percent the invoice's sale type charges.</summary>
    public static decimal RateOf(InvoicePakistan? pakistan) => (pakistan?.SaleType ?? StandardSaleType) switch
    {
        ReducedSaleType => pakistan?.ReducedRate ?? 0m,
        ExemptSaleType or ZeroRatedSaleType => 0m,
        _ => StandardRate
    };

    /// <summary>Whether the sale type needs the schedule or S.R.O. and the item's serial number in it (FBR errors 0077 and 0078).</summary>
    public static bool NeedsSro(string? saleType) => saleType is ReducedSaleType or ExemptSaleType or ZeroRatedSaleType;

    /// <summary>The seller's NTN or CNIC as FBR takes it, digits only: the home sales tax registration's number, else the one in settings.</summary>
    public static string? SellerNtn(CompanyData data) =>
        Digits(EInvoiceSettingsDraft.HomeRegistration(data)?.Number) ?? Digits(SettingsOf(data)?.Ntn);

    /// <summary>Whether a number is an NTN (7 digits, or 9 with the check digits FBR sometimes prints) or a CNIC (13 digits).</summary>
    public static bool IsNtnOrCnic(string? digits) => digits is { Length: 7 or 9 or 13 } && digits.All(char.IsAsciiDigit);

    /// <summary>Only the digits of a number typed with dashes or spaces, or null when it has none.</summary>
    public static string? Digits(string? number)
    {
        var digits = number == null ? string.Empty : new string(number.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }

    /// <summary>Whether an HS code is in FBR's form, four digits, a point and four digits, such as 5208.5200.</summary>
    public static bool IsHsCode(string? code) =>
        code is { Length: 9 } && code[4] == '.' && code.Remove(4, 1).All(char.IsAsciiDigit);

    private static decimal Cents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>The number FBR gives an invoice, as in the DI API's samples: the seller's NTN, DI, and the Unix time in milliseconds FBR got it.</summary>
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
}
