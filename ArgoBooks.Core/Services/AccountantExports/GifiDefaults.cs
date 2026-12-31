using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>The GIFI code each account starts on until the owner picks another, from its kind and, for a category, its name.</summary>
public static class GifiDefaults
{
    private static readonly Dictionary<string, string> FixedAccounts = new()
    {
        [BookAccountKeys.Cash] = "1002",
        [BookAccountKeys.Receivables] = "1060",
        [BookAccountKeys.Inventory] = "1121",
        [BookAccountKeys.FixedAssets] = "1740",
        [BookAccountKeys.AccumulatedDepreciation] = "1741",
        [BookAccountKeys.Payables] = "2621",
        [BookAccountKeys.SalesTaxOwed] = "2680",
        [BookAccountKeys.UnregisteredTax] = "2680",
        [BookAccountKeys.SecurityDeposits] = "2960",
        [BookAccountKeys.PayrollOwing] = "2627",
        [BookAccountKeys.TdsOwed] = "2628",
        [BookAccountKeys.TcsOwed] = "2628",
        [BookAccountKeys.Loans] = "3140",
        [BookAccountKeys.OpeningBalance] = GifiCodes.RetainedEarnings,
        [BookAccountKeys.OwnerContributions] = "2780",
        [BookAccountKeys.OwnerDraws] = "2780",
        [BookAccountKeys.OwnersEquity] = GifiCodes.RetainedEarnings,
        [BookAccountKeys.RetainedEarnings] = GifiCodes.RetainedEarnings,
        [BookAccountKeys.Refunds] = "8000",
        [BookAccountKeys.SalesTaxKept] = "8230",
        [BookAccountKeys.AssetDisposals] = "8210",
        [BookAccountKeys.CostOfGoodsSold] = "8320",
        [BookAccountKeys.Wages] = "9060",
        [BookAccountKeys.EmployerContributions] = "8622",
        [BookAccountKeys.Depreciation] = "8670",
        [BookAccountKeys.BadDebts] = "8590"
    };

    // The first rule whose words appear in a category's name gives its code, so the narrower rules come first.
    private static readonly (Regex Words, string Code)[] RevenueRules =
    [
        (Words(@"rent|rental|lease|leasing|loyer|location"), "8140"),
        (Words(@"dividend|dividende"), "8095"),
        (Words(@"interest|intérêt|interet"), "8090"),
        (Words(@"commissions?"), "8120"),
        (Words(@"grant|subsidy|subvention|recover|recovery|recouvrement"), "8230")
    ];

    private static readonly (Regex Words, string Code)[] ExpenseRules =
    [
        (Words(@"advertising|advertisement|ads|marketing|promotion|publicité|publicite"), "8521"),
        (Words(@"meals?|entertainment|repas|restaurant"), "8523"),
        (Words(@"bank|merchant|card fees?|processing|frais bancaires"), "8715"),
        (Words(@"interest|intérêt|interet"), "8710"),
        (Words(@"insurance|assurance"), "8690"),
        (Words(@"legal|lawyer|juridique|avocat"), "8861"),
        (Words(@"accounting|accountant|bookkeeping|comptabilité|comptabilite|comptable"), "8862"),
        (Words(@"consulting|consultant|conseil"), "8863"),
        (Words(@"professional|professionnel"), "8860"),
        (Words(@"property tax|taxes foncières|taxes foncieres"), "9180"),
        (Words(@"rent|lease|leasing|loyer"), "8910"),
        (Words(@"repairs?|maintenance|réparation|reparation|entretien"), "8960"),
        (Words(@"salary|salaries|wages?|payroll|salaire|salaires"), "9060"),
        (Words(@"subcontract|subcontractors?|contractors?|sous-traitance"), "9110"),
        (Words(@"tools?|outils?"), "9131"),
        (Words(@"software|computer|subscriptions?|saas|hosting|logiciel|informatique"), "9150"),
        (Words(@"travel|voyage|déplacement|deplacement"), "9200"),
        (Words(@"fuel|gasoline|carburant|essence"), "9224"),
        (Words(@"phone|telephone|mobile|cell|internet|téléphone|telecom"), "9225"),
        (Words(@"utilities|utility|electricity|hydro|water|heating|électricité|electricite"), "9220"),
        (Words(@"vehicles?|car|auto|automobile|mileage|véhicule|vehicule"), "9281"),
        (Words(@"shipping|delivery|freight|postage|courier|livraison|expédition|expedition|poste"), "9275"),
        (Words(@"office supplies|stationery|fournitures de bureau"), "8811"),
        (Words(@"office|bureau"), "8810"),
        (Words(@"supplies|fournitures"), "9130"),
        (Words(@"licen[cs]es?|memberships?|dues|permits?|cotisations?"), "8760")
    ];

    public static string CodeFor(BookAccount account)
    {
        if (FixedAccounts.TryGetValue(account.Key, out var code))
            return code;

        if (account.Key.StartsWith(BookAccountKeys.RevenuePrefix, StringComparison.Ordinal))
            return Match(RevenueRules, account.Name) ?? "8000";

        return Match(ExpenseRules, account.Name) ?? "9270";
    }

    private static string? Match((Regex Words, string Code)[] rules, string name) =>
        rules.FirstOrDefault(r => r.Words.IsMatch(name)).Code;

    private static Regex Words(string alternatives) =>
        new($@"\b({alternatives})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
