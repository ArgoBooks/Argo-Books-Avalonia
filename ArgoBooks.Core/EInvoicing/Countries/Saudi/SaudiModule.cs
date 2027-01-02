using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using EInvoiceProfile = ArgoBooks.Core.EInvoicing.Checks.EInvoiceProfile;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>
/// Saudi Arabia: every document is signed on this computer into the unit's chain; tax invoices are cleared by ZATCA
/// before the customer gets them, and simplified invoices are given at once and reported within 24 hours.
/// </summary>
public sealed class SaudiModule : IEInvoiceCountryModule, IEInvoiceAfterIssue, IEInvoiceAnswersBeforePrinting, IEInvoiceCoreProfile
{
    // What a document was signed from waits here until it has gone out, so it can be signed again if the chain moved meanwhile.
    private static readonly ConditionalWeakTable<EInvoiceRecord, Signing> Pending = new();

    private sealed record Signing(EInvoiceDocument Document, bool Simplified, DateTime IssuedAt, string? Reason, long? Replaces);

    public EInvoiceCountry Country => EInvoiceCountry.SaudiArabia;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
        // A note's supply date is the invoice's own, and a tax invoice without one was supplied the day it was issued (KSA-5).
        document.Delivery ??= new EInvoiceDelivery();
        document.Delivery.Date ??= document.PrecedingInvoices.FirstOrDefault()?.IssueDate ?? document.IssueDate;
        if (Note(data, document) is { } note && ZatcaFacts.Reason(note.ReasonCode) is { } reason)
            document.CorrectionReason = reason.English;
    }

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.ZatcaUbl;

    // ZATCA's BR-KSA rules replace EN 16931's, which forbid a reason on a zero-rated line and know only the EU's VATEX codes.
    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

    public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => !IsSimplified(data, document);

    /// <summary>Whether the document is simplified: a note follows its invoice, and an invoice follows the unit's types and then the customer.</summary>
    public static bool IsSimplified(CompanyData data, EInvoiceDocument document)
    {
        if (document.IsCorrection && document.PrecedingInvoices.FirstOrDefault() is { } preceding)
            return data.Invoices.FirstOrDefault(i => i.InvoiceNumber == preceding.Number)?.EInvoice?.Zatca is { } original
                ? original.Flow == ZatcaFlow.Reporting
                : document.Buyer.IsConsumer;
        return Settings(data)?.InvoiceTypes switch
        {
            ZatcaInvoiceTypes.SimplifiedOnly => true,
            ZatcaInvoiceTypes.StandardOnly => false,
            _ => document.Buyer.IsConsumer
        };
    }

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        var settings = Settings(data);
        var credentials = data.Settings.EInvoicing?.Credentials;
        if (settings?.Certificate == null || credentials?.ZatcaPrivateKey == null || credentials.ZatcaSecret == null)
            problems.Add(Problem("ARGO-SA-UNIT", NotConnected, NotConnectedStep, EInvoiceFieldTarget.Settings, "ConnectZatca"));
        else if (settings.CertificateValidUntil is { } until && until < Clock())
            problems.Add(Problem("ARGO-SA-CERTIFICATE", CertificateEnded, CertificateEndedStep, EInvoiceFieldTarget.Settings, "ConnectZatca"));

        var simplified = IsSimplified(data, document);
        var gulf = document.Country.Gulf;
        if (!IsVatNumber(document.Seller.VatId))
            problems.Add(Rule("BR-KSA-39", ZatcaMessages.SellerVat, ZatcaMessages.SellerVatStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"));
        if (document.Seller.LegalRegistrationId is not { Value.Length: > 0 })
            problems.Add(Rule("BR-KSA-08", ZatcaMessages.SellerCr, ZatcaMessages.SellerCrStep, EInvoiceFieldTarget.Settings, nameof(CompanyEInvoiceIdentity.LegalRegistrationId)));
        if (!IsFourDigits(gulf?.Seller.BuildingNumber) || string.IsNullOrWhiteSpace(gulf?.Seller.District)
            || string.IsNullOrWhiteSpace(document.Seller.Address.Line1) || string.IsNullOrWhiteSpace(document.Seller.Address.City))
            problems.Add(Rule("BR-KSA-37", ZatcaMessages.SellerAddress, ZatcaMessages.SellerAddressStep, EInvoiceFieldTarget.Settings, nameof(CompanyEInvoiceIdentity.BuildingNumber)));
        if (!IsFiveDigits(document.Seller.Address.PostCode))
            problems.Add(Rule("BR-KSA-66", ZatcaMessages.SellerPostalCode, ZatcaMessages.SellerAddressStep, EInvoiceFieldTarget.Settings, "PostalCode"));

        if (document.IssueDate > DateOnly.FromDateTime(Clock()))
            problems.Add(Rule("BR-KSA-04", ZatcaMessages.IssueDate, ZatcaMessages.IssueDateStep, EInvoiceFieldTarget.Invoice, "IssueDate"));

        var buyer = document.Buyer;
        if (!simplified)
        {
            if (string.IsNullOrWhiteSpace(buyer.Name))
                problems.Add(Rule("BR-KSA-42", ZatcaMessages.BuyerName, ZatcaMessages.BuyerNameStep, EInvoiceFieldTarget.Customer, "Name"));
            if (buyer.Address.CountryCode is "SA" or "")
            {
                if (string.IsNullOrWhiteSpace(buyer.Address.Line1) || string.IsNullOrWhiteSpace(buyer.Address.City)
                    || !IsFourDigits(gulf?.Buyer.BuildingNumber) || string.IsNullOrWhiteSpace(gulf?.Buyer.District))
                    problems.Add(Rule("BR-KSA-63", ZatcaMessages.BuyerAddress, ZatcaMessages.BuyerAddressStep, EInvoiceFieldTarget.Customer, nameof(CustomerEInvoiceDetails.BuildingNumber)));
                if (!IsFiveDigits(buyer.Address.PostCode))
                    problems.Add(Rule("BR-KSA-67", ZatcaMessages.BuyerPostalCode, ZatcaMessages.BuyerPostalCodeStep, EInvoiceFieldTarget.Customer, "ZipCode"));
            }
            if (ZatcaXml.Digits(buyer.VatId) == null && ZatcaXml.OtherId(document) == null && !ZatcaXml.IsExport(document))
                problems.Add(Rule("BR-KSA-81", ZatcaMessages.BuyerId, ZatcaMessages.BuyerIdStep, EInvoiceFieldTarget.Customer, nameof(CustomerEInvoiceDetails.SaudiIdScheme)));
        }
        if (ZatcaXml.Digits(buyer.VatId) != null && !IsVatNumber(buyer.VatId) && buyer.Address.CountryCode is "SA" or "")
            problems.Add(Rule("BR-KSA-44", ZatcaMessages.BuyerVat, ZatcaMessages.BuyerVatStep, EInvoiceFieldTarget.Customer, "TaxNumber"));

        if (ZatcaXml.Breakdown(document).Any(r => r.Category != "S" && r.Code == null))
            problems.Add(Rule("BR-KSA-69", ZatcaMessages.Exemption, ZatcaMessages.ExemptionStep, EInvoiceFieldTarget.TaxCode, ""));
        if (document.Currency != "SAR" && document.Totals.TaxTotalInTaxCurrency == null)
            problems.Add(Problem("ARGO-SA-SAR", SarNeeded, SarNeededStep, EInvoiceFieldTarget.Invoice, ""));

        if (document.IsCorrection)
        {
            if (document.PrecedingInvoices.Count == 0)
                problems.Add(Rule("BR-KSA-56", ZatcaMessages.Reference, ZatcaMessages.ReasonStep, EInvoiceFieldTarget.Invoice, ""));
            if (string.IsNullOrWhiteSpace(document.CorrectionReason))
                problems.Add(Rule("BR-KSA-17", ZatcaMessages.Reason, ZatcaMessages.ReasonStep, EInvoiceFieldTarget.Invoice, "Reason"));
        }
        return problems;
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var simplified = IsSimplified(data, document);
        var rejected = Earlier(data, document);
        var now = Clock();
        // A rejected tax invoice goes again with today's date; only a tax invoice reopens, since a simplified one is locked once given.
        var issuedAt = rejected != null || document.IssueDate == DateOnly.FromDateTime(now)
            ? now
            : document.IssueDate.ToDateTime(TimeOnly.FromDateTime(now));
        var signing = new Signing(document, simplified, issuedAt, document.CorrectionReason, rejected?.Zatca?.Counter);
        Pending.AddOrUpdate(record, signing);
        return Sign(data, record, signing);
    }

    /// <summary>Moves the unit's chain on to the document once it has gone out in Argo.</summary>
    public void Issued(CompanyData data, Invoice invoice, CorrectionNote? note, EInvoiceRecord record)
    {
        if (record.Zatca is not { } track || Settings(data) is not { } settings)
            return;
        if (Pending.TryGetValue(record, out var signing))
        {
            Pending.Remove(record);
            // Another document signed between writing and issuing would leave this one quoting the wrong hash, so it is signed again.
            if ((track.Counter != settings.Counter + 1 || track.PreviousHash != settings.LastHash) && record.Status == EInvoiceStatus.WaitingToSend)
            {
                var file = Sign(data, record, signing);
                record.File = file.Content;
                record.FileName = file.FileName;
                track = record.Zatca!;
            }
        }
        settings.Counter = Math.Max(settings.Counter, track.Counter);
        settings.LastHash = track.Hash;

        if (track.ReportBy is { } by && record.Status == EInvoiceStatus.WaitingToSend)
        {
            record.Deadline = by;
            var id = note?.Id ?? invoice.Id;
            foreach (var item in data.EInvoiceOutbox?.Where(i => i.DocumentId == id) ?? [])
                item.Deadline = by;
        }
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => new ZatcaRoute(context);

    private static EInvoiceFile Sign(CompanyData data, EInvoiceRecord record, Signing signing)
    {
        var settings = Settings(data)!;
        var credentials = data.Settings.EInvoicing!.Credentials;
        var document = signing.Document;
        var certificate = ZatcaKeys.Read(settings.Certificate!);
        var facts = new ZatcaChainFacts
        {
            Uuid = Guid.NewGuid().ToString(),
            Counter = settings.Counter + 1,
            PreviousHash = settings.LastHash,
            Simplified = signing.Simplified,
            IssuedAt = signing.IssuedAt,
            Reason = signing.Reason
        };
        var xml = ZatcaXml.Write(document, facts);
        var qr = new ZatcaQrFacts(ZatcaXml.SellerName(document), ZatcaXml.Digits(document.Seller.VatId) ?? string.Empty,
            ToUtc(signing.IssuedAt), document.Totals.TaxInclusive, document.Totals.TaxTotal);
        var signed = ZatcaStamp.Sign(xml, credentials.ZatcaPrivateKey!, certificate, qr, EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime, signing.Simplified);

        record.Ids.Uuid = facts.Uuid;
        record.Ids.QrUrl = signed.Qr;
        record.Environment = settings.Environment;
        record.Zatca = new ZatcaTrack
        {
            Flow = signing.Simplified ? ZatcaFlow.Reporting : ZatcaFlow.Clearance,
            TypeCode = ZatcaXml.TypeCode(document.TypeCode),
            Counter = facts.Counter,
            Hash = signed.Hash,
            PreviousHash = facts.PreviousHash,
            Unit = settings.UnitName,
            IssuedAt = signing.IssuedAt,
            ReportBy = signing.Simplified ? ToUtc(signing.IssuedAt) + ZatcaFacts.ReportWithin : null,
            ReplacesCounter = signing.Replaces,
            Reason = Note(data, document)?.ReasonCode
        };
        return new EInvoiceFile
        {
            Content = Encoding.UTF8.GetBytes(signed.Xml),
            FileName = FileName(facts.IssuedAt, qr.VatNumber, document.Number),
            Format = EInvoiceFormat.ZatcaUbl
        };
    }

    /// <summary>The name ZATCA's standard gives an archived document: VAT number, date and time of issue, and the invoice number.</summary>
    public static string FileName(DateTime issuedAt, string vatNumber, string number) =>
        $"{vatNumber}_{issuedAt.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)}_{new string(number.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray())}.xml";

    /// <summary>The record a document had before this issue, when it is being sent again after ZATCA rejected it.</summary>
    private static EInvoiceRecord? Earlier(CompanyData data, EInvoiceDocument document)
    {
        var record = document.IsCorrection
            ? Note(data, document)?.EInvoice
            : data.Invoices.FirstOrDefault(i => i.InvoiceNumber == document.Number)?.EInvoice;
        return record is { Status: EInvoiceStatus.Rejected, Zatca: not null } ? record : null;
    }

    private static CorrectionNote? Note(CompanyData data, EInvoiceDocument document) =>
        document.IsCorrection ? CorrectionNotes.All(data).FirstOrDefault(n => n.Number == document.Number) : null;

    internal static SaudiEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.SaudiArabia;

    /// <summary>Now in Saudi time, which has no daylight saving and stays three hours ahead of UTC.</summary>
    internal static DateTime Clock() => DateTime.SpecifyKind(EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime.AddHours(3), DateTimeKind.Unspecified);

    internal static DateTime ToUtc(DateTime saudiTime) => DateTime.SpecifyKind(saudiTime.AddHours(-3), DateTimeKind.Utc);

    /// <summary>A Saudi VAT number: 15 digits, starting and ending with 3 (BR-KSA-39, BR-KSA-40).</summary>
    public static bool IsVatNumber(string? value) => ZatcaXml.Digits(value) is { Length: 15 } digits && digits[0] == '3' && digits[^1] == '3';

    private static bool IsFourDigits(string? value) => value?.Trim() is { Length: 4 } v && v.All(char.IsAsciiDigit);

    private static bool IsFiveDigits(string? value) => value?.Trim() is { Length: 5 } v && v.All(char.IsAsciiDigit);

    private static EInvoiceProblem Rule(string code, string meaning, string step, EInvoiceFieldTarget target, string name) =>
        Problem(code, meaning, step, target, name);

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name }
    };

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string NotConnected = "This computer isn't connected to ZATCA yet, so it can't sign invoices.";
    public const string NotConnectedStep = "In Settings, E-invoicing, choose Connect with ZATCA and type the one-time code from the Fatoora portal.";
    public const string CertificateEnded = "This unit's certificate from ZATCA has ended.";
    public const string CertificateEndedStep = "In Settings, E-invoicing, choose Renew and type a new one-time code from the Fatoora portal.";
    public const string SarNeeded = "An invoice in another currency also gives its VAT in SAR, and the exchange rate for the day is missing.";
    public const string SarNeededStep = "Check the exchange rate to SAR for the invoice date, then issue it again.";
}
