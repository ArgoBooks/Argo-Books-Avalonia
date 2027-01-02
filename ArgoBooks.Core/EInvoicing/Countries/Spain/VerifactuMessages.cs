using System.Text.RegularExpressions;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>What the AEAT's VERI*FACTU error codes mean in plain English and what to do about them, from its published list (errores.properties).</summary>
public static partial class VerifactuMessages
{
    private sealed record Explained(string Meaning, string Step, EInvoiceFieldTarget? Target = null, string? Field = null);

    private static readonly Dictionary<int, Explained> Known = new()
    {
        [2001] = new(CustomerNotInCensus, CustomerNotInCensusStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        [1109] = new(CustomerNotInCensus, CustomerNotInCensusStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        [1110] = new(CustomerNotInCensus, CustomerNotInCensusStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        [1121] = new(CustomerNotInCensus, CustomerNotInCensusStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        [1193] = new(CustomerNotInCensus, CustomerNotInCensusStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        [1283] = new(CustomerNameMissing, CustomerNotInCensusStep, EInvoiceFieldTarget.Customer, "Name"),
        [4104] = new(OwnNifUnknown, OwnNifStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"),
        [4107] = new(OwnNifUnknown, OwnNifStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"),
        [4115] = new(OwnNifUnknown, OwnNifStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"),
        [1282] = new(OwnNameMissing, OwnNameStep, EInvoiceFieldTarget.Settings, "SpainLegalName"),
        [4112] = new(CertificateNotAllowed, CertificateNotAllowedStep, EInvoiceFieldTarget.Settings, "AeatCertificate"),
        [4141] = new(Suspended, SuspendedStep),
        [1124] = new(RateNotAllowed, RateNotAllowedStep, EInvoiceFieldTarget.TaxCode),
        [1112] = new(DateInFuture, DateStep, EInvoiceFieldTarget.Invoice, "IssueDate"),
        [1152] = new(DateTooEarly, DateStep, EInvoiceFieldTarget.Invoice, "IssueDate"),
        [1130] = new(NumberCharacters, NumberStep, EInvoiceFieldTarget.Settings, "Numbering"),
        [1287] = new(NumberCharacters, NumberStep, EInvoiceFieldTarget.Settings, "Numbering"),
        [2004] = new(ClockOff, ClockOffStep),
        [1142] = new(TotalsOff, TotalsOffStep, EInvoiceFieldTarget.Invoice),
        [1210] = new(TotalsOff, TotalsOffStep, EInvoiceFieldTarget.Invoice),
        [1216] = new(TotalsOff, TotalsOffStep, EInvoiceFieldTarget.Invoice),
        [2005] = new(TotalsOff, TotalsOffStep, EInvoiceFieldTarget.Invoice),
        [2006] = new(TotalsOff, TotalsOffStep, EInvoiceFieldTarget.Invoice),
        [2000] = new(ChainOff, ChainOffStep),
        [2002] = new(ChainOff, ChainOffStep),
        [2003] = new(ChainOff, ChainOffStep),
        [2007] = new(ChainOff, ChainOffStep),
        [2008] = new(ChainOff, ChainOffStep),
        [1150] = new(SimplifiedTooLarge, SimplifiedTooLargeStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        [1189] = new(CustomerIdMissing, CustomerIdStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        [1289] = new(IntraEuNeedsVat, IntraEuNeedsVatStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        [3001] = new(AlreadyCancelled, AlreadyCancelledStep),
        [3002] = new(NotRegistered, NotRegisteredStep)
    };

    // Codes the AEAT gives for trouble on its own side, after which the same record goes again unchanged.
    private static readonly HashSet<int> Technical = [1129, 1241, 1243, 1256, 1288, 3500, 3501, 4108, 4110, 4111, 4128, 4134];

    /// <summary>True when the code means the AEAT had a technical problem, so the record is sent again as it is.</summary>
    public static bool IsTechnical(string? code) => int.TryParse(code, out var number) && Technical.Contains(number);

    /// <summary>The problem to show for an AEAT answer: its code, its Spanish text, and what it means.</summary>
    public static EInvoiceProblem Problem(string? code, string? text)
    {
        var known = int.TryParse(code, out var number) ? Known.GetValueOrDefault(number) : null;
        return new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = string.IsNullOrWhiteSpace(code) ? "AEAT" : "AEAT " + code.Trim(),
            SystemText = string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
            Meaning = known?.Meaning ?? Refused,
            WhatToDo = [known?.Step ?? RefusedStep],
            Field = known?.Target is { } target ? new EInvoiceFieldRef { Target = target, Name = known.Field ?? string.Empty } : null
        };
    }

    /// <summary>The AEAT's code in a SOAP fault's text, such as 4102 in "Codigo[4102].El XML no cumple el esquema".</summary>
    public static string? CodeInFault(string text) => FaultCode().Match(text) is { Success: true } match ? match.Groups[1].Value : null;

    [GeneratedRegex(@"Codigo\[(\d+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex FaultCode();

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string Refused = "The AEAT didn't accept this record.";
    public const string RefusedStep = "Read what the AEAT says, fix the invoice or your settings, then send a corrected record.";
    public const string CustomerNotInCensus = "The AEAT doesn't find the customer's NIF with the name on the invoice.";
    public const string CustomerNotInCensusStep = "Check the customer's NIF and name exactly as their tax registration has them, then send a corrected record.";
    public const string CustomerNameMissing = "The customer's name is missing.";
    public const string OwnNifUnknown = "The AEAT doesn't find your NIF.";
    public const string OwnNifStep = "In Sales tax settings, check your NIF, nine characters, such as B82417692.";
    public const string OwnNameMissing = "Your name as the AEAT's census has it is missing.";
    public const string OwnNameStep = "In Settings, E-invoicing, enter your name or company name exactly as it appears on your tax registration.";
    public const string CertificateNotAllowed = "The certificate belongs to someone who can't send records for this NIF.";
    public const string CertificateNotAllowedStep = "Use the business's own certificate, or give the certificate's holder power of attorney for VERI*FACTU in the AEAT's Sede electrónica.";
    public const string Suspended = "The AEAT has suspended this NIF's access to VERI*FACTU.";
    public const string SuspendedStep = "Call the AEAT's VERI*FACTU help line, then send the waiting records again.";
    public const string RateNotAllowed = "A VAT rate on the invoice isn't one Spain allows on its date.";
    public const string RateNotAllowedStep = "Use 21%, 10%, 4% or 0%, then send a corrected record.";
    public const string DateInFuture = "The invoice is dated after today.";
    public const string DateTooEarly = "VERI*FACTU takes invoices dated 28 October 2024 or later.";
    public const string DateStep = "Check the invoice date.";
    public const string NumberCharacters = "The invoice number has characters the AEAT doesn't take.";
    public const string NumberStep = "In Settings, E-invoicing, use a number series of letters, digits, hyphens and slashes.";
    public const string ClockOff = "This computer's clock was wrong when the record was made.";
    public const string ClockOffStep = "Set the computer's clock to the right time. The record stays accepted.";
    public const string TotalsOff = "The AEAT's sum of the bases and VAT doesn't match the invoice total.";
    public const string TotalsOffStep = "Check the invoice's lines and rounding, then send a corrected record.";
    public const string ChainOff = "The AEAT found a fault in the record's fingerprint or its chain.";
    public const string ChainOffStep = "Open Settings, E-invoicing, VERI*FACTU records and check the chain, then contact Argo Books support.";
    public const string SimplifiedTooLarge = "A simplified invoice (F2) can't be over €3,000.";
    public const string SimplifiedTooLargeStep = "Add the customer's NIF, then send a corrected record as a full invoice.";
    public const string CustomerIdMissing = "A full invoice needs the customer's NIF or tax number.";
    public const string CustomerIdStep = "Add the customer's NIF in the customer's window, then send a corrected record.";
    public const string IntraEuNeedsVat = "A sale to another EU country needs the customer's EU VAT number.";
    public const string IntraEuNeedsVatStep = "Add the customer's VAT number with its country prefix, then send a corrected record.";
    public const string AlreadyCancelled = "The AEAT already holds a cancellation for this invoice.";
    public const string AlreadyCancelledStep = "Nothing more to do.";
    public const string NotRegistered = "The AEAT holds no record for this invoice.";
    public const string NotRegisteredStep = "Argo sends the cancellation again marked as having no earlier record.";
}
