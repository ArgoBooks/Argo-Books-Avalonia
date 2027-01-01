using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Peruvian;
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

internal enum SampleBusiness
{
    /// <summary>Cevichería Mar de Alcanfores, a restaurant in Miraflores under the MYPE rate for restaurants.</summary>
    Lima,
    /// <summary>Nodo Austral Consultores SpA, a software consultancy in Providencia.</summary>
    Santiago
}

/// <summary>
/// The restaurant in Miraflores on Wednesday 20 January 2027, with every figure the screens show. Prices include the 15% IGV of a
/// small restaurant in 2027 (12% IGV and 3% IPM), and every net value is the price divided by 1.15 to the céntimo. The RUCs pass
/// SUNAT's check digit, but every name, address and number is made up.
/// </summary>
internal static class SamplePeru
{
    public static readonly DateTime Today = new(2027, 1, 20);

    public static readonly DateTime Now = Today.AddHours(16).AddMinutes(20);

    public const string Ruc = "20607814539";

    public const string AndinaId = "CUS-PE-01";
    public const string CostaVerdeId = "CUS-PE-02";
    public const string PacificoId = "CUS-PE-03";
    public const string MirafloresNorteId = "CUS-PE-04";
    public const string ParedesId = "CUS-PE-05";
    public const string DinersId = "CUS-PE-06";

    public const string Rejected = "F001-475";
    public const string CostaVerde = "F001-478";
    public const string Observed = "F001-479";
    public const string Voided = "F001-481";
    public const string Accepted = "F001-482";
    public const string InSummary = "B001-3917";
    public const string BoletaDraft = "DRAFT-PE-B";
    public const string FacturaDraft = "DRAFT-PE-F";
    public const string CreditNote = "FC01-23";

    private const string Rate = "PE:mype-hospitality";
    private const decimal Percent = 15m;

    private sealed record Dish(string Name, decimal Price, string Product);

    private static readonly Dish Menu = new("Menú ejecutivo corporativo", 57.50m, "PRD-PE-01");
    private static readonly Dish Ceviche = new("Ceviche clásico", 46.00m, "PRD-PE-02");
    private static readonly Dish Arroz = new("Arroz con mariscos", 51.75m, "PRD-PE-03");
    private static readonly Dish Chicha = new("Chicha morada (jarra)", 23.00m, "PRD-PE-04");
    private static readonly Dish Suspiro = new("Suspiro a la limeña", 17.25m, "PRD-PE-05");
    private static readonly Dish Pisco = new("Pisco sour", 28.75m, "PRD-PE-06");

    public static void Apply(CompanyData data)
    {
        SampleCommon.Clear(data);
        data.Settings.Localization.Currency = "PEN";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        InvoiceTemplateFactory.EnsureDefaults(data);
        Company(data);
        Products(data);
        data.Customers.AddRange(Customers());
        var invoices = Invoices();
        data.Invoices.AddRange(invoices);
        data.Payments.AddRange(Payments(invoices));
        data.CorrectionNotes = [Note(invoices.Single(i => i.Id == CostaVerde))];
        foreach (var invoice in data.Invoices)
            InvoiceTotalsService.Recalculate(invoice, data.Payments);
        foreach (var template in data.InvoiceTemplates)
            template.ShowLogo = false;
        for (var i = 0; i < data.Customers.Count; i++)
            data.Customers[i].CreatedAt = new DateTime(2025, 11, 3).AddDays(i * 11);
        data.InvalidateLookupCaches();
    }

    private static void Company(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = "Cevichería Mar de Alcanfores";
        company.BusinessType = CompanyInfo.LimitedCompany;
        company.Country = "Peru";
        company.ProvinceState = "Lima";
        company.City = "Miraflores";
        company.Address = "Calle Alcanfores 455";
        company.PostalCode = "15074";
        company.Email = "reservas@mardealcanfores.pe";
        company.Phone = "(01) 445 2870";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-PE", Country = "PE", AgencyId = "pe-sunat", IsHome = true, Number = Ruc, FilingMethodId = "regular",
                Frequency = SalesTaxFrequency.Monthly
            }
        ];

        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Peru = new PeruEInvoiceSettings
            {
                Enabled = true, StartDate = new DateTime(2027, 1, 2), Environment = EInvoiceEnvironment.Production,
                Ruta = "https://api.nubefact.com/api/v1/6e3b1f0a-27c4-4d9e-b85a-f41c02d7a913", LocalName = "Miraflores",
                LegalName = "MAR DE ALCANFORES S.A.C.", Regime = "RMT", HospitalityRate = true, EmailCustomer = true, BoletaTicket = true,
                OseRegistered = true, LastConnectedAt = new DateTime(2027, 1, 2, 9, 12, 0), LastAcceptedAt = Today.AddHours(13).AddMinutes(56),
                Series =
                [
                    new PeruSeries { Type = PeruDocumentType.Factura, Serie = "F001", NextNumber = 483 },
                    new PeruSeries { Type = PeruDocumentType.Boleta, Serie = "B001", NextNumber = 3918 },
                    new PeruSeries { Type = PeruDocumentType.CreditNote, Modifies = PeruDocumentType.Factura, Serie = "FC01", NextNumber = 24 },
                    new PeruSeries { Type = PeruDocumentType.CreditNote, Modifies = PeruDocumentType.Boleta, Serie = "BC01", NextNumber = 6 }
                ]
            },
            Credentials = new EInvoiceCredentials { NubefactToken = "b71d4e09a2c8f3156e7a0d94c2b8e15f3a6d907c4e21b8f5d0a3c6e9f17b2d48" }
        };
    }

    private static void Products(CompanyData data)
    {
        foreach (var dish in new[] { Menu, Ceviche, Arroz, Chicha, Suspiro, Pisco })
            data.Products.Add(new Product { Id = dish.Product, Name = dish.Name, ItemType = "Product", UnitPrice = dish.Price, TaxRate = Percent });
    }

    private static Customer Company(string id, string contact, string company, string ruc, string street, string email, string phone) => new()
    {
        Id = id, Name = contact, CompanyName = company, TaxNumber = ruc, Email = email, Phone = phone,
        Address = new Address { Street = street, City = "Miraflores", State = "Lima", Country = "Peru" },
        EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, PeruIdentityType = PeruDocuments.Ruc }
    };

    private static List<Customer> Customers() =>
    [
        Company(AndinaId, "Rosa Huamán Torres", "Consultora Andina de Proyectos S.A.C.", "20549138277", "Av. José Larco 1232, Of. 602", "facturas@consultoraandina.pe", "+51 987 412 356"),
        Company(CostaVerdeId, "Jorge Salinas Rivero", "Inmobiliaria Costa Verde S.A.C.", "20516420970", "Malecón de la Reserva 610", "contabilidad@costaverde.pe", "+51 994 208 731"),
        Company(PacificoId, "Milagros Chávez León", "Agencia de Viajes Pacífico Sur E.I.R.L.", "20601258731", "Calle Schell 343", "administracion@pacificosur.pe", "+51 946 537 120"),
        Company(MirafloresNorteId, "Luis Cárdenas Vega", "Constructora Miraflores Norte S.A.C.", "20605123482", "Av. Angamos Oeste 580", "pagos@mirafloresnorte.pe", "+51 912 684 395"),
        new()
        {
            Id = ParedesId, Name = "Lucía Paredes Quispe", TaxNumber = "45871236", Email = "lucia.paredes@correo.pe", Phone = "+51 953 170 842",
            Address = new Address { Street = "Jr. Tarata 266", City = "Miraflores", State = "Lima", Country = "Peru" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true, PeruIdentityType = PeruDocuments.Dni }
        },
        new()
        {
            Id = DinersId, Name = "Clientes varios",
            Address = new Address { City = "Miraflores", State = "Lima", Country = "Peru" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true }
        }
    ];

    private static List<Invoice> Invoices()
    {
        var rejected = Sale(Rejected, AndinaId, new DateTime(2027, 1, 2), (10, Menu));
        var first = Sale("F001-476", CostaVerdeId, new DateTime(2027, 1, 6), (12, Menu));
        var second = Sale("F001-477", AndinaId, new DateTime(2027, 1, 9), (8, Menu));
        var costaVerde = Sale(CostaVerde, CostaVerdeId, new DateTime(2027, 1, 12), (20, Menu));
        var observed = Sale(Observed, PacificoId, new DateTime(2027, 1, 14), (6, Ceviche), (6, Pisco));
        var voided = Sale(Voided, MirafloresNorteId, new DateTime(2027, 1, 16), (16, Menu));
        var accepted = Sale(Accepted, AndinaId, Today, (14, Menu), (4, Chicha), (14, Pisco));
        var lunch = Boleta("B001-3915", DinersId, new DateTime(2027, 1, 19), "Mesa 4", "Efectivo", (2, Ceviche), (2, Chicha));
        var dinner = Boleta("B001-3916", DinersId, new DateTime(2027, 1, 19), "Mesa 9", "Yape", (3, Ceviche), (3, Pisco));
        var table = Boleta(InSummary, DinersId, Today, "Mesa 7", "Tarjeta Visa", (2, Ceviche), (1, Arroz), (1, Chicha), (2, Suspiro));

        Credit(accepted, new DateTime(2027, 2, 19));
        Credit(costaVerde, new DateTime(2027, 2, 11));

        Rejects(rejected, new DateTime(2027, 1, 2, 12, 41, 0));
        AcceptedBySunat(first, new DateTime(2027, 1, 6, 15, 2, 0));
        AcceptedBySunat(second, new DateTime(2027, 1, 9, 14, 37, 0));
        AcceptedBySunat(costaVerde, new DateTime(2027, 1, 12, 16, 5, 0));
        AcceptedBySunat(observed, new DateTime(2027, 1, 14, 21, 48, 0), observation: "4019 - El cálculo del IGV es incorrecto");
        AcceptedBySunat(voided, new DateTime(2027, 1, 16, 13, 20, 0));
        voided.EInvoice!.Peru!.Baja = new PeruBaja
        {
            Reason = "Emitida por error a otro cliente", SentAt = new DateTime(2027, 1, 16, 17, 45, 0), Ticket = "1768603520871",
            State = PeruBajaState.Accepted, AnsweredAt = new DateTime(2027, 1, 17, 9, 14, 0)
        };
        voided.EInvoice.Log(new DateTime(2027, 1, 16, 17, 45, 0), "Comunicación de baja sent to SUNAT with ticket 1768603520871");
        voided.EInvoice.Log(new DateTime(2027, 1, 17, 9, 14, 0), "SUNAT accepted the baja. The factura is voided");
        voided.Status = InvoiceStatus.Cancelled;
        AcceptedBySunat(accepted, Today.AddHours(10).AddMinutes(42));
        AcceptedBySunat(lunch, new DateTime(2027, 1, 20, 3, 10, 0), summary: true);
        AcceptedBySunat(dinner, new DateTime(2027, 1, 20, 3, 10, 0), summary: true);
        WaitsForSummary(table, Today.AddHours(13).AddMinutes(55));

        foreach (var paid in new[] { first, second, lunch, dinner, table })
            paid.Status = InvoiceStatus.Paid;
        return [rejected, first, second, costaVerde, observed, voided, accepted, lunch, dinner, table, BoletaDraftFor(), FacturaDraftFor()];
    }

    private static LineItem Line(int quantity, Dish dish) => new()
    {
        Description = dish.Name, Quantity = quantity, UnitPrice = dish.Price, TaxCodeId = Rate, TaxRate = Percent, ProductId = dish.Product, UnitCode = "NIU"
    };

    private static Invoice Sale(string number, string customerId, DateTime issued, params (int Quantity, Dish Dish)[] lines) =>
        Build(number, number, customerId, issued, PeruDocumentType.Factura, lines);

    private static Invoice Boleta(string number, string customerId, DateTime issued, string table, string paidWith, params (int Quantity, Dish Dish)[] lines)
    {
        var invoice = Build(number, number, customerId, issued, PeruDocumentType.Boleta, lines);
        invoice.EInvoiceDetails!.Peru!.TableNote = table;
        invoice.EInvoiceDetails.Peru.PaidWith = paidWith;
        return invoice;
    }

    private static Invoice Build(string id, string number, string customerId, DateTime issued, PeruDocumentType type, (int Quantity, Dish Dish)[] lines)
    {
        var items = lines.Select(l => Line(l.Quantity, l.Dish)).ToList();
        var total = lines.Sum(l => l.Quantity * l.Dish.Price);
        var net = lines.Sum(l => Math.Round(l.Quantity * l.Dish.Price / 1.15m, 2, MidpointRounding.AwayFromZero));
        var igv = Math.Round(net * 0.12m, 2, MidpointRounding.AwayFromZero);
        var ipm = total - net - igv;
        return new Invoice
        {
            Id = id, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = issued, LineItems = items,
            PricesIncludeTax = true, TaxRate = Percent, Subtotal = net, TaxAmount = total - net, Total = total, Balance = total,
            TaxParts =
            [
                new RecordedTaxPart { AgencyId = "pe-sunat", PartId = "pe-igv-mype", Name = "IGV", Percent = 12m, Taxable = net, Amount = igv },
                new RecordedTaxPart { AgencyId = "pe-sunat", PartId = "pe-ipm", Name = "IPM", Percent = 3m, Taxable = net, Amount = ipm }
            ],
            Status = InvoiceStatus.Sent, OriginalCurrency = "PEN", TotalUSD = Math.Round(total * 0.27m, 2),
            CreatedAt = issued.AddHours(13), UpdatedAt = issued.AddHours(13),
            EInvoiceDetails = new InvoiceEInvoiceDetails
            {
                Peru = new PeruInvoiceChoices { Type = type, Serie = number.Length > 4 ? number[..4] : null, PaidWith = type == PeruDocumentType.Factura ? "Transferencia bancaria" : null }
            }
        };
    }

    private static void Credit(Invoice invoice, DateTime due)
    {
        invoice.DueDate = due;
        var choices = invoice.EInvoiceDetails!.Peru!;
        choices.OnCredit = true;
        choices.PaidWith = null;
        choices.Instalments = [new PeruInstalment { DueDate = due, Amount = invoice.Total }];
    }

    private static PeruTrack Track(Invoice invoice)
    {
        var choices = invoice.EInvoiceDetails!.Peru!;
        var dash = invoice.InvoiceNumber.IndexOf('-', StringComparison.Ordinal);
        return new PeruTrack
        {
            Type = choices.Type, Serie = invoice.InvoiceNumber[..dash],
            Numero = int.Parse(invoice.InvoiceNumber[(dash + 1)..], CultureInfo.InvariantCulture)
        };
    }

    private static EInvoiceRecord Record(PeruTrack track, EInvoiceStatus status, DateTime issued, DateTime sent) => new()
    {
        Country = EInvoiceCountry.Peru, Format = EInvoiceFormat.SunatUbl21, Route = EInvoiceRouteKind.Provider,
        Environment = EInvoiceEnvironment.Production, Status = status, IssuedAt = issued, SentAt = sent, FileName = $"{Ruc}-{PeruDocuments.SunatCode(track.Type)}-{track.Number}.xml", Peru = track
    };

    /// <summary>What Nubefact answers once SUNAT, or Nubefact as the OSE, has accepted the comprobante: the hash, the QR's text and the customer's link.</summary>
    private static void AcceptedBySunat(Invoice invoice, DateTime at, string? observation = null, bool summary = false)
    {
        var track = Track(invoice);
        var customer = invoice.CustomerId;
        var anonymous = customer == DinersId;
        var buyerType = anonymous ? PeruDocuments.NoDocument : customer == ParedesId ? PeruDocuments.Dni : PeruDocuments.Ruc;
        var buyerId = anonymous ? PeruDocuments.NoDocument : BuyerIdOf(customer);
        track.Answer = observation == null ? PeruSunatAnswer.Accepted : PeruSunatAnswer.AcceptedWithObservations;
        track.SunatCode = "0";
        track.SunatDescription = $"La {(track.Type == PeruDocumentType.Boleta ? "Boleta" : "Factura")} numero {track.Number}, ha sido aceptada";
        track.SunatNote = observation;
        track.Hash = Hash(track.Number);
        track.QrText = string.Join('|', Ruc, PeruDocuments.SunatCode(track.Type), track.Serie, track.Numero.ToString(CultureInfo.InvariantCulture),
            invoice.TaxAmount.ToString("0.00", CultureInfo.InvariantCulture), invoice.Total.ToString("0.00", CultureInfo.InvariantCulture),
            invoice.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), buyerType, buyerId, track.Hash) + "|";
        track.Link = "https://www.nubefact.com/cpe/" + Guid(track.Number);
        track.InDailySummary = summary;
        var issued = summary ? invoice.IssueDate.AddHours(14).AddMinutes(12) : at.AddMinutes(-2);
        var sent = summary ? invoice.IssueDate.AddHours(20).AddMinutes(31) : at.AddMinutes(-1);
        var record = Record(track, EInvoiceStatus.Accepted, issued, sent);
        record.DecidedAt = at;
        record.Receipts =
        [
            new EInvoiceReceipt { At = sent, Kind = "XML", FileName = $"{Ruc}-{PeruDocuments.SunatCode(track.Type)}-{track.Number}.xml", Content = Encoding.UTF8.GetBytes("<Invoice/>") },
            new EInvoiceReceipt { At = at, Kind = "CDR", FileName = $"R-{Ruc}-{PeruDocuments.SunatCode(track.Type)}-{track.Number}.zip", Content = [0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] }
        ];
        record.Log(sent, summary ? "Issued and handed to the diner; sent to Nubefact for the daily summary" : "Sent to Nubefact");
        if (summary)
            record.Log(at, "SUNAT accepted the daily summary with this boleta");
        else
            record.Log(at, observation == null ? "SUNAT accepted the factura" : "SUNAT accepted the factura with an observation");
        invoice.EInvoice = record;
    }

    private static void WaitsForSummary(Invoice invoice, DateTime issued)
    {
        var track = Track(invoice);
        track.InDailySummary = true;
        track.Hash = Hash(track.Number);
        track.QrText = string.Join('|', Ruc, "03", track.Serie, track.Numero.ToString(CultureInfo.InvariantCulture),
            invoice.TaxAmount.ToString("0.00", CultureInfo.InvariantCulture), invoice.Total.ToString("0.00", CultureInfo.InvariantCulture),
            invoice.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), PeruDocuments.NoDocument, PeruDocuments.NoDocument, track.Hash) + "|";
        track.Link = "https://www.nubefact.com/cpe/" + Guid(track.Number);
        var record = Record(track, EInvoiceStatus.Sending, issued, issued.AddMinutes(1));
        record.Deadline = PeruDeadlines.SendBy(PeruDocumentType.Boleta, issued);
        record.Receipts = [new EInvoiceReceipt { At = issued, Kind = "XML", FileName = $"{Ruc}-03-{track.Number}.xml", Content = Encoding.UTF8.GetBytes("<Invoice/>") }];
        record.Log(issued.AddMinutes(1), "Issued and handed to the diner; sent to Nubefact for the daily summary");
        record.Log(PeruDeadlines.SendBy(PeruDocumentType.Boleta, issued), "SUNAT receives the daily summary", EInvoiceHistoryState.Waiting);
        invoice.EInvoice = record;
    }

    private static void Rejects(Invoice invoice, DateTime at)
    {
        var track = Track(invoice);
        const string sunat = "El RUC del archivo no corresponde al RUC del usuario o el proveedor no esta autorizado a enviar comprobantes del contribuyente";
        track.Answer = PeruSunatAnswer.Rejected;
        track.SunatCode = "0154";
        track.SunatDescription = sunat;
        var record = Record(track, EInvoiceStatus.Rejected, at.AddMinutes(-2), at.AddMinutes(-1));
        record.DecidedAt = at;
        record.Problems =
        [
            new EInvoiceProblem
            {
                Source = EInvoiceProblemSource.TaxSystem, Code = "0154", SystemText = sunat,
                Meaning = "SUNAT doesn't have Nubefact registered as your OSE yet, so it won't take comprobantes Nubefact sends for your RUC.",
                WhatToDo =
                [
                    "In SUNAT Operaciones en Línea, register Nubefact as your OSE (Empresas, Comprobantes de pago, SEE - OSE).",
                    "In Settings, E-invoicing, tick Nubefact is registered as my OSE with SUNAT.",
                    "Send the factura again. It goes under the next number of the series, since Nubefact keeps F001-475 as refused."
                ]
            }
        ];
        record.Log(at.AddMinutes(-1), "Sent to Nubefact");
        record.Log(at, "SUNAT rejected the factura (0154)", EInvoiceHistoryState.Failed);
        invoice.EInvoice = record;
    }

    private static string BuyerIdOf(string customerId) => customerId switch
    {
        AndinaId => "20549138277",
        CostaVerdeId => "20516420970",
        PacificoId => "20601258731",
        MirafloresNorteId => "20605123482",
        ParedesId => "45871236",
        _ => PeruDocuments.NoDocument
    };

    // The valor resumen is a base64 SHA-1 of the signed XML, so each comprobante gets a fixed one made from its number.
    private static string Hash(string number) => Convert.ToBase64String(SHA1.HashData(Encoding.UTF8.GetBytes("mar-de-alcanfores/" + number)));

    private static string Guid(string number)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes("cpe/" + number));
        return new System.Guid(bytes).ToString();
    }

    private static IEnumerable<Payment> Payments(List<Invoice> invoices)
    {
        var paid = new Dictionary<string, (DateTime Day, PaymentMethod Method)>
        {
            ["F001-476"] = (new DateTime(2027, 1, 13), PaymentMethod.BankTransfer),
            ["F001-477"] = (new DateTime(2027, 1, 9), PaymentMethod.BankTransfer),
            ["B001-3915"] = (new DateTime(2027, 1, 19), PaymentMethod.Cash),
            ["B001-3916"] = (new DateTime(2027, 1, 19), PaymentMethod.CreditCard),
            [InSummary] = (Today, PaymentMethod.CreditCard)
        };
        return invoices.Where(i => paid.ContainsKey(i.Id)).Select(i => new Payment
        {
            Id = "PAY-" + i.Id, InvoiceId = i.Id, CustomerId = i.CustomerId, Date = paid[i.Id].Day, Amount = i.Total, PaymentMethod = paid[i.Id].Method,
            OriginalCurrency = "PEN", AmountUSD = i.TotalUSD, CreatedAt = paid[i.Id].Day.AddHours(20)
        });
    }

    /// <summary>FC01-23, which takes four menús off F001-478 because the company was charged for menús that weren't served.</summary>
    private static CorrectionNote Note(Invoice original)
    {
        const decimal taxable = 200.00m;
        var note = new CorrectionNote
        {
            Id = CreditNote, Number = CreditNote, Kind = DocumentKind.CreditNote, Date = new DateTime(2027, 1, 15), InvoiceId = original.Id,
            CustomerId = original.CustomerId, Correction = CorrectionKind.CreditPart, Status = CorrectionNoteStatus.Issued, NoteReasonCode = "09",
            ReasonText = "Se cobraron 4 menús ejecutivos que no se sirvieron", Taxable = taxable, Tax = 30.00m, Total = 230.00m,
            Lines = [new CorrectionNoteLine { LineIndex = 0, Description = Menu.Name, ProductId = Menu.Product, TaxCodeId = Rate, Quantity = 4, Taxable = taxable }],
            TaxParts =
            [
                new RecordedTaxPart { AgencyId = "pe-sunat", PartId = "pe-igv-mype", Name = "IGV", Percent = 12m, Taxable = taxable, Amount = 24.00m },
                new RecordedTaxPart { AgencyId = "pe-sunat", PartId = "pe-ipm", Name = "IPM", Percent = 3m, Taxable = taxable, Amount = 6.00m }
            ],
            SentAt = new DateTime(2027, 1, 15, 11, 3, 0), CreatedAt = new DateTime(2027, 1, 15, 11, 0, 0)
        };
        var track = new PeruTrack { Type = PeruDocumentType.CreditNote, Serie = "FC01", Numero = 23, Answer = PeruSunatAnswer.Accepted, SunatCode = "0" };
        track.SunatDescription = "La Nota de Credito numero FC01-23, ha sido aceptada";
        track.Hash = Hash(track.Number);
        track.QrText = string.Join('|', Ruc, "07", "FC01", "23", "30.00", "230.00", "2027-01-15", PeruDocuments.Ruc, "20516420970", track.Hash) + "|";
        track.Link = "https://www.nubefact.com/cpe/" + Guid(track.Number);
        note.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Peru, Format = EInvoiceFormat.SunatUbl21, Route = EInvoiceRouteKind.Provider, Environment = EInvoiceEnvironment.Production,
            Status = EInvoiceStatus.Accepted, IssuedAt = new DateTime(2027, 1, 15, 11, 3, 0), SentAt = new DateTime(2027, 1, 15, 11, 3, 0),
            DecidedAt = new DateTime(2027, 1, 15, 11, 4, 0), Peru = track
        };
        return note;
    }

    /// <summary>A birthday dinner for ten at table 12, over the S/ 700 from which a boleta names the diner.</summary>
    private static Invoice BoletaDraftFor()
    {
        var draft = Build(BoletaDraft, "B001-3918", ParedesId, Today, PeruDocumentType.Boleta, [(8, Ceviche), (4, Arroz), (2, Chicha), (8, Suspiro)]);
        draft.Status = InvoiceStatus.Draft;
        draft.EInvoiceDetails!.Peru!.TableNote = "Mesa 12";
        draft.EInvoiceDetails.Peru.PaidWith = "Tarjeta Visa";
        return draft;
    }

    /// <summary>Lunch for thirty at the Costa Verde's sales event on Friday, invoiced on 30 days' credit.</summary>
    private static Invoice FacturaDraftFor()
    {
        var draft = Build(FacturaDraft, "F001-483", CostaVerdeId, Today, PeruDocumentType.Factura, [(30, Menu)]);
        draft.Status = InvoiceStatus.Draft;
        Credit(draft, new DateTime(2027, 2, 19));
        draft.Notes = "Almuerzo del evento de ventas del viernes 22 de enero.";
        return draft;
    }
}
