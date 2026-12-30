using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

/// <summary>A choice in one of the India drop-downs: the value saved and the words shown.</summary>
public sealed record IndiaChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>What the line under a GSTIN box says: the check line when it is valid, the problem when it isn't, or nothing when it is empty.</summary>
public sealed record GstinLine(string? Check, string? Error, GstState? State, string? Pan)
{
    public static GstinLine Empty { get; } = new(null, null, null, null);

    public bool IsValid => Check != null;
}

/// <summary>The words and choices the India fields of the company, product, customer and supplier windows share.</summary>
public static class IndiaFieldText
{
    /// <summary>Shown when a status that needs a GSTIN has none.</summary>
    public const string MissingGstinMessage = "Enter their GSTIN, or change their GST status.";

    /// <summary>Who a PAN belongs to, from its fourth character, in the reader's language, or null when it isn't a PAN.</summary>
    public static string? PanHolder(string? pan) => IndianIds.PanHolder(pan)?.Translate();

    /// <summary>Checks a GSTIN as it is typed. With <paramref name="ownPan"/>, it must be built on that PAN and the line names it.</summary>
    public static GstinLine Gstin(string? text, string? ownPan = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return GstinLine.Empty;

        var pan = IndianIds.IsPan(ownPan) ? IndianIds.Clean(ownPan) : null;
        var result = IndianIds.CheckGstin(text, pan);
        if (!result.IsValid)
        {
            var message = IndianIds.MessageFor(result.Issue);
            var error = result.Issue == GstinIssue.NotYourPan ? message?.TranslateFormat(pan!) : message?.Translate();
            return new GstinLine(null, error, null, null);
        }

        var state = result.State?.Label ?? GstStates.ByCode(IndianIds.Clean(text)[..2])?.Label ?? IndianIds.Clean(text)[..2];
        var check = pan != null
            ? "{0} · PAN {1} · check digit OK".TranslateFormat(state, pan)
            : "{0} · check digit OK".TranslateFormat(state);
        return new GstinLine(check, null, result.State, result.Pan);
    }

    /// <summary>A rupee amount as typed, with or without the ₹ sign and lakh commas, or null when it isn't one.</summary>
    public static decimal? ParseRupees(string? text)
    {
        var digits = new string((text ?? "").Where(c => !char.IsWhiteSpace(c) && c is not (',' or '₹')).ToArray());
        if (digits.Length == 0)
            return null;
        return decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ? amount : null;
    }

    /// <summary>A rupee amount with lakh and crore commas and no paise, such as 2,40,00,000.</summary>
    public static string Rupees(decimal amount) => MoneyFormat.Number(amount, "INR", 0);

    /// <summary>A percentage as Indian tax notices write it: 18%, 0.25%, 1.5%.</summary>
    public static string Percent(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    public static IReadOnlyList<IndiaChoice<GstStatus>> CustomerStatuses() =>
    [
        new(GstStatus.Registered, "Registered business".Translate()),
        new(GstStatus.Unregistered, "Consumer or unregistered business".Translate()),
        new(GstStatus.Composition, "Composition dealer".Translate()),
        new(GstStatus.Sez, "SEZ unit".Translate()),
        new(GstStatus.Overseas, "Overseas".Translate())
    ];

    public static IReadOnlyList<IndiaChoice<GstStatus>> SupplierStatuses() =>
    [
        new(GstStatus.Registered, "Registered business".Translate()),
        new(GstStatus.Unregistered, "Unregistered".Translate()),
        new(GstStatus.Composition, "Composition dealer".Translate()),
        new(GstStatus.Overseas, "Overseas".Translate())
    ];

    /// <summary>Whether a customer or supplier with this status carries a GSTIN.</summary>
    public static bool HasGstin(GstStatus status) => status is GstStatus.Registered or GstStatus.Composition or GstStatus.Sez;

    public static IReadOnlyList<IndiaChoice<ReverseChargeSupply>> ReverseChargeKinds() =>
    [
        new(ReverseChargeSupply.ShopRent, "Rent of a shop or office (unregistered landlord)".Translate()),
        new(ReverseChargeSupply.LegalServices, "Legal services from an advocate".Translate()),
        new(ReverseChargeSupply.GoodsTransport, "Goods transport (GTA)".Translate()),
        new(ReverseChargeSupply.SecurityServices, "Security services".Translate()),
        new(ReverseChargeSupply.DirectorServices, "Services from a director".Translate()),
        new(ReverseChargeSupply.Other, "Other reverse-charge services".Translate())
    ];

    public static IReadOnlyList<IndiaChoice<TdsPayment>> TdsPayments() =>
    [
        new(TdsPayment.ContractWork, "Contract work (was section 194C)".Translate()),
        new(TdsPayment.ProfessionalFees, "Professional fees (was section 194J)".Translate()),
        new(TdsPayment.TechnicalServices, "Technical services (was section 194J)".Translate()),
        new(TdsPayment.Commission, "Commission or brokerage (was section 194H)".Translate()),
        new(TdsPayment.RentOfProperty, "Rent of land, building or furniture (was section 194-I)".Translate()),
        new(TdsPayment.RentOfMachinery, "Rent of machinery or equipment (was section 194-I)".Translate()),
        new(TdsPayment.BuyingGoods, "Buying goods, over ₹50 lakh a year (was section 194Q)".Translate())
    ];

    /// <summary>The rate line under "You pay them for": contract work names both rates, the one that applies first.</summary>
    public static string TdsRate(TdsPayment payment, string? pan)
    {
        if (payment != TdsPayment.ContractWork)
            return Percent(IndiaTds.RateFor(payment, pan));
        if (!IndianIds.IsPan(pan))
            return "1% for individuals and HUFs, 2% for firms and companies.".Translate();
        return IndiaTds.IsPersonOrHuf(pan)
            ? "1% (individual). 2% for firms and companies.".Translate()
            : "2% (firm or company). 1% for individuals.".Translate();
    }

    /// <summary>The TCS choices for a product, None first.</summary>
    public static IReadOnlyList<IndiaChoice<TcsGoods?>> TcsKinds() =>
    [
        new(null, "None".Translate()),
        new(TcsGoods.Scrap, "Scrap".Translate()),
        new(TcsGoods.Timber, "Timber".Translate()),
        new(TcsGoods.ForestProduce, "Forest produce".Translate()),
        new(TcsGoods.Minerals, "Minerals".Translate()),
        new(TcsGoods.MotorVehicle, "Motor vehicle over ₹10 lakh".Translate())
    ];

    /// <summary>The GST rates a product can carry, then Exempt. The value is the rate, or null for Exempt.</summary>
    public static IReadOnlyList<IndiaChoice<decimal?>> GstRates() =>
        IndiaGstRates.Rates.Select(r => new IndiaChoice<decimal?>(r, Percent(r)))
            .Append(new IndiaChoice<decimal?>(null, "Exempt".Translate()))
            .ToList();
}
