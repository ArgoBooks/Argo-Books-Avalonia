using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>One status of the official invoice lifecycle (XP Z12-014 and the DGFiP's external specifications).</summary>
/// <param name="Meaning">What it means for the business, in plain English; the windows translate it.</param>
/// <param name="ToTaxAdministration">True for the four statuses the platform passes to the tax administration.</param>
public sealed record FrenchStatus(int Code, string Name, string Meaning, FrenchStatusParty SetBy, bool ToTaxAdministration);

/// <summary>Every lifecycle status, and how an invoice's statuses read as the engine's own.</summary>
public static class FrenchStatuses
{
    public const int Deposited = 200;
    public const int Issued = 201;
    public const int Received = 202;
    public const int MadeAvailable = 203;
    public const int TakenOn = 204;
    public const int Approved = 205;
    public const int PartlyApproved = 206;
    public const int Disputed = 207;
    public const int Suspended = 208;
    public const int Completed = 209;
    public const int Refused = 210;
    public const int PaymentSent = 211;
    public const int Cashed = 212;
    public const int Rejected = 213;
    public const int Endorsed = 214;
    public const int Cancelled = 220;
    public const int RoutingError = 221;
    public const int Inadmissible = 501;

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string DepositedMeaning = "Your platform checked the invoice and took it in. Its data goes to the tax administration.";
    public const string IssuedMeaning = "Your platform sent it on to the customer's platform.";
    public const string ReceivedMeaning = "The customer's platform received it.";
    public const string MadeAvailableMeaning = "The customer can see it in their own software or platform.";
    public const string TakenOnMeaning = "The customer has started dealing with it.";
    public const string ApprovedMeaning = "The customer approved it for payment.";
    public const string PartlyApprovedMeaning = "The customer approved part of it and disputes the rest.";
    public const string DisputedMeaning = "The customer disputes it and will talk it through with you before deciding.";
    public const string SuspendedMeaning = "The customer is waiting for something from you, such as a missing document.";
    public const string CompletedMeaning = "You sent what the customer asked for while it was suspended.";
    public const string RefusedMeaning = "The customer refused it and gave a reason. The tax administration is told.";
    public const string PaymentSentMeaning = "The customer says the payment is on its way.";
    public const string CashedMeaning = "You received the payment. When you pay VAT on receipts, this tells the tax administration the VAT is now due.";
    public const string RejectedMeaning = "A platform turned it down before the customer got it, for a format or address problem. For tax purposes it was never issued.";
    public const string EndorsedMeaning = "An agent working for the customer checked it.";
    public const string CancelledMeaning = "The customer marked it cancelled after you replaced it with a corrected invoice.";
    public const string RoutingErrorMeaning = "The customer's platform doesn't handle the address it went to. Your platform sends it again once the directory is right.";
    public const string InadmissibleMeaning = "Your platform couldn't take the file in, for example because it couldn't read it. For tax purposes it was never issued.";

    public static IReadOnlyList<FrenchStatus> All { get; } =
    [
        new(Deposited, "Déposée", DepositedMeaning, FrenchStatusParty.SellerPlatform, true),
        new(Issued, "Émise par la plateforme", IssuedMeaning, FrenchStatusParty.SellerPlatform, false),
        new(Received, "Reçue par la plateforme", ReceivedMeaning, FrenchStatusParty.BuyerPlatform, false),
        new(MadeAvailable, "Mise à disposition", MadeAvailableMeaning, FrenchStatusParty.BuyerPlatform, false),
        new(TakenOn, "Prise en charge", TakenOnMeaning, FrenchStatusParty.Buyer, false),
        new(Approved, "Approuvée", ApprovedMeaning, FrenchStatusParty.Buyer, false),
        new(PartlyApproved, "Approuvée partiellement", PartlyApprovedMeaning, FrenchStatusParty.Buyer, false),
        new(Disputed, "En litige", DisputedMeaning, FrenchStatusParty.Buyer, false),
        new(Suspended, "Suspendue", SuspendedMeaning, FrenchStatusParty.Buyer, false),
        new(Completed, "Complétée", CompletedMeaning, FrenchStatusParty.Seller, false),
        new(Refused, "Refusée", RefusedMeaning, FrenchStatusParty.Buyer, true),
        new(PaymentSent, "Paiement transmis", PaymentSentMeaning, FrenchStatusParty.Buyer, false),
        new(Cashed, "Encaissée", CashedMeaning, FrenchStatusParty.Seller, true),
        new(Rejected, "Rejetée", RejectedMeaning, FrenchStatusParty.SellerPlatform, true),
        new(Endorsed, "Visée", EndorsedMeaning, FrenchStatusParty.Agent, false),
        new(Cancelled, "Annulée", CancelledMeaning, FrenchStatusParty.Buyer, false),
        new(RoutingError, "Erreur de routage", RoutingErrorMeaning, FrenchStatusParty.BuyerPlatform, false)
    ];

    /// <summary>The usual way an invoice goes, which the details window draws as steps still to come.</summary>
    public static IReadOnlyList<int> MainPath { get; } = [Deposited, Issued, Received, MadeAvailable, TakenOn, Approved, PaymentSent, Cashed];

    /// <summary>The statuses a customer sets on a supplier's invoice from the incoming window.</summary>
    public static IReadOnlyList<int> BuyerChoices { get; } = [TakenOn, Approved, PartlyApproved, Disputed, Suspended, Refused, PaymentSent];

    // Irrecevable happens before an invoice exists, so the guide of statuses an invoice goes through leaves it out.
    private static readonly FrenchStatus InadmissibleStatus = new(Inadmissible, "Irrecevable", InadmissibleMeaning, FrenchStatusParty.SellerPlatform, false);

    public static FrenchStatus? Find(int code) => code == Inadmissible ? InadmissibleStatus : All.FirstOrDefault(s => s.Code == code);

    public static string Name(int code) => Find(code)?.Name ?? code.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>What an invoice's statuses mean for the engine: sent and waiting, issued, rejected by a platform, or refused by the customer.</summary>
    public static EInvoiceStatus StatusOf(FrenchInvoiceTrack track) =>
        track.Has(Rejected) || track.Has(Inadmissible) ? EInvoiceStatus.Rejected
        : track.Has(Refused) ? EInvoiceStatus.RejectedByCustomer
        : track.Events.Any(e => e.Code is >= Deposited and <= Endorsed) ? EInvoiceStatus.Accepted
        : EInvoiceStatus.Sending;

    /// <summary>The day a business of this size must start sending e-invoices and e-reporting: the large ones a year before the others.</summary>
    public static DateOnly SendingStart(FrenchCompanySize size) =>
        size is FrenchCompanySize.Large or FrenchCompanySize.Eti ? new DateOnly(2026, 9, 1) : new DateOnly(2027, 9, 1);

    /// <summary>How much of the invoice the Encaissée statuses sent so far have reported as received.</summary>
    public static decimal CashedSoFar(FrenchInvoiceTrack track) => track.Events.Where(e => e.Code == Cashed).Sum(e => e.Amount ?? 0m);
}
