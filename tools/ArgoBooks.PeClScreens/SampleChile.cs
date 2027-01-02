using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.PeClScreens;

/// <summary>
/// The software consultancy in Providencia on Wednesday 20 January 2027. Facturas are priced net with 19% IVA on top; the boleta's
/// price includes it. The RUTs pass the módulo 11 check, the timbres are real PDF417 of a made-up TED, and every name and number is made up.
/// </summary>
internal static class SampleChile
{
    public static readonly DateTime Today = SamplePeru.Today;

    public static readonly DateTime Now = Today.AddHours(16).AddMinutes(20);

    public const string Rut = "77482915-6";

    public const string AndesId = "CUS-CL-01";
    public const string MapochoId = "CUS-CL-02";
    public const string VinaId = "CUS-CL-03";
    public const string QuilicuraId = "CUS-CL-04";
    public const string PehuenId = "CUS-CL-05";
    public const string FuentesId = "CUS-CL-06";

    public const string Exempt = "FEX 12";
    public const string VinaAccepted = "FE 1236";
    public const string Claimed = "FE 1241";
    public const string Reparos = "FE 1244";
    public const string VinaLicence = "FE 1246";
    public const string Boleta = "BE 312";
    public const string Main = "FE 1248";
    public const string Draft = "DRAFT-CL-FE";

    public const string CertificatePassword = "Nodo-Austral-2026";

    private static byte[]? _certificate;
    private static readonly Dictionary<string, byte[]> Timbres = [];

    public static void Apply(CompanyData data)
    {
        SampleCommon.Clear(data);
        data.Settings.Localization.Currency = "CLP";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        InvoiceTemplateFactory.EnsureDefaults(data);
        Company(data);
        data.Products.Add(new Product { Id = "PRD-CL-01", Name = "Desarrollo de software", ItemType = "Service", TaxRate = 19m });
        data.Products.Add(new Product { Id = "PRD-CL-02", Name = "Soporte y mantención", ItemType = "Service", TaxRate = 19m });
        data.Products.Add(new Product { Id = "PRD-CL-03", Name = "Subarriendo de oficina", ItemType = "Service" });
        data.Products.Add(new Product { Id = "PRD-CL-04", Name = "Talleres", ItemType = "Service", TaxRate = 19m });
        data.Customers.AddRange(Customers());
        var invoices = Invoices(data);
        data.Invoices.AddRange(invoices);
        data.Payments.AddRange(Payments(invoices));
        foreach (var invoice in data.Invoices)
            InvoiceTotalsService.Recalculate(invoice, data.Payments);
        foreach (var template in data.InvoiceTemplates)
            template.ShowLogo = false;
        for (var i = 0; i < data.Customers.Count; i++)
            data.Customers[i].CreatedAt = new DateTime(2025, 10, 6).AddDays(i * 13);
        data.InvalidateLookupCaches();
    }

    private static void Company(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = "Nodo Austral Consultores";
        company.BusinessType = CompanyInfo.LimitedCompany;
        company.Country = "Chile";
        company.ProvinceState = "Región Metropolitana";
        company.City = "Santiago";
        company.Address = "Av. Nueva Providencia 2155, oficina 804";
        company.PostalCode = "7510000";
        company.Email = "facturacion@nodoaustral.cl";
        company.Phone = "+56 2 2946 3180";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-CL", Country = "CL", AgencyId = "cl-sii", IsHome = true, Number = Rut, FilingMethodId = "regular",
                Frequency = SalesTaxFrequency.Monthly
            }
        ];

        var (certificate, validTo) = Certificate();
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Chile = new ChileEInvoiceSettings
            {
                Enabled = true, StartDate = new DateTime(2026, 10, 1), Environment = EInvoiceEnvironment.Production,
                LegalName = "NODO AUSTRAL CONSULTORES SPA", Giro = "Consultoría informática y desarrollo de software",
                Actecos = ["620200", "620100"], Comuna = "Providencia", SiiUnit = "SANTIAGO ORIENTE", ResolutionNumber = 80,
                ResolutionDate = new DateTime(2014, 8, 22), SignerRut = "13567204-1", CertificateName = "Matías Andrés Ríos Cárcamo",
                CertificateValidTo = validTo, LastConnectedAt = new DateTime(2026, 10, 1, 10, 5, 0), LastAcceptedAt = Today.AddHours(10).AddMinutes(31),
                LowFolios = 20, Cafs = Cafs()
            },
            Credentials = new EInvoiceCredentials
            {
                SimpleApiKey = "4F2A-91C7-D3E8-5B60-7A1E", ChileCertificate = certificate, ChileCertificatePassword = CertificatePassword,
                ChileCafs = Cafs().ToDictionary(c => c.Key, c => Encoding.Latin1.GetBytes(CafXml(c.Type, c.From, c.To, c.AuthorisedOn)))
            }
        };
    }

    /// <summary>A certificate for the signer made for this run only, so the settings tab reads a real file with the signer's name and validity.</summary>
    private static (byte[] File, DateTime ValidTo) Certificate()
    {
        var validTo = new DateTime(2027, 11, 10);
        if (_certificate == null)
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=Matías Andrés Ríos Cárcamo, SERIALNUMBER=13567204-1, C=CL", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var made = request.CreateSelfSigned(new DateTimeOffset(new DateTime(2026, 11, 10, 12, 0, 0)), new DateTimeOffset(validTo.AddHours(12)));
            _certificate = made.Export(X509ContentType.Pfx, CertificatePassword);
        }
        return (_certificate, validTo);
    }

    private static List<ChileCaf> Cafs() =>
    [
        Caf(DteTypes.Factura, 1001, 1200, new DateTime(2026, 5, 12), 1201),
        Caf(DteTypes.Factura, 1201, 1400, new DateTime(2026, 10, 5), 1249),
        Caf(DteTypes.FacturaExenta, 1, 50, new DateTime(2026, 10, 5), 13),
        Caf(DteTypes.Boleta, 301, 400, new DateTime(2026, 9, 14), 313),
        Caf(DteTypes.CreditNote, 51, 100, new DateTime(2026, 7, 28), 58),
        Caf(DteTypes.DebitNote, 1, 20, new DateTime(2026, 10, 5), 4)
    ];

    private static ChileCaf Caf(int type, int from, int to, DateTime authorised, int next) => new()
    {
        Type = type, From = from, To = to, AuthorisedOn = authorised, NextFolio = next,
        FileName = $"FoliosSII{Rut.Replace("-", string.Empty, StringComparison.Ordinal)}{type}{from}{authorised:yyyyMMddHHmm}.xml"
    };

    private static string CafXml(int type, int from, int to, DateTime authorised) =>
        $"<AUTORIZACION><CAF version=\"1.0\"><DA><RE>{Rut}</RE><RS>NODO AUSTRAL CONSULTORES SPA</RS><TD>{type}</TD><RNG><D>{from}</D><H>{to}</H></RNG>" +
        $"<FA>{authorised:yyyy-MM-dd}</FA><RSAPK><M>{Bytes($"M{type}{from}", 64)}</M><E>Aw==</E></RSAPK><IDK>300</IDK></DA>" +
        $"<FRMA algoritmo=\"SHA1withRSA\">{Bytes($"FRMA{type}{from}", 64)}</FRMA></CAF></AUTORIZACION>";

    // Made-up key material of the right length, the same on every run so the timbres never change between renders.
    private static string Bytes(string seed, int length) => Convert.ToBase64String(SHA512.HashData(Encoding.UTF8.GetBytes(seed))[..length]);

    private static Customer Business(string id, string contact, string name, string rut, string giro, string street, string comuna, string city, string email, string phone) => new()
    {
        Id = id, Name = contact, CompanyName = name, TaxNumber = rut, Email = email, Phone = phone,
        Address = new Address { Street = street, City = city, State = "Región Metropolitana", Country = "Chile" },
        EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, ChileGiro = giro, ChileComuna = comuna }
    };

    private static List<Customer> Customers()
    {
        var customers = new List<Customer>
        {
            Business(AndesId, "Francisca Morales Díaz", "Constructora Los Andes Sur Limitada", "76215843-4", "Construcción de edificios",
                "Av. Apoquindo 4499, piso 9", "Las Condes", "Santiago", "pagos@losandessur.cl", "+56 2 2748 3150"),
            Business(MapochoId, "Rodrigo Saavedra Muñoz", "Comercial Mapocho SpA", "77904165-4", "Venta al por mayor de artículos de ferretería",
                "Av. Presidente Balmaceda 1398", "Santiago", "Santiago", "contabilidad@comercialmapocho.cl", "+56 2 2697 4410"),
            Business(VinaId, "Carolina Vergara Rojas", "Viña Cerro Alegre S.A.", "96873520-9", "Elaboración de vinos",
                "Camino Lo Orozco km 3", "Casablanca", "Casablanca", "facturas@vinacerroalegre.cl", "+56 32 274 1860"),
            Business(QuilicuraId, "Patricio Herrera Soto", "Transportes Quilicura Limitada", "78120455-2", "Transporte de carga por carretera",
                "Av. Lo Echevers 550", "Quilicura", "Santiago", "administracion@tquilicura.cl", "+56 2 2603 9275"),
            Business(PehuenId, "Daniela Pizarro Araya", "Estudio Jurídico Pehuén Limitada", "76094315-0", "Actividades jurídicas",
                "Av. Nueva Providencia 2155, oficina 806", "Providencia", "Santiago", "contacto@pehuenabogados.cl", "+56 2 2946 3322"),
            new()
            {
                Id = FuentesId, Name = "Ignacia Fuentes Bravo", Email = "ignacia.fuentes@correo.cl", Phone = "+56 9 8742 1563",
                Address = new Address { City = "Santiago", State = "Región Metropolitana", Country = "Chile" },
                EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true }
            }
        };
        customers[3].EInvoicing!.ChileComuna = "Quilicura";
        customers[2].Address.State = "Valparaíso";
        return customers;
    }

    private sealed record Line(string Description, decimal Quantity, decimal Price, string Product);

    private static List<Invoice> Invoices(CompanyData data)
    {
        var exempt = Dte(Exempt, DteTypes.FacturaExenta, 12, PehuenId, new DateTime(2027, 1, 2), 1,
            new Line("Subarriendo oficina 806 sin amoblar, enero 2027", 1, 650000m, "PRD-CL-03"));
        var vina = Dte(VinaAccepted, DteTypes.Factura, 1236, VinaId, new DateTime(2027, 1, 5), 2,
            new Line("Mantención sistema de inventario, diciembre 2026", 1, 950000m, "PRD-CL-02"));
        var claimed = Dte(Claimed, DteTypes.Factura, 1241, MapochoId, new DateTime(2027, 1, 8), 2,
            new Line("Levantamiento de procesos de bodega y despacho", 1, 1200000m, "PRD-CL-01"));
        var reparos = Dte(Reparos, DteTypes.Factura, 1244, QuilicuraId, new DateTime(2027, 1, 13), 2,
            new Line("Integración GPS de la flota con el ERP", 1, 1800000m, "PRD-CL-01"));
        var licence = Dte(VinaLicence, DteTypes.Factura, 1246, VinaId, new DateTime(2027, 1, 15), 2,
            new Line("Licencia anual módulo de trazabilidad de barricas", 1, 1500000m, "PRD-CL-01"));
        var boleta = Dte(Boleta, DteTypes.Boleta, 312, FuentesId, new DateTime(2027, 1, 17), 1,
            new Line("Taller de automatización con planillas, 17 de enero", 1, 45000m, "PRD-CL-04"));
        var main = Dte(Main, DteTypes.Factura, 1248, AndesId, Today, 2,
            new Line("Desarrollo módulo de cotizaciones, enero 2027", 1, 2850000m, "PRD-CL-01"),
            new Line("Soporte y mantención plataforma, enero 2027", 1, 480000m, "PRD-CL-02"));
        main.EInvoiceDetails!.Chile!.References = [new ChileReference { Type = "801", Folio = "OC-2027-0142", Date = new DateTime(2027, 1, 6) }];
        reparos.EInvoiceDetails!.Chile!.References = [new ChileReference { Type = "801", Folio = "4500018832", Date = new DateTime(2027, 1, 11) }];

        Accepted(data, exempt, new DateTime(2027, 1, 2, 9, 40, 0), "0231694127", ("ACD", new DateTime(2027, 1, 4, 12, 15, 0)));
        Accepted(data, vina, new DateTime(2027, 1, 5, 11, 2, 0), "0231721558", ("ACD", new DateTime(2027, 1, 7, 9, 30, 0)));
        Accepted(data, claimed, new DateTime(2027, 1, 8, 16, 18, 0), "0231758306", ("RCD", new DateTime(2027, 1, 14, 18, 2, 0)));
        Accepted(data, reparos, new DateTime(2027, 1, 13, 12, 47, 0), "0231802774");
        reparos.EInvoice!.Chile!.Answer = ChileSiiAnswer.AcceptedWithReparos;
        reparos.EInvoice.Chile.SiiText = "Reparo: la razón social del receptor no coincide con la registrada en el SII.";
        Accepted(data, licence, new DateTime(2027, 1, 15, 10, 12, 0), "0231829413", ("ERM", new DateTime(2027, 1, 18, 8, 55, 0)));
        Accepted(data, boleta, new DateTime(2027, 1, 17, 13, 5, 0), "0231851902");
        Accepted(data, main, Today.AddHours(10).AddMinutes(31), "0231884760");

        claimed.EInvoice!.Status = EInvoiceStatus.RejectedByCustomer;
        claimed.EInvoice.Problems =
        [
            new EInvoiceProblem
            {
                Source = EInvoiceProblemSource.Customer, Code = "RCD", SystemText = "Reclamo al contenido del documento",
                Meaning = "Comercial Mapocho claimed the factura's content in the SII's registry, so it can't use it for its IVA credit or pay it as it stands.",
                WhatToDo =
                [
                    "Ask the buyer what they dispute.",
                    "Cancel the factura with a nota de crédito that cites it, then issue a new one if the work is still owed."
                ]
            }
        ];
        claimed.EInvoice.Log(new DateTime(2027, 1, 14, 18, 2, 0), "Comercial Mapocho claimed the factura in the SII's registry (RCD)", EInvoiceHistoryState.Failed);

        foreach (var paid in new[] { exempt, vina, boleta })
            paid.Status = InvoiceStatus.Paid;
        return [exempt, vina, claimed, reparos, licence, boleta, main, DraftFor()];
    }

    private static Invoice Dte(string number, int type, int folio, string customerId, DateTime issued, int paymentForm, params Line[] lines)
    {
        var exempt = DteTypes.IsExempt(type);
        var boleta = DteTypes.IsBoleta(type);
        var gross = lines.Sum(l => l.Quantity * l.Price);
        var net = exempt ? gross : boleta ? Math.Round(gross / 1.19m, 0, MidpointRounding.AwayFromZero) : gross;
        var iva = exempt ? 0 : boleta ? gross - net : Math.Round(net * 0.19m, 0, MidpointRounding.AwayFromZero);
        var total = net + iva;
        return new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = paymentForm == 2 ? issued.AddDays(30) : issued,
            LineItems = lines.Select(l => new LineItem
            {
                Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Price, ProductId = l.Product,
                TaxCodeId = exempt ? "CL:exempt" : "CL:standard", TaxRate = exempt ? 0 : 19m
            }).ToList(),
            PricesIncludeTax = boleta, TaxRate = exempt ? 0 : 19m, Subtotal = net, TaxAmount = iva, Total = total, Balance = total,
            TaxParts = exempt ? [] : [new RecordedTaxPart { AgencyId = "cl-sii", PartId = "cl-iva", Name = "IVA", Percent = 19m, Taxable = net, Amount = iva }],
            Status = InvoiceStatus.Sent, OriginalCurrency = "CLP", TotalUSD = Math.Round(total * 0.00105m, 2),
            CreatedAt = issued.AddHours(10), UpdatedAt = issued.AddHours(10),
            EInvoiceDetails = new InvoiceEInvoiceDetails { Chile = new ChileInvoiceChoices { DteType = type, PaymentForm = paymentForm } },
            Series = new SeriesNumber { Kind = DocumentKind.Invoice, Year = issued.Year, Number = folio }
        };
    }

    /// <summary>A DTE SimpleAPI signed and the SII took, with its timbre and, where there is one, the buyer's answer in the registry.</summary>
    private static void Accepted(CompanyData data, Invoice invoice, DateTime received, string trackId, params (string Code, DateTime At)[] buyer)
    {
        var choices = invoice.EInvoiceDetails!.Chile!;
        var folio = invoice.Series!.Number;
        var customer = data.Customers.Single(c => c.Id == invoice.CustomerId);
        var track = new ChileTrack
        {
            DteType = choices.DteType, Folio = folio, TrackId = trackId, EnvioState = "EPR", Answer = ChileSiiAnswer.Accepted, SiiReceivedAt = received,
            BuyerEvents = buyer.Select(b => new ChileBuyerEvent { Code = b.Code, At = b.At, Rut = customer.TaxNumber }).ToList(),
            Timbre = Timbre(choices.DteType, folio, invoice.IssueDate, customer, invoice.Total, invoice.LineItems[0].Description, received.AddMinutes(-2))
        };
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Chile, Format = EInvoiceFormat.SiiDte, Route = EInvoiceRouteKind.Provider, Environment = EInvoiceEnvironment.Production,
            Status = EInvoiceStatus.Accepted, IssuedAt = received.AddMinutes(-2), SentAt = received.AddMinutes(-1), DecidedAt = received.AddMinutes(4),
            FileName = $"DTE_{choices.DteType}_{folio}.xml", Chile = track,
            Receipts = [new EInvoiceReceipt { At = received.AddMinutes(-1), Kind = "XML", FileName = $"DTE_{choices.DteType}_{folio}.xml", Content = Encoding.UTF8.GetBytes("<DTE/>") }]
        };
        record.Log(received.AddMinutes(-1), "Signed and sent to the SII through SimpleAPI");
        record.Log(received.AddMinutes(4), "The SII accepted the DTE");
        invoice.EInvoice = record;
    }

    /// <summary>The TED the timbre holds: the DTE's key figures, the CAF, and a signature, drawn as PDF417.</summary>
    public static byte[] Timbre(int type, int folio, DateTime issued, Customer? buyer, decimal total, string firstLine, DateTime stamped)
    {
        var key = $"{type}-{folio}";
        if (Timbres.TryGetValue(key, out var cached))
            return cached;
        var caf = Cafs().First(c => c.Type == type && folio >= c.From && folio <= c.To);
        string Cut(string text, int length) => text.Length <= length ? text : text[..length];
        var buyerName = buyer?.CompanyName ?? buyer?.Name ?? string.Empty;
        var ted = "<TED version=\"1.0\"><DD>" +
                  $"<RE>{Rut}</RE><TD>{type}</TD><F>{folio}</F><FE>{issued:yyyy-MM-dd}</FE>" +
                  $"<RR>{(string.IsNullOrEmpty(buyer?.TaxNumber) ? "66666666-6" : buyer.TaxNumber)}</RR><RSR>{Cut(buyerName.ToUpperInvariant(), 40)}</RSR>" +
                  $"<MNT>{total.ToString("0", CultureInfo.InvariantCulture)}</MNT><IT1>{Cut(firstLine, 40)}</IT1>" +
                  CafXml(caf.Type, caf.From, caf.To, caf.AuthorisedOn)[14..^15] +
                  $"<TSTED>{stamped:yyyy-MM-ddTHH:mm:ss}</TSTED></DD><FRMT algoritmo=\"SHA1withRSA\">{Bytes($"FRMT{key}", 64)}</FRMT></TED>";
        var png = SampleCommon.Pdf417(ted);
        Timbres[key] = png;
        return png;
    }

    private static IEnumerable<Payment> Payments(List<Invoice> invoices)
    {
        var paid = new Dictionary<string, (DateTime Day, PaymentMethod Method)>
        {
            [Exempt] = (new DateTime(2027, 1, 5), PaymentMethod.BankTransfer),
            [VinaAccepted] = (new DateTime(2027, 1, 18), PaymentMethod.BankTransfer),
            [Boleta] = (new DateTime(2027, 1, 17), PaymentMethod.DebitCard)
        };
        return invoices.Where(i => paid.ContainsKey(i.Id)).Select(i => new Payment
        {
            Id = "PAY-" + i.Id.Replace(' ', '-'), InvoiceId = i.Id, CustomerId = i.CustomerId, Date = paid[i.Id].Day, Amount = i.Total,
            PaymentMethod = paid[i.Id].Method, OriginalCurrency = "CLP", AmountUSD = i.TotalUSD, CreatedAt = paid[i.Id].Day.AddHours(17)
        });
    }

    /// <summary>January's maintenance for the winery, ready to send, citing its purchase order.</summary>
    private static Invoice DraftFor()
    {
        var draft = Dte(Draft, DteTypes.Factura, 1249, VinaId, Today, 2,
            new Line("Mantención sistema de inventario, enero 2027", 1, 950000m, "PRD-CL-02"));
        draft.InvoiceNumber = "FE 1249";
        draft.Status = InvoiceStatus.Draft;
        draft.Series = null;
        draft.EInvoiceDetails!.Chile!.References = [new ChileReference { Type = "801", Folio = "VCA-OC-0077", Date = new DateTime(2027, 1, 19) }];
        return draft;
    }

    /// <summary>NC 58, which cancels FE 1241 in full after Comercial Mapocho's claim, as it prints once the SII has accepted it.</summary>
    public static CorrectionNote CancelNote(CompanyData data)
    {
        var original = data.Invoices.Single(i => i.Id == Claimed);
        var customer = data.Customers.Single(c => c.Id == MapochoId);
        var line = original.LineItems[0];
        var note = new CorrectionNote
        {
            Id = "NC 58", Number = "NC 58", Kind = DocumentKind.CreditNote, Date = Today, InvoiceId = original.Id, CustomerId = original.CustomerId,
            Correction = CorrectionKind.CancelInFull, Status = CorrectionNoteStatus.Issued, NoteReasonCode = "1",
            ReasonText = "Reclamo del receptor: el levantamiento se postergó a marzo", Taxable = original.Subtotal, Tax = original.TaxAmount, Total = original.Total,
            Lines = [new CorrectionNoteLine { LineIndex = 0, Description = line.Description, ProductId = line.ProductId, TaxCodeId = line.TaxCodeId, Quantity = 1, Taxable = original.Subtotal }]
        };
        note.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Chile, Format = EInvoiceFormat.SiiDte, Route = EInvoiceRouteKind.Provider, Environment = EInvoiceEnvironment.Production,
            Status = EInvoiceStatus.Accepted,
            Chile = new ChileTrack
            {
                DteType = DteTypes.CreditNote, Folio = 58, Answer = ChileSiiAnswer.Accepted,
                Timbre = Timbre(DteTypes.CreditNote, 58, Today, customer, original.Total, line.Description, Today.AddHours(15).AddMinutes(48))
            }
        };
        return note;
    }
}
