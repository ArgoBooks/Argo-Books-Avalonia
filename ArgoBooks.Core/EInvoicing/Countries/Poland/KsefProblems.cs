using System.Globalization;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Poland;

/// <summary>
/// What KSeF's status and error codes mean in plain English, from the API 2.0 documentation's status tables (open-api.json,
/// uwierzytelnianie.md, sesja-interaktywna.md). The texts are constants because the windows translate them and the translation tool reads constants.
/// </summary>
public static class KsefProblems
{
    public const string Status410 = "Your KSeF sign-in isn't allowed to send invoices for this company.";
    public const string Status410Step = "In KSeF, give the token or certificate the permission to issue invoices (InvoiceWrite) for this NIP, then send the invoice again.";
    public const string Status415 = "KSeF doesn't accept attachments from this company.";
    public const string Status415Step = "Remove the attachment from the invoice and send it again.";
    public const string Status430 = "KSeF found the invoice file doesn't follow the FA(3) layout.";
    public const string Status430Step = "Check the details KSeF gave below, fix the invoice and send it again. If nothing looks wrong, contact Argo Books support.";
    public const string Status440 = "KSeF already has an invoice from this company with the same number.";
    public const string Status440Step = "Check the invoice number. If this invoice is a different one, issue it again under a new number.";
    public const string Status450 = "KSeF refused the invoice because of its content, such as a missing VAT rate or a wrong date.";
    public const string Status450Step = "Read KSeF's details below, fix the field it names, then send the invoice again.";
    public const string StatusOther = "KSeF couldn't accept the invoice.";
    public const string StatusOtherStep = "Read KSeF's message below. If it doesn't say what to change, send the invoice again later.";

    public const string Auth415 = "KSeF signed you in, but the token or certificate has no permission for this company.";
    public const string Auth425 = "KSeF says the sign-in was withdrawn.";
    public const string Auth450 = "KSeF didn't accept the KSeF token.";
    public const string Auth450Expired = "The KSeF token has expired or isn't active yet.";
    public const string Auth450Revoked = "The KSeF token was revoked in KSeF.";
    public const string Auth450Context = "The KSeF token belongs to a different NIP than this company's.";
    public const string Auth460 = "KSeF didn't accept the certificate: it is invalid, revoked, suspended or not from a trusted issuer.";
    public const string Auth470 = "KSeF can't use this sign-in because the person it belongs to has died.";
    public const string Auth480 = "KSeF has blocked this sign-in after a security incident.";
    public const string AuthOther = "KSeF couldn't complete the sign-in. It may be busy.";
    public const string AuthStep = "Check the token or certificate in Settings, E-invoicing, then use Test connection.";

    public const string NoCredentials = "No KSeF token or certificate is saved.";
    public const string NoCredentialsStep = "In Settings, E-invoicing, add your KSeF token or certificate.";
    public const string CertificateUnreadable = "Argo Books couldn't open the KSeF certificate. The file or its password may be wrong.";
    public const string NoNip ="Your company's NIP is missing or isn't a valid NIP.";
    public const string NoNipStep = "Add your Polish VAT registration and its NIP in Sales tax settings.";
    public const string NoPermission = "KSeF says this sign-in isn't allowed to do that.";
    public const string TooManyRequests = "KSeF asked Argo Books to slow down. It tries again shortly.";
    public const string Unreachable = "KSeF couldn't be reached.";

    public const string Error21001 = "KSeF couldn't read what Argo Books sent.";
    public const string Error21111 = "The sign-in challenge expired before KSeF received it.";
    public const string Error21115 = "KSeF says the certificate is not valid.";
    public const string Error21117 = "The certificate doesn't belong to this company's NIP.";
    public const string Error21155 = "The KSeF session is full. Argo Books opens a new one.";
    public const string Error21164 = "KSeF has no invoice with that KSeF number.";
    public const string Error21165 = "KSeF has the invoice but it isn't ready to download yet.";
    public const string Error21166 = "This invoice already has a technical correction in KSeF.";
    public const string Error21167 = "KSeF accepted this invoice, so it can't take a technical correction.";
    public const string Error21173 = "The KSeF session has ended. Argo Books opens a new one.";
    public const string Error21180 = "The KSeF session can't take invoices any more. Argo Books opens a new one.";
    public const string Error21184 = "KSeF is doing maintenance on the session. Argo Books opens a new one.";
    public const string Error21217 = "KSeF couldn't read the characters in the sign-in request.";
    public const string Error21301 = "KSeF refused the sign-in tokens, for example because the KSeF token was revoked.";
    public const string Error21304 = "KSeF couldn't find the sign-in Argo Books started.";
    public const string Error21308 = "KSeF can't use this sign-in because the person it belongs to has died.";
    public const string Error21401 = "The sign-in request doesn't follow KSeF's layout.";
    public const string Error21402 = "The size of the file didn't match what KSeF received.";
    public const string Error21403 = "The fingerprint of the file didn't match what KSeF received.";
    public const string Error21405 = "KSeF found a value it doesn't accept in the request.";
    public const string Error21406 = "The signature doesn't match the kind of sign-in.";
    public const string Error21470 = "KSeF's encryption key changed. Argo Books fetches the new one.";
    public const string Error9101 = "KSeF couldn't read the signed sign-in request.";
    public const string Error9102 = "The sign-in request reached KSeF without a signature.";
    public const string Error9103 = "The sign-in request carried more than one signature.";
    public const string Error9105 = "KSeF says the signature on the sign-in request is not valid.";

    /// <summary>The problem for an invoice status KSeF gave as final.</summary>
    public static EInvoiceProblem ForInvoiceStatus(int code, string? description, IReadOnlyList<string>? details)
    {
        var (meaning, step, field) = code switch
        {
            410 => (Status410, Status410Step, new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings }),
            415 => (Status415, Status415Step, new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Invoice }),
            430 => (Status430, Status430Step, new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Invoice }),
            440 => (Status440, Status440Step, new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Invoice, Name = "InvoiceNumber" }),
            450 => (Status450, Status450Step, new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Invoice }),
            _ => (StatusOther, StatusOtherStep, (EInvoiceFieldRef?)null)
        };
        return new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = "KSeF " + code.ToString(CultureInfo.InvariantCulture),
            SystemText = SystemText(description, details),
            Meaning = meaning,
            WhatToDo = [step],
            Field = field
        };
    }

    /// <summary>What an authentication status other than 100 and 200 means.</summary>
    public static string ForAuthStatus(int code, IReadOnlyList<string>? details)
    {
        var detail = string.Join(' ', details ?? []).ToLowerInvariant();
        return code switch
        {
            415 => Auth415,
            425 => Auth425,
            450 when detail.Contains("unieważ") || detail.Contains("revok") => Auth450Revoked,
            450 when detail.Contains("ważnoś") || detail.Contains("nieaktywn") => Auth450Expired,
            450 when detail.Contains("kontek") => Auth450Context,
            450 => Auth450,
            460 => Auth460,
            470 => Auth470,
            480 => Auth480,
            _ => AuthOther
        };
    }

    /// <summary>What a KSeF exception code means, or null for one the documentation doesn't list.</summary>
    public static string? ForException(int code) => code switch
    {
        21001 => Error21001,
        21111 => Error21111,
        21115 => Error21115,
        21117 => Error21117,
        21155 => Error21155,
        21164 => Error21164,
        21165 => Error21165,
        21166 => Error21166,
        21167 => Error21167,
        21173 => Error21173,
        21180 => Error21180,
        21184 => Error21184,
        21217 => Error21217,
        21301 => Error21301,
        21304 => Error21304,
        21308 => Error21308,
        21401 => Error21401,
        21402 => Error21402,
        21403 => Error21403,
        21405 => Error21405,
        21406 => Error21406,
        21470 => Error21470,
        9101 => Error9101,
        9102 => Error9102,
        9103 => Error9103,
        9105 => Error9105,
        _ => null
    };

    /// <summary>KSeF's own words, its description followed by each detail.</summary>
    public static string? SystemText(string? description, IReadOnlyList<string>? details)
    {
        var parts = new[] { description }.Concat(details ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }
}
