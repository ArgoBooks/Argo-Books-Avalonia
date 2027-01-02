using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Brazil;

namespace ArgoBooks.Core.EInvoicing.Brazilian;

/// <summary>What a Brazilian document is for the Sefin Nacional.</summary>
public enum NfseKind
{
    /// <summary>A DPS for an invoice, which the Sefin Nacional turns into an NFS-e.</summary>
    Invoice,

    /// <summary>A DPS that replaces an NFS-e (subst), after which the Sefin Nacional cancels the old one itself (event 105102).</summary>
    Substitute,

    /// <summary>Not a DPS: the request to cancel an NFS-e (event e101101).</summary>
    Cancellation
}

/// <summary>Brazil: each invoice is a DPS signed with the business's e-CNPJ and sent to the Sefin Nacional, which answers with the NFS-e.</summary>
public sealed class BrazilModule : IEInvoiceCountryModule, IEInvoiceCoreProfile, IEInvoiceAnswersBeforePrinting
{
    public EInvoiceCountry Country => EInvoiceCountry.Brazil;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
    }

    // The NFS-e layout's own rules, which the checks below and the Sefin Nacional apply, replace EN 16931's.
    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.NfseNacional;

    public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => KindOf(data, document) != NfseKind.Cancellation;

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => new NfseRoute(context);

    /// <summary>The corrective document a built document came from, found by its number, or null for an invoice.</summary>
    public static CorrectionNote? NoteOf(CompanyData data, EInvoiceDocument document) =>
        document.TypeCode == EInvoiceTypeCodes.Invoice ? null : CorrectionNotes.All(data).FirstOrDefault(n => n.Number == document.Number);

    public static NfseKind KindOf(CompanyData data, EInvoiceDocument document) => NoteOf(data, document) is { } note ? KindOf(note) : NfseKind.Invoice;

    public static NfseKind KindOf(CorrectionNote note) => note.Correction == CorrectionKind.CancelInFull ? NfseKind.Cancellation : NfseKind.Substitute;

    /// <summary>The invoice a document is for: the invoice itself, or the one a correction cancels or replaces.</summary>
    public static Invoice? InvoiceOf(CompanyData data, EInvoiceDocument document) =>
        NoteOf(data, document) is { } note ? data.GetInvoice(note.InvoiceId) : data.Invoices.FirstOrDefault(i => i.InvoiceNumber == document.Number);

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        var settings = BrazilCompany.Nfse(data) ?? new BrazilEInvoiceSettings();
        var invoice = InvoiceOf(data, document);
        var note = NoteOf(data, document);
        var kind = note is { } n ? KindOf(n) : NfseKind.Invoice;

        if (!BrazilCompany.InSimples(settings))
            problems.Add(Problem("ARGO-BR-REGIME", settings.MunicipalityCode == BrazilCities.SaoPaulo ? SaoPauloOwnSystem : SimplesOnly,
                SimplesOnlyStep, EInvoiceFieldTarget.Settings, "SelectedBrazilSimples"));
        if (!IsValidCnpj(BrazilCompany.Cnpj(data)))
            problems.Add(Problem("ARGO-BR-CNPJ", NfseMessages.OwnCnpjWrong, NfseMessages.OwnCnpjStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"));
        if (BrazilCities.Find(settings.MunicipalityCode) == null)
            problems.Add(Problem("ARGO-BR-CITY", CityMissing, CityMissingStep, EInvoiceFieldTarget.Settings, "SelectedBrazilCity"));
        if (!IsValidSeries(settings.DpsSeries))
            problems.Add(Problem("ARGO-BR-SERIES", NfseMessages.SeriesWrong, NfseMessages.SeriesStep, EInvoiceFieldTarget.Settings, "BrazilDpsSeries"));
        if (NfseSigning.Load(data.Settings.EInvoicing?.Credentials?.IcpCertificate, data.Settings.EInvoicing?.Credentials?.IcpCertificatePassword) is not { } certificate)
            problems.Add(Problem("ARGO-BR-CERTIFICATE", CertificateMissing, NfseMessages.CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"));
        else
        {
            if (certificate.NotAfter < EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime)
                problems.Add(Problem("ARGO-BR-CERTIFICATE", NfseMessages.CertificateExpired, NfseMessages.CertificateStep, EInvoiceFieldTarget.Settings, "IcpCertificate"));
            certificate.Dispose();
        }
        if (invoice == null)
            return problems;

        if (kind == NfseKind.Cancellation)
        {
            CheckTarget(invoice, problems);
            if (NfseXml.Text(note!.ReasonText, 255) is not { Length: >= 15 })
                problems.Add(Problem("ARGO-BR-REASON", ReasonLength, ReasonLengthStep, EInvoiceFieldTarget.Invoice, "Reason"));
            return problems;
        }

        if (!IsValidNumber(document.Number))
            problems.Add(Problem("ARGO-BR-NUMBER", NumberWrong, NumberStep, EInvoiceFieldTarget.Settings, "Numbering"));
        var today = DateOnly.FromDateTime(EInvoiceIssuer.Clock.GetUtcNow().ToOffset(NfseXml.Brasilia).DateTime);
        var competence = invoice.Brazil?.Competence ?? invoice.IssueDate;
        if (DateOnly.FromDateTime(competence) > today || document.IssueDate > today)
            problems.Add(Problem("ARGO-BR-DATE", NfseMessages.CompetenceAfterIssue, NfseMessages.CompetenceStep, EInvoiceFieldTarget.Invoice, "IssueDate"));
        var facts = invoice.Brazil;
        if (BrazilServices.Find(facts?.ServiceCode) == null)
            problems.Add(Problem("ARGO-BR-SERVICE", ServiceMissing, NfseMessages.ServiceStep, EInvoiceFieldTarget.Invoice, "BrazilService"));

        var customer = data.GetCustomer(note?.CustomerId is { Length: > 0 } id ? id : invoice.CustomerId);
        var taxNumber = BrazilCompany.Document(customer?.TaxNumber);
        if (taxNumber.Length > 0 && !(taxNumber.Length == 14 ? IsValidCnpj(taxNumber) : taxNumber.Length == 11 && IsValidCpf(taxNumber)))
            problems.Add(Problem("ARGO-BR-CUSTOMER", NfseMessages.CustomerDocumentWrong, NfseMessages.CustomerDocumentStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
        else if (customer != null && (taxNumber.Length == 14 || facts?.IssWithheld == true) && NfseXml.Address(customer) == null)
            problems.Add(Problem("ARGO-BR-ADDRESS", NfseMessages.CustomerAddressNeeded, NfseMessages.CustomerAddressStep, EInvoiceFieldTarget.Customer, "Address"));
        if (facts?.IssWithheld == true && taxNumber.Length == 0)
            problems.Add(Problem("ARGO-BR-WITHHOLDING", WithholdingNeedsDocument, NfseMessages.CustomerDocumentStep, EInvoiceFieldTarget.Customer, "TaxNumber"));

        if (kind == NfseKind.Substitute)
        {
            CheckTarget(invoice, problems);
            if (NfseXml.Text(note!.ReasonText, 255) is not { Length: >= 15 })
                problems.Add(Problem("ARGO-BR-REASON", ReasonLength, NfseMessages.ReasonNeededStep, EInvoiceFieldTarget.Invoice, "Reason"));
            // For a Simples company the national rules lock these on a substitute (E0061, E0063).
            if (SimplesNacional.SubstituteValue(note, invoice) != Math.Round(invoice.Subtotal, 2, MidpointRounding.AwayFromZero)
                || note.CustomerId is { Length: > 0 } customerId && customerId != invoice.CustomerId)
                problems.Add(Problem("ARGO-BR-LOCKED", NfseMessages.ReplaceFieldsLocked, NfseMessages.ReplaceFieldsLockedStep, EInvoiceFieldTarget.Invoice, ""));
        }
        return problems;
    }

    private static void CheckTarget(Invoice invoice, List<EInvoiceProblem> problems)
    {
        var ids = invoice.EInvoice?.Ids;
        if (ids?.NfseKey is not { Length: 50 })
            problems.Add(Problem("ARGO-BR-KEY", NotIssued, NotIssuedStep, EInvoiceFieldTarget.Invoice, ""));
        else if (ids.NfseCancelledAt != null || ids.NfseReplacedBy != null)
            problems.Add(Problem("ARGO-BR-KEY", NfseMessages.ReplacingCancelled, NfseMessages.ReplacingCancelledStep, EInvoiceFieldTarget.Invoice, ""));
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var invoice = InvoiceOf(data, document) ?? throw new InvalidOperationException("The invoice behind the DPS is gone.");
        var note = NoteOf(data, document);
        var credentials = data.Settings.EInvoicing?.Credentials;
        using var certificate = NfseSigning.Load(credentials?.IcpCertificate, credentials?.IcpCertificatePassword)
                                ?? throw new InvalidOperationException(CertificateMissing);
        var now = EInvoiceIssuer.Clock.GetUtcNow();

        if (note != null && KindOf(note) == NfseKind.Cancellation)
        {
            var key = invoice.EInvoice!.Ids.NfseKey!;
            record.Ids.NfseKey = key;
            record.Ids.NfseNumber = invoice.EInvoice.Ids.NfseNumber;
            var request = NfseXml.Cancellation(data, key, note.NfseMotive ?? "1", note.ReasonText ?? string.Empty, now);
            return File(NfseSigning.Sign(request, certificate), $"PedRegEvento_{key}_{NfseXml.CancellationEvent}.xml");
        }

        var dps = Facts(data, invoice, note, document.Number, now);
        var xml = NfseXml.Dps(data, dps);
        record.Ids.DpsId = xml.Root!.Element(NfseXml.Ns + "infDPS")!.Attribute("Id")!.Value;
        if (dps.Substitution != null)
            record.Ids.NfseReplaces = dps.Substitution.ReplacedKey;
        return File(NfseSigning.Sign(xml, certificate), record.Ids.DpsId + ".xml");
    }

    /// <summary>What the DPS of an invoice or of a substitute says.</summary>
    public static DpsFacts Facts(CompanyData data, Invoice invoice, CorrectionNote? note, string number, DateTimeOffset now)
    {
        var settings = BrazilCompany.Nfse(data);
        var facts = (invoice.Brazil ?? BrazilCompany.Facts(data, invoice, settings?.MainServiceCode ?? BrazilServices.Advertising, null)) with { };
        var lines = note?.After ?? invoice.LineItems;
        var value = note != null ? SimplesNacional.SubstituteValue(note, invoice) : invoice.Subtotal;
        if (facts is { IssWithheld: true, IssRate: { } rate })
            facts.IssAmount = Math.Round(value * rate / 100m, 2, MidpointRounding.AwayFromZero);
        var description = string.Join("; ", lines.Select(l => l.Description.Trim()).Where(d => d.Length > 0));
        var customer = data.GetCustomer(note?.CustomerId is { Length: > 0 } id ? id : invoice.CustomerId);
        var substitution = note != null
            ? new NfseSubstitution(invoice.EInvoice?.Ids.NfseKey ?? string.Empty, note.NfseMotive ?? NfseMotives.Other, NfseXml.Text(note.ReasonText, 255))
            : null;
        return new DpsFacts(number, now, value, description, facts, customer, BrazilCompany.SimplesFigures(data, invoice).TotalPercent, substitution);
    }

    private static EInvoiceFile File(string xml, string name) =>
        new() { Content = new UTF8Encoding(false).GetBytes(xml), FileName = name, Format = EInvoiceFormat.NfseNacional };

    /// <summary>A DPS number the layout takes: 1 to 15 digits, not starting with 0.</summary>
    public static bool IsValidNumber(string? number) =>
        number is { Length: >= 1 and <= 15 } && number[0] != '0' && number.All(char.IsAsciiDigit);

    /// <summary>A series for the business's own software: 00001 to 49999.</summary>
    public static bool IsValidSeries(string? series) =>
        series is { Length: 5 } && series.All(char.IsAsciiDigit) && int.Parse(series, CultureInfo.InvariantCulture) is >= 1 and <= 49999;

    /// <summary>True for a CNPJ, numeric or alphanumeric, whose two check digits are right, with or without its dots, slash and dash.</summary>
    public static bool IsValidCnpj(string? value)
    {
        var digits = BrazilCompany.Document(value);
        if (digits.Length != 14 || !digits[12..].All(char.IsAsciiDigit) || digits.Distinct().Count() == 1)
            return false;
        return CheckDigit(digits[..12], [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2]) == digits[12] - '0'
               && CheckDigit(digits[..13], [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2]) == digits[13] - '0';
    }

    /// <summary>True for a CPF whose two check digits are right.</summary>
    public static bool IsValidCpf(string? value)
    {
        var digits = BrazilCompany.Document(value);
        if (digits.Length != 11 || !digits.All(char.IsAsciiDigit) || digits.Distinct().Count() == 1)
            return false;
        return CheckDigit(digits[..9], [10, 9, 8, 7, 6, 5, 4, 3, 2]) == digits[9] - '0'
               && CheckDigit(digits[..10], [11, 10, 9, 8, 7, 6, 5, 4, 3, 2]) == digits[10] - '0';
    }

    // A letter of an alphanumeric CNPJ counts as its ASCII code less 48, so A is 17 (IN RFB 2.229/2024).
    private static int CheckDigit(string digits, int[] weights)
    {
        var sum = digits.Select((c, i) => (c - '0') * weights[i]).Sum();
        var rest = sum % 11;
        return rest < 2 ? 0 : 11 - rest;
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string field) => new()
    {
        Source = EInvoiceProblemSource.Check,
        Code = code,
        Meaning = meaning,
        WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = field }
    };

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string SimplesOnly = "Argo Books issues NFS-e for companies in the Simples Nacional.";
    public const string SaoPauloOwnSystem = "São Paulo issues NFS-e for companies outside the Simples Nacional through its own system, the Nota Fiscal Paulistana, not the national one.";
    public const string SimplesOnlyStep = "Issue this invoice's NFS-e through your city's system, or set the tax regime in Settings, E-invoicing if your company is in the Simples Nacional.";
    public const string CityMissing = "Your city of issue isn't set.";
    public const string CityMissingStep = "Choose the city where your company is registered in Settings, E-invoicing.";
    public const string CertificateMissing = "Argo can't open your e-CNPJ certificate, so it can't sign the DPS.";
    public const string NumberWrong = "The invoice number is the DPS number, which must be 1 to 15 digits and can't start with 0.";
    public const string NumberStep = "Number invoices with digits only, such as 204, in Settings, Invoices.";
    public const string ServiceMissing = "The invoice has no national service code (código de tributação nacional).";
    public const string WithholdingNeedsDocument = "A customer who withholds ISS must be named on the NFS-e by CNPJ or CPF.";
    public const string ReasonLength = "The reason sent to the Sefin Nacional must be 15 to 255 characters.";
    public const string ReasonLengthStep = "Write a longer reason, then cancel again.";
    public const string NotIssued = "This invoice has no NFS-e to cancel or replace.";
    public const string NotIssuedStep = "Wait until the Sefin Nacional has issued its NFS-e, or fix and send the invoice again if it was refused.";
}
