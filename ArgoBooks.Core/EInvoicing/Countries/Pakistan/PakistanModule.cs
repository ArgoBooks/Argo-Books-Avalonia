using System.Runtime.CompilerServices;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Pakistan;
using EInvoiceProfile = ArgoBooks.Core.EInvoicing.Checks.EInvoiceProfile;

namespace ArgoBooks.Core.EInvoicing.Pakistani;

/// <summary>Pakistan: each sales tax invoice and debit note is posted to FBR Digital Invoicing through PRAL as JSON, not as an EN 16931 e-invoice.</summary>
public sealed class PakistanModule : IEInvoiceCountryModule, IEInvoiceCoreProfile, IEInvoiceAnswersBeforePrinting, IEInvoiceReadsSource
{
    private static readonly ConditionalWeakTable<EInvoiceDocument, Tuple<Invoice, CorrectionNote?>> Sources = new();

    public EInvoiceCountry Country => EInvoiceCountry.Pakistan;

    public void BuiltFrom(EInvoiceDocument document, Invoice invoice, CorrectionNote? note) => Sources.AddOrUpdate(document, Tuple.Create(invoice, note));

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
    }

    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.FbrDigitalInvoice;

    // The printed invoice carries FBR's number and QR code (rule 150R(13)), so it waits for FBR's answer.
    public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => true;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var (invoice, note) = Find(data, document);
        return invoice == null ? [Problem("ARGO-PK-INVOICE", InvoiceMissing, InvoiceMissingStep, EInvoiceFieldTarget.Invoice, "")] : Check(data, invoice, note);
    }

    /// <summary>What FBR would refuse, or Argo can't fill, before anything is posted.</summary>
    public static List<EInvoiceProblem> Check(CompanyData data, Invoice invoice, CorrectionNote? note)
    {
        var problems = new List<EInvoiceProblem>();
        var settings = FbrDigitalInvoicing.SettingsOf(data);
        if (!FbrDigitalInvoicing.IsNtnOrCnic(FbrDigitalInvoicing.SellerNtn(data)))
            problems.Add(Problem("ARGO-PK-NTN", NtnMissing, NtnStep, EInvoiceFieldTarget.Settings, "Ntn"));
        if (string.IsNullOrWhiteSpace(settings?.RegisteredName))
            problems.Add(Problem("ARGO-PK-NAME", NameMissing, NameStep, EInvoiceFieldTarget.Settings, "RegisteredName"));
        if (settings?.Province is not { } province || !FbrDigitalInvoicing.Provinces.Contains(province))
            problems.Add(Problem("ARGO-PK-PROVINCE", ProvinceMissing, ProvinceStep, EInvoiceFieldTarget.Settings, "Province"));
        if (string.IsNullOrWhiteSpace(data.Settings.Company.Address))
            problems.Add(Problem("ARGO-PK-ADDRESS", AddressMissing, AddressStep, EInvoiceFieldTarget.Settings, "Address"));
        if (FbrRoute.TokenFor(data.Settings.EInvoicing?.Credentials, settings?.Environment ?? EInvoiceEnvironment.Test) == null)
            problems.Add(Problem("ARGO-PK-TOKEN", TokenMissing, TokenStep, EInvoiceFieldTarget.Settings, "Token"));

        var customer = data.GetCustomer(invoice.CustomerId);
        var buyer = FbrDigitalInvoicing.BuyerTypeOf(invoice, customer);
        var number = FbrDigitalInvoicing.Digits(customer?.TaxNumber);
        if (customer == null || string.IsNullOrWhiteSpace(customer.CompanyName) && string.IsNullOrWhiteSpace(customer.Name))
            problems.Add(Problem("ARGO-PK-BUYER", BuyerMissing, BuyerStep, EInvoiceFieldTarget.Customer, "Name"));
        else if (buyer == FbrBuyerType.Registered ? !FbrDigitalInvoicing.IsNtnOrCnic(number) : number != null && !FbrDigitalInvoicing.IsNtnOrCnic(number))
            problems.Add(Problem("ARGO-PK-BUYER-NTN", FbrErrors.Meaning("0002")!, FbrErrors.BuyerNumberStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
        else if (number != null && number == FbrDigitalInvoicing.SellerNtn(data))
            problems.Add(Problem("ARGO-PK-SELF", FbrErrors.Meaning("0058")!, OwnNumberStep, EInvoiceFieldTarget.Customer, "TaxNumber"));

        if (invoice.DiscountAmount != 0 || invoice.ShippingAmount != 0 || invoice.CustomFeeAmount != 0 || invoice.SecurityDeposit != 0)
            problems.Add(Problem("ARGO-PK-EXTRAS", ExtrasNotTaken, ExtrasStep, EInvoiceFieldTarget.Invoice, "Discount"));

        var pakistan = invoice.Pakistan;
        var saleType = pakistan?.SaleType ?? FbrDigitalInvoicing.StandardSaleType;
        if (!FbrDigitalInvoicing.SaleTypes.Contains(saleType))
            problems.Add(Problem("ARGO-PK-SALE-TYPE", FbrErrors.Meaning("0013")!, FbrErrors.SaleTypeStep, EInvoiceFieldTarget.Invoice, "SaleType"));
        if (saleType == FbrDigitalInvoicing.ReducedSaleType && pakistan?.ReducedRate is not (> 0m and < FbrDigitalInvoicing.StandardRate))
            problems.Add(Problem("ARGO-PK-RATE", ReducedRateMissing, ReducedRateStep, EInvoiceFieldTarget.Invoice, "Rate"));
        if (FbrDigitalInvoicing.NeedsSro(saleType) && (string.IsNullOrWhiteSpace(pakistan?.SroSchedule) || string.IsNullOrWhiteSpace(pakistan?.SroItem)))
            problems.Add(Problem("ARGO-PK-SRO", FbrErrors.Meaning("0077")!, SroStep, EInvoiceFieldTarget.Invoice, "SroSchedule"));

        var lines = note == null ? invoice.LineItems : FbrDigitalInvoicing.NoteLines(note, invoice);
        var hsUnits = settings?.HsUnits ?? [];
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (!FbrDigitalInvoicing.IsHsCode(line.HsnCode))
                problems.Add(Problem("ARGO-PK-HS", HsCodeWrong, HsCodeStep, EInvoiceFieldTarget.Product, "HsCode", i));
            else if (string.IsNullOrWhiteSpace(line.Unit))
                problems.Add(Problem("ARGO-PK-UNIT", UnitMissing, UnitStep, EInvoiceFieldTarget.Product, "FbrUnit", i));
            else if (hsUnits.TryGetValue(line.HsnCode!, out var units) && units.Count > 0
                     && !units.Any(u => string.Equals(u, line.Unit.Trim(), StringComparison.OrdinalIgnoreCase)))
                problems.Add(Problem("ARGO-PK-UNIT-HS", FbrErrors.Meaning("0099")!, UnitStep, EInvoiceFieldTarget.Product, "FbrUnit", i));
            if (saleType == FbrDigitalInvoicing.ThirdScheduleSaleType && line.RetailPrice is not > 0m)
                problems.Add(Problem("ARGO-PK-RETAIL", FbrErrors.Meaning("0090")!, RetailStep, EInvoiceFieldTarget.Product, "RetailPrice", i));
        }

        // The books and FBR must carry the same tax, or the return would disagree with Annex-C.
        if (note == null)
        {
            var fbr = FbrDigitalInvoicing.Lines(invoice, buyer);
            if (Math.Abs(fbr.Sum(l => l.SalesTax + l.FurtherTax) - invoice.TaxAmount) > 0.01m * Math.Max(1, fbr.Count))
                problems.Add(Problem("ARGO-PK-TAX", TaxDiffers, TaxStep, EInvoiceFieldTarget.TaxCode, ""));
        }

        var today = DateOnly.FromDateTime(FbrInvoiceHtml.PakistanTime(EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime));
        var date = DateOnly.FromDateTime(note?.Date ?? invoice.IssueDate);
        if (date > today)
            problems.Add(Problem("ARGO-PK-DATE", DateInFuture, DateStep, EInvoiceFieldTarget.Invoice, "IssueDate"));

        if (FbrPayload.IsDebitNote(note))
        {
            if ((note!.OriginalSystemId ?? invoice.EInvoice?.Ids.FbrInvoiceNumber) is not { Length: > 0 })
                problems.Add(Problem("ARGO-PK-REFERENCE", FbrErrors.Meaning("0026")!, ReferenceStep, EInvoiceFieldTarget.Invoice, "Reference"));
            if (note.Date.Date > FbrDigitalInvoicing.NoteBy(invoice))
                problems.Add(Problem("ARGO-PK-180", FbrErrors.Meaning("0034")!, FbrErrors.Steps("0034")[0], EInvoiceFieldTarget.Invoice, "IssueDate"));
            if (note.Date.Date < invoice.IssueDate.Date)
                problems.Add(Problem("ARGO-PK-NOTE-DATE", FbrErrors.Meaning("0029")!, DateStep, EInvoiceFieldTarget.Invoice, "IssueDate"));
            if (lines.Count == 0)
                problems.Add(Problem("ARGO-PK-NOTE-EMPTY", NoteEmpty, NoteEmptyStep, EInvoiceFieldTarget.Line, "Quantity"));
            if ((note.FbrReason ?? FbrDigitalInvoicing.NoteReasons[^1]) == FbrDigitalInvoicing.NoteReasons[^1] && string.IsNullOrWhiteSpace(note.ReasonText))
                problems.Add(Problem("ARGO-PK-REMARKS", FbrErrors.Meaning("0028")!, RemarksStep, EInvoiceFieldTarget.Invoice, "Reason"));
        }
        return problems;
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var (invoice, note) = Find(data, document);
        var settings = FbrDigitalInvoicing.SettingsOf(data);
        var buyer = FbrDigitalInvoicing.BuyerTypeOf(invoice!, data.GetCustomer(invoice!.CustomerId));
        var scenario = record.Environment == EInvoiceEnvironment.Production
            ? null
            : FbrPayload.ScenarioFor(settings?.Activity, invoice.Pakistan?.SaleType, buyer);
        var json = FbrPayload.For(data, invoice, note, scenario);
        return new EInvoiceFile
        {
            Content = Encoding.UTF8.GetBytes(json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })),
            FileName = FileName(document.Number) + ".json",
            Format = EInvoiceFormat.FbrDigitalInvoice,
            MediaType = "application/json"
        };
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => new FbrRoute(context);

    /// <summary>The invoice a document was built from, and the note when it is one.</summary>
    internal static (Invoice? Invoice, CorrectionNote? Note) Find(CompanyData data, EInvoiceDocument document)
    {
        if (Sources.TryGetValue(document, out var source))
            return (source.Item1, source.Item2);
        if (CorrectionNotes.All(data).FirstOrDefault(n => n.Number == document.Number) is { } note)
            return (data.GetInvoice(note.InvoiceId), note);
        return (data.Invoices.LastOrDefault(i => i.InvoiceNumber == document.Number), null);
    }

    private static string FileName(string number)
    {
        var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return safe.Length == 0 ? "invoice" : safe;
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name, int? line = null) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name, LineIndex = line }
    };

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string InvoiceMissing = "Argo couldn't find the invoice this document was made from.";
    public const string InvoiceMissingStep = "Close the window and issue the invoice again.";
    public const string NtnMissing = "Your NTN is missing, or isn't 7 digits (13 for an individual's CNIC).";
    public const string NtnStep = "In Settings, E-invoicing, enter the NTN IRIS shows for your business.";
    public const string NameMissing = "Your name as FBR registers it is missing.";
    public const string NameStep = "In Settings, E-invoicing, enter the business name exactly as your registration shows it.";
    public const string ProvinceMissing = "The province you are registered in is missing.";
    public const string ProvinceStep = "In Settings, E-invoicing, choose the province of your sales tax registration.";
    public const string AddressMissing = "Your business address is missing, and FBR asks for it on every invoice.";
    public const string AddressStep = "In Settings, Company, enter your business address.";
    public const string TokenMissing = "The security token for posting to FBR is missing.";
    public const string TokenStep = "In Settings, E-invoicing, paste the token IRIS shows under Digital Invoicing, API Integration, then press Test connection.";
    public const string BuyerMissing = "The invoice has no buyer, or the buyer has no name.";
    public const string BuyerStep = "Choose the customer, and give them the name their registration shows.";
    public const string OwnNumberStep = "Check the customer's NTN: it is your own.";
    public const string ExtrasNotTaken = "FBR takes discounts only on lines, and no charges outside them.";
    public const string ExtrasStep = "Put the discount on the lines, and add delivery or other charges as lines of their own.";
    public const string ReducedRateMissing = "Goods at a reduced rate need the rate, below 18%.";
    public const string ReducedRateStep = "Enter the reduced rate the schedule or S.R.O. sets for the goods.";
    public const string SroStep = "Enter the schedule or S.R.O. and the item's serial number in it, as IRIS lists them for the goods.";
    public const string HsCodeWrong = "A line's HS code is missing, or isn't in FBR's form of four digits, a point and four digits.";
    public const string HsCodeStep = "Open the product and enter its HS code from the Pakistan Customs Tariff, such as 5208.5200.";
    public const string UnitMissing = "A line has no unit for FBR.";
    public const string UnitStep = "Open the product and choose the unit FBR lists for its HS code, such as Meter or KG.";
    public const string RetailStep = "Open the product and enter the retail price printed on it.";
    public const string TaxDiffers = "The tax on the invoice doesn't match what FBR will be told for this sale type and buyer.";
    public const string TaxStep = "Give the lines the tax code that matches: sales tax 18% for a registered buyer, with further tax 4% for an unregistered one, or Exempt or Zero-rated for those sale types.";
    public const string DateInFuture = "FBR doesn't take an invoice dated after today.";
    public const string DateStep = "Check the date, then post again.";
    public const string ReferenceStep = "Post the original invoice to FBR first. The note then cites the number FBR gave it.";
    public const string NoteEmpty = "The note takes nothing off the invoice.";
    public const string NoteEmptyStep = "Lower a quantity or price on the note.";
    public const string RemarksStep = "Pick the reason FBR records, or write the remarks that explain the note.";
}
