namespace ArgoBooks.Core.EInvoicing.Chilean;

/// <summary>What SimpleAPI's answers and the SII's states mean, in plain words. The texts are constants because the windows translate them when they show them.</summary>
public static class SimpleApiMessages
{
    // Connection test.
    public const string NoKey = "Paste your SimpleAPI key first.";
    public const string KeyRefused = "SimpleAPI didn't accept this key. Copy it again from your SimpleAPI account.";
    public const string Unavailable = "SimpleAPI isn't answering right now. Try again in a few minutes.";
    public const string Connected = "Connected to SimpleAPI. Every DTE you issue is signed and sent to the SII through it.";
    public const string ConnectedNoCertificate = "Connected to SimpleAPI. Choose the certificado digital that signs your DTEs before you issue one.";

    // History lines.
    public const string SentToSii = "Signed and sent to the SII through SimpleAPI";
    public const string WaitingForSii = "The SII is processing the envío";
    public const string Accepted = "The SII accepted the DTE";
    public const string AcceptedWithReparos = "The SII accepted the DTE with reparos";
    public const string Rejected = "The SII rejected the DTE";
    public const string AcceptedEarlier = "The SII already had this DTE from an earlier try, with the same folio, total and date, so that one stands";
    public const string Unreachable = "Couldn't reach SimpleAPI, trying again soon";
    public const string BuyerAccepted = "The buyer accepted the factura in the SII's registry";
    public const string BuyerClaimed = "The buyer claimed the factura in the SII's registry";
    public const string BuyerDaysPassed = "The buyer's eight days passed without a claim, so the factura stands";

    // What a refusal means and what to do about it.
    public const string KeyNotAccepted = "SimpleAPI didn't accept your key.";
    public const string KeyStep = "In Settings, E-invoicing, paste the key again from your SimpleAPI account and press Test connection.";
    public const string CertificateMissing = "Argo has no certificado digital, or no password for it, to sign with.";
    public const string CertificateStep = "In Settings, E-invoicing, choose the certificate file of the person who signs your DTEs and type its password.";
    public const string SignerMissing = "The signer's RUT is missing or its check digit is wrong.";
    public const string SignerStep = "In Settings, E-invoicing, type the RUT of the person the certificado digital belongs to.";
    public const string CompanyRutMissing = "The company's RUT is missing or its check digit is wrong.";
    public const string CompanyRutStep = "In Settings, Company, add the RUT the SII gave the business.";
    public const string CafMissing = "The CAF file with this document's folio isn't in Argo any more.";
    public const string CafStep = "Load the CAF file again in Settings, E-invoicing, Folios.";
    public const string Refused = "SimpleAPI couldn't sign or send the DTE, so the SII hasn't seen it.";
    public const string RefusedStep = "Fix what SimpleAPI's message names, then send the DTE again. It keeps its folio.";
    public const string SiiRejected = "The SII rejected the DTE. It counts as never issued, so the folio can go again.";
    public const string SiiRejectedStep = "Fix what the SII's message names, then send the DTE again under the same folio.";
    public const string ClaimMeaning = "The buyer claimed the factura in the SII's registry, so they can't use it for their IVA credit or pay it as it stands.";
    public const string ClaimStep = "Ask the buyer what they dispute.";
    public const string ClaimCancelStep = "Cancel the factura with a nota de crédito that cites it, then issue a new one if the sale still stands.";
}
