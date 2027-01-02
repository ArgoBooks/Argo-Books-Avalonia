using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Services.Brazil;

namespace ArgoBooks.Core.EInvoicing.Brazilian;

/// <summary>What the Sefin Nacional's rejection codes mean in plain English and what to do, from the rules of Anexos I and II of layout 1.02.</summary>
public static class NfseMessages
{
    private sealed record Explained(string Meaning, string Step, EInvoiceFieldTarget? Target = null, string? Field = null);

    private static readonly Dictionary<string, Explained> Known = new()
    {
        ["E0006"] = new(WrongEnvironment, WrongEnvironmentStep, EInvoiceFieldTarget.Settings, "Environment"),
        ["E0008"] = new(ClockAhead, ClockAheadStep),
        ["E0010"] = new(SeriesWrong, SeriesStep, EInvoiceFieldTarget.Settings, "BrazilDpsSeries"),
        ["E0015"] = new(CompetenceAfterIssue, CompetenceStep, EInvoiceFieldTarget.Invoice, "IssueDate"),
        ["E0016"] = new(CompetenceBeforeCity, CompetenceBeforeCityStep, EInvoiceFieldTarget.Invoice, "IssueDate"),
        ["E0037"] = new(CityNotInSystem, CityNotInSystemStep, EInvoiceFieldTarget.Settings, "SelectedBrazilCity"),
        ["E0038"] = new(CityNotInSystem, CityNotInSystemStep, EInvoiceFieldTarget.Settings, "SelectedBrazilCity"),
        ["E0046"] = new(ReplacingCancelled, ReplacingCancelledStep),
        ["E0050"] = new(ReplaceTooLate, ReplaceTooLateStep),
        ["E0058"] = new(ReplaceCustomerChanged, ReplaceCustomerChangedStep),
        ["E0060"] = new(ReplaceFieldsLocked, ReplaceFieldsLockedStep),
        ["E0061"] = new(ReplaceFieldsLocked, ReplaceFieldsLockedStep),
        ["E0063"] = new(ReplaceFieldsLocked, ReplaceFieldsLockedStep),
        ["E0078"] = new(ReasonNeeded, ReasonNeededStep),
        ["E0080"] = new(OwnCnpjWrong, OwnCnpjStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"),
        ["E0116"] = new(OwnImNeeded, OwnImStep, EInvoiceFieldTarget.Settings, "BrazilMunicipalRegistration"),
        ["E0160"] = new(SimplesMismatch, SimplesMismatchStep, EInvoiceFieldTarget.Settings, "SelectedBrazilSimples"),
        ["E0188"] = new(CustomerDocumentWrong, CustomerDocumentStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        ["E0235"] = new(CustomerAddressNeeded, CustomerAddressStep, EInvoiceFieldTarget.Customer, "Address"),
        ["E0238"] = new(CustomerAddressNeeded, CustomerAddressStep, EInvoiceFieldTarget.Customer, "Address"),
        ["E0653"] = new(CustomerAddressNeeded, CustomerAddressStep, EInvoiceFieldTarget.Customer, "Address"),
        ["E0310"] = new(ServiceUnknown, ServiceStep, EInvoiceFieldTarget.Invoice, "BrazilService"),
        ["E0316"] = new(ServiceUnknown, ServiceStep, EInvoiceFieldTarget.Invoice, "BrazilService"),
        ["E0595"] = new(RateTooHigh, RateTooHighStep, EInvoiceFieldTarget.Invoice, "BrazilService"),
        ["E0635"] = new(RetentionNotAllowed, RetentionStep, EInvoiceFieldTarget.Customer, "BrazilWithholdsIss"),
        ["E0714"] = new(SignatureRefused, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E0715"] = new(SignatureRefused, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E0716"] = new(SignatureRefused, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E0717"] = new(SignatureRefused, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E0718"] = new(CertificateNotTheCompany, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E0812"] = new(CertificateNotTheCompany, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E0822"] = new(CancelTooLate, CancelTooLateStep),
        ["E0831"] = new(WrongEnvironment, WrongEnvironmentStep),
        ["E1200"] = new(CertificateRefused, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E1203"] = new(CertificateExpired, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E1207"] = new(CertificateRefused, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E1208"] = new(CertificateRefused, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
        ["E1209"] = new(CertificateRefused, CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"),
    };

    /// <summary>The code for a DPS whose series and number already made an NFS-e, which the route looks up instead of reporting.</summary>
    public const string AlreadyIssued = "E0014";

    /// <summary>The code for a DPS or event whose id the national system already holds, which the route also looks up.</summary>
    public const string IdAlreadyUsed = "E0802";

    /// <summary>The code for a cancellation refused because an event is already linked to the NFS-e, which may be the cancellation itself.</summary>
    public const string EventAlreadyLinked = "E0840";

    private static readonly Lazy<Dictionary<string, string>> Official = new(() =>
        BrazilLists.Read("br-nfse-erros.tsv.gz", p => (Code: p[0], Text: p.Length > 1 ? p[1] : string.Empty)).ToDictionary(e => e.Code, e => e.Text));

    /// <summary>The layout's own words for a code, such as "A data de competência ... não pode ser posterior à data de emissão" for E0015.</summary>
    public static string? OfficialText(string code) => Official.Value.GetValueOrDefault(code.Trim());

    /// <summary>The problem to show for one of the Sefin Nacional's messages.</summary>
    public static EInvoiceProblem Problem(NfseMessage message)
    {
        var code = message.Code.Trim();
        var known = Known.GetValueOrDefault(code);
        var text = string.Join(" ", new[] { message.Text, message.Detail }.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim()));
        return new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = code.Length > 0 ? code : "Sefin Nacional",
            SystemText = text.Length > 0 ? text : OfficialText(code),
            Meaning = known?.Meaning ?? Refused,
            WhatToDo = [known?.Step ?? RefusedStep],
            Field = known?.Target is { } target ? new EInvoiceFieldRef { Target = target, Name = known.Field ?? string.Empty } : null
        };
    }

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string Refused = "The Sefin Nacional didn't accept this DPS.";
    public const string RefusedStep = "Read what the Sefin Nacional says, fix the invoice or your settings, then send it again. It keeps its DPS number, because no NFS-e was issued for it.";
    public const string WrongEnvironment = "The DPS went to the wrong environment: the test environment and production don't share notes.";
    public const string WrongEnvironmentStep = "Check the environment in Settings, E-invoicing. A note is cancelled or replaced in the environment that issued it.";
    public const string ClockAhead = "The DPS is timed after the Sefin Nacional's own clock, which means this computer's clock is ahead.";
    public const string ClockAheadStep = "Set the computer's clock to the right time, then send the invoice again.";
    public const string SeriesWrong = "The DPS series is outside 00001 to 49999, the range for a business's own software.";
    public const string SeriesStep = "Set a DPS series from 00001 to 49999 in Settings, E-invoicing, then send the invoice again.";
    public const string CompetenceAfterIssue = "The competence date, which is the date the service was provided, is after the moment the DPS was sent. A DPS can't be sent before its competence date.";
    public const string CompetenceStep = "Date the invoice today or earlier and send it again, or wait until its date and send it then.";
    public const string CompetenceBeforeCity = "The competence date is before your city joined the national NFS-e system.";
    public const string CompetenceBeforeCityStep = "Issue notes for services before that date through your city's own system.";
    public const string CityNotInSystem = "Your city of issue isn't issuing through the national NFS-e system.";
    public const string CityNotInSystemStep = "Check the city of issue in Settings, E-invoicing. If it is right, your city issues through its own system for now.";
    public const string ReplacingCancelled = "A cancelled NFS-e can't be replaced.";
    public const string ReplacingCancelledStep = "Issue a new invoice instead.";
    public const string ReplaceTooLate = "The time your city allows for replacing an NFS-e has passed.";
    public const string ReplaceTooLateStep = "Ask your city's tax office how to correct it, or issue a new invoice for any difference.";
    public const string ReplaceCustomerChanged = "Your city doesn't allow a substitute for a different customer.";
    public const string ReplaceCustomerChangedStep = "Cancel the NFS-e and issue a new invoice to the right customer.";
    public const string ReplaceFieldsLocked = "A substitute NFS-e keeps the competence date, the customer and the value of the note it replaces: the national rules for the Simples Nacional don't let it change them.";
    public const string ReplaceFieldsLockedStep = "To change the value or the customer, cancel the NFS-e and issue a new invoice.";
    public const string ReasonNeeded = "The motive Outros needs a reason of 15 to 255 characters.";
    public const string ReasonNeededStep = "Write the reason and send it again.";
    public const string OwnCnpjWrong = "The Sefin Nacional doesn't accept your company's CNPJ.";
    public const string OwnCnpjStep = "Check the CNPJ in Settings, Company, then send the invoice again.";
    public const string OwnImNeeded = "Your city has you registered with an inscrição municipal, and the DPS must carry it.";
    public const string OwnImStep = "Enter your inscrição municipal in Settings, E-invoicing, then send the invoice again.";
    public const string SimplesMismatch = "The tax regime on the DPS doesn't match the Simples Nacional's register for the invoice's month.";
    public const string SimplesMismatchStep = "Check the tax regime in Settings, E-invoicing against your Simples Nacional status, then send the invoice again.";
    public const string CustomerDocumentWrong = "The customer's CNPJ or CPF isn't valid.";
    public const string CustomerDocumentStep = "Check the customer's CNPJ or CPF, then send the invoice again.";
    public const string CustomerAddressNeeded = "A customer with a CNPJ needs a full address on the NFS-e: city, CEP, street, number and neighbourhood.";
    public const string CustomerAddressStep = "Write the customer's street as \"Rua Augusta, 1508 - Consolação\", with the CEP and the city, then send the invoice again.";
    public const string ServiceUnknown = "The national service code or the NBS code isn't on the national list.";
    public const string ServiceStep = "Pick the service again in the invoice's NFS-e section, then send it again.";
    public const string RateTooHigh = "The ISS rate is over 5%, the most any city may charge.";
    public const string RateTooHighStep = "Check the withheld ISS in the invoice's NFS-e section.";
    public const string RetentionNotAllowed = "Your city doesn't have this customer withhold the ISS on this service.";
    public const string RetentionStep = "Untick \"Withholds ISS\" for the customer, then send the invoice again.";
    public const string SignatureRefused = "The Sefin Nacional couldn't check the DPS's signature.";
    public const string CertificateStep = "Choose your company's e-CNPJ A1 certificate again in Settings, E-invoicing, with its password, then send the invoice again.";
    public const string CertificateNotTheCompany = "The certificate isn't your company's e-CNPJ, and no one gave it permission to issue for your company.";
    public const string CertificateRefused = "The Sefin Nacional didn't accept the certificate. It must be an ICP-Brasil e-CNPJ carrying your CNPJ.";
    public const string CertificateExpired = "The e-CNPJ certificate has expired.";
    public const string CancelTooLate = "The time your city allows for cancelling an NFS-e has passed.";
    public const string CancelTooLateStep = "Ask your city's tax office to review it. The national portal takes a request for review (event 101103).";
}
