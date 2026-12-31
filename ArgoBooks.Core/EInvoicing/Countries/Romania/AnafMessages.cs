using System.Text.RegularExpressions;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>What ANAF's messages mean in plain English, and what to do about each.</summary>
public static partial class AnafMessages
{
    // Every text is a constant because the details window translates them when it shows them, and the translation tool reads constants.
    public const string UnclearAnswer = "ANAF gave an answer Argo couldn't read";
    public const string RuleMeaning = "ANAF's checks found a problem with the invoice.";
    public const string RuleStep = "Fix what ANAF's message describes, then save the invoice to send it again.";
    public const string SchemaMeaning = "ANAF couldn't read the file, because it doesn't follow the e-Factura layout.";
    public const string SupportStep = "Contact Argo support and include ANAF's message shown here.";
    public const string RightsMeaning = "ANAF says your certificate has no SPV rights for your business's CUI.";
    public const string RightsStep = "Check the CUI in Settings, then make sure the certificate's holder is enrolled in SPV for the business, as its representative or an empowered person.";
    public const string CuiMeaning = "ANAF didn't accept the CUI Argo sent for your business.";
    public const string CuiStep = "Open Settings, then E-invoicing, and check your business's CUI.";
    public const string SizeMeaning = "The file is larger than the 10 MB ANAF takes.";
    public const string SizeStep = "Remove large attachments from the invoice, then save it to send it again.";
    public const string LimitMeaning = "ANAF's daily limit for this kind of call was reached.";
    public const string LimitStep = "Nothing to do. Argo tries again later by itself.";
    public const string UnreadableMeaning = "ANAF couldn't process the file and kept nothing of it.";
    public const string UnreadableStep = "Save the invoice to send it again. If it keeps happening, contact Argo support.";
    public const string NoErrorFileMeaning = "ANAF rejected the invoice, and Argo couldn't download its list of errors.";
    public const string NoErrorFileStep = "Open SPV and download ANAF's answer for this upload to see what to fix.";
    public const string GeneralMeaning = "ANAF refused the file.";

    /// <summary>The problem one of ANAF's messages describes, such as "E: validari globale eroare: [BR-RO-010] ...".</summary>
    public static EInvoiceProblem Problem(string message)
    {
        var text = message.Trim();
        if (RuleCode().Match(text) is { Success: true } match)
        {
            var code = match.Groups[1].Value;
            var meaning = EInvoiceRuleMeanings.For(code);
            return new EInvoiceProblem
            {
                Source = EInvoiceProblemSource.TaxSystem,
                Code = code,
                SystemText = text,
                Meaning = meaning.Meaning,
                WhatToDo = [.. meaning.Steps],
                Field = meaning.Target is { } target ? new EInvoiceFieldRef { Target = target, Name = meaning.Name ?? string.Empty } : null
            };
        }

        var (kind, plain, step, field) = Classify(text);
        return new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = kind,
            SystemText = text,
            Meaning = plain,
            WhatToDo = [step],
            Field = field
        };
    }

    public static List<EInvoiceProblem> Problems(IEnumerable<string> messages) => messages.Select(Problem).ToList();

    /// <summary>True when the message is about the business's access to SPV rather than the file, so sending again later can work.</summary>
    public static bool IsAccess(string message) => Classify(message.Trim()).Kind is "ANAF-RIGHTS" or "ANAF-CUI" or "ANAF-LIMIT";

    /// <summary>The history line for an access problem, which says what to do without reopening the invoice.</summary>
    public static string AccessLine(string message) => Classify(message.Trim()).Kind switch
    {
        "ANAF-RIGHTS" => RightsLine,
        "ANAF-CUI" => CuiLine,
        _ => LimitLine
    };

    public const string RightsLine = "ANAF says the certificate has no SPV rights for your CUI, check Settings";
    public const string CuiLine = "ANAF didn't accept your business's CUI, check Settings";
    public const string LimitLine = "ANAF's daily limit was reached, trying again later";

    private static (string Kind, string Meaning, string Step, EInvoiceFieldRef? Field) Classify(string text)
    {
        var plain = text.ToLowerInvariant();
        if (plain.Contains("drept", StringComparison.Ordinal))
            return ("ANAF-RIGHTS", RightsMeaning, RightsStep, EInvoiceFields.Settings("Certificate"));
        if (plain.Contains("cif", StringComparison.Ordinal) && (plain.Contains("numar", StringComparison.Ordinal) || plain.Contains("invalid", StringComparison.Ordinal)
                                                               || plain.Contains("nu este", StringComparison.Ordinal)))
            return ("ANAF-CUI", CuiMeaning, CuiStep, EInvoiceFields.Settings("VatNumber"));
        if (plain.Contains("10 mb", StringComparison.Ordinal) || plain.Contains("marime", StringComparison.Ordinal) || plain.Contains("dimensiune", StringComparison.Ordinal))
            return ("ANAF-SIZE", SizeMeaning, SizeStep, EInvoiceFields.Invoice("Attachments"));
        if (plain.Contains("limita", StringComparison.Ordinal) || plain.Contains("depasit", StringComparison.Ordinal) || plain.Contains("too many", StringComparison.Ordinal))
            return ("ANAF-LIMIT", LimitMeaning, LimitStep, null);
        if (plain.Contains("schema", StringComparison.Ordinal) || plain.Contains("cvc-", StringComparison.Ordinal) || plain.Contains("sax", StringComparison.Ordinal)
            || plain.Contains("nu este valid", StringComparison.Ordinal))
            return ("ANAF-SCHEMA", SchemaMeaning, SupportStep, null);
        return ("ANAF", GeneralMeaning, RuleStep, null);
    }

    [GeneratedRegex(@"\[((?:BR|PEPPOL|UBL|CII)[A-Z0-9-]*-[A-Z0-9]+)\]")]
    private static partial Regex RuleCode();
}
