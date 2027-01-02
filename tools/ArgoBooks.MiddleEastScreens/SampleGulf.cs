using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Integrations;

namespace ArgoBooks.MiddleEastScreens;

internal enum SampleBusiness
{
    /// <summary>Nasaem Al Diriyah Perfumes Est., a VAT-registered perfume shop in Riyadh that also sells on Salla.</summary>
    Riyadh,
    /// <summary>Marsa Byte IT Services L.L.C, an IT services firm in Business Bay, Dubai, sending e-invoices ahead of its July 2027 date.</summary>
    Dubai
}

/// <summary>
/// The design's two businesses, with every figure the screens show. Amounts add up line by line and VAT numbers have the
/// right shape, but every name, address and number is made up.
/// </summary>
internal static class SampleGulf
{
    /// <summary>Tuesday 26 January 2027, two weeks after the Riyadh shop connected its counter computer to ZATCA.</summary>
    public static readonly DateTime RiyadhNow = new(2027, 1, 26, 10, 42, 0);

    /// <summary>Wednesday 27 January 2027, when the Dubai firm has sent e-invoices through A-Cube for three weeks.</summary>
    public static readonly DateTime DubaiNow = new(2027, 1, 27, 11, 5, 0);

    public const string ShopName = "Nasaem Al Diriyah Perfumes Est.";
    public const string ShopNameArabic = "مؤسسة نسائم الدرعية للعطور";
    public const string ShopVat = "310482765900003";
    public const string UnitName = "Shop counter PC";
    private const string Serial = "1-Argo Books|2-2.0.28|3-6f1c2a94-5b7e-4d08-9a3c-e27b41d5f086";

    public const string MuroojId = "CUS-SA-01";
    public const string RawabiId = "CUS-SA-02";
    public const string ClearedInvoiceId = "NSM-2027-0046";
    public const string ReportedInvoiceId = "NSM-2027-0045";
    public const string RejectedInvoiceId = "NSM-2027-0048";
    public const string WaitingInvoiceId = "NSM-2027-0050";
    public const string CreditedInvoiceId = "NSM-2027-0042";
    public const string CreditNoteNumber = "NSM-CN-2027-0004";

    public const string DhafraId = "CUS-AE-01";
    public const string SaffronId = "CUS-AE-02";
    public const string DeliveredInvoiceId = "MB-2027-0013";
    public const string ReportedOnlyInvoiceId = "MB-2027-0009";
    public const string DraftInvoiceId = "MB-2027-0014";

    private const string SaudiStandard = "SA:standard";
    private const string UaeStandard = "AE:standard";
    private const string UaeExport = "AE:export";

    public static void Apply(CompanyData data, SampleBusiness business)
    {
        data.Customers.Clear();
        data.Invoices.Clear();
        data.Payments.RemoveAll(p => !string.IsNullOrEmpty(p.InvoiceId));
        data.Products.RemoveAll(p => p.Id.StartsWith("PRD-SA", StringComparison.Ordinal) || p.Id.StartsWith("PRD-AE", StringComparison.Ordinal));
        data.Revenues.Clear();
        data.CorrectionNotes = [];
        data.IncomingEInvoices = [];
        data.EInvoiceOutbox = [];
        data.Settings.Integrations.Salla = new SallaIntegrationSettings();
        var prefix = business == SampleBusiness.Riyadh ? "NSM" : "MB";
        data.Settings.DocumentSeries = new DocumentSeriesSettings
        {
            Series =
            [
                new DocumentSeries { Kind = DocumentKind.Invoice, Pattern = prefix + "-{YYYY}-{0000}", Last = { [2027] = business == SampleBusiness.Riyadh ? 51 : 15 } },
                new DocumentSeries { Kind = DocumentKind.CorrectiveInvoice, Pattern = prefix + "-CN-{YYYY}-{0000}", Last = { [2027] = business == SampleBusiness.Riyadh ? 4 : 0 } }
            ]
        };
        if (business == SampleBusiness.Riyadh)
            ApplyRiyadh(data);
        else
            ApplyDubai(data);
        foreach (var template in data.InvoiceTemplates)
            template.ShowLogo = false;
        for (var i = 0; i < data.Customers.Count; i++)
            data.Customers[i].CreatedAt = new DateTime(2025, 3, 2).AddDays(i * 31);
        data.InvalidateLookupCaches();
    }

    // Riyadh -------------------------------------------------------------------------------------------------------------------

    private static void ApplyRiyadh(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = ShopName;
        company.BusinessType = Core.Models.CompanyInfo.SoleProprietorship;
        company.Country = "Saudi Arabia";
        company.ProvinceState = null;
        company.City = "Riyadh";
        company.Address = "Anas Ibn Malik Road";
        company.PostalCode = "13315";
        company.Email = "orders@nasaem-diriyah.sa";
        company.Phone = "+966 11 456 2870";
        company.SalesTaxRegistrations = [Registration("REG-SA", "SA", "sa-zatca", ShopVat, SalesTaxFrequency.Quarterly)];
        company.EInvoicing = new CompanyEInvoiceIdentity
        {
            LegalRegistrationId = "1010734582", NameArabic = ShopNameArabic, BuildingNumber = "7421", AdditionalNumber = "3188",
            District = "Al Sahafah", Iban = "SA9280000482765900012345"
        };

        data.Settings.EInvoicing = new EInvoicingSettings
        {
            SaudiArabia = ConnectedUnit(),
            Credentials = new EInvoiceCredentials { ZatcaPrivateKey = "MHQCAQEEIBm5e0Jq2x7v", ZatcaSecret = "Vk3tQ9pL2wXy8Rz4Nc6Hd1Mf" }
        };

        AddShopProducts(data);
        data.Customers.AddRange(ShopCustomers());
        data.Customers.Single(c => c.Id == MuroojId).Phone = "+966 112184400";
        var invoices = ShopInvoices();
        data.Invoices.AddRange(invoices);
        data.Payments.AddRange(ShopPayments(invoices));
        data.Revenues.AddRange(SallaRevenue(data));
        var unit = data.Settings.EInvoicing.SaudiArabia!;
        var last = invoices.Where(i => i.EInvoice?.Zatca != null).MaxBy(i => i.EInvoice!.Zatca!.Counter)!;
        unit.Counter = last.EInvoice!.Zatca!.Counter;
        unit.LastHash = last.EInvoice.Zatca.Hash;
    }

    /// <summary>The counter computer's unit as it stands on the screens' day: connected on 12 January with a production certificate.</summary>
    public static SaudiEInvoiceSettings ConnectedUnit() => new()
    {
        Enabled = true, StartDate = new DateTime(2027, 1, 12), Environment = EInvoiceEnvironment.Production,
        UnitName = UnitName, BranchName = "Al Sahafah showroom", Industry = "Perfume and incense retail",
        UnitSerial = Serial,
        InvoiceTypes = ZatcaInvoiceTypes.Both, ComplianceRequestId = "1234567890123",
        Checks = Enum.GetValues<ZatcaCheckDocument>().Select(d => new ZatcaComplianceCheck { Document = d, Passed = true, At = new DateTime(2027, 1, 12, 9, 34, 0) }).ToList(),
        CertificateIssuedAt = new DateTime(2027, 1, 12, 9, 35, 0), CertificateValidUntil = new DateTime(2032, 1, 11),
        Certificate = "MIID3jCCA4SgAwIBAgITEQAAOAPF90Ajs",
        ConnectBy = new DateTime(2027, 2, 1), LastConnectedAt = new DateTime(2027, 1, 12, 9, 35, 0), LastAcceptedAt = new DateTime(2027, 1, 25, 17, 45, 6)
    };

    /// <summary>The shop as it was before 12 January: the unit named and the date it must connect by, with nothing signed yet.</summary>
    public static void BeforeConnecting(CompanyData data)
    {
        data.Settings.EInvoicing!.SaudiArabia = new SaudiEInvoiceSettings
        {
            Enabled = false, Environment = EInvoiceEnvironment.Production, UnitName = UnitName, UnitSerial = Serial, BranchName = "Al Sahafah showroom",
            Industry = "Perfume and incense retail", InvoiceTypes = ZatcaInvoiceTypes.Both, ConnectBy = new DateTime(2027, 2, 1)
        };
        data.Settings.EInvoicing.Credentials = new EInvoiceCredentials();
        foreach (var invoice in data.Invoices)
            invoice.EInvoice = null;
    }

    private static TaxRegistration Registration(string id, string country, string agency, string number, SalesTaxFrequency frequency) => new()
    {
        Id = id, Country = country, AgencyId = agency, IsHome = true, Number = number, FilingMethodId = "regular", Frequency = frequency
    };

    private static void AddShopProducts(CompanyData data)
    {
        var category = data.Categories.FirstOrDefault(c => c.Type == CategoryType.Revenue)?.Id;
        Product Item(string id, string name, string arabic, decimal net, string type = "Product") => new()
        {
            Id = id, Name = name, NameArabic = arabic, ItemType = type, UnitPrice = net, TaxRate = 15m, CategoryId = category
        };
        data.Products.AddRange(
        [
            Item("PRD-SA-01", "Oud Al Diriyah, eau de parfum 100 ml", "عود الدرعية، ماء عطر 100 مل", 300m),
            Item("PRD-SA-02", "Musk Al Tahara 50 ml", "مسك الطهارة 50 مل", 80m),
            Item("PRD-SA-03", "Nasaem bakhoor, 12 pieces", "بخور نسائم، 12 قطعة", 60m),
            Item("PRD-SA-04", "Hotel amenity perfume 30 ml", "عطر ضيافة للفنادق 30 مل", 18m),
            Item("PRD-SA-05", "Ramadan gift box", "صندوق هدايا رمضان", 160m),
            Item("PRD-SA-06", "Taif rose oil 12 ml", "دهن الورد الطائفي 12 مل", 200m),
            Item("PRD-SA-07", "Engraving and gift wrapping", "نقش وتغليف الهدايا", 15m, "Service")
        ]);
    }

    private static Customer SaudiBusiness(string id, string person, string company, string arabic, string vat, string cr, string building,
        string street, string district, string postCode, string additional, string email) => new()
    {
        Id = id, Name = person, CompanyName = company, Email = email, TaxNumber = vat,
        Address = new Address { Street = street, City = "Riyadh", ZipCode = postCode, Country = "Saudi Arabia" },
        EInvoicing = new CustomerEInvoiceDetails
        {
            IsConsumer = false, LegalId = cr, SaudiIdScheme = "CRN", NameArabic = arabic, BuildingNumber = building, District = district,
            AdditionalNumber = additional
        }
    };

    private static Customer Shopper(string id, string name, string district) => new()
    {
        Id = id, Name = name, Email = $"{name.ToLowerInvariant().Replace(' ', '.')}@example.sa",
        Address = new Address { Street = district, City = "Riyadh", Country = "Saudi Arabia" },
        EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true }
    };

    private static List<Customer> ShopCustomers() =>
    [
        SaudiBusiness(MuroojId, "Reem Al Mutairi", "Al Murooj Hospitality Co.", "شركة المروج للضيافة", "300915237400003", "1010458213",
            "2846", "King Fahd Road", "Al Olaya", "12214", "7190", "purchasing@almurooj-hotels.sa"),
        SaudiBusiness(RawabiId, "Khalid Al Shammari", "Rawabi Events Co.", "شركة روابي للفعاليات", "311204587600003", "1010612947",
            "", "Prince Turki Bin Abdulaziz Al Awwal Road", "Al Malqa", "13521", "6402", "accounts@rawabi-events.sa"),
        SaudiBusiness("CUS-SA-03", "Hessa Al Dosari", "Lamasat Beauty Salon", "صالون لمسات للتجميل", "302781946500003", "1010893360",
            "3315", "Tahlia Street", "Al Sulimaniyah", "12244", "8842", "hello@lamasat-salon.sa"),
        Shopper("CUS-SA-04", "Noura Al Qahtani", "Al Yasmin"),
        Shopper("CUS-SA-05", "Faisal Al Harbi", "Al Nakheel"),
        Shopper("CUS-SA-06", "Sara Al Otaibi", "Hittin"),
        Shopper("CUS-SA-07", "Abdullah Al Dossari", "Al Aqiq"),
        Shopper("CUS-SA-08", "Huda Al Shehri", "Al Rabie"),
        new Customer { Id = "CUS-SA-09", Name = "Walk-in customer", Address = new Address { City = "Riyadh", Country = "Saudi Arabia" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true } }
    ];

    private sealed record Line(string Product, string Description, decimal Quantity, decimal Price);

    private static Line Oud(decimal q) => new("PRD-SA-01", "Oud Al Diriyah, eau de parfum 100 ml", q, 300m);
    private static Line Musk(decimal q) => new("PRD-SA-02", "Musk Al Tahara 50 ml", q, 80m);
    private static Line Bakhoor(decimal q) => new("PRD-SA-03", "Nasaem bakhoor, 12 pieces", q, 60m);
    private static Line Amenity(decimal q) => new("PRD-SA-04", "Hotel amenity perfume 30 ml", q, 18m);
    private static Line GiftBox(decimal q) => new("PRD-SA-05", "Ramadan gift box", q, 160m);
    private static Line RoseOil(decimal q) => new("PRD-SA-06", "Taif rose oil 12 ml", q, 200m);
    private static Line Wrapping(decimal q) => new("PRD-SA-07", "Engraving and gift wrapping", q, 15m);

    private static Invoice Invoice(string number, string customerId, DateTime issued, int dueDays, string currency, decimal rate, string code,
        string agency, string part, params Line[] lines)
    {
        var items = lines.Select(l => new LineItem
        {
            Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Price, TaxCodeId = code, TaxRate = rate / 100m, ProductId = l.Product
        }).ToList();
        var subtotal = items.Sum(l => l.Subtotal);
        var tax = items.Sum(l => l.TaxAmount);
        var parts = rate > 0
            ? new List<RecordedTaxPart> { new() { AgencyId = agency, PartId = part, Name = "VAT", Percent = rate, Taxable = subtotal, Amount = tax } }
            : [];
        var usd = currency == "SAR" ? 0.2666m : 0.2723m;
        return new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued.Date, DueDate = issued.Date.AddDays(dueDays), SupplyDate = issued.Date,
            LineItems = items, Subtotal = subtotal, TaxAmount = tax, TaxParts = parts, Total = subtotal + tax, Balance = subtotal + tax,
            Status = InvoiceStatus.Sent, OriginalCurrency = currency, TotalUSD = Math.Round((subtotal + tax) * usd, 2),
            CreatedAt = issued, UpdatedAt = issued,
            Series = new SeriesNumber { Kind = DocumentKind.Invoice, Year = issued.Year, Number = int.Parse(number[^4..], CultureInfo.InvariantCulture) }
        };
    }

    private static Invoice Shop(string number, string customerId, DateTime issued, int dueDays, params Line[] lines) =>
        Invoice(number, customerId, issued, dueDays, "SAR", 15m, SaudiStandard, "sa-zatca", "sa-vat", lines);

    private static string Base64Hash(string seed) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));

    private static byte[] Bytes(string seed, int length)
    {
        var result = new List<byte>();
        var block = Encoding.UTF8.GetBytes(seed);
        while (result.Count < length)
        {
            block = SHA256.HashData(block);
            result.AddRange(block);
        }
        return [.. result.Take(length)];
    }

    public static string Uuid(string seed) => new Guid(MD5.HashData(Encoding.UTF8.GetBytes(seed))).ToString();

    /// <summary>Signs the invoice into the unit's chain: its counter, its hash, the one before it, and the QR code the printed copy carries.</summary>
    private static string Zatca(Invoice invoice, ZatcaFlow flow, long counter, string previous, EInvoiceStatus status, DateTime issuedAt, DateTime? decidedAt)
    {
        var hash = Base64Hash("zatca|" + invoice.InvoiceNumber);
        var utc = DateTime.SpecifyKind(issuedAt.AddHours(-3), DateTimeKind.Utc);
        var qr = ZatcaQr.Payload(ShopNameArabic, ShopVat, utc, invoice.Total, invoice.TaxAmount, hash, Bytes("signature|" + invoice.InvoiceNumber, 71),
            Bytes("unit public key", 88), flow == ZatcaFlow.Reporting ? Bytes("zatca stamp|" + invoice.InvoiceNumber, 72) : null);
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.SaudiArabia, Format = EInvoiceFormat.ZatcaUbl, Route = EInvoiceRouteKind.Direct, Environment = EInvoiceEnvironment.Production,
            Status = status, IssuedAt = issuedAt, SentAt = status == EInvoiceStatus.WaitingToSend ? null : issuedAt.AddSeconds(2), DecidedAt = decidedAt,
            FileName = $"{ShopVat}_{issuedAt:yyyyMMdd'T'HHmmss}_{invoice.InvoiceNumber}.xml",
            // ZATCA puts the QR code on a tax invoice when it clears it, so a rejected one has none.
            Ids = new EInvoiceIdentifiers { Uuid = Uuid(invoice.InvoiceNumber), QrUrl = flow == ZatcaFlow.Clearance && status == EInvoiceStatus.Rejected ? null : qr },
            Zatca = new ZatcaTrack
            {
                Flow = flow, Counter = counter, Hash = hash, PreviousHash = previous, Unit = UnitName, IssuedAt = issuedAt,
                ReportBy = flow == ZatcaFlow.Reporting && status == EInvoiceStatus.WaitingToSend ? issuedAt + ZatcaFacts.ReportWithin : null
            }
        };
        record.Log(issuedAt, "Signed on " + UnitName);
        if (decidedAt is { } at)
        {
            if (status == EInvoiceStatus.Rejected)
                record.Log(at, "Rejected by ZATCA", EInvoiceHistoryState.Failed);
            else
                record.Log(at, flow == ZatcaFlow.Clearance ? "Cleared by ZATCA" : "Reported to ZATCA");
        }
        else
            record.Log(issuedAt, "Waiting to report to ZATCA", EInvoiceHistoryState.Waiting);
        invoice.EInvoice = record;
        if (flow == ZatcaFlow.Reporting)
            invoice.Status = InvoiceStatus.Paid;
        return hash;
    }

    private static List<Invoice> ShopInvoices()
    {
        var huda = Shop("NSM-2027-0041", "CUS-SA-08", new DateTime(2027, 1, 17, 11, 5, 0), 0, GiftBox(1));
        var murooj1 = Shop(CreditedInvoiceId, MuroojId, new DateTime(2027, 1, 18, 9, 40, 0), 30, Amenity(300));
        var abdullah = Shop("NSM-2027-0043", "CUS-SA-07", new DateTime(2027, 1, 19, 16, 20, 0), 0, Oud(1));
        var lamasat = Shop("NSM-2027-0044", "CUS-SA-03", new DateTime(2027, 1, 20, 12, 10, 0), 30, Bakhoor(10), Musk(10));
        var noura = Shop(ReportedInvoiceId, "CUS-SA-04", new DateTime(2027, 1, 21, 18, 30, 0), 0, Oud(1), Musk(2));
        var murooj2 = Shop(ClearedInvoiceId, MuroojId, new DateTime(2027, 1, 24, 10, 15, 0), 30, Amenity(240), GiftBox(20), Wrapping(20));
        var faisal = Shop("NSM-2027-0047", "CUS-SA-05", new DateTime(2027, 1, 24, 19, 5, 0), 0, RoseOil(1), Bakhoor(1));
        var rawabi = Shop(RejectedInvoiceId, RawabiId, new DateTime(2027, 1, 25, 11, 30, 0), 30, GiftBox(50), Wrapping(50));
        var walkIn = Shop("NSM-2027-0049", "CUS-SA-09", new DateTime(2027, 1, 25, 17, 45, 0), 0, Musk(1), Bakhoor(1));
        var sara = Shop(WaitingInvoiceId, "CUS-SA-06", new DateTime(2027, 1, 26, 9, 55, 0), 0, Oud(2));
        var walkIn2 = Shop("NSM-2027-0051", "CUS-SA-09", new DateTime(2027, 1, 26, 10, 20, 0), 0, RoseOil(1), Wrapping(1));

        var previous = Base64Hash("zatca|NSM-2027-0040");
        long counter = 28;
        string Sign(Invoice invoice, ZatcaFlow flow, EInvoiceStatus status, int decidedAfterSeconds = 4)
        {
            var issued = invoice.CreatedAt;
            var decided = status == EInvoiceStatus.WaitingToSend ? (DateTime?)null : issued.AddSeconds(decidedAfterSeconds);
            previous = Zatca(invoice, flow, ++counter, previous, status, issued, decided);
            return previous;
        }
        Sign(huda, ZatcaFlow.Reporting, EInvoiceStatus.Accepted, 52);
        Sign(murooj1, ZatcaFlow.Clearance, EInvoiceStatus.Accepted);
        Sign(abdullah, ZatcaFlow.Reporting, EInvoiceStatus.Accepted, 47);
        Sign(lamasat, ZatcaFlow.Clearance, EInvoiceStatus.Accepted, 5);
        Sign(noura, ZatcaFlow.Reporting, EInvoiceStatus.Accepted, 61);
        Sign(murooj2, ZatcaFlow.Clearance, EInvoiceStatus.Accepted, 8);
        Sign(faisal, ZatcaFlow.Reporting, EInvoiceStatus.Accepted, 38);
        Sign(rawabi, ZatcaFlow.Clearance, EInvoiceStatus.Rejected, 4);
        // The credit note for Al Murooj's returned bottles was signed between these two, so it holds a place in the chain.
        counter++;
        previous = Base64Hash("zatca|" + CreditNoteNumber);
        Sign(walkIn, ZatcaFlow.Reporting, EInvoiceStatus.Accepted, 44);
        Sign(sara, ZatcaFlow.Reporting, EInvoiceStatus.WaitingToSend);
        Sign(walkIn2, ZatcaFlow.Reporting, EInvoiceStatus.WaitingToSend);

        murooj2.EInvoiceDetails = new InvoiceEInvoiceDetails { OrderReference = "PO-MH-2027-0118" };
        rawabi.EInvoice!.Problems =
        [
            new EInvoiceProblem
            {
                Source = EInvoiceProblemSource.TaxSystem, Code = "BR-KSA-63",
                SystemText = "If the buyer country code is SA, the buyer postal address must contain the street name, building number, postal code, city and district.",
                Meaning = "Rawabi Events Co.'s address has no building number. A tax invoice to a Saudi business carries its full national address.",
                WhatToDo =
                [
                    "Add the building number in the customer window. It is the 4-digit number on their national address.",
                    "Then choose Fix and send again."
                ],
                Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Customer, Name = nameof(CustomerEInvoiceDetails.BuildingNumber) }
            }
        ];
        return [huda, murooj1, abdullah, lamasat, noura, murooj2, faisal, rawabi, walkIn, sara, walkIn2];
    }

    private static IEnumerable<Payment> ShopPayments(List<Invoice> invoices)
    {
        var paid = invoices.Where(i => i.Status == InvoiceStatus.Paid).ToList();
        var murooj = invoices.Single(i => i.Id == CreditedInvoiceId);
        murooj.Status = InvoiceStatus.Paid;
        murooj.AmountPaid = murooj.Total;
        murooj.Balance = 0;
        foreach (var invoice in paid)
        {
            invoice.AmountPaid = invoice.Total;
            invoice.Balance = 0;
        }
        return paid.Select(i => Payment(i, i.IssueDate, i.CustomerId == "CUS-SA-09" ? PaymentMethod.Cash : PaymentMethod.DebitCard))
            .Append(Payment(murooj, new DateTime(2027, 1, 24), PaymentMethod.BankTransfer));
    }

    private static Payment Payment(Invoice invoice, DateTime day, PaymentMethod method) => new()
    {
        Id = "PAY-" + invoice.Id, InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Date = day, Amount = invoice.Total, PaymentMethod = method,
        OriginalCurrency = invoice.OriginalCurrency, AmountUSD = invoice.TotalUSD, CreatedAt = day.AddHours(18)
    };

    /// <summary>The credit note for 40 amenity bottles Al Murooj sent back from NSM-2027-0042, as ZATCA cleared it on 25 January.</summary>
    public static CorrectionNote AmenityCreditNote(CompanyData data)
    {
        var original = data.Invoices.Single(i => i.Id == CreditedInvoiceId);
        var issued = new DateTime(2027, 1, 25, 15, 10, 0);
        var note = new CorrectionNote
        {
            Id = CreditNoteNumber, Number = CreditNoteNumber, Kind = DocumentKind.CreditNote, Date = issued.Date, InvoiceId = original.Id,
            CustomerId = original.CustomerId, Status = CorrectionNoteStatus.Issued, Correction = CorrectionKind.CreditPart, ReasonCode = "returned",
            ReasonText = "40 bottles sent back unopened",
            Lines = [new CorrectionNoteLine { LineIndex = 0, Description = "Hotel amenity perfume 30 ml", ProductId = "PRD-SA-04", GstRate = 15m, TaxCodeId = SaudiStandard, Quantity = 40, Taxable = 720m }],
            Taxable = 720m, Tax = 108m, Total = 828m,
            TaxParts = [new RecordedTaxPart { AgencyId = "sa-zatca", PartId = "sa-vat", Name = "VAT", Percent = 15m, Taxable = 720m, Amount = 108m }]
        };
        var utc = DateTime.SpecifyKind(issued.AddHours(-3), DateTimeKind.Utc);
        var hash = Base64Hash("zatca|" + note.Number);
        note.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.SaudiArabia, Format = EInvoiceFormat.ZatcaUbl, Route = EInvoiceRouteKind.Direct, Status = EInvoiceStatus.Accepted,
            IssuedAt = issued, DecidedAt = issued.AddSeconds(6),
            Ids = new EInvoiceIdentifiers
            {
                Uuid = Uuid(note.Number),
                QrUrl = ZatcaQr.Payload(ShopNameArabic, ShopVat, utc, note.Total, note.Tax, hash, Bytes("signature|" + note.Number, 71), Bytes("unit public key", 88), null)
            },
            Zatca = new ZatcaTrack
            {
                Flow = ZatcaFlow.Clearance, TypeCode = "381", Counter = 37, Hash = hash, PreviousHash = Base64Hash("zatca|" + RejectedInvoiceId), Unit = UnitName,
                IssuedAt = issued, Reason = "returned"
            }
        };
        return note;
    }

    /// <summary>What Salla has waiting since the sync on Tuesday evening: fourteen orders and a refund, in halalas.</summary>
    public static SallaPendingPage SallaWaiting()
    {
        SallaOrder Order(string id, int day, int hour, string name, string city, string method, string? scheme, long items, long shipping, params SallaLine[] lines)
        {
            var total = (items + shipping) * 100;
            return new SallaOrder(id, id, new DateTime(2027, 1, day, hour, 12, 0).ToString("s", CultureInfo.InvariantCulture), "SAR", name, city, method, scheme,
                items * 100, shipping * 100, 0, total * 3 / 23, total, "SI-" + id, Uuid("salla|" + id), lines);
        }
        SallaLine L(string name, int quantity, long price) => new(name, null, quantity, price * 100);
        return new SallaPendingPage(
        [
            Order("218507", 20, 9, "Lama Al Ghamdi", "Jeddah", "mada", null, 345, 23, L("Oud Al Diriyah 100 ml", 1, 345)),
            Order("218519", 20, 14, "Turki Al Subaie", "Riyadh", "apple_pay", "mada", 184, 23, L("Musk Al Tahara 50 ml", 2, 92)),
            Order("218524", 21, 11, "Maha Al Zahrani", "Dammam", "credit_card", null, 552, 0, L("Ramadan gift box", 3, 184)),
            Order("218538", 21, 20, "Yousef Al Anazi", "Riyadh", "tabby", null, 230, 23, L("Taif rose oil 12 ml", 1, 230)),
            Order("218546", 22, 10, "Reema Al Juhani", "Medina", "stc_pay", null, 138, 23, L("Nasaem bakhoor", 2, 69)),
            Order("218553", 22, 17, "Saad Al Rashidi", "Riyadh", "mada", null, 437, 0, L("Oud Al Diriyah 100 ml", 1, 345), L("Musk Al Tahara 50 ml", 1, 92)),
            Order("218561", 23, 12, "Amal Al Maliki", "Abha", "apple_pay", "credit", 184, 23, L("Ramadan gift box", 1, 184)),
            Order("218570", 23, 21, "Nawaf Al Otaibi", "Riyadh", "tamara", null, 690, 0, L("Oud Al Diriyah 100 ml", 2, 345)),
            Order("218584", 24, 9, "Ghada Al Harthi", "Taif", "mada", null, 276, 23, L("Musk Al Tahara 50 ml", 3, 92)),
            Order("218592", 24, 16, "Majed Al Qahtani", "Khobar", "credit_card", null, 299, 23, L("Taif rose oil 12 ml", 1, 230), L("Nasaem bakhoor", 1, 69)),
            Order("218605", 25, 10, "Dalal Al Shamrani", "Riyadh", "mada", null, 368, 0, L("Ramadan gift box", 2, 184)),
            Order("218611", 25, 19, "Bandar Al Mutlaq", "Buraidah", "cod", null, 69, 23, L("Nasaem bakhoor", 1, 69)),
            Order("218624", 26, 8, "Wafa Al Enezi", "Riyadh", "apple_pay", "mada", 345, 23, L("Oud Al Diriyah 100 ml", 1, 345)),
            Order("218630", 26, 9, "Rakan Al Sahli", "Jeddah", "mada", null, 161, 23, L("Musk Al Tahara 50 ml", 1, 92), L("Nasaem bakhoor", 1, 69))
        ],
        [
            new SallaRefund("R-5521", "218561", "218561", "2027-01-25T13:40:00", 18400, 2400, "SC-218561")
        ], new SallaCounts(14, 1), false, null);
    }

    /// <summary>The Salla orders brought in at the last sync, as the Revenue page lists them, each with the shopper the sync added as a customer.</summary>
    private static List<Revenue> SallaRevenue(CompanyData data)
    {
        var number = 20;
        Revenue Sale(string order, int day, string shopper, string city, string product, decimal quantity, decimal itemsTotal, decimal shipping, PaymentMethod method)
        {
            var customer = new Customer
            {
                Id = $"CUS-SA-{number++}", Name = shopper, Address = new Address { City = city, Country = "Saudi Arabia" },
                Notes = "Added by the Salla sync", EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true }
            };
            data.Customers.Add(customer);
            var total = itemsTotal + shipping;
            var vat = total * 3m / 23m;
            var date = new DateTime(2027, 1, day, 20, 30, 0);
            return new Revenue
            {
                Id = "REV-SA-" + order, Date = date.Date, Description = $"Salla order {order}", CustomerId = customer.Id,
                LineItems =
                [
                    new LineItem
                    {
                        ProductId = product, Description = data.GetProduct(product)?.Name ?? string.Empty, Quantity = quantity, UnitPrice = itemsTotal / quantity,
                        TaxCodeId = SaudiStandard, TaxRate = 3m / 23m
                    }
                ],
                Quantity = quantity, UnitPrice = itemsTotal / quantity, Amount = itemsTotal, Subtotal = itemsTotal, ShippingCost = shipping, TaxRate = 15m, TaxAmount = vat,
                TaxCodeId = SaudiStandard, PricesIncludeTax = true, Total = total, ReferenceNumber = "SI-" + order, PaymentMethod = method,
                OriginalCurrency = "SAR", TotalUSD = Math.Round(total * 0.2666m, 2), ImportSource = "salla", Notes = "Imported from Salla",
                CreatedAt = date, UpdatedAt = date,
                TaxParts = [new RecordedTaxPart { AgencyId = "sa-zatca", PartId = "sa-vat", Name = "VAT", Percent = 15m, Taxable = total - vat, Amount = vat }]
            };
        }
        return
        [
            Sale("218402", 13, "Mishari Al Qahtani", "Riyadh", "PRD-SA-01", 1, 345m, 23m, PaymentMethod.DebitCard),
            Sale("218417", 14, "Jawaher Al Dosari", "Jeddah", "PRD-SA-02", 2, 184m, 23m, PaymentMethod.CreditCard),
            Sale("218433", 15, "Tariq Al Zahrani", "Dammam", "PRD-SA-05", 2, 368m, 0m, PaymentMethod.DebitCard),
            Sale("218451", 16, "Munira Al Shahrani", "Riyadh", "PRD-SA-06", 1, 230m, 23m, PaymentMethod.DebitCard),
            Sale("218466", 17, "Hamad Al Balawi", "Tabuk", "PRD-SA-01", 2, 690m, 0m, PaymentMethod.CreditCard),
            Sale("218480", 18, "Asma Al Ghamdi", "Mecca", "PRD-SA-03", 3, 207m, 23m, PaymentMethod.DebitCard),
            Sale("218495", 19, "Ziyad Al Harbi", "Riyadh", "PRD-SA-05", 1, 184m, 23m, PaymentMethod.DebitCard)
        ];
    }

    /// <summary>The store connected on 8 January and last synced on Tuesday evening.</summary>
    public static void ConnectSalla(CompanyData data) => data.Settings.Integrations.Salla = new SallaIntegrationSettings
    {
        Connected = true, StoreId = "1948207315", StoreName = "Nasaem Al Diriyah", StoreDomain = "salla.sa/nasaem-diriyah",
        ConnectionToken = "slc_4Qz8Nw2Vt6Rb1Kx9", CompanyUid = "c3f07d1e9a2b4c58", ImportFrom = new DateTime(2027, 1, 1),
        LastSyncTime = new DateTime(2027, 1, 19, 21, 10, 0), ImportedBatches = ["b_20270119"]
    };

    // Dubai --------------------------------------------------------------------------------------------------------------------

    private static void ApplyDubai(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = "Marsa Byte IT Services L.L.C";
        company.BusinessType = Core.Models.CompanyInfo.LimitedCompany;
        company.Country = "United Arab Emirates";
        company.ProvinceState = null;
        company.City = "Dubai";
        company.Address = "Office 1407, Bay Square Building 11, Business Bay, Dubai";
        company.PostalCode = null;
        company.Email = "accounts@marsabyte.ae";
        company.Phone = "+971 4 552 8190";
        company.SalesTaxRegistrations = [Registration("REG-AE", "AE", "ae-fta", "100384726500003", SalesTaxFrequency.Quarterly)];
        company.EInvoicing = new CompanyEInvoiceIdentity
        {
            LegalRegistrationId = "1184327", NameArabic = "مرسى بايت لخدمات تقنية المعلومات ش.ذ.م.م", Iban = "AE890260001015738492601"
        };

        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Uae = new UaeEInvoiceSettings
            {
                Enabled = true, StartDate = new DateTime(2027, 1, 4), Environment = EInvoiceEnvironment.Production, Provider = UaeProvider.ACube,
                AccountEmail = "accounts@marsabyte.ae", EntityStatus = UaeEntityStatus.Active, EntityId = "ent_ae_7Q2M9KX4",
                LegalNameEnglish = "Marsa Byte IT Services L.L.C", LegalNameArabic = "مرسى بايت لخدمات تقنية المعلومات ش.ذ.م.م",
                RegistrationType = UaeRegistrationType.TradeLicence, IssuingAuthority = "Dubai Economy and Tourism", Emirate = "DXB",
                Size = UaeBusinessSize.Under50Million, LastConnectedAt = new DateTime(2026, 12, 29, 14, 20, 0), LastAcceptedAt = new DateTime(2027, 1, 26, 9, 12, 0)
            },
            Credentials = new EInvoiceCredentials { UaeProviderPassword = "mb-acube-2027-Qw7x" }
        };

        data.Products.AddRange(
        [
            new Product { Id = "PRD-AE-01", Name = "Managed IT support, monthly", ItemType = "Service", UnitPrice = 4800m, TaxRate = 5m },
            new Product { Id = "PRD-AE-02", Name = "Microsoft 365 Business Standard, per user per month", ItemType = "Service", UnitPrice = 48m, TaxRate = 5m },
            new Product { Id = "PRD-AE-03", Name = "Cat6 network point, supplied and installed", ItemType = "Service", UnitPrice = 350m, TaxRate = 5m },
            new Product { Id = "PRD-AE-04", Name = "Lenovo ThinkPad E14 laptop", ItemType = "Product", UnitPrice = 3650m, TaxRate = 5m },
            new Product { Id = "PRD-AE-05", Name = "On-site engineer, per hour", ItemType = "Service", UnitPrice = 275m, TaxRate = 5m }
        ]);
        data.Customers.AddRange(FirmCustomers());
        data.Customers.Single(c => c.Id == DhafraId).Phone = "+971 25501834";
        data.Customers.Single(c => c.Id == SaffronId).Phone = "+971 43449021";
        var invoices = FirmInvoices();
        data.Invoices.AddRange(invoices);
        data.Payments.AddRange(invoices.Where(i => i.Status == InvoiceStatus.Paid).Select(i => Payment(i, i.IssueDate.AddDays(14), PaymentMethod.BankTransfer)));
    }

    private static Customer UaeBusiness(string id, string person, string company, string trn, string licence, string authority, string emirate,
        string street, string city, bool onNetwork, string email) => new()
    {
        Id = id, Name = person, CompanyName = company, Email = email, TaxNumber = trn,
        Address = new Address { Street = street, City = city, Country = "United Arab Emirates" },
        EInvoicing = new CustomerEInvoiceDetails
        {
            IsConsumer = false, LegalId = licence, UaeRegistrationType = UaeRegistrationType.TradeLicence, UaeIssuingAuthority = authority, Emirate = emirate,
            ElectronicAddressScheme = onNetwork ? null : UaeFacts.Scheme, ElectronicAddress = onNetwork ? null : UaeFacts.NotOnSystemId
        }
    };

    private static List<Customer> FirmCustomers() =>
    [
        UaeBusiness(DhafraId, "Omar Al Mansoori", "Al Dhafra Freight & Logistics L.L.C", "100217394800003", "CN-1049382",
            "Abu Dhabi ADDED", "AUH", "Plot 14, ICAD II, Mussafah", "Abu Dhabi", true, "ap@aldhafra-freight.ae"),
        UaeBusiness(SaffronId, "Priya Menon", "Saffron Lane Restaurants L.L.C", "100562918300003", "892451",
            "Dubai Economy and Tourism", "DXB", "Unit 3, Al Wasl Road, Jumeirah 1", "Dubai", false, "finance@saffronlane.ae"),
        new Customer
        {
            Id = "CUS-AE-03", Name = "Fahad Al Mutairi", CompanyName = "Najd Retail Company", Email = "it@najdretail.sa", TaxNumber = "310998877600003",
            Address = new Address { Street = "Olaya Street", City = "Riyadh", ZipCode = "12213", Country = "Saudi Arabia" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, ElectronicAddressScheme = UaeFacts.Scheme, ElectronicAddress = "9900000099" }
        },
        UaeBusiness("CUS-AE-04", "Dr. Leila Haddad", "Harbour Point Dental Clinic L.L.C", "100749203600003", "1021773",
            "Dubai Economy and Tourism", "DXB", "Marina Plaza, Dubai Marina", "Dubai", true, "admin@harbourpointdental.ae"),
        UaeBusiness("CUS-AE-05", "Samir Khoury", "Sharjah Prime Academy", "100638201500003", "751902",
            "Sharjah SEDD", "SHJ", "University City Road", "Sharjah", true, "accounts@sharjahprime.ae")
    ];

    private static Line Support(decimal price = 4800m) => new("PRD-AE-01", "Managed IT support, February 2027", 1, price);
    private static Line Microsoft(decimal q) => new("PRD-AE-02", "Microsoft 365 Business Standard, per user per month", q, 48m);
    private static Line Cabling(decimal q) => new("PRD-AE-03", "Cat6 network point, supplied and installed", q, 350m);
    private static Line Laptop(decimal q) => new("PRD-AE-04", "Lenovo ThinkPad E14 laptop", q, 3650m);
    private static Line Engineer(decimal q) => new("PRD-AE-05", "On-site engineer, per hour", q, 275m);

    private static Invoice Firm(string number, string customerId, DateTime issued, params Line[] lines) =>
        Invoice(number, customerId, issued, 30, "AED", 5m, UaeStandard, "ae-fta", "ae-vat", lines);

    private static void Sent(Invoice invoice, EInvoiceStatus status, string endpoint, string flags, UaeDelivery delivery, UaeReporting reporting,
        UaeBuyerResponse response = UaeBuyerResponse.None, int deliveredAfterMinutes = 1, int reportedAfterMinutes = 9, int? respondedAfterHours = null)
    {
        var sent = invoice.CreatedAt;
        var track = new UaeTrack
        {
            ProviderId = "ae_inv_" + Uuid("acube|" + invoice.InvoiceNumber)[..12].Replace("-", ""), BuyerEndpoint = endpoint, Flags = flags,
            Delivery = delivery, Reporting = reporting, BuyerResponse = response,
            DeliveredAt = delivery == UaeDelivery.Delivered ? sent.AddMinutes(deliveredAfterMinutes) : null,
            ReportedAt = reporting == UaeReporting.Accepted ? sent.AddMinutes(reportedAfterMinutes) : null,
            RespondedAt = respondedAfterHours is { } hours ? sent.AddHours(hours) : null
        };
        invoice.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.UnitedArabEmirates, Format = EInvoiceFormat.PintAe, Route = EInvoiceRouteKind.Provider, Environment = EInvoiceEnvironment.Production,
            Status = status, IssuedAt = sent, SentAt = status == EInvoiceStatus.WaitingToSend ? null : sent.AddSeconds(3),
            DecidedAt = track.DeliveredAt ?? track.ReportedAt, FileName = $"{invoice.InvoiceNumber}.xml",
            Ids = new EInvoiceIdentifiers { Uuid = Uuid(invoice.InvoiceNumber), ProviderName = "A-Cube" }, Uae = track
        };
        invoice.EInvoice.Log(sent.AddSeconds(3), "Sent to A-Cube");
        if (track.DeliveredAt is { } delivered)
            invoice.EInvoice.Log(delivered, "Delivered to the buyer's provider");
        if (track.ReportedAt is { } reported)
            invoice.EInvoice.Log(reported, "Reported to the Federal Tax Authority");
        if (track.RespondedAt is { } responded)
            invoice.EInvoice.Log(responded, "Accepted by the buyer");
    }

    private static List<Invoice> FirmInvoices()
    {
        var dhafra1 = Firm("MB-2027-0008", DhafraId, new DateTime(2027, 1, 5, 9, 20, 0), Support() with { Description = "Managed IT support, January 2027" });
        var saffron1 = Firm(ReportedOnlyInvoiceId, SaffronId, new DateTime(2027, 1, 6, 10, 0, 0), Support(3200m) with { Description = "Managed IT support, January 2027, two sites" });
        var harbour = Firm("MB-2027-0010", "CUS-AE-04", new DateTime(2027, 1, 11, 15, 30, 0), Laptop(3), Engineer(4));
        var najd = Invoice("MB-2027-0011", "CUS-AE-03", new DateTime(2027, 1, 14, 12, 0, 0), 30, "AED", 0m, UaeExport, "ae-fta", "ae-vat",
            new Line("PRD-AE-05", "Remote IT consulting, point-of-sale roll-out", 20, 275m));
        var academy = Firm("MB-2027-0012", "CUS-AE-05", new DateTime(2027, 1, 18, 13, 45, 0), Cabling(24), Microsoft(40));
        var dhafra2 = Firm(DeliveredInvoiceId, DhafraId, new DateTime(2027, 1, 25, 10, 10, 0), Cabling(16), Engineer(6));
        var dhafra3 = Firm(DraftInvoiceId, DhafraId, new DateTime(2027, 1, 27, 10, 50, 0), Support(), Microsoft(55), Laptop(1));
        var saffron2 = Firm("MB-2027-0015", SaffronId, new DateTime(2027, 1, 27, 10, 58, 0), Engineer(3));

        Sent(dhafra1, EInvoiceStatus.Accepted, "0235:1002173948", "00001000", UaeDelivery.Delivered, UaeReporting.Accepted, UaeBuyerResponse.Accepted, respondedAfterHours: 26);
        Sent(saffron1, EInvoiceStatus.Accepted, UaeFacts.NotOnSystem, "00001000", UaeDelivery.ReportedOnly, UaeReporting.Accepted, reportedAfterMinutes: 4);
        Sent(harbour, EInvoiceStatus.Accepted, "0235:1007492036", "00000000", UaeDelivery.Delivered, UaeReporting.Accepted, UaeBuyerResponse.Accepted, respondedAfterHours: 3);
        Sent(najd, EInvoiceStatus.Accepted, UaeFacts.ExportNotOnPeppol, "00000001", UaeDelivery.ReportedOnly, UaeReporting.Accepted, reportedAfterMinutes: 6);
        Sent(academy, EInvoiceStatus.Accepted, "0235:1006382015", "00000000", UaeDelivery.Delivered, UaeReporting.Accepted, reportedAfterMinutes: 5);
        Sent(dhafra2, EInvoiceStatus.Accepted, "0235:1002173948", "00000000", UaeDelivery.Delivered, UaeReporting.Accepted, UaeBuyerResponse.Accepted, respondedAfterHours: 23);
        Sent(saffron2, EInvoiceStatus.Sending, UaeFacts.NotOnSystem, "00000000", UaeDelivery.Waiting, UaeReporting.Waiting);
        dhafra3.Status = InvoiceStatus.Draft;
        dhafra3.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.UnitedArabEmirates, Format = EInvoiceFormat.PintAe, Route = EInvoiceRouteKind.Provider, Status = EInvoiceStatus.WaitingToSend,
            IssuedAt = dhafra3.CreatedAt, Ids = new EInvoiceIdentifiers { Uuid = Uuid(dhafra3.InvoiceNumber), ProviderName = "A-Cube" },
            Uae = new UaeTrack { BuyerEndpoint = "0235:1002173948", Flags = "00001000" }
        };
        dhafra3.EInvoiceDetails = new InvoiceEInvoiceDetails { OrderReference = "ADF-PO-55120", UaeTransactionFlags = "00001000" };
        dhafra2.EInvoiceDetails = new InvoiceEInvoiceDetails { OrderReference = "ADF-PO-55081" };

        foreach (var invoice in new[] { dhafra1, saffron1, harbour, najd })
            invoice.Status = InvoiceStatus.Paid;
        foreach (var invoice in new[] { dhafra1, saffron1, harbour, najd })
        {
            invoice.AmountPaid = invoice.Total;
            invoice.Balance = 0;
        }
        return [dhafra1, saffron1, harbour, najd, academy, dhafra2, dhafra3, saffron2];
    }
}
