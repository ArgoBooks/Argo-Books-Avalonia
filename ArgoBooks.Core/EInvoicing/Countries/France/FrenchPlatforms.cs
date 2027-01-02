namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>What the settings tab says about a registered platform, and the pages the business opens to set it up.</summary>
/// <param name="PriceLine">The platform's own price for its API, in plain English; the tab translates it.</param>
public sealed record FrenchPlatformInfo(
    FrenchPlatform Id,
    string Name,
    string SignUpUrl,
    string DocsUrl,
    string PricingUrl,
    string PriceLine);

/// <summary>The registered platforms Argo connects to. A new one is a new entry here and its own client behind the same route.</summary>
public static class FrenchPlatforms
{
    public const string SuperPdpPrice = "Super PDP charges your account €0.01 for each invoice sent through its API, with €10 a year at least and €2 for each identity check.";

    public static IReadOnlyList<FrenchPlatformInfo> All { get; } =
    [
        new(FrenchPlatform.SuperPdp, "Super PDP",
            SignUpUrl: "https://www.superpdp.tech/",
            DocsUrl: "https://www.superpdp.tech/documentation",
            PricingUrl: "https://www.superpdp.tech/tarifs",
            PriceLine: SuperPdpPrice)
    ];

    public static FrenchPlatformInfo For(FrenchPlatform platform) => All.First(p => p.Id == platform);
}

/// <summary>The fixed wording of the mentions French invoices print.</summary>
public static class FrenchMentions
{
    /// <summary>The franchise en base mention; the business can change it in settings.</summary>
    public const string Franchise = "TVA non applicable, art. 293 B du CGI";

    /// <summary>Printed when the business opted to pay VAT on its services when invoiced (CGI annexe II, art. 242 nonies A, 11° bis).</summary>
    public const string VatOnDebits = "Option pour le paiement de la taxe d'après les débits";

    public const string LatePenalties =
        "Pénalités de retard : taux d'intérêt de la BCE majoré de 10 points, exigibles sans rappel (art. L441-10 du code de commerce).";

    public const string RecoveryFee = "Indemnité forfaitaire pour frais de recouvrement : 40 € (art. D441-5 du code de commerce).";

    public const string NoDiscount = "Pas d'escompte pour paiement anticipé.";

    /// <summary>The category mention (8° bis) in the words an invoice prints it.</summary>
    public static string Category(FrenchOperationCategory category) => category switch
    {
        FrenchOperationCategory.Goods => "Livraison de biens",
        FrenchOperationCategory.Services => "Prestation de services",
        _ => "Livraison de biens et prestation de services"
    };

    /// <summary>The first letter of BT-23, the cadre de facturation: B for goods, S for services, M for both.</summary>
    public static char CategoryLetter(FrenchOperationCategory category) => category switch
    {
        FrenchOperationCategory.Goods => 'B',
        FrenchOperationCategory.Services => 'S',
        _ => 'M'
    };
}
