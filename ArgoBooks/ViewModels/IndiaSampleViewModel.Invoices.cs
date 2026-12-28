using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;

namespace ArgoBooks.ViewModels;

/// <summary>One invoice in the E-way bills window: goods that need an e-way bill before they leave.</summary>
public sealed partial class IndiaEwayBillRow : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private string _vehicle = "";

    [ObservableProperty]
    private string _ewayBill = "";

    public required string Invoice { get; init; }

    public required string DateText { get; init; }

    public required string Customer { get; init; }

    public required string GoodsValue { get; init; }

    public required string To { get; init; }

    public required string Km { get; init; }

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }

    /// <summary>True until the e-way bill number is typed back, which is when the vehicle and number are still boxes.</summary>
    public bool NeedsOne { get; init; }
}

/// <summary>An Indian document the sample shop prints, rendered by the app's own invoice renderer.</summary>
public enum IndiaSampleDocument
{
    TaxInvoice,
    InterStateInvoice,
    ThreeCopies,
    BillOfSupply,
    ExportInvoice,
    ReverseChargeInvoice,
    CreditNote,
    DebitNote,
    SelfInvoice,
    PaymentVoucher,
    EwayBillInvoice
}

public partial class IndiaSampleViewModel
{
    #region Invoices: S7 to S12

    partial void FillInvoices()
    {
        FillEwayBills();
    }

    #endregion

    #region Sample documents

    /// <summary>Kothari Developers' December invoice: 20 office chairs and their installation, ₹1,62,840.</summary>
    public static IReadOnlyList<IndiaSampleLine> KothariInvoiceLines { get; } = new List<IndiaSampleLine>
    {
        new("Office chair, high back", "9401", 20, "NOS", 6_400m, 18m),
        new("Fitting and installation", "9987", 1, null, 10_000m, 18m),
    };

    public static DateTime KothariInvoiceDate { get; } = new(2026, 12, 8);

    public static decimal KothariInvoiceTotal { get; } = 1_62_840m;

    /// <summary>Goa Coastal Resorts' invoice, inter-state, so IGST: ₹1,03,000 of goods, ₹1,21,540 in all.</summary>
    public static IReadOnlyList<IndiaSampleLine> GoaInvoiceLines { get; } = new List<IndiaSampleLine>
    {
        new("Teak dining table, 6-seater", "9403", 2, "NOS", 38_000m, 18m),
        new("Bar stool, sheesham", "9401", 6, "NOS", 4_500m, 18m),
    };

    public static string GoaInvoice { get; } = "INV/26-27/0445";

    public static DateTime GoaInvoiceDate { get; } = new(2026, 12, 23);

    public static decimal GoaInvoiceTotal { get; } = 1_21_540m;

    /// <summary>Ravi Menon's invoice to Bengaluru, the one sale in GSTR-1 table 5: ₹1,20,000 taxable, ₹21,600 IGST.</summary>
    public static IReadOnlyList<IndiaSampleLine> RaviInvoiceLines { get; } = new List<IndiaSampleLine>
    {
        new("Teak dining table, 6-seater", "9403", 2, "NOS", 38_000m, 18m),
        new("Office chair, high back", "9401", 6, "NOS", 6_400m, 18m),
        new("Fitting and installation", "9987", 1, null, 5_600m, 18m),
    };

    public static string RaviInvoice { get; } = "INV/26-27/0451";

    public static DateTime RaviInvoiceDate { get; } = new(2026, 12, 26);

    /// <summary>The credit note's lines: 2 of the 20 chairs returned, and ₹5,200 off the installation.</summary>
    public static IReadOnlyList<IndiaSampleLine> CreditNoteLines { get; } = new List<IndiaSampleLine>
    {
        new("Office chair, high back", "9401", 2, "NOS", 6_400m, 18m),
        new("Fitting and installation", "9987", 1, null, 5_200m, 18m),
    };

    public static DateTime CreditNoteDate { get; } = new(2026, 12, 22);

    public static decimal CreditNoteTotal { get; } = 21_240m;

    /// <summary>A January debit note to Goa Coastal Resorts: 8 bar stools went out on an invoice that billed 6.</summary>
    public static string DebitNote { get; } = "DN/26-27/0001";

    public static DateTime DebitNoteDate { get; } = new(2027, 1, 12);

    public static IReadOnlyList<IndiaSampleLine> DebitNoteLines { get; } = new List<IndiaSampleLine>
    {
        new("Bar stool, sheesham", "9401", 2, "NOS", 4_500m, 18m),
    };

    public static decimal DebitNoteTotal { get; } = 10_620m;

    /// <summary>A January export to Dubai under the shop's LUT, billed in dollars.</summary>
    public static string ExportInvoice { get; } = "INV/26-27/0470";

    public static DateTime ExportInvoiceDate { get; } = new(2027, 1, 12);

    public static IReadOnlyList<IndiaSampleLine> ExportInvoiceLines { get; } = new List<IndiaSampleLine>
    {
        new("Teak dining table, 6-seater", "9403", 20, "NOS", 500m, 0m),
        new("Bar stool, sheesham", "9401", 50, "NOS", 50m, 0m),
    };

    public static decimal ExportRupeeRate { get; } = 85.40m;

    public static string LutNumber { get; } = "AD2703260012345";

    public static string SelfInvoice { get; } = "SI/26-27/0010";

    public static string PaymentVoucher { get; } = "PV/26-27/0010";

    public static DateTime RentDate { get; } = new(2026, 12, 1);

    public static decimal Rent { get; } = 45_000m;

    private static readonly Dictionary<string, (string Street, string Place)> Addresses = new()
    {
        ["Café Mocha Hospitality LLP"] = ("14 Lane 5, Koregaon Park", "Pune|411001"),
        ["Kothari Developers LLP"] = ("Kothari House, Baner Road", "Pune|411045"),
        ["Goa Coastal Resorts Pvt Ltd"] = ("Candolim Beach Road, Candolim", "Bardez|403515"),
        ["Ravi Menon"] = ("No. 42, 8th Cross, Indiranagar", "Bengaluru|560038"),
        ["Suresh Bhosale"] = ("Flat 7, Shivneri Apartments, Karve Road", "Pune|411038"),
    };

    /// <summary>One of the shop's documents as the app's invoice renderer makes it, or as the editor's paper shows it.</summary>
    public string DocumentHtml(IndiaSampleDocument document, bool editable = false)
    {
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        template.LogoBase64 = Convert.ToBase64String(SampleLogo.Value);
        template.SignatureBase64 = Convert.ToBase64String(SampleSignature.Value);
        template.PaymentInstructions = $"{BankName}\nA/c {BankAccount}\nIFSC {Ifsc}";
        // A buyer abroad pays by international transfer, which needs the bank's SWIFT code.
        if (document == IndiaSampleDocument.ExportInvoice) template.PaymentInstructions += "\nSWIFT HDFCINBB";
        var data = new CompanyData
        {
            Settings = new CompanySettings
            {
                Company = new CompanyInfo
                {
                    Name = CompanyName,
                    Address = AddressLines[0],
                    City = City,
                    PostalCode = "411004",
                    ProvinceState = State.IsoCode,
                    Country = "India",
                    Email = "deshmukhhome@gmail.com",
                    Phone = "+91 98220 41876",
                },
            },
        };

        var cafe = CustomerNamed("Café Mocha Hospitality LLP");
        var (invoice, india) = document switch
        {
            IndiaSampleDocument.TaxInvoice => Sale(SampleInvoice, SampleInvoiceDate, SampleInvoiceDue, cafe, SampleInvoiceLines),
            IndiaSampleDocument.InterStateInvoice => Change(Sale(GoaInvoice, GoaInvoiceDate, GoaInvoiceDate.AddDays(30), CustomerNamed("Goa Coastal Resorts Pvt Ltd"), GoaInvoiceLines),
                d => d with { EwayBillNumber = "1412 1188 0412", VehicleNumber = "MH12CD7788" }),
            IndiaSampleDocument.ThreeCopies => Change(Sale(CreditedInvoice, KothariInvoiceDate, KothariInvoiceDate.AddDays(30), CustomerNamed("Kothari Developers LLP"), KothariInvoiceLines),
                d => d with { EwayBillNumber = "1412 0987 6543", VehicleNumber = "MH12AB4521" }),
            IndiaSampleDocument.BillOfSupply => Change(Sale(SampleInvoice, SampleInvoiceDate, SampleInvoiceDue, cafe, SampleInvoiceLines),
                d => d with { Kind = IndiaDocumentKind.BillOfSupply, IsComposition = true }),
            IndiaSampleDocument.ReverseChargeInvoice => Change(Sale(SampleInvoice, SampleInvoiceDate, SampleInvoiceDue, cafe, SampleInvoiceLines),
                d => d with { ReverseCharge = true }),
            IndiaSampleDocument.EwayBillInvoice => Sale(RaviInvoice, RaviInvoiceDate, RaviInvoiceDate.AddDays(15), CustomerNamed("Ravi Menon"), RaviInvoiceLines),
            IndiaSampleDocument.ExportInvoice => Export(),
            IndiaSampleDocument.CreditNote => Note(CreditNote, CreditNoteDate, CustomerNamed("Kothari Developers LLP"), CreditNoteLines, CreditedInvoice, KothariInvoiceDate,
                IndiaDocumentKind.CreditNote, "Goods returned", [20m, null]),
            IndiaSampleDocument.DebitNote => Note(DebitNote, DebitNoteDate, CustomerNamed("Goa Coastal Resorts Pvt Ltd"), DebitNoteLines, GoaInvoice, GoaInvoiceDate,
                IndiaDocumentKind.DebitNote, "Mistake on the invoice", [null]),
            IndiaSampleDocument.SelfInvoice => Purchase(SelfInvoice, IndiaDocumentKind.SelfInvoice),
            _ => Purchase(PaymentVoucher, IndiaDocumentKind.PaymentVoucher),
        };

        if (document == IndiaSampleDocument.ThreeCopies)
            template.CopyLabel = IndiaCopyLabel.ThreeCopies;
        var party = invoice.CustomerId;
        data.Customers.Add(PartyFor(party));
        return new InvoiceHtmlRenderer().RenderInvoice(invoice, template, data, invoice.OriginalCurrency == "INR" ? "₹" : "$", editable, india: india);
    }

    private static (Invoice Invoice, IndiaInvoiceDetails India) Change((Invoice Invoice, IndiaInvoiceDetails India) document,
        Func<IndiaInvoiceDetails, IndiaInvoiceDetails> change) => (document.Invoice, change(document.India));

    private static IndiaSampleCustomer CustomerNamed(string name) => Customers.First(c => c.Name == name);

    private static Customer PartyFor(string name)
    {
        if (name == "Harbourline Interiors LLC")
        {
            return new Customer
            {
                Id = name,
                Name = name,
                Address = new Address { Street = "Office 1204, Bay Square Building 9, Business Bay", City = "Dubai", Country = "United Arab Emirates" },
            };
        }

        var (street, place) = Addresses[name];
        var parts = place.Split('|');
        var state = name == "Suresh Bhosale" ? State : CustomerNamed(name).State;
        return new Customer
        {
            Id = name,
            Name = name,
            Address = new Address { Street = street, City = parts[0], ZipCode = parts[1], State = state.Name, Country = "India" },
        };
    }

    private static List<LineItem> Items(IEnumerable<IndiaSampleLine> lines) =>
        lines.Select(l => new LineItem { Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Rate, Unit = l.Unit ?? "" }).ToList();

    private static Invoice Bill(string number, DateTime date, DateTime due, string party, IReadOnlyList<IndiaSampleLine> lines, decimal total, string currency = "INR")
    {
        var items = Items(lines);
        var subtotal = items.Sum(i => i.Subtotal);
        return new Invoice
        {
            Id = number,
            InvoiceNumber = number,
            CustomerId = party,
            IssueDate = date,
            DueDate = due,
            LineItems = items,
            Subtotal = subtotal,
            TaxAmount = total - subtotal,
            Total = total,
            Balance = total,
            OriginalCurrency = currency,
            Notes = "Thank you for your business!",
        };
    }

    private static (Invoice Invoice, IndiaInvoiceDetails India) Sale(string number, DateTime date, DateTime due, IndiaSampleCustomer customer, IReadOnlyList<IndiaSampleLine> lines)
    {
        var total = lines.Sum(l => l.Amount);
        return (Bill(number, date, due, customer.Name, lines, total), new IndiaInvoiceDetails
        {
            Gstin = Gstin,
            State = State,
            PartyGstin = customer.Gstin,
            PartyState = customer.State,
            PlaceOfSupply = customer.State,
            Lines = lines.Select(l => new IndiaLineDetails(l.Hsn, l.Unit, l.GstRate)).ToList(),
            UpiId = UpiId,
        });
    }

    private static (Invoice Invoice, IndiaInvoiceDetails India) Export()
    {
        const string party = "Harbourline Interiors LLC";
        var total = ExportInvoiceLines.Sum(l => l.Taxable);
        return (Bill(ExportInvoice, ExportInvoiceDate, ExportInvoiceDate.AddDays(30), party, ExportInvoiceLines, total, "USD"), new IndiaInvoiceDetails
        {
            Gstin = Gstin,
            State = State,
            PlaceOfSupply = GstStates.ByCode(GstStates.OtherCountryCode)!,
            Lines = ExportInvoiceLines.Select(l => new IndiaLineDetails(l.Hsn, l.Unit, 0m)).ToList(),
            LutNumber = LutNumber,
            PortCode = "INNSA1",
            RupeeRate = ExportRupeeRate,
        });
    }

    private static (Invoice Invoice, IndiaInvoiceDetails India) Note(string number, DateTime date, IndiaSampleCustomer customer, IReadOnlyList<IndiaSampleLine> lines,
        string original, DateTime originalDate, IndiaDocumentKind kind, string reason, decimal?[] left)
    {
        var total = lines.Sum(l => l.Amount);
        var invoice = Bill(number, date, date, customer.Name, lines, total);
        if (kind == IndiaDocumentKind.CreditNote)
            invoice.Balance = 0;
        return (invoice, new IndiaInvoiceDetails
        {
            Kind = kind,
            Gstin = Gstin,
            State = State,
            PartyGstin = customer.Gstin,
            PartyState = customer.State,
            PlaceOfSupply = customer.State,
            Lines = lines.Select((l, i) => new IndiaLineDetails(l.Hsn, l.Unit, l.GstRate, AmountOnly: l.Unit == null, QuantityLeft: left[i])).ToList(),
            UpiId = UpiId,
            OriginalNumber = original,
            OriginalDate = originalDate,
            Reason = reason,
        });
    }

    private static (Invoice Invoice, IndiaInvoiceDetails India) Purchase(string number, IndiaDocumentKind kind)
    {
        var lines = new List<IndiaSampleLine> { new("Shop rent, December 2026", "9972", 1, null, Rent, 18m) };
        var invoice = Bill(number, RentDate, RentDate, "Suresh Bhosale", lines, Rent);
        invoice.Balance = 0;
        invoice.AmountPaid = Rent;
        return (invoice, new IndiaInvoiceDetails
        {
            Kind = kind,
            Gstin = Gstin,
            State = State,
            PartyPan = Suppliers.First(s => s.Name == "Suresh Bhosale").Pan,
            PartyState = State,
            PlaceOfSupply = State,
            ReverseCharge = true,
            Lines = [new IndiaLineDetails("9972", null, 18m)],
            OriginalNumber = kind == IndiaDocumentKind.PaymentVoucher ? SelfInvoice : null,
            PaymentMethod = kind == IndiaDocumentKind.PaymentVoucher ? "Bank transfer (NEFT)" : null,
        });
    }

    // The shop's logo and the owner's signature are drawn rather than shipped as files, since they exist only for these screens.
    private static readonly Lazy<byte[]> SampleLogo = new(() => Draw(160, 160, canvas =>
    {
        using var plate = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(0, 0, 160, 160), 30, 30, plate);
        using var font = new SKFont(SKTypeface.FromFamilyName("Georgia", SKFontStyle.Bold), 76);
        using var ink = new SKPaint { Color = SKColor.Parse("#9A5B2E"), IsAntialias = true };
        canvas.DrawText("DH", 80, 106, SKTextAlign.Center, font, ink);
        using var rule = new SKPaint { Color = SKColor.Parse("#9A5B2E"), IsAntialias = true, StrokeWidth = 5 };
        canvas.DrawLine(40, 124, 120, 124, rule);
    }));

    private static readonly Lazy<byte[]> SampleSignature = new(() => Draw(420, 120, canvas =>
    {
        using var font = new SKFont(SKTypeface.FromFamilyName("Segoe Script"), 52);
        using var ink = new SKPaint { Color = SKColor.Parse("#1E3A8A"), IsAntialias = true };
        canvas.Skew(-0.12f, 0);
        canvas.DrawText("A. Deshmukh", 222, 82, SKTextAlign.Center, font, ink);
    }));

    private static byte[] Draw(int width, int height, Action<SKCanvas> draw)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        draw(surface.Canvas);
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    #endregion

    #region S7 Invoice editor

    public IReadOnlyList<string> DocumentKinds { get; } = ["Tax invoice".Translate(), "Bill of supply".Translate()];

    [ObservableProperty]
    private string _documentKind = "Tax invoice".Translate();

    public IReadOnlyList<string> PlacesOfSupply { get; } =
        GstStates.States.Select(s => s.Label).Append("Outside India (export)".Translate()).ToList();

    [ObservableProperty]
    private string _placeOfSupply = State.Label;

    [ObservableProperty]
    private string _placeOfSupplyNote = "Same state as you: CGST and SGST".Translate();

    [ObservableProperty]
    private bool _customerPaysGst;

    [ObservableProperty]
    private bool _needsEwayBill;

    [ObservableProperty]
    private string _transportNote = "No e-way bill needed: goods are {0}, under {1}.".TranslateFormat(RupeesWhole(39_412m), RupeesWhole(50_000m));

    [ObservableProperty]
    private string _vehicleNumber = "";

    [ObservableProperty]
    private string _distanceKm = "";

    [ObservableProperty]
    private string _transporter = "";

    [ObservableProperty]
    private string _transportDocument = "";

    [ObservableProperty]
    private string _ewayBillNumber = "";

    [ObservableProperty]
    private string _ewayValidUntil = "";

    /// <summary>The editor's paper for the invoice being shown.</summary>
    public IndiaSampleDocument EditorDocument { get; private set; } = IndiaSampleDocument.TaxInvoice;

    /// <summary>Shows Ravi Menon's invoice to Bengaluru instead, whose goods need an e-way bill.</summary>
    public void ShowEwayBillInvoice()
    {
        EditorDocument = IndiaSampleDocument.EwayBillInvoice;
        PlaceOfSupply = CustomerNamed("Ravi Menon").State.Label;
        PlaceOfSupplyNote = "Another state: IGST".Translate();
        NeedsEwayBill = true;
        DistanceKm = "840";
        EwayValidUntil = DocumentDate(RaviInvoiceDate.AddDays(5));
    }

    #endregion

    #region S9 Credit and debit notes

    [ObservableProperty]
    private bool _isDebitNote;

    public string NoteTitle => IsDebitNote ? "New Debit Note".Translate() : "New Credit Note".Translate();

    public string NoteOriginalNumber => IsDebitNote ? GoaInvoice : CreditedInvoice;

    public string NoteOriginalDate => DocumentDate(IsDebitNote ? GoaInvoiceDate : KothariInvoiceDate);

    public string NoteOriginalParty =>
        IsDebitNote ? $"Goa Coastal Resorts Pvt Ltd · {Rupees(GoaInvoiceTotal)}" : $"Kothari Developers LLP · {Rupees(KothariInvoiceTotal)}";

    public IReadOnlyList<string> NoteReasons => IsDebitNote
        ? ["Price increased after the sale".Translate(), "Mistake on the invoice".Translate(), "Other".Translate()]
        : ["Goods returned".Translate(), "Price reduced after the sale".Translate(), "Mistake on the invoice".Translate(),
           "Service not given as agreed".Translate(), "Other".Translate()];

    [ObservableProperty]
    private string _noteReason = "Goods returned".Translate();

    [ObservableProperty]
    private bool _putBackInStock = true;

    public DateTimeOffset NoteDate => IsDebitNote ? DebitNoteDate : CreditNoteDate;

    public string NoteEffect => IsDebitNote
        ? "This raises what {0} owes from {1} to {2}.".TranslateFormat("Goa Coastal Resorts Pvt Ltd", Rupees(GoaInvoiceTotal), Rupees(GoaInvoiceTotal + DebitNoteTotal))
        : "This reduces what {0} owes from {1} to {2}.".TranslateFormat("Kothari Developers LLP", Rupees(KothariInvoiceTotal), Rupees(KothariInvoiceTotal - CreditNoteTotal));

    public IndiaSampleDocument NoteDocument => IsDebitNote ? IndiaSampleDocument.DebitNote : IndiaSampleDocument.CreditNote;

    /// <summary>Shows the debit note to Goa Coastal Resorts instead of the credit note to Kothari Developers.</summary>
    public void ShowDebitNote()
    {
        IsDebitNote = true;
        NoteReason = "Mistake on the invoice".Translate();
        PutBackInStock = false;
        OnPropertyChanged(string.Empty);
    }

    #endregion

    #region S10 Reverse-charge purchase

    public string ReverseChargeIntro => "You pay the GST on this purchase, not {0}.".TranslateFormat("Suresh Bhosale");

    public string ReverseChargeSupply => "Rent of a shop or office · SAC {0}".TranslateFormat("9972");

    public string RentTaxableText => Amount(Rent);

    public string RentCgstText => Amount(Rent * 0.09m);

    public string RentSgstText => Amount(Rent * 0.09m);

    public string ReverseChargeDocuments => "Self-invoice {0} · Payment voucher {1}".TranslateFormat(SelfInvoice, PaymentVoucher);

    #endregion

    #region S11 Share on WhatsApp

    [ObservableProperty]
    private bool _isWhatsAppOpen;

    [ObservableProperty]
    private string _whatsAppNumber = CustomerNamed("Café Mocha Hospitality LLP").Mobile!;

    [ObservableProperty]
    private string _whatsAppMessage =
        $"Hello Café Mocha Hospitality LLP,\nInvoice {SampleInvoice} for {Rupees(SampleInvoiceTotal)} is due on {DocumentDate(SampleInvoiceDue)}.\n"
        + $"Pay by UPI to {UpiId} or online here:\nhttps://argorobots.com/invoice/9c4e7a1b2d3f6a8e0b5c7d9f1a2e4b6c8d0f2a4c6e8b1d3f\n\nThank you,\n{CompanyName}";

    [RelayCommand]
    private void CloseWhatsApp() => IsWhatsAppOpen = false;

    #endregion

    #region S12 E-way bills

    [ObservableProperty]
    private bool _isEwayBillsOpen;

    public IReadOnlyList<string> EwayBillMonths { get; } = ["January 2027", "December 2026", "November 2026"];

    [ObservableProperty]
    private string _ewayBillMonth = "December 2026";

    public ObservableCollection<IndiaEwayBillRow> EwayBills { get; } = [];

    public string EwayBillsDownloadText =>
        "Download file for {0} invoice".TranslateFormat(EwayBills.Count(r => r.IsSelected));

    [RelayCommand]
    private void CloseEwayBills() => IsEwayBillsOpen = false;

    private void FillEwayBills()
    {
        string Valid(DateTime date) => "Valid till {0}".TranslateFormat(date.ToString("dd-MM", System.Globalization.CultureInfo.InvariantCulture));

        EwayBills.Add(new IndiaEwayBillRow
        {
            Invoice = CreditedInvoice, DateText = DocumentDate(KothariInvoiceDate), Customer = "Kothari Developers LLP",
            GoodsValue = Amount(1_51_040m), To = "Maharashtra", Km = "12", Vehicle = "MH12AB4521", EwayBill = "1412 0987 6543",
            Status = Valid(KothariInvoiceDate.AddDays(1)), Tone = IndiaTone.Good,
        });
        EwayBills.Add(new IndiaEwayBillRow
        {
            Invoice = GoaInvoice, DateText = DocumentDate(GoaInvoiceDate), Customer = "Goa Coastal Resorts Pvt Ltd",
            GoodsValue = Amount(1_21_540m), To = "Goa", Km = "450", Vehicle = "MH12CD7788", EwayBill = "1412 1188 0412",
            Status = Valid(GoaInvoiceDate.AddDays(3)), Tone = IndiaTone.Good,
        });
        EwayBills.Add(new IndiaEwayBillRow
        {
            Invoice = RaviInvoice, DateText = DocumentDate(RaviInvoiceDate), Customer = "Ravi Menon",
            GoodsValue = Amount(1_34_992m), To = "Karnataka", Km = "840", IsSelected = true, NeedsOne = true,
            Status = "Needs one".Translate(), Tone = IndiaTone.Warning,
        });
    }

    #endregion
}
