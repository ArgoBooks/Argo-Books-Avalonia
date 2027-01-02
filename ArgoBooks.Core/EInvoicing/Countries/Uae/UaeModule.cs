using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using EInvoiceProfile = ArgoBooks.Core.EInvoicing.Checks.EInvoiceProfile;
using static ArgoBooks.Core.EInvoicing.Emirati.UaeMessages;

namespace ArgoBooks.Core.EInvoicing.Emirati;

/// <summary>
/// The UAE: a sale to a business or government body is PINT AE, sent through the business's own accredited service provider,
/// which delivers it over Peppol and reports it to the FTA. A sale to a consumer is outside e-invoicing and gets the printed tax invoice.
/// </summary>
public sealed class UaeModule : IEInvoiceCountryModule, IEInvoiceCoreProfile
{
    public EInvoiceCountry Country => EInvoiceCountry.UnitedArabEmirates;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
        var uae = Settings(data);
        var gulf = document.Country.Gulf ??= new EInvoiceGulfData();
        var note = Note(data, document);

        if (SellerTin(document) is { } tin)
            document.Seller.ElectronicAddress = new EInvoiceId(tin, UaeFacts.Scheme);
        if (document.Seller.Address.CountryCode == "AE" && uae?.Emirate is { Length: > 0 } emirate)
            document.Seller.Address.Subdivision = emirate;
        if (document.Buyer.Address.CountryCode == "AE" && gulf.BuyerEmirate is { Length: > 0 } buyerEmirate)
            document.Buyer.Address.Subdivision = buyerEmirate;

        var flags = Flags(document, gulf.TransactionFlags);
        gulf.TransactionFlags = flags;
        if (BuyerEndpoint(document, flags) is { } endpoint)
            document.Buyer.ElectronicAddress = endpoint;

        if (flags[6] == '1' || flags[7] == '1')
        {
            document.Delivery ??= new EInvoiceDelivery();
            document.Delivery.Date ??= document.IssueDate;
            document.Delivery.Address ??= Copy(document.Buyer.Address);
        }

        // A credit note's reason goes in BTAE-03, so it isn't repeated as a note.
        if (note != null)
        {
            gulf.CreditReason = UaeFacts.CreditReasons.Any(r => r.Code == note.ReasonCode) ? note.ReasonCode : null;
            document.CorrectionReason = null;
        }

        if (document.PaymentInstructions.Count == 0)
            document.PaymentInstructions.Add(new EInvoicePaymentInstruction { MeansCode = "1" });
    }

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => NeedsEInvoice(document) ? EInvoiceFormat.PintAe : EInvoiceFormat.PdfOnly;

    /// <summary>Sales to businesses and government bodies are e-invoiced; sales to consumers are not (Guidelines 6.2).</summary>
    public static bool NeedsEInvoice(EInvoiceDocument document) => !document.Buyer.IsConsumer;

    // PINT AE's own rules replace EN 16931's, whose VATEX list has no place for the FTA's exemption codes.
    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        if (!NeedsEInvoice(document))
            return problems;
        var uae = Settings(data);
        var gulf = document.Country.Gulf ?? new EInvoiceGulfData();
        var flags = gulf.TransactionFlags ?? "00000000";
        var credit = IsCredit(document);
        var registered = SellerHasVat(document);

        if (registered ? !IsTrn(document.Seller.VatId) : SellerTin(document) == null)
            problems.Add(Problem("IBR-177-AE", SellerTrnMissing, SellerTrnStep, EInvoiceFieldTarget.Settings, "VatNumber"));
        if (string.IsNullOrWhiteSpace(document.Seller.LegalRegistrationId?.Value))
            problems.Add(Problem("IBR-178-AE", SellerLicenceMissing, SellerLicenceStep, EInvoiceFieldTarget.Settings, "TradeLicence"));
        else if (uae?.RegistrationType is null or UaeRegistrationType.TradeLicence && string.IsNullOrWhiteSpace(uae?.IssuingAuthority))
            problems.Add(Problem("IBR-172-AE", SellerAuthorityMissing, SellerAuthorityStep, EInvoiceFieldTarget.Settings, "UaeIssuingAuthority"));
        if (MissesAddress(document.Seller.Address))
            problems.Add(Problem("IBR-143-AE", SellerAddressMissing, SellerAddressStep, EInvoiceFieldTarget.Company, "Address"));

        var inUae = document.Buyer.Address.CountryCode == "AE";
        if (inUae)
        {
            if (!IsTrn(document.Buyer.VatId) && BuyerTin(document) == null)
                problems.Add(Problem("IBR-135-AE", BuyerTrnMissing, BuyerTrnStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            if (string.IsNullOrWhiteSpace(document.Buyer.LegalRegistrationId?.Value))
                problems.Add(Problem("IBR-149-AE", BuyerLicenceMissing, BuyerLicenceStep, EInvoiceFieldTarget.Customer, "LegalId"));
            else if (gulf.BuyerRegistrationType is null or UaeRegistrationType.TradeLicence && string.IsNullOrWhiteSpace(gulf.BuyerIssuingAuthority))
                problems.Add(Problem("IBR-101-AE", BuyerAuthorityMissing, BuyerAuthorityStep, EInvoiceFieldTarget.Customer, "UaeIssuingAuthority"));
            if (!UaeFacts.Emirates.Any(e => e.Code == document.Buyer.Address.Subdivision))
                problems.Add(Problem("IBR-128-AE", BuyerEmirateMissing, BuyerEmirateStep, EInvoiceFieldTarget.Customer, "Emirate"));
        }
        if (MissesAddress(document.Buyer.Address))
            problems.Add(Problem("IBR-144-AE", BuyerAddressMissing, BuyerAddressStep, EInvoiceFieldTarget.Customer, "Street"));

        foreach (var row in document.VatBreakdown)
        {
            var category = row.Category.Trim();
            if (!registered && category is not ("E" or "O"))
                problems.Add(Problem("IBR-188-AE", NotRegisteredCategory, NotRegisteredCategoryStep, EInvoiceFieldTarget.TaxCode, "Category"));
            else if (category == "S" && row.Rate != 5m)
                problems.Add(Problem("IBR-190-AE", StandardRateWrong, StandardRateStep, EInvoiceFieldTarget.TaxCode, "Rate"));
            else if (category == "E" && row.ExemptionReasonCode?.StartsWith("DL8.46", StringComparison.Ordinal) != true)
                problems.Add(Problem("IBR-AE-E", ExemptReasonMissing, ExemptReasonStep, EInvoiceFieldTarget.TaxCode, "ExemptionReasonCode"));
            else if (category == "AE" && !IsTrn(document.Buyer.VatId))
                problems.Add(Problem("IBR-AE-AE", ReverseChargeBuyer, ReverseChargeBuyerStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
        }
        if (document.Lines.Any(l => l.VatCategory.Trim() == "AE" && l.StandardItemId is not { Scheme: "0160", Value.Length: > 0 }))
            problems.Add(Problem("IBR-AE-GTIN", ReverseChargeGtin, ReverseChargeGtinStep, EInvoiceFieldTarget.Product, "Barcode"));

        if (!credit && flags[1] != '1' && document.Totals.Payable > 0 && document.DueDate == null)
            problems.Add(Problem("IBR-127-AE", DueDateMissing, DueDateStep, EInvoiceFieldTarget.Invoice, "DueDate"));
        if (credit)
        {
            if (gulf.CreditReason is not { } reason)
                problems.Add(Problem("IBR-198-AE", CreditReasonMissing, CreditReasonStep, EInvoiceFieldTarget.Invoice, "ReasonCode"));
            else if (reason != "VD" && document.PrecedingInvoices.Count == 0)
                problems.Add(Problem("IBR-055-AE", OriginalMissing, OriginalStep, EInvoiceFieldTarget.Invoice, "PrecedingInvoiceId"));
        }
        if (flags[3] == '1' && document.InvoicePeriod is not { Start: not null, End: not null })
            problems.Add(Problem("IBR-138-AE", SummaryPeriodMissing, SummaryPeriodStep, EInvoiceFieldTarget.Invoice, "InvoicePeriod"));
        if (flags[5] == '1')
            problems.Add(Problem("IBR-137-AE", AgentBillingNotSupported, AgentBillingStep, EInvoiceFieldTarget.Invoice, "UaeTransactionFlags"));
        if ((flags[6] == '1' || flags[7] == '1') && string.IsNullOrWhiteSpace(document.Delivery?.Address?.Line1))
            problems.Add(Problem("IBR-AE-DELIVERY", DeliveryAddressMissing, DeliveryAddressStep, EInvoiceFieldTarget.Customer, "Street"));

        if (Settings(data) is { Route: not EInvoiceRouteChoice.FileExport } connected
            && (string.IsNullOrWhiteSpace(connected.AccountEmail) || string.IsNullOrWhiteSpace(data.Settings.EInvoicing?.Credentials.UaeProviderPassword)))
            problems.Add(Problem("ARGO-AE-ACCOUNT", AccountMissing, AccountStep, EInvoiceFieldTarget.Settings, "UaeAccountEmail"));
        return problems;
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var uae = Settings(data);
        var gulf = document.Country.Gulf ?? new EInvoiceGulfData();
        var facts = new PintAeFacts
        {
            Uuid = Guid.NewGuid().ToString(),
            Flags = gulf.TransactionFlags ?? "00000000",
            SellerHasVat = SellerHasVat(document),
            SellerRegistration = uae?.RegistrationType ?? UaeRegistrationType.TradeLicence,
            SellerIssuingAuthority = uae?.IssuingAuthority,
            BuyerRegistration = document.Buyer.LegalRegistrationId == null ? null : gulf.BuyerRegistrationType ?? UaeRegistrationType.TradeLicence,
            BuyerIssuingAuthority = gulf.BuyerIssuingAuthority,
            CreditReason = gulf.CreditReason,
            ItemTypes = gulf.ItemTypes ?? []
        };
        record.Ids.Uuid = facts.Uuid;
        record.Ids.ProviderName = UaeFacts.Provider(uae?.Provider ?? UaeProvider.ACube).Name;
        record.Uae = new UaeTrack
        {
            BuyerEndpoint = document.Buyer.ElectronicAddress is { } endpoint ? $"{endpoint.Scheme}:{endpoint.Value}" : null,
            Flags = facts.Flags,
            CreditReason = facts.CreditReason
        };
        return new EInvoiceFile { Content = PintAeWriter.Write(document, facts), FileName = FileName(document.Number) + ".xml", Format = EInvoiceFormat.PintAe };
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
        context.Settings.Route == EInvoiceRouteChoice.FileExport ? null : new UaeRoute(context);

    /// <summary>
    /// Writes a waiting invoice's file again after the send window changed its flags or item types, so what goes to the
    /// provider is what the owner checked. Returns the problems that stop it, or none once the file is rewritten.
    /// </summary>
    public static IReadOnlyList<EInvoiceProblem> Rewrite(CompanyData data, Invoice invoice)
    {
        if (invoice.EInvoice is not { Country: EInvoiceCountry.UnitedArabEmirates, Status: EInvoiceStatus.WaitingToSend } record
            || EInvoiceModules.For(EInvoiceCountry.UnitedArabEmirates) is not { } module)
            return [];
        var document = EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.UnitedArabEmirates, invoice, null);
        var problems = module.Check(data, document);
        if (problems.Count > 0)
            return problems;
        var file = module.Write(data, document, record);
        record.File = file.Content;
        record.FileName = file.FileName;
        return [];
    }

    /// <summary>BTAE-02 as the document gives it, with the export flag set for a buyer outside the UAE.</summary>
    internal static string Flags(EInvoiceDocument document, string? given)
    {
        var flags = (given is { Length: 8 } && given.All(c => c is '0' or '1') ? given : "00000000").ToCharArray();
        if (document.Buyer.Address.CountryCode is { Length: > 0 } country && country != "AE")
            flags[7] = '1';
        return new string(flags);
    }

    /// <summary>
    /// Where the buyer gets the document: an address the customer gave under scheme 0235 or another real scheme, the FTA-only
    /// address for an export to a buyer not on Peppol or a deemed supply, or the buyer's own TIN.
    /// </summary>
    internal static EInvoiceId? BuyerEndpoint(EInvoiceDocument document, string flags)
    {
        if (document.Buyer.ElectronicAddress is { Scheme: { Length: > 0 } scheme, Value.Length: > 0 } given && scheme.Trim() is not ("EM" or "9950"))
            return given;
        if (flags[7] == '1')
            return new EInvoiceId(UaeFacts.ExportNotOnPeppol[5..], UaeFacts.Scheme);
        if (flags[1] == '1')
            return new EInvoiceId(UaeFacts.DeemedSupply[5..], UaeFacts.Scheme);
        return BuyerTin(document) is { } tin ? new EInvoiceId(tin, UaeFacts.Scheme) : new EInvoiceId(UaeFacts.NotOnSystemId, UaeFacts.Scheme);
    }

    /// <summary>True when the buyer's address is one of the FTA's own, so nothing is delivered and the buyer gets the PDF.</summary>
    public static bool IsReportedOnly(string? endpoint) =>
        endpoint is UaeFacts.NotOnSystem or UaeFacts.ExportNotOnPeppol or UaeFacts.DeemedSupply;

    internal static bool SellerHasVat(EInvoiceDocument document) => IsTrn(document.Seller.VatId);

    internal static string? SellerTin(EInvoiceDocument document) => UaeFacts.Tin(document.Seller.VatId) ?? TinOf(document.Seller.TaxRegistrationId);

    internal static string? BuyerTin(EInvoiceDocument document) => UaeFacts.Tin(document.Buyer.VatId) ?? TinOf(document.Buyer.TaxRegistrationId);

    /// <summary>A TRN: 15 digits starting with 1, with or without the AE the shared model puts in front.</summary>
    public static bool IsTrn(string? value)
    {
        var digits = Digits(value);
        return digits.Length == 15 && digits[0] == '1';
    }

    private static string? TinOf(string? value)
    {
        var digits = Digits(value);
        return digits.Length >= 10 && digits[0] == '1' ? digits[..10] : null;
    }

    private static string Digits(string? value) => new((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    internal static bool IsCredit(EInvoiceDocument document) => Checks.EInvoiceCodeLists.CreditNoteTypes.Contains(document.TypeCode.Trim());

    private static bool MissesAddress(EInvoiceAddress address) => string.IsNullOrWhiteSpace(address.Line1) || string.IsNullOrWhiteSpace(address.City);

    private static CorrectionNote? Note(CompanyData data, EInvoiceDocument document) =>
        IsCredit(document) ? CorrectionNotes.All(data).FirstOrDefault(n => n.Number == document.Number) : null;

    internal static UaeEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Uae;

    private static EInvoiceAddress Copy(EInvoiceAddress a) => new()
    {
        Line1 = a.Line1, Line2 = a.Line2, Line3 = a.Line3, City = a.City, PostCode = a.PostCode, Subdivision = a.Subdivision, CountryCode = a.CountryCode
    };

    private static string FileName(string number)
    {
        var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return safe.Length == 0 ? "invoice" : safe;
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name }
    };
}
