using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Syntax;
using EInvoiceProfile = ArgoBooks.Core.EInvoicing.Checks.EInvoiceProfile;

namespace ArgoBooks.Core.EInvoicing.Croatian;

/// <summary>
/// Croatia: an invoice to a business is an HR-CIUS eRačun sent through FINA and fiscalised with CIS; an invoice to a
/// consumer is fiscalised with CIS (RacunZahtjev) and printed with its ZKI, JIR and verification QR code.
/// </summary>
public sealed class CroatiaModule : IEInvoiceCountryModule, IEInvoiceCoreProfile, IEInvoiceAnswersBeforePrinting
{
    public EInvoiceCountry Country => EInvoiceCountry.Croatia;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
        var settings = Settings(data);
        var croatia = document.Country.Croatia ??= new EInvoiceCroatiaData();
        if (string.IsNullOrWhiteSpace(croatia.Premises))
            croatia.Premises = settings?.CurrentPremises ?? string.Empty;
        if (string.IsNullOrWhiteSpace(croatia.Device))
            croatia.Device = settings?.CurrentDevice ?? string.Empty;
        if (string.IsNullOrWhiteSpace(croatia.OperatorOib))
            croatia.OperatorOib = settings?.CurrentOperatorOib ?? string.Empty;
        if (string.IsNullOrWhiteSpace(croatia.OperatorMark))
            croatia.OperatorMark = settings?.Operators.FirstOrDefault(o => o.Oib == croatia.OperatorOib)?.Name is { Length: > 0 } name ? name : croatia.OperatorOib;
        croatia.ProcessType = document.TypeCode switch
        {
            EInvoiceTypeCodes.CreditNote => "P9",
            EInvoiceTypeCodes.Corrected => "P10",
            EInvoiceTypeCodes.Prepayment => "P4",
            _ => croatia.ProcessType
        };
        document.IssueTime ??= TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(EInvoiceIssuer.Clock.GetUtcNow(), TimeZoneInfo.Local).DateTime);

        // HR-CIUS identifies both parties by their OIB in the 9934 scheme, which FINA routes on.
        if (SellerOib(document) is { } seller)
            document.Seller.ElectronicAddress = new EInvoiceId(seller, "9934");
        if (!document.Buyer.IsConsumer && BuyerOib(document) is { } buyer)
            document.Buyer.ElectronicAddress = new EInvoiceId(buyer, "9934");

        foreach (var payment in document.PaymentInstructions)
        {
            if (payment.RemittanceInformation is not { } reference || !reference.StartsWith("HR", StringComparison.Ordinal))
                payment.RemittanceInformation = PaymentReference(payment.RemittanceInformation ?? document.Number);
        }
    }

    /// <summary>HR-CIUS for an eRačun; none for a consumer's fiscalised invoice, which is not an e-invoice and has no buyer OIB.</summary>
    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => document.Buyer.IsConsumer ? null : EInvoiceProfile.HrCius;

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => !document.Buyer.IsConsumer
        ? EInvoiceFormat.UblHrCius
        : Settings(data) is { FiscaliseConsumerInvoices: true } ? EInvoiceFormat.CisRacun : EInvoiceFormat.PdfOnly;

    public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => FormatFor(data, document) == EInvoiceFormat.CisRacun;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        var settings = Settings(data);
        var croatia = document.Country.Croatia;
        var format = FormatFor(data, document);
        if (format == EInvoiceFormat.PdfOnly)
            return problems;
        if (!CroatianOib.IsValid(SellerOib(document)))
            problems.Add(Problem("ARGO-HR-OIB", SellerOibMissing, SellerOibStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"));
        if (!CroatianOib.IsValid(croatia?.OperatorOib))
            problems.Add(Problem("ARGO-HR-OPERATOR", OperatorMissing, OperatorStep, EInvoiceFieldTarget.Settings, "CurrentOperatorOib"));
        if (NumberParts(document) is not { } parts || !IsMark(parts.Premises, 20, digitsOnly: false) || !IsMark(parts.Device, 20, digitsOnly: true))
            problems.Add(Problem("ARGO-HR-NUMBER", NumberWrong, NumberStep, EInvoiceFieldTarget.Settings, "Numbering"));

        var live = settings is { Route: not EInvoiceRouteChoice.FileExport };
        var credentials = data.Settings.EInvoicing?.Credentials;
        if (live || format == EInvoiceFormat.CisRacun)
        {
            using var fiscal = CroatianSigning.Load(credentials?.FiscalCertificate, credentials?.FiscalCertificatePassword);
            if (fiscal == null)
                problems.Add(Problem("ARGO-HR-FISCAL-CERTIFICATE", FiscalCertificateMissing, FiscalCertificateStep, EInvoiceFieldTarget.Settings, "FiscalCertificate"));
        }
        if (live && format == EInvoiceFormat.UblHrCius)
        {
            using var fina = CroatianSigning.Load(credentials?.FinaCertificate, credentials?.FinaCertificatePassword);
            if (fina == null)
                problems.Add(Problem("ARGO-HR-FINA-CERTIFICATE", FinaCertificateMissing, FinaCertificateStep, EInvoiceFieldTarget.Settings, "FinaCertificate"));
            if (FinaClient.BaseAddress(settings) == null)
                problems.Add(Problem("ARGO-HR-FINA-ADDRESS", FinaAddressMissing, FinaAddressStep, EInvoiceFieldTarget.Settings, "FinaAddress"));
        }
        foreach (var (line, index) in document.Lines.Select((l, i) => (l, i)))
        {
            if (line.Classifications.FirstOrDefault(c => c.Scheme == "CG") is { } kpd && !KpdCodes.IsWellFormed(kpd.Value))
            {
                var problem = Problem("ARGO-HR-KPD", KpdWrong, KpdStep, EInvoiceFieldTarget.Product, "KpdCode");
                problem.Field!.LineIndex = index;
                problems.Add(problem);
            }
        }
        return problems;
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var credentials = data.Settings.EInvoicing?.Credentials;
        if (FormatFor(data, document) == EInvoiceFormat.CisRacun)
        {
            var parts = NumberParts(document)!.Value;
            var issuedAt = IssuedAt(document);
            var oib = SellerOib(document) ?? string.Empty;
            var sign = document.TypeCode == EInvoiceTypeCodes.CreditNote ? -1m : 1m;
            var total = sign * document.Totals.TaxInclusive;
            using var certificate = CroatianSigning.Load(credentials?.FiscalCertificate, credentials?.FiscalCertificatePassword);
            using var key = certificate?.GetRSAPrivateKey();
            var zki = key == null ? string.Empty : CisZki.Compute(CisZki.Input(oib, issuedAt, parts.Sequence, parts.Premises, parts.Device, total), key);
            var croatia = document.Country.Croatia!;
            croatia.Zki = zki;
            var racun = CisConsumerInvoice.Racun(document, oib, VatRegistered(document), issuedAt, parts.Sequence, parts.Premises, parts.Device,
                croatia.OperatorOib, PaymentMark(croatia.PaymentMethod), zki, sign);
            record.Ids.Zki = zki;
            record.Ids.Jir = null;
            record.Ids.QrUrl = CisZki.QrUrl(null, zki, issuedAt, total);
            return new EInvoiceFile
            {
                Content = Encoding.UTF8.GetBytes(racun.ToString(SaveOptions.DisableFormatting)),
                FileName = FileName(document.Number) + ".xml",
                Format = EInvoiceFormat.CisRacun
            };
        }

        var content = UblWriter.Write(document, EInvoiceProfile.HrCius);
        using (var fina = CroatianSigning.Load(credentials?.FinaCertificate, credentials?.FinaCertificatePassword))
        {
            if (fina != null)
                content = CroatianSigning.SignUbl(content, fina);
        }
        record.Ids.Uuid ??= Guid.NewGuid().ToString();
        return new EInvoiceFile { Content = content, FileName = FileName(document.Number) + ".xml", Format = EInvoiceFormat.UblHrCius };
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
        context.Settings.Route == EInvoiceRouteChoice.FileExport ? null : new CroatiaRoute(context);

    /// <summary>The HR model payment reference (HRxx PNB) HR-CIUS asks for: model 00 with the number's digit groups, such as HR00 214-1-1.</summary>
    public static string PaymentReference(string number)
    {
        var groups = number.Split(['/', '-', ' ', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(g => new string(g.Where(char.IsAsciiDigit).ToArray()))
            .Where(g => g.Length > 0)
            .Take(3)
            .ToList();
        var reference = groups.Count == 0 ? "0" : string.Join('-', groups);
        return "HR00 " + (reference.Length > 22 ? reference[..22].TrimEnd('-') : reference);
    }

    /// <summary>The three parts of a Croatian number, such as 214, ZG1 and 1 in 214/ZG1/1, with the sequence's leading zeros taken off as CIS asks.</summary>
    public static (string Sequence, string Premises, string Device)? NumberParts(EInvoiceDocument document)
    {
        var parts = document.Number.Split('/');
        var croatia = document.Country.Croatia;
        var sequence = new string(parts[0].Where(char.IsAsciiDigit).ToArray()).TrimStart('0');
        var premises = parts.Length >= 3 ? parts[1] : croatia?.Premises ?? string.Empty;
        var device = (parts.Length >= 3 ? parts[2] : croatia?.Device ?? string.Empty).TrimStart('0');
        return sequence.Length == 0 || premises.Length == 0 || device.Length == 0 ? null : (sequence, premises, device);
    }

    public static string? SellerOib(EInvoiceDocument document) =>
        CroatianOib.Clean(document.Seller.VatId) ?? CroatianOib.Clean(document.Seller.TaxRegistrationId) ?? CroatianOib.Clean(document.Seller.LegalRegistrationId?.Value);

    public static string? BuyerOib(EInvoiceDocument document) =>
        CroatianOib.Clean(document.Buyer.VatId) ?? CroatianOib.Clean(document.Buyer.TaxRegistrationId) ?? CroatianOib.Clean(document.Buyer.LegalRegistrationId?.Value)
        ?? CroatianOib.Clean(document.Buyer.ElectronicAddress?.Value);

    internal static DateTime IssuedAt(EInvoiceDocument document) => document.IssueDate.ToDateTime(document.IssueTime ?? TimeOnly.MinValue);

    internal static CroatiaEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Croatia;

    // A seller outside the VAT system carries no VAT ID, only its OIB as the tax registration.
    private static bool VatRegistered(EInvoiceDocument document) => !string.IsNullOrWhiteSpace(document.Seller.VatId);

    private static string PaymentMark(string? method) => method is "G" or "K" or "T" or "O" ? method : "O";

    private static bool IsMark(string value, int length, bool digitsOnly) =>
        value.Length <= length && (digitsOnly ? value.All(char.IsAsciiDigit) && !value.StartsWith('0') : value.All(char.IsAsciiLetterOrDigit));

    private static string FileName(string number)
    {
        var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return safe.Length == 0 ? "racun" : safe;
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name }
    };

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string SellerOibMissing = "Your company's OIB is missing or isn't a valid Croatian OIB.";
    public const string SellerOibStep = "In Sales tax settings, enter your Croatian VAT number or OIB, 11 digits.";
    public const string OperatorMissing = "Fiscalised invoices need the OIB of the person issuing them.";
    public const string OperatorStep = "In Settings, E-invoicing, choose the operator issuing invoices on this computer.";
    public const string NumberWrong = "A Croatian invoice number needs the sequence, premises and device, such as 214/ZG1/1.";
    public const string NumberStep = "In Settings, E-invoicing, use a numbering pattern with {PREMISES} and {DEVICE}, a premises mark of letters and digits and a device mark of digits.";
    public const string FiscalCertificateMissing = "The fiscal certificate is missing, or its password is wrong.";
    public const string FiscalCertificateStep = "In Settings, E-invoicing, add your fiscal certificate (.p12) and its password.";
    public const string FinaCertificateMissing = "The FINA e-Račun certificate is missing, or its password is wrong.";
    public const string FinaCertificateStep = "In Settings, E-invoicing, add the FINA application certificate (.p12) and its password.";
    public const string FinaAddressMissing = "FINA's web service address is missing.";
    public const string FinaAddressStep = "In Settings, E-invoicing, enter the web service address FINA gave you with your e-Račun account.";
    public const string KpdWrong = "A product's KPD code isn't in the KPD 2025 form, such as 62.01.11.";
    public const string KpdStep = "Open the product and pick its KPD code from the list.";
}

/// <summary>What Croatian printing needs to know about quotes.</summary>
public static class CroatianQuotes
{
    /// <summary>Whether a Croatian company's quotes show payment details, its IBAN, which makes them print "OVO NIJE FISKALIZIRANI RAČUN".</summary>
    public static bool ShowsPaymentDetails(CompanyData data) =>
        EInvoiceCountries.Of(data) == EInvoiceCountry.Croatia && !string.IsNullOrWhiteSpace(data.Settings.Company.EInvoicing?.Iban);
}

/// <summary>What the invoice window says to a Croatian company while Argo doesn't fiscalise yet.</summary>
public static class CroatianRelease
{
    public const string NotFiscalised = "Consumer invoices from Argo Books aren't fiscalised with the Tax Administration yet, so issue them with your fiscal cash register.";

    /// <summary>Whether the invoice window shows <see cref="NotFiscalised"/>: a Croatian company while Croatia isn't released.</summary>
    public static bool ShowsNotice(CompanyData? data) => EInvoiceCountries.Of(data) == EInvoiceCountry.Croatia && !EInvoicingRelease.Croatia;
}
