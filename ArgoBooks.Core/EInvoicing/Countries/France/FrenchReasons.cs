namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>One reason code (MDT-113) of the status reasons table of XP Z12-012 annexe A v1.5, with its official French label.</summary>
/// <param name="Choice">What the owner reads in the reason list, in plain English; the windows translate it.</param>
/// <param name="NeedsNote">True when the annexe asks for a note that says what is meant, as with Autre.</param>
public sealed record FrenchReason(string Code, string Label, string Choice, bool NeedsNote = false);

/// <summary>The reasons a buyer may give with each status, as the annexe's table allows them.</summary>
public static class FrenchReasons
{
    // The choices are constants because the incoming window translates them, and the translation tool reads constants.
    public const string DuplicateChoice = "You already received this invoice";
    public const string WrongRecipientChoice = "It isn't addressed to your business";
    public const string WrongOrderChoice = "No order of yours matches it";
    public const string WrongTotalChoice = "Prices or amounts are wrong";
    public const string UnknownTransactionChoice = "I don't recognise this transaction";
    public const string WrongVatRateChoice = "The VAT rate is wrong";
    public const string MiscalculatedChoice = "The totals don't add up";
    public const string MentionMissingChoice = "A mention the law asks for is missing";
    public const string BilledTwiceChoice = "It bills something already invoiced";
    public const string UnknownSupplierChoice = "You don't know this supplier";
    public const string ContractEndedChoice = "The contract it bills has ended";
    public const string ContractReferenceChoice = "Your contract reference is missing";
    public const string WrongQuantityChoice = "Quantities don't match what arrived";
    public const string IncompleteDeliveryChoice = "The delivery was incomplete or not as ordered";
    public const string OtherChoice = "Another reason";
    public const string MissingProofChoice = "A delivery note or proof of the work is missing";
    public const string MissingOrderChoice = "Your order number is missing";
    public const string WrongBankDetailsChoice = "The bank details don't match the ones you hold";
    public const string WrongReferenceChoice = "A reference on it is wrong";
    public const string NoteNeeded = "Say in the note what is wrong, as this reason asks.";

    private const string Duplicate = "Facture en doublon (déjà émise / réçue)";
    private const string OrderNumber = "N° de COMMANDE Incorrect ou manquant";
    private const string TotalWrong = "Montant Total Erroné";
    private const string UnknownTransaction = "Transaction inconnue";
    private const string ContractReference = "Référence contractuelle nécessaire pour le traitement de la facture manquante";

    /// <summary>Refusée on a B2B invoice: the annexe allows no "other" reason for it, so every choice is a precise one.</summary>
    public static IReadOnlyList<FrenchReason> Refusal { get; } =
    [
        new("DOUBLON", Duplicate, DuplicateChoice),
        new("DEST_ERR", "Erreur de destinataire", WrongRecipientChoice),
        new("CMD_ERR", OrderNumber, WrongOrderChoice),
        new("MONTANTTOTAL_ERR", TotalWrong, WrongTotalChoice),
        new("TRANSAC_INC", UnknownTransaction, UnknownTransactionChoice),
        new("TX_TVA_ERR", "Taux de TVA erroné", WrongVatRateChoice),
        new("CALCUL_ERR", "Erreur de calcul de la facture", MiscalculatedChoice),
        new("NON_CONFORME", "Mention légale manquante", MentionMissingChoice),
        new("DOUBLE_FACT", "DOUBLE FACTURE", BilledTwiceChoice),
        new("EMMET_INC", "Emetteur inconnu", UnknownSupplierChoice),
        new("CONTRAT_TERM", "Contrat terminé", ContractEndedChoice),
        new("REF_CT_ABSENT", ContractReference, ContractReferenceChoice)
    ];

    public static IReadOnlyList<FrenchReason> Dispute { get; } =
    [
        new("MONTANTTOTAL_ERR", TotalWrong, WrongTotalChoice),
        new("QTE_ERR", "Quantité facturée incorrecte", WrongQuantityChoice),
        new("TRANSAC_INC", UnknownTransaction, UnknownTransactionChoice),
        new("LIVR_INCOMP", "Problème de livraison", IncompleteDeliveryChoice),
        new("AUTRE", "Autre", OtherChoice, NeedsNote: true)
    ];

    public static IReadOnlyList<FrenchReason> Suspension { get; } =
    [
        new("JUSTIF_ABS", "Justificatif absent ou insuffisant", MissingProofChoice),
        new("CMD_ERR", OrderNumber, MissingOrderChoice),
        new("REF_CT_ABSENT", ContractReference, ContractReferenceChoice),
        new("COORD_BANC_ERR", "Erreur de coordonnées bancaires", WrongBankDetailsChoice),
        new("REF_ERR", "Référence incorrecte", WrongReferenceChoice, NeedsNote: true)
    ];

    /// <summary>The reasons a status allows; none for the statuses that carry no reason.</summary>
    public static IReadOnlyList<FrenchReason> For(int status) => status switch
    {
        FrenchStatuses.Refused => Refusal,
        FrenchStatuses.Disputed => Dispute,
        FrenchStatuses.Suspended => Suspension,
        _ => []
    };

    // The codes a platform's Rejetée or Irrecevable carries, which the owner never picks but reads on a rejected invoice.
    private static readonly Dictionary<string, string> PlatformLabels = new(StringComparer.Ordinal)
    {
        ["REJ_SEMAN"] = "Rejet pour erreur sémantique",
        ["REJ_UNI"] = "Rejet sur contrôle unicité",
        ["REJ_COH"] = "Rejet sur contrôle Cohérence de données",
        ["REJ_ADR"] = "Rejet sur Contrôle d'adressage",
        ["REJ_CONT_B2G"] = "Rejet sur Contrôles métier B2G",
        ["REJ_REF_PJ"] = "Rejet sur Référence de PJ",
        ["REJ_ASS_PJ"] = "Rejet sur Erreur d'association de la PJ",
        ["DEST_INC"] = "Destinataire inconnu",
        ["ADR_ERR"] = "L'adresse de facturation électronique erronée",
        ["ROUTAGE_ERR"] = "Erreur de routage",
        ["SIRET_ERR"] = "SIRET Erroné ou absent",
        ["CODE_ROUTAGE_ERR"] = "CODE_ROUTAGE Absent ou Erroné",
        ["REF_ERR"] = "Référence incorrecte",
        ["PU_ERR"] = "Prix Unitaires incorrects",
        ["REM_ERR"] = "Remise erronée",
        ["ART_ERR"] = "Article facturé incorrect",
        ["MODPAI_ERR"] = "Modalités de paiement incorrectes",
        ["QUALITE_ERR"] = "Qualité d'article livré incorrecte",
        ["COORD_BANC_ERR"] = "Erreur de coordonnées bancaires",
        ["NON_TRANSMISE"] = "Destinataire non connecté",
        ["AUTRE"] = "Autre"
    };

    public static FrenchReason? Find(int status, string? code) => For(status).FirstOrDefault(r => r.Code == code);

    /// <summary>The official French label of a reason code, or null for a code outside the table.</summary>
    public static string? Label(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;
        return Refusal.Concat(Dispute).Concat(Suspension).FirstOrDefault(r => r.Code == code)?.Label ?? PlatformLabels.GetValueOrDefault(code)
            ?? (code.StartsWith("IRR_", StringComparison.Ordinal) ? "Flux irrecevable" : null);
    }
}
