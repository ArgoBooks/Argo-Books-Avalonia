using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>What one of SdI's error codes means in plain English, the steps that fix it and the field they start at; the words are translated when shown.</summary>
internal sealed record SdiErrorMeaning(string Official, string Meaning, string[] Steps, EInvoiceFieldTarget? Target = null, string? Name = null);

/// <summary>Plain-language texts for SdI's rejection codes (00xxx, Allegato A, Appendix 1) and Argo's own Italian checks, which reuse the same codes.</summary>
public static class SdiErrors
{
    private const string SendAgain = "Argo sends it again with the same number and date under a new file name.";
    private const string Resave = "Save the invoice again so Argo makes a new file, then send it again.";

    private static SdiErrorMeaning M(string official, string meaning, string step, EInvoiceFieldTarget? target = null, string? name = null) =>
        new(official, meaning, [step, SendAgain], target, name);

    private static readonly Dictionary<string, SdiErrorMeaning> Meanings = new()
    {
        ["00001"] = M("Nome file non valido", "SdI didn't accept the file's name.", "Save the invoice again so Argo names the file afresh."),
        ["00002"] = M("Nome file duplicato", "SdI already has a file with this name.", "Save the invoice again so Argo gives the file the next free name."),
        ["00003"] = M("Le dimensioni del file superano quelle ammesse", "The file is larger than SdI accepts.", "Remove large attachments from the invoice."),
        ["00100"] = M("Certificato di firma scaduto", "The digital signature on the file has expired.", Resave),
        ["00101"] = M("Certificato di firma revocato", "The digital signature on the file was revoked.", Resave),
        ["00102"] = M("La firma elettronica apposta al file non risulta valida", "SdI couldn't verify the file's digital signature.", Resave),
        ["00103"] = M("Alla firma elettronica manca il riferimento temporale", "The file's digital signature has no time on it.", Resave),
        ["00104"] = M("La CA che ha emesso il certificato non è nell'elenco pubblico", "The certificate that signed the file isn't one SdI trusts.", Resave),
        ["00105"] = M("Il riferimento temporale della firma non è coerente", "The time on the file's signature doesn't match its certificate.", Resave),
        ["00106"] = M("Il file compresso è vuoto oppure non è leggibile", "SdI couldn't open the file.", Resave),
        ["00107"] = M("Il certificato di firma non è valido", "The certificate that signed the file isn't valid.", Resave),
        ["00200"] = M("File non conforme al formato", "The file doesn't follow the FatturaPA layout.", Resave),
        ["00201"] = M("Superato il numero massimo di errori di formato", "The file has too many layout problems for SdI to check further.", Resave),
        ["00300"] = M("1.2.1.1.2 IdCodice del CedentePrestatore non valido", "Your partita IVA isn't valid.",
            "Check your partita IVA in Sales tax settings.", EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"),
        ["00301"] = M("1.2.1.1.2 IdCodice del CedentePrestatore non presente in Anagrafe Tributaria", "Your partita IVA isn't in the Agenzia delle Entrate's register.",
            "Check your partita IVA in Sales tax settings: a digit may be swapped.", EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"),
        ["00303"] = M("1.3.1.1.2 IdCodice del RappresentanteFiscale non valido", "The tax representative's partita IVA isn't valid.",
            "Check the partita IVA of your tax representative."),
        ["00305"] = M("1.4.1.1.2 IdCodice del CessionarioCommittente non valido", "The customer's partita IVA isn't in the Agenzia delle Entrate's register.",
            "Check the partita IVA with the customer: a digit may be swapped, or the company may have a new one. Correct it on the customer, then save this invoice.",
            EInvoiceFieldTarget.Customer, "TaxNumber"),
        ["00306"] = M("1.4.1.2 CodiceFiscale del CessionarioCommittente non valido", "The customer's codice fiscale isn't valid.",
            "Check the codice fiscale with the customer and correct it in their e-invoicing details.", EInvoiceFieldTarget.Customer, "NationalTaxId"),
        ["00311"] = M("1.1.4 CodiceDestinatario non valido", "The customer's codice destinatario isn't valid.",
            "Ask the customer for their 7-character codice destinatario, or leave it empty and give their PEC address instead.", EInvoiceFieldTarget.Customer, "CodiceDestinatario"),
        ["00312"] = M("1.1.4 CodiceDestinatario non attivo", "The customer's codice destinatario isn't active.",
            "Ask the customer for their current codice destinatario.", EInvoiceFieldTarget.Customer, "CodiceDestinatario"),
        ["00313"] = M("1.1.4 CodiceDestinatario non valido per FPR12", "The codice destinatario belongs to a public administration, which needs a different invoice format.",
            "Check the customer's codice destinatario: a private business has a 7-character code.", EInvoiceFieldTarget.Customer, "CodiceDestinatario"),
        ["00320"] = M("Attività di trasmissione non autorizzata", "SdI didn't accept files from this sender.", "Check that the PEC mailbox belongs to your business."),
        ["00330"] = M("1.1.6 PECDestinatario non valido", "The customer's PEC address is one of SdI's own addresses.",
            "Enter the customer's own PEC address, or their codice destinatario.", EInvoiceFieldTarget.Customer, "Pec"),
        ["00400"] = M("2.2.1.14 Natura non presente a fronte di AliquotaIVA pari a zero", "A line without VAT doesn't say why no VAT is charged.",
            "Give the line a tax code that names its Natura, such as N2.2 or N4.", EInvoiceFieldTarget.TaxCode, "EInvoice"),
        ["00401"] = M("2.2.1.14 Natura presente a fronte di AliquotaIVA diversa da zero", "A line with VAT also has a reason for charging none.",
            "Choose the tax code for the line again.", EInvoiceFieldTarget.TaxCode, "EInvoice"),
        ["00403"] = M("2.1.1.3 Data successiva alla data di ricezione", "The invoice date is later than the day SdI received it.",
            "Change the invoice date to today or earlier.", EInvoiceFieldTarget.Invoice, "IssueDate"),
        ["00411"] = M("2.1.1.5 DatiRitenuta non presente a fronte di linee con Ritenuta", "Lines are marked for ritenuta but the invoice has no ritenuta.",
            "Fill in the ritenuta on the invoice, or turn it off.", EInvoiceFieldTarget.Invoice, "EInvoiceDetails"),
        ["00413"] = M("2.1.1.7.7 Natura non presente a fronte di AliquotaIVA della cassa pari a zero", "The cassa previdenziale has no VAT and no reason for none.",
            "Set the VAT rate of the cassa previdenziale, or its Natura.", EInvoiceFieldTarget.Invoice, "EInvoiceDetails"),
        ["00414"] = M("2.1.1.7.7 Natura presente a fronte di AliquotaIVA della cassa diversa da zero", "The cassa previdenziale has VAT and a reason for none.",
            "Clear the Natura of the cassa previdenziale.", EInvoiceFieldTarget.Invoice, "EInvoiceDetails"),
        ["00415"] = M("2.1.1.5 DatiRitenuta non presente a fronte di cassa con Ritenuta", "The cassa previdenziale is marked for ritenuta but the invoice has none.",
            "Fill in the ritenuta on the invoice.", EInvoiceFieldTarget.Invoice, "EInvoiceDetails"),
        ["00417"] = M("1.4.1.1 IdFiscaleIVA e 1.4.1.2 CodiceFiscale non valorizzati", "The customer has neither a partita IVA nor a codice fiscale.",
            "Enter the customer's partita IVA, or for a private person their codice fiscale.", EInvoiceFieldTarget.Customer, "TaxNumber"),
        ["00418"] = M("2.1.1.3 Data antecedente a 2.1.6.3 Data della fattura collegata", "A credit or debit note is dated before the invoice it corrects.",
            "Date the note on or after the original invoice.", EInvoiceFieldTarget.Invoice, "IssueDate"),
        ["00419"] = M("2.2.2 DatiRiepilogo non presente per una AliquotaIVA", "The VAT summary is missing a rate the lines use.", Resave),
        ["00420"] = M("2.2.2.2 Natura N6 a fronte di EsigibilitaIVA uguale a S", "A reverse-charge line can't use split payment.",
            "Choose a different tax code for the line.", EInvoiceFieldTarget.TaxCode, "EInvoice"),
        ["00421"] = M("2.2.2.6 Imposta non calcolato secondo le regole", "The VAT in the summary doesn't match its rate.", Resave),
        ["00422"] = M("2.2.2.5 ImponibileImporto non calcolato secondo le regole", "The taxable amount in the summary doesn't add up from the lines.", Resave),
        ["00423"] = M("2.2.1.11 PrezzoTotale non calcolato secondo le regole", "A line's total doesn't match its quantity and price.", Resave),
        ["00424"] = M("2.2.1.12 AliquotaIVA non indicata in termini percentuali", "A VAT rate is written as a fraction, not a percentage.",
            "Open the tax code and check its rate.", EInvoiceFieldTarget.TaxCode, "EInvoice"),
        ["00425"] = M("2.1.1.4 Numero non contenente caratteri numerici", "The invoice number has no digits.",
            "Give the invoice a number with at least one digit.", EInvoiceFieldTarget.Invoice, "InvoiceNumber"),
        ["00427"] = M("1.1.4 CodiceDestinatario di 7 caratteri a fronte di FormatoTrasmissione FPA12", "The codice destinatario doesn't fit this invoice format.",
            "Check the customer's codice destinatario.", EInvoiceFieldTarget.Customer, "CodiceDestinatario"),
        ["00429"] = M("2.2.2.2 Natura non presente a fronte di AliquotaIVA pari a zero", "A summary row without VAT has no Natura.",
            "Give the lines without VAT a tax code that names its Natura.", EInvoiceFieldTarget.TaxCode, "EInvoice"),
        ["00430"] = M("2.2.2.2 Natura presente a fronte di AliquotaIVA diversa da zero", "A summary row with VAT also has a Natura.", Resave),
        ["00437"] = M("2.1.1.8.2 Percentuale e 2.1.1.8.3 Importo non presenti a fronte di ScontoMaggiorazione", "A discount has neither a percentage nor an amount.", Resave),
        ["00438"] = M("2.2.1.10.2 Percentuale e 2.2.1.10.3 Importo non presenti a fronte di ScontoMaggiorazione", "A line discount has neither a percentage nor an amount.", Resave),
        ["00443"] = M("Non c'è corrispondenza tra AliquotaIVA e Natura delle linee e del riepilogo", "The VAT rates and Natura codes on the lines don't match the summary.", Resave),
        ["00444"] = M("Non c'è corrispondenza tra Natura delle linee e del riepilogo", "The Natura codes on the lines don't match the summary.", Resave),
        ["00445"] = M("Non è più ammesso il valore generico N2, N3 o N6 come Natura", "A line uses a Natura that is too general: SdI wants the detailed code, such as N2.2 rather than N2.",
            "Open the tax code and choose its detailed Natura.", EInvoiceFieldTarget.TaxCode, "EInvoice"),
        ["00460"] = M("Importo totale superiore al limite previsto per le fatture semplificate", "The total is too high for a simplified invoice.", Resave),
        ["00471"] = M("Per il TipoDocumento il cedente non può essere uguale al cessionario", "You and the customer are the same business, which this kind of invoice doesn't allow.",
            "Choose the right customer for the invoice.", EInvoiceFieldTarget.Customer, "TaxNumber"),
        ["00473"] = M("Per il TipoDocumento il valore di IdPaese del cedente non è ammesso", "A self-invoice for a purchase from abroad needs a supplier based outside Italy.",
            "Check the supplier's country and VAT number.", EInvoiceFieldTarget.Customer, "Address"),
        ["00474"] = M("Per il TipoDocumento non sono ammesse linee con AliquotaIVA pari a zero", "Every line of this kind of document needs a VAT rate.",
            "Give each line a tax code with a rate.", EInvoiceFieldTarget.TaxCode, "EInvoice"),
        ["00475"] = M("Per il TipoDocumento deve essere presente IdFiscaleIVA del cessionario", "This kind of document needs the buyer's partita IVA.",
            "Check your partita IVA in Sales tax settings.", EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"),
        ["00476"] = M("IdPaese del cedente e del cessionario entrambi diversi da IT", "Either you or the customer must be Italian on an Italian e-invoice.",
            "Check your country and the customer's country.", EInvoiceFieldTarget.Customer, "Address"),

        [SellerMissing] = M("Dati del cedente incompleti", "Your company name, address, postal code or city is missing.",
            "Complete your company details in Company settings.", EInvoiceFieldTarget.Company, "Address"),
        [BuyerMissing] = M("Dati del cessionario incompleti", "The customer's name, address, postal code or city is missing.",
            "Complete the customer's address.", EInvoiceFieldTarget.Customer, "Address"),
        [PostCode] = M("CAP non valido", "An Italian postal code (CAP) must have 5 digits.",
            "Correct the postal code of your company or of the customer.", EInvoiceFieldTarget.Customer, "Address"),
        [NoLines] = M("Nessuna linea di dettaglio", "The invoice has no lines.", "Add at least one line to the invoice.", EInvoiceFieldTarget.Invoice, "LineItems")
    };

    /// <summary>Argo's own check codes for what SdI rejects only as a layout error.</summary>
    public const string SellerMissing = "IT-SELLER";
    public const string BuyerMissing = "IT-BUYER";
    public const string PostCode = "IT-CAP";
    public const string NoLines = "IT-LINES";

    private static readonly SdiErrorMeaning Unknown = new(string.Empty, "SdI found a problem in the file.",
        ["Read SdI's wording below and correct the detail it names.", SendAgain]);

    public static bool Knows(string code) => Meanings.ContainsKey(code);

    /// <summary>A problem for an SdI code, with SdI's own wording when the receipt gives it and the official description otherwise.</summary>
    public static EInvoiceProblem Problem(string code, EInvoiceProblemSource source, string? systemText = null, string? suggestion = null)
    {
        var meaning = Meanings.GetValueOrDefault(code.Trim()) ?? Unknown;
        var official = string.IsNullOrWhiteSpace(systemText) ? meaning.Official : systemText.Trim();
        if (!string.IsNullOrWhiteSpace(suggestion))
            official = $"{official} ({suggestion.Trim()})";

        return new EInvoiceProblem
        {
            Source = source,
            Code = code.Trim(),
            SystemText = official.Length == 0 ? null : official,
            Meaning = meaning.Meaning,
            WhatToDo = source == EInvoiceProblemSource.TaxSystem ? [.. meaning.Steps] : [meaning.Steps[0]],
            Field = meaning.Target is { } target ? new EInvoiceFieldRef { Target = target, Name = meaning.Name ?? string.Empty } : null
        };
    }
}
