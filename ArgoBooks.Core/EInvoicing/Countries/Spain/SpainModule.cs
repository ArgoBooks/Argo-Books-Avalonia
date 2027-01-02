using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Spain;
using EInvoiceProfile = ArgoBooks.Core.EInvoicing.Checks.EInvoiceProfile;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>
/// Spain: every invoice and factura rectificativa leaves a VERI*FACTU record (RegistroAlta) chained to the one before it, which
/// goes to the AEAT with the business's own certificate. The record is not an e-invoice, so EN 16931's rules don't apply.
/// </summary>
public sealed class SpainModule : IEInvoiceCountryModule, IEInvoiceCoreProfile, IEInvoiceAfterIssue
{
    // The record made for a document waits here until the document has gone out, so an abandoned issue leaves the chain untouched.
    private static readonly ConditionalWeakTable<EInvoiceRecord, VerifactuLink> Pending = new();

    private static readonly HashSet<string> EuCountries =
        ["AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "EL", "GR", "FI", "FR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK"];

    /// <summary>The largest simplified invoice (F2) a professional may issue (RD 1619/2012 article 4.1).</summary>
    public const decimal SimplifiedLimit = 400m;

    /// <summary>The largest simplified invoice a shop, restaurant or other business of article 4.2 may issue, which the AEAT also checks (error 1150).</summary>
    public const decimal RetailSimplifiedLimit = 3000m;

    public EInvoiceCountry Country => EInvoiceCountry.Spain;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
    }

    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.Verifactu;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        if (!VerifactuDeclaration.HasProducerId)
            problems.Add(Problem("ARGO-ES-PRODUCER", ProducerMissing, ProducerStep, EInvoiceFieldTarget.Settings, ""));
        if (!SpainCompany.IsValidNif(SpainCompany.Nif(data)))
            problems.Add(Problem("ARGO-ES-NIF", NifMissing, NifStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"));
        if (!IsValidNumber(document.Number))
            problems.Add(Problem("ARGO-ES-NUMBER", NumberWrong, NumberStep, EInvoiceFieldTarget.Settings, "Numbering"));

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(EInvoiceIssuer.Clock.GetUtcNow(), TimeZoneInfo.Local).DateTime);
        if (document.IssueDate < new DateOnly(2024, 10, 28) || document.IssueDate > today)
            problems.Add(Problem("ARGO-ES-DATE", DateWrong, DateStep, EInvoiceFieldTarget.Invoice, "IssueDate"));

        var type = InvoiceType(data, document);
        if (type is "F1" or "R1" or "R4" && Recipient(document) == null)
        {
            var total = Math.Abs(document.Totals.TaxInclusive);
            problems.Add(Problem("ARGO-ES-CUSTOMER", total > Limit(data) ? CustomerIdNeeded : CustomerIdWrong, CustomerIdStep,
                EInvoiceFieldTarget.Customer, "TaxNumber"));
        }
        var lines = Lines(document, type);
        if (lines.Count > 12)
            problems.Add(Problem("ARGO-ES-RATES", TooManyRates, TooManyRatesStep, EInvoiceFieldTarget.Invoice, ""));
        if (lines.Any(l => l.Qualification == "S1" && l.Rate is { } rate && !IsAllowedRate(rate, document.IssueDate)))
            problems.Add(Problem("ARGO-ES-RATE", VerifactuMessages.RateNotAllowed, VerifactuMessages.RateNotAllowedStep, EInvoiceFieldTarget.TaxCode, ""));
        if (lines.Any(l => l.Exemption == "E5") && Recipient(document) is not { IdType: "02" })
            problems.Add(Problem("ARGO-ES-EU-VAT", VerifactuMessages.IntraEuNeedsVat, VerifactuMessages.IntraEuNeedsVatStep, EInvoiceFieldTarget.Customer, "TaxNumber"));

        if (Settings(data) is not { Route: EInvoiceRouteChoice.FileExport } && VerifactuClient.Certificate(data.Settings.EInvoicing?.Credentials) == null)
            problems.Add(Problem("ARGO-ES-CERTIFICATE", CertificateMissing, CertificateStep, EInvoiceFieldTarget.Settings, "AeatCertificate"));
        return problems;
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        // A document that already has a record goes again as a correction of it (Subsanacion S), marked X when the AEAT never took one.
        var earlier = VerifactuChain.Find(data, record.Ids.Huella);
        var link = MakeAlta(data, document, subsanacion: earlier != null, rechazoPrevio: earlier != null && !IsHeld(data, earlier) ? "X" : null);
        Pending.AddOrUpdate(record, link);
        Stamp(record, link);
        return File(link);
    }

    /// <summary>Puts the document's record on the chain once the document has gone out in Argo.</summary>
    public void Issued(CompanyData data, Invoice invoice, CorrectionNote? note, EInvoiceRecord record)
    {
        if (!Pending.TryGetValue(record, out var link))
            return;
        Pending.Remove(record);
        link.DocumentKind = note != null ? EInvoiceDocumentKind.CorrectionNote : EInvoiceDocumentKind.Invoice;
        link.DocumentId = note?.Id ?? invoice.Id;
        // Another record made between writing and issuing would leave this one quoting the wrong fingerprint, so it is chained again.
        if (link.PreviousHuella != VerifactuChain.LastHuella(data))
        {
            link = Rechain(data, link);
            Stamp(record, link);
            record.File = File(link).Content;
        }
        VerifactuChain.Append(data, link);
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
        context.Settings.Route == EInvoiceRouteChoice.FileExport ? null : new VerifactuRoute(context);

    /// <summary>Makes an invoice record for a document, chained to the last record, without adding it to the chain.</summary>
    internal static VerifactuLink MakeAlta(CompanyData data, EInvoiceDocument document, bool subsanacion, string? rechazoPrevio)
    {
        var nif = SpainCompany.Nif(data) ?? string.Empty;
        var type = InvoiceType(data, document);
        var sign = document.TypeCode == EInvoiceTypeCodes.CreditNote ? -1m : 1m;
        var lines = Lines(document, type).Select(l => l with
        {
            Base = sign * l.Base,
            Cuota = l.Cuota is { } cuota ? sign * cuota : null
        }).ToList();
        var corrected = document.PrecedingInvoices.FirstOrDefault();
        var madeAt = EInvoiceIssuer.Clock.GetUtcNow();
        var alta = new VerifactuAlta
        {
            Id = new VerifactuInvoiceId(nif, document.Number, document.IssueDate.ToDateTime(TimeOnly.MinValue)),
            IssuerName = IssuerName(data),
            InvoiceType = type,
            RectificationType = type.StartsWith('R') ? (document.TypeCode == EInvoiceTypeCodes.Corrected ? "S" : "I") : null,
            Rectified = type.StartsWith('R') && corrected is { IssueDate: { } date }
                ? [new VerifactuInvoiceId(nif, corrected.Number, date.ToDateTime(TimeOnly.MinValue))]
                : [],
            Description = Description(document),
            Recipients = type is "F2" or "R5" || Recipient(document) is not { } recipient ? [] : [recipient],
            Lines = lines,
            CuotaTotal = lines.Sum(l => l.Cuota ?? 0m),
            ImporteTotal = sign * document.Totals.TaxInclusive,
            Previous = VerifactuChain.Previous(data),
            System = SystemOf(data),
            RecordTime = Verifactu.RecordTime(TimeZoneInfo.ConvertTime(madeAt, MadridZone()).DateTime),
            Subsanacion = subsanacion,
            RechazoPrevio = rechazoPrevio,
            Replaced = document.TypeCode == EInvoiceTypeCodes.Corrected ? SubstitutedAmounts(data, corrected) : null
        };
        var huella = VerifactuXml.Huella(alta);
        var element = VerifactuXml.Alta(alta, huella);
        return new VerifactuLink
        {
            Kind = VerifactuLinkKind.Alta,
            Nif = nif,
            Number = document.Number,
            IssueDate = alta.Id.IssueDate,
            InvoiceType = type,
            CuotaTotal = alta.CuotaTotal,
            ImporteTotal = alta.ImporteTotal,
            RecordTime = alta.RecordTime,
            MadeAt = madeAt.UtcDateTime,
            Huella = huella,
            PreviousHuella = alta.Previous?.Huella,
            Subsanacion = subsanacion,
            RechazoPrevio = rechazoPrevio,
            Environment = Settings(data)?.Environment ?? EInvoiceEnvironment.Test,
            Xml = element.ToString(SaveOptions.DisableFormatting)
        };
    }

    /// <summary>Whether the AEAT holds an invoice record for the same invoice as this one.</summary>
    internal static bool IsHeld(CompanyData data, VerifactuLink link) =>
        VerifactuChain.Links(data).Any(l => l.Kind == VerifactuLinkKind.Alta && l.Nif == link.Nif && l.Number == link.Number
                                            && l.Status is VerifactuLinkStatus.Accepted or VerifactuLinkStatus.AcceptedWithErrors);

    /// <summary>Makes a cancellation record for an invoice, chained to the last record, without adding it to the chain.</summary>
    internal static VerifactuLink MakeAnulacion(CompanyData data, string number, DateTime issueDate, bool sinRegistroPrevio, string? rechazoPrevio)
    {
        var nif = SpainCompany.Nif(data) ?? string.Empty;
        var madeAt = EInvoiceIssuer.Clock.GetUtcNow();
        var anulacion = new VerifactuAnulacion
        {
            Id = new VerifactuInvoiceId(nif, number, issueDate.Date),
            Previous = VerifactuChain.Previous(data),
            System = SystemOf(data),
            RecordTime = Verifactu.RecordTime(TimeZoneInfo.ConvertTime(madeAt, MadridZone()).DateTime),
            SinRegistroPrevio = sinRegistroPrevio,
            RechazoPrevio = rechazoPrevio
        };
        var huella = VerifactuXml.Huella(anulacion);
        return new VerifactuLink
        {
            Kind = VerifactuLinkKind.Anulacion,
            Nif = nif,
            Number = number,
            IssueDate = issueDate.Date,
            RecordTime = anulacion.RecordTime,
            MadeAt = madeAt.UtcDateTime,
            Huella = huella,
            PreviousHuella = anulacion.Previous?.Huella,
            SinRegistroPrevio = sinRegistroPrevio,
            RechazoPrevio = rechazoPrevio,
            Environment = Settings(data)?.Environment ?? EInvoiceEnvironment.Test,
            Xml = VerifactuXml.Anulacion(anulacion, huella).ToString(SaveOptions.DisableFormatting)
        };
    }

    /// <summary>Copies the link's fingerprint, time, type and QR address onto the document's record.</summary>
    internal static void Stamp(EInvoiceRecord record, VerifactuLink link)
    {
        record.Ids.Huella = link.Huella;
        record.Ids.PreviousHuella = link.PreviousHuella;
        record.Ids.RecordTime = link.RecordTime;
        record.Ids.InvoiceType = link.InvoiceType;
        record.Ids.Cancellation = link.Kind == VerifactuLinkKind.Anulacion;
        record.Ids.Csv = null;
        if (link.Kind == VerifactuLinkKind.Alta)
            record.Ids.QrUrl = Verifactu.QrUrl(link.Nif, link.Number, link.IssueDate, link.ImporteTotal, link.Environment);
    }

    internal static EInvoiceFile File(VerifactuLink link) => new()
    {
        Content = Encoding.UTF8.GetBytes(link.Xml),
        FileName = FileName(link.Number) + (link.Kind == VerifactuLinkKind.Anulacion ? "-anulacion" : string.Empty) + ".xml",
        Format = EInvoiceFormat.Verifactu
    };

    /// <summary>F1, F2 for a simplified invoice without the customer's NIF, R1 for a rectificativa, or R5 for one that corrects a simplified invoice.</summary>
    internal static string InvoiceType(CompanyData data, EInvoiceDocument document)
    {
        if (document.TypeCode is EInvoiceTypeCodes.CreditNote or EInvoiceTypeCodes.DebitNote or EInvoiceTypeCodes.Corrected)
        {
            var original = document.PrecedingInvoices.FirstOrDefault()?.Number;
            var originalType = VerifactuChain.Links(data).LastOrDefault(l => l.Kind == VerifactuLinkKind.Alta && l.Number == original)?.InvoiceType;
            return originalType == "F2" ? "R5" : "R1";
        }
        return Recipient(document) == null && Math.Abs(document.Totals.TaxInclusive) <= Limit(data) ? "F2" : "F1";
    }

    /// <summary>The customer as Destinatarios names them: a Spanish NIF, an EU VAT number (IDType 02) or another country's tax number (04).</summary>
    internal static VerifactuParty? Recipient(EInvoiceDocument document)
    {
        var buyer = document.Buyer;
        var country = string.IsNullOrWhiteSpace(buyer.Address.CountryCode) ? "ES" : buyer.Address.CountryCode.Trim().ToUpperInvariant();
        var id = Clean(buyer.VatId) ?? Clean(buyer.TaxRegistrationId) ?? Clean(buyer.LegalRegistrationId?.Value);
        if (id == null)
            return null;
        var name = string.IsNullOrWhiteSpace(buyer.Name) ? buyer.TradingName ?? string.Empty : buyer.Name;
        if (country == "ES")
        {
            var nif = id.StartsWith("ES", StringComparison.Ordinal) && id.Length == 11 ? id[2..] : id;
            return SpainCompany.IsValidNif(nif) ? new VerifactuParty(name, nif) : null;
        }
        var prefix = id.Length > 2 ? id[..2] : string.Empty;
        if (EuCountries.Contains(country))
            return new VerifactuParty(name, null, null, "02", EuCountries.Contains(prefix) ? id : (country == "GR" ? "EL" : country) + id);
        return new VerifactuParty(name, null, country, "04", id);
    }

    /// <summary>The tax breakdown: each VAT rate, exemption or operation outside Spanish VAT, as DetalleDesglose takes it.</summary>
    internal static List<VerifactuLine> Lines(EInvoiceDocument document, string type)
    {
        var foreign = !string.IsNullOrWhiteSpace(document.Buyer.Address.CountryCode) && document.Buyer.Address.CountryCode.Trim().ToUpperInvariant() != "ES";
        return document.VatBreakdown.Select(row => row.Category switch
        {
            EInvoiceVatCategories.Exempt => new VerifactuLine("01", null, "E1", null, row.TaxableAmount, null),
            EInvoiceVatCategories.IntraCommunity => new VerifactuLine("01", null, "E5", null, row.TaxableAmount, null),
            EInvoiceVatCategories.Export => new VerifactuLine("02", null, "E2", null, row.TaxableAmount, null),
            // A simplified invoice can't carry a reverse-charge line (AEAT error 1197), and a business buyer makes the invoice full anyway.
            EInvoiceVatCategories.ReverseCharge when type is not ("F2" or "R5") => new VerifactuLine("01", "S2", null, 0m, row.TaxableAmount, 0m),
            EInvoiceVatCategories.OutOfScope or EInvoiceVatCategories.CanaryIslands or EInvoiceVatCategories.CeutaMelilla =>
                new VerifactuLine("01", foreign || row.Category != EInvoiceVatCategories.OutOfScope ? "N2" : "N1", null, null, row.TaxableAmount, null),
            _ => new VerifactuLine("01", "S1", null, row.Rate, row.TaxableAmount, row.TaxAmount)
        }).ToList();
    }

    /// <summary>Whether a VAT rate was in force in Spain on the date (AEAT validations, section 15.1).</summary>
    public static bool IsAllowedRate(decimal rate, DateOnly date) => rate switch
    {
        0m or 4m or 10m or 21m => true,
        5m => date >= new DateOnly(2022, 7, 1) && date <= new DateOnly(2024, 9, 30),
        2m or 7.5m => date >= new DateOnly(2024, 10, 1) && date <= new DateOnly(2024, 12, 31),
        _ => false
    };

    /// <summary>Whether an invoice number is one the AEAT takes: up to 60 printable ASCII characters without " ' &lt; &gt; or =.</summary>
    public static bool IsValidNumber(string number) =>
        number.Length is > 0 and <= 60 && number.All(c => c is >= ' ' and <= '~' && c is not ('"' or '\'' or '<' or '>' or '='));

    /// <summary>The name every record gives the business, as the AEAT's census holds it.</summary>
    internal static string IssuerName(CompanyData data) =>
        Settings(data)?.LegalName is { Length: > 0 } legal ? legal : data.Settings.Company.Name ?? string.Empty;

    internal static SpainEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Spain;

    internal static VerifactuSystem SystemOf(CompanyData data) =>
        new(VerifactuDeclaration.Producer, AppInfo.VersionNumber, VerifactuInstallation.Number(Settings(data)), MultipleTaxpayers: true);

    private static VerifactuLink Rechain(CompanyData data, VerifactuLink link)
    {
        var record = XElement.Parse(link.Xml);
        var previous = VerifactuChain.Previous(data);
        var time = Verifactu.RecordTime(TimeZoneInfo.ConvertTime(EInvoiceIssuer.Clock.GetUtcNow(), MadridZone()).DateTime);
        var chain = record.Element(VerifactuXml.Sf + "Encadenamiento")!;
        chain.ReplaceNodes(previous is not { } before
            ? new XElement(VerifactuXml.Sf + "PrimerRegistro", "S")
            : new XElement(VerifactuXml.Sf + "RegistroAnterior",
                new XElement(VerifactuXml.Sf + "IDEmisorFactura", before.Id.Nif),
                new XElement(VerifactuXml.Sf + "NumSerieFactura", before.Id.Number),
                new XElement(VerifactuXml.Sf + "FechaExpedicionFactura", Verifactu.Date(before.Id.IssueDate)),
                new XElement(VerifactuXml.Sf + "Huella", before.Huella)));
        link.PreviousHuella = previous?.Huella;
        link.RecordTime = time;
        link.Huella = Verifactu.AltaHuella(link.Nif, link.Number, link.IssueDate, link.InvoiceType ?? "F1", link.CuotaTotal, link.ImporteTotal, link.PreviousHuella, time);
        record.Element(VerifactuXml.Sf + "FechaHoraHusoGenRegistro")!.Value = time;
        record.Element(VerifactuXml.Sf + "Huella")!.Value = link.Huella;
        link.Xml = record.ToString(SaveOptions.DisableFormatting);
        return link;
    }

    // A rectificativa by substitution says what the corrected invoice's base and VAT were (ImporteRectificacion).
    private static (decimal Base, decimal Cuota)? SubstitutedAmounts(CompanyData data, EInvoicePrecedingInvoice? corrected)
    {
        if (corrected == null || VerifactuChain.Links(data).LastOrDefault(l => l.Kind == VerifactuLinkKind.Alta && l.Number == corrected.Number) is not { } original)
            return null;
        return (original.ImporteTotal - original.CuotaTotal, original.CuotaTotal);
    }

    private static string Description(EInvoiceDocument document)
    {
        if (document.TypeCode is EInvoiceTypeCodes.CreditNote or EInvoiceTypeCodes.DebitNote or EInvoiceTypeCodes.Corrected)
        {
            var original = document.PrecedingInvoices.FirstOrDefault()?.Number;
            var reason = document.CorrectionReason ?? document.Notes.FirstOrDefault()?.Text;
            return $"Rectificación de la factura {original}" + (string.IsNullOrWhiteSpace(reason) ? "" : ": " + reason.Trim());
        }
        var names = document.Lines.Select(l => l.Name.Trim()).Where(n => n.Length > 0).Distinct().ToList();
        return names.Count == 0 ? "Factura" : string.Join("; ", names);
    }

    private static decimal Limit(CompanyData data) => SpainCompany.Details(data).Professional ? SimplifiedLimit : RetailSimplifiedLimit;

    private static string? Clean(string? id)
    {
        var cleaned = id == null ? null : new string(id.Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();
        return string.IsNullOrEmpty(cleaned) ? null : cleaned;
    }

    private static string FileName(string number)
    {
        var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return safe.Length == 0 ? "registro" : safe;
    }

    internal static TimeZoneInfo MadridZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");
        }
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name }
    };

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string ProducerMissing = "This version of Argo Books can't make VERI*FACTU records yet.";
    public const string ProducerStep = "Update Argo Books to the latest version.";
    public const string NifMissing = "Your NIF is missing or isn't a valid Spanish NIF.";
    public const string NifStep = "In Sales tax settings, enter your NIF, nine characters, such as 24587316V or B82417692.";
    public const string NumberWrong = "The invoice number has characters the AEAT doesn't take, or is longer than 60 characters.";
    public const string NumberStep = "In Settings, E-invoicing, use a number series of letters, digits, hyphens and slashes, such as F{YYYY}-{0000}.";
    public const string DateWrong = "VERI*FACTU takes invoices dated from 28 October 2024 to today.";
    public const string DateStep = "Check the invoice date.";
    public const string CustomerIdNeeded = "An invoice over the simplified-invoice limit needs the customer's NIF or tax number.";
    public const string CustomerIdWrong = "The customer's NIF isn't a valid Spanish NIF.";
    public const string CustomerIdStep = "Open the customer and enter their NIF, or their VAT or tax number if they are abroad.";
    public const string TooManyRates = "A VERI*FACTU record holds at most 12 different VAT rates or exemptions.";
    public const string TooManyRatesStep = "Split the invoice in two.";
    public const string CertificateMissing = "The electronic certificate is missing, or its password is wrong.";
    public const string CertificateStep = "In Settings, E-invoicing, add your FNMT certificate (.p12 or .pfx) and its password.";
}
