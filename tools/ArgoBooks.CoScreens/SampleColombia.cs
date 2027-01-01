using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.CoScreens;

/// <summary>Where the bakery's January payroll stands when a screen is drawn.</summary>
internal enum CoStage
{
    /// <summary>29 January, before January's payroll is run.</summary>
    BeforeRun,

    /// <summary>The morning of 4 February: the nómina electrónica accepted, with Jhon Fredy's cédula still mistyped in NE308.</summary>
    Sent,

    /// <summary>4 February after the nota de ajuste NA1 replaced NE308.</summary>
    Adjusted
}

/// <summary>
/// The design's bakery, Panadería Horno de Laureles S.A.S. in Laureles, Medellín: an IVA responsable SAS with six staff, two on the minimum wage,
/// that invoices hotels and cafés through its own Dataico account. Every figure the screens show comes from these books through the app's own services.
/// </summary>
internal static class SampleColombia
{
    public const string CompanyName = "Panadería Horno de Laureles S.A.S.";
    public const string LegalName = "PANADERÍA HORNO DE LAURELES S.A.S.";
    public const string Nit = "901482736";
    public const string SoftwarePin = "40712";

    public const string Hotel = "CUS-CO-01";
    public const string Cafe = "CUS-CO-02";
    public const string Ceiba = "CUS-CO-03";

    public const string Rubiel = "SUP-CO-01";
    public const string Molinos = "SUP-CO-02";
    public const string Lacteos = "SUP-CO-03";
    public const string Gladys = "SUP-CO-04";

    public const string PrintedInvoice = "FEHL1287";
    public const string RejectedInvoice = "FEHL1286";
    public const string CreditedInvoice = "FEHL1279";
    public const string DebitedInvoice = "FEHL1275";
    public const string CreditNote = "NC38";
    public const string DebitNote = "ND5";
    public const string SupportDocument = "DSHL46";
    public const string SupportExpense = "EXP-CO-004";
    public const string NewPurchase = "EXP-CO-005";
    public const string DraftId = "DRAFT-CO-0001";

    public const string Valentina = "EMP-CO-01";
    public const string Jhon = "EMP-CO-02";
    public const string Andres = "EMP-CO-03";
    public const string Daniela = "EMP-CO-04";
    public const string Luisa = "EMP-CO-05";
    public const string Kevin = "EMP-CO-06";

    /// <summary>Jhon Fredy's cédula as it went out in NE308, two digits swapped.</summary>
    public const string MistypedCedula = "71654980";

    public static readonly DateTime January = new(2027, 1, 1);
    public static readonly DateTime PayDay = new(2027, 1, 29);
    public static readonly DateTime RunDay = new(2027, 1, 29);
    public static readonly DateTime AsOf = new(2027, 2, 4);

    private static readonly TimeSpan Bogota = TimeSpan.FromHours(-5);

    private static readonly SalesTaxRulesService Rules = SalesTaxRulesService.Shared;

    private static readonly DianResolution InvoiceRange = new()
    {
        Document = DianResolutionKind.Invoice,
        Number = "18764083215790",
        Date = new DateTime(2026, 3, 2),
        Prefix = "FEHL",
        From = 1,
        To = 5000,
        ValidFrom = new DateTime(2026, 3, 2),
        ValidTo = new DateTime(2028, 3, 2),
        TechnicalKey = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes("FEHL 18764083215790")))[..40],
        Next = 1288
    };

    private static readonly DianResolution SupportRange = new()
    {
        Document = DianResolutionKind.SupportDocument,
        Number = "18764083216012",
        Date = new DateTime(2026, 3, 2),
        Prefix = "DSHL",
        From = 1,
        To = 1000,
        ValidFrom = new DateTime(2026, 3, 2),
        ValidTo = new DateTime(2028, 3, 2),
        Next = 47
    };

    public static void Apply(CompanyData data, CoStage stage)
    {
        Clear(data);
        data.Settings.Localization.Currency = "COP";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        InvoiceTemplateFactory.EnsureDefaults(data);
        Company(data);
        Dian(data);
        Customers(data);
        Suppliers(data);
        Invoices(data);
        Notes(data);
        Expenses(data);
        Payroll(data, stage);
        foreach (var invoice in data.Invoices)
            InvoiceTotalsService.Recalculate(invoice, data.Payments);
    }

    private static void Clear(CompanyData data)
    {
        data.Customers.Clear();
        data.Suppliers.Clear();
        data.Invoices.Clear();
        data.Revenues.Clear();
        data.Expenses.Clear();
        data.Payments.Clear();
        data.Quotes.Clear();
        data.RecurringInvoices.Clear();
        data.RecurringTransactions.Clear();
        data.Receipts.Clear();
        data.Returns.Clear();
        data.LostDamaged.Clear();
        data.BankImportSessions.Clear();
        data.Employees.Clear();
        data.PayRuns.Clear();
        data.Rentals.Clear();
        data.RentalInventory.Clear();
        data.Inventory.Clear();
        data.StockAdjustments.Clear();
        data.StockTransfers.Clear();
        data.PurchaseOrders.Clear();
        data.Loans.Clear();
        data.LoanEntries.Clear();
        data.OwnerMoney.Clear();
        data.Assets.Clear();
        data.Trips.Clear();
        data.Cars.Clear();
        data.CorrectionNotes = [];
        data.EInvoiceOutbox = [];
        data.CoPayrollFilings = null;
    }

    #region The company and DIAN

    private static void Company(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = CompanyName;
        company.BusinessType = CompanyInfo.Corporation;
        company.Country = "Colombia";
        company.ProvinceState = "Antioquia";
        company.City = "Medellín";
        company.Address = "Carrera 76 # 39B-24, Laureles";
        company.PostalCode = "050031";
        company.Email = "facturacion@hornodelaureles.co";
        company.Phone = "(604) 444 7182";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-CO", Country = "CO", AgencyId = "co-dian", Frequency = SalesTaxFrequency.FourMonthly, IsHome = true, FilingMethodId = "regular", Number = Nit
            }
        ];
        foreach (var template in data.InvoiceTemplates)
        {
            template.ShowLogo = false;
            template.PaymentInstructions = "Transferencia a Bancolombia, cuenta de ahorros 102-845731-26, a nombre de Panadería Horno de Laureles S.A.S.";
            template.DefaultNotes = string.Empty;
            template.ShowDueDateProminent = false;
        }
    }

    private static void Dian(CompanyData data)
    {
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Colombia = new ColombiaEInvoiceSettings
            {
                Enabled = true,
                StartDate = new DateTime(2026, 3, 2),
                Environment = EInvoiceEnvironment.Production,
                LegalName = LegalName,
                Nit = Nit,
                Responsibilities = ["O-48"],
                Municipality = "05001",
                Provider = "Dataico",
                AccountId = "7c1e4a92-3b58-4f0d-9e26-58a1d3c7f40b",
                Resolutions = [InvoiceRange with { }, SupportRange with { }],
                SendsPayroll = true,
                LastConnectedAt = new DateTime(2027, 2, 4, 10, 5, 0, DateTimeKind.Local),
                LastAcceptedAt = new DateTime(2027, 2, 4, 10, 5, 7, DateTimeKind.Local)
            },
            Credentials = new EInvoiceCredentials { DataicoToken = "dtc_5f2b8c1e9a7d4036b1e8c2f4a9d6e3b7" }
        };
    }

    #endregion

    #region Customers and suppliers

    private static void Customers(CompanyData data)
    {
        Customer(data, Hotel, "Natalia Restrepo Gil", "Hotel Los Almendros S.A.S.", "900318452", "Calle 10 # 43D-12, El Poblado", "Medellín", "05001",
            "compras@hotellosalmendros.co", "+57 604 312 5566");
        Customer(data, Cafe, "Juan Camilo Arango", "Café Aromas del Sur S.A.S.", "901156207", "Calle 37 Sur # 43A-21", "Envigado", "05266",
            "pedidos@cafearomasdelsur.co", "+57 300 415 2280");
        Customer(data, Ceiba, "Diana Marcela Zapata", "Alimentos La Ceiba S.A.S.", "900774319", "Carrera 50 # 48-17", "Itagüí", "05360",
            string.Empty, "+57 604 372 1904");
    }

    private static void Customer(CompanyData data, string id, string contact, string company, string nit, string street, string city, string municipality,
        string email, string phone) =>
        data.Customers.Add(new Customer
        {
            Id = id,
            Name = contact,
            CompanyName = company,
            TaxNumber = nit,
            Email = email,
            Phone = phone,
            Address = new Address { Street = street, City = city, State = "Antioquia", Country = "Colombia" },
            EInvoicing = new CustomerEInvoiceDetails
            {
                ColombiaIdType = "31", ColombiaPersonType = "1", ColombiaResponsibilities = ["O-48"], ColombiaMunicipality = municipality
            },
            CreatedAt = new DateTime(2026, 3, 2),
            UpdatedAt = new DateTime(2026, 3, 2)
        });

    private static void Suppliers(CompanyData data)
    {
        Supplier(data, Rubiel, "Rubiel Antonio Gómez Arango", "15435872", "Vereda La Mosquita, finca El Recreo", "Guarne", "054050", ContractorKind.Person);
        Supplier(data, Molinos, "Molinos del Aburrá S.A.S.", "890912467", "Carrera 48 # 10-45", "Medellín", "050021", ContractorKind.Business);
        Supplier(data, Lacteos, "Lácteos San Pedro S.A.S.", "900215874", "Calle 30 # 65-120", "Medellín", "050031", ContractorKind.Business);
        Supplier(data, Gladys, "Gladys Elena Valencia Ospina", "43521987", "Vereda Piedras Blancas", "Guarne", "054050", ContractorKind.Person);
    }

    private static void Supplier(CompanyData data, string id, string name, string nit, string street, string city, string postal, ContractorKind kind) =>
        data.Suppliers.Add(new Supplier
        {
            Id = id,
            Name = name,
            TaxNumber = nit,
            ContractorKind = kind,
            Address = new Address { Street = street, City = city, State = "Antioquia", ZipCode = postal, Country = "Colombia" },
            PaymentTerms = kind == ContractorKind.Person ? "Contado" : "30 días",
            CreatedAt = new DateTime(2026, 3, 2),
            UpdatedAt = new DateTime(2026, 3, 2)
        });

    #endregion

    #region Invoices and notes

    private static LineItem PanTajado(decimal n) => Line("Pan tajado integral 600 g", n, 7_500m, "CO:excluded");
    private static LineItem PanCampesino(decimal n) => Line("Pan campesino 500 g", n, 4_200m, "CO:excluded");
    private static LineItem Almojabana(decimal n) => Line("Almojábana", n, 1_600m, "CO:excluded");
    private static LineItem Pandebono(decimal n) => Line("Pandebono", n, 1_800m, "CO:reduced");
    private static LineItem Torta(decimal n) => Line("Torta de zanahoria, 12 porciones", n, 68_000m, "CO:standard");
    private static LineItem Galletas(decimal n) => Line("Galletas de mantequilla, paquete x 12", n, 9_500m, "CO:standard");

    private static void Invoices(CompanyData data)
    {
        (int Number, int Day, string Customer, int Hour, int Minute, LineItem[] Lines)[] invoices =
        [
            (1274, 18, Hotel, 7, 12, [PanTajado(40), Pandebono(100)]),
            (1275, 18, Cafe, 7, 48, [Pandebono(80), Galletas(30)]),
            (1276, 19, Hotel, 7, 5, [PanCampesino(30), Almojabana(60)]),
            (1277, 20, Cafe, 7, 31, [Pandebono(80), Torta(2)]),
            (1278, 21, Hotel, 7, 9, [PanTajado(40), Pandebono(120)]),
            (1279, 21, Cafe, 7, 52, [Galletas(40), Almojabana(50)]),
            (1280, 22, Hotel, 7, 15, [PanCampesino(30), Torta(3)]),
            (1281, 25, Hotel, 7, 2, [PanTajado(40), Almojabana(80)]),
            (1282, 25, Cafe, 7, 40, [Pandebono(80), Galletas(20)]),
            (1283, 26, Hotel, 7, 11, [PanTajado(40), Pandebono(120)]),
            (1284, 27, Cafe, 7, 36, [Torta(2), Almojabana(60)]),
            (1285, 28, Hotel, 7, 8, [PanCampesino(30), Galletas(20)]),
            (1286, 28, Ceiba, 9, 26, [PanTajado(60), Pandebono(150)]),
            (1287, 29, Hotel, 10, 42, [PanTajado(40), Pandebono(120), Torta(4), Galletas(20)]),
        ];
        foreach (var (number, day, customer, hour, minute, lines) in invoices)
        {
            var issued = new DateTime(2027, 1, day);
            var days = customer == Cafe ? 15 : 30;
            var invoice = Build(data, "FEHL" + number, "FEHL" + number, customer, issued, issued.AddDays(days), lines);
            var at = new DateTimeOffset(issued.AddHours(hour).AddMinutes(minute).AddSeconds(number == 1287 ? 18 : 6 + number % 40), Bogota);
            invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { PaymentMeansCode = "47", IssueTime = TimeOnly.FromDateTime(at.DateTime) };
            data.Invoices.Add(invoice);
            InvoiceSendService.BookRevenue(invoice, data);
            invoice.EInvoice = number == 1286 ? Rejected(data, invoice, at) : Validated(data, invoice, at);
            if (number == 1277)
                Pay(data, invoice, new DateTime(2027, 1, 29));
        }

        var draft = Build(data, DraftId, string.Empty, Cafe, new DateTime(2027, 2, 4), new DateTime(2027, 2, 19), [Pandebono(100), Almojabana(60), Torta(2)]);
        draft.Status = InvoiceStatus.Draft;
        draft.EInvoiceDetails = new InvoiceEInvoiceDetails { PaymentMeansCode = "47" };
        data.Invoices.Add(draft);
    }

    private static void Pay(CompanyData data, Invoice invoice, DateTime on) =>
        data.Payments.Add(new Payment
        {
            Id = "PAY-" + invoice.Id,
            InvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            Date = on,
            Amount = invoice.Total,
            AmountUSD = invoice.Total,
            OriginalCurrency = "COP",
            PaymentMethod = PaymentMethod.BankTransfer
        });

    private static LineItem Line(string description, decimal quantity, decimal unitPrice, string codeId) =>
        new() { Description = description, Quantity = quantity, UnitPrice = unitPrice, TaxCodeId = codeId };

    private static Invoice Build(CompanyData data, string id, string number, string customerId, DateTime issued, DateTime due, LineItem[] lines)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        var subtotal = InvoiceMath.Subtotal(lines);
        var parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, code => catalog.Resolve(code, issued), pricesIncludeTax: false);
        var tax = TaxPartMath.Tax(parts);
        return new Invoice
        {
            Id = id,
            InvoiceNumber = number,
            CustomerId = customerId,
            IssueDate = issued,
            DueDate = due,
            LineItems = [.. lines],
            Subtotal = subtotal,
            TaxAmount = tax,
            TaxRate = InvoiceMath.CodedTaxRate(subtotal, tax, false),
            TaxParts = parts,
            PricesIncludeTax = false,
            Total = subtotal + tax,
            TotalUSD = subtotal + tax,
            OriginalCurrency = "COP",
            TemplateId = InvoiceTemplateFactory.DefaultFor(data)?.Id ?? string.Empty,
            PassProcessingFee = false,
            Status = InvoiceStatus.Sent,
            CreatedAt = issued,
            UpdatedAt = issued
        };
    }

    private static string BuyerNit(CompanyData data, string customerId) => data.Customers.Single(c => c.Id == customerId).TaxNumber!;

    /// <summary>The invoice as DIAN validated it through Dataico three seconds after it was made.</summary>
    private static EInvoiceRecord Validated(CompanyData data, Invoice invoice, DateTimeOffset at)
    {
        var buyer = BuyerNit(data, invoice.CustomerId);
        var cufe = DianHashes.Cufe(invoice.InvoiceNumber, at, invoice.Subtotal, invoice.TaxAmount, 0m, 0m, invoice.Total, Nit, buyer,
            InvoiceRange.TechnicalKey!, production: true);
        var record = Record(at, EInvoiceStatus.Accepted);
        record.Ids.Cufe = cufe;
        record.Ids.DianQrText = DianHashes.InvoiceQr(invoice.InvoiceNumber, at, Nit, buyer, invoice.Subtotal, invoice.TaxAmount, 0m, invoice.Total, cufe);
        record.Ids.DataicoId = DataicoId(invoice.InvoiceNumber);
        record.Log(record.IssuedAt!.Value, "Sent to DIAN through Dataico");
        record.Log(record.DecidedAt!.Value, "Validated by DIAN");
        return record;
    }

    /// <summary>La Ceiba is a new customer saved without an email, which DIAN requires of a business buyer (Anexo 1.9 rule FAK55).</summary>
    private static EInvoiceRecord Rejected(CompanyData data, Invoice invoice, DateTimeOffset at)
    {
        var record = Record(at, EInvoiceStatus.Rejected);
        record.Ids.DataicoId = DataicoId(invoice.InvoiceNumber);
        record.Log(record.IssuedAt!.Value, "Sent to DIAN through Dataico");
        record.Log(record.DecidedAt!.Value, "Rejected by DIAN", EInvoiceHistoryState.Failed);
        record.Problems.Add(new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = "FAK55",
            SystemText = "Regla: FAK55, Rechazo: Correo electrónico no informado",
            Meaning = "The customer has no email address, and DIAN needs one for a business buyer so the invoice can be delivered to them.",
            WhatToDo = ["Add the email address where Alimentos La Ceiba receives invoices to the customer, then send the invoice again with the same number."],
            Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Customer, Name = "Email" }
        });
        return record;
    }

    private static EInvoiceRecord Record(DateTimeOffset at, EInvoiceStatus status) => new()
    {
        Country = EInvoiceCountry.Colombia,
        Format = EInvoiceFormat.DianUbl21,
        Route = EInvoiceRouteKind.Provider,
        Environment = EInvoiceEnvironment.Production,
        Status = status,
        IssuedAt = at.UtcDateTime,
        SentAt = at.UtcDateTime.AddSeconds(1),
        DecidedAt = at.UtcDateTime.AddSeconds(3)
    };

    private static string DataicoId(string number)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes("dataico " + number));
        return new Guid(hash.AsSpan(0, 16)).ToString();
    }

    /// <summary>
    /// NC38 takes back ten packs of biscuits the café returned from FEHL1279 (concept 1, partial return), and ND5 charges the café's delivery
    /// on FEHL1275, which the invoice left out (concept 2, expenses to collect).
    /// </summary>
    private static void Notes(CompanyData data)
    {
        AddNote(data, "CN-CO-38", CreditNote, DocumentKind.CreditNote, CorrectionKind.CreditPart, "1", CreditedInvoice, new DateTime(2027, 1, 22, 11, 20, 0),
            new CorrectionNoteLine { LineIndex = 0, Description = "Galletas de mantequilla, paquete x 12", Quantity = 10, Taxable = 95_000m, TaxCodeId = "CO:standard" },
            "Devolución de 10 paquetes de galletas con el empaque dañado.");
        AddNote(data, "DN-CO-5", DebitNote, DocumentKind.DebitNote, CorrectionKind.ChargeMore, "2", DebitedInvoice, new DateTime(2027, 1, 20, 8, 5, 0),
            new CorrectionNoteLine { LineIndex = 2, Description = "Domicilio a Envigado", Quantity = 1, Taxable = 25_000m, TaxCodeId = "CO:standard" },
            "Cobro del domicilio del pedido, que la factura no incluyó.");
    }

    private static void AddNote(CompanyData data, string id, string number, DocumentKind kind, CorrectionKind correction, string concept, string invoiceNumber,
        DateTime madeAt, CorrectionNoteLine line, string reason)
    {
        var original = data.Invoices.Single(i => i.InvoiceNumber == invoiceNumber);
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(line.TaxCodeId!, madeAt.Date)!, line.Taxable, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        var note = new CorrectionNote
        {
            Id = id,
            Number = number,
            Series = new SeriesNumber { Kind = kind, Year = madeAt.Year, Number = int.Parse(number[2..], CultureInfo.InvariantCulture) },
            Kind = kind,
            Correction = correction,
            Date = madeAt.Date,
            InvoiceId = original.Id,
            CustomerId = original.CustomerId,
            Lines = [line],
            Taxable = line.Taxable,
            TaxParts = parts,
            Tax = tax,
            Total = line.Taxable + tax,
            ReasonText = reason,
            DianConcept = concept,
            OriginalSystemId = original.EInvoice!.Ids.Cufe,
            Status = CorrectionNoteStatus.Issued,
            Settlement = CorrectionNoteSettlement.KeepAsCredit,
            SentAt = madeAt
        };
        var at = new DateTimeOffset(madeAt, Bogota);
        var buyer = BuyerNit(data, original.CustomerId);
        var record = Record(at, EInvoiceStatus.Accepted);
        record.Ids.Cufe = DianHashes.Cude(number, at, note.Taxable, tax, 0m, 0m, note.Total, Nit, buyer, SoftwarePin, production: true);
        record.Ids.DianQrText = DianHashes.InvoiceQr(number, at, Nit, buyer, note.Taxable, tax, 0m, note.Total, record.Ids.Cufe);
        record.Ids.DataicoId = DataicoId(number);
        record.Log(record.IssuedAt!.Value, "Sent to DIAN through Dataico");
        record.Log(record.DecidedAt!.Value, "Validated by DIAN");
        note.EInvoice = record;
        data.CorrectionNotes!.Add(note);
    }

    #endregion

    #region Expenses and the documento soporte

    private static void Expenses(CompanyData data)
    {
        AddExpense(data, "EXP-CO-001", Molinos, new DateTime(2027, 1, 8), "Harina de trigo, 20 bultos de 50 kg", [Line("Harina de trigo, bulto 50 kg", 20, 142_000m, "CO:reduced")],
            PaymentMethod.BankTransfer, "FMA-88213");
        AddExpense(data, "EXP-CO-002", Lacteos, new DateTime(2027, 1, 11), "Leche, mantequilla y queso", [Line("Leche entera, litro", 240, 3_900m, "CO:excluded"),
            Line("Queso campesino, kg", 30, 21_500m, "CO:excluded"), Line("Mantequilla sin sal, kg", 20, 28_000m, "CO:standard")], PaymentMethod.BankTransfer, "LSP-40177");
        AddExpense(data, "EXP-CO-003", Molinos, new DateTime(2027, 1, 22), "Azúcar y harina de trigo", [Line("Azúcar refinada, bulto 50 kg", 6, 178_000m, "CO:reduced"),
            Line("Harina de trigo, bulto 50 kg", 10, 142_000m, "CO:reduced")], PaymentMethod.BankTransfer, "FMA-88540");

        var moras = AddExpense(data, SupportExpense, Rubiel, new DateTime(2027, 1, 26), "Moras y fresas para tortas",
            [Line("Mora de Castilla, kg", 40, 7_000m, "CO:excluded"), Line("Fresa, kg", 25, 8_000m, "CO:excluded")], PaymentMethod.Cash, string.Empty);
        var at = new DateTimeOffset(new DateTime(2027, 1, 26, 14, 7, 33), Bogota);
        var cuds = DianHashes.Cuds(SupportDocument, at, moras.Amount, 0m, moras.Total, Nit, "15435872", SoftwarePin, production: true);
        var record = Record(at, EInvoiceStatus.Accepted);
        record.Ids.Cufe = cuds;
        record.Ids.DianQrText = string.Join("\n", "NumDS: " + SupportDocument, "FecDS: " + DianHashes.Date(at), "HorDS: " + DianHashes.Time(at),
            "NumSNO: 15435872", "NITABS: " + Nit, "ValDS: " + DianHashes.Amount(moras.Amount), "ValIva: 0.00", "ValTolDS: " + DianHashes.Amount(moras.Total),
            "CUDS: " + cuds, "QRCode: " + DianHashes.SearchAddress + cuds);
        record.Ids.DataicoId = DataicoId(SupportDocument);
        record.Log(record.IssuedAt!.Value, "Sent to DIAN through Dataico");
        record.Log(record.DecidedAt!.Value, "Validated by DIAN");
        moras.SelfInvoice = new EInvoiceSelfInvoice { DocumentType = "05", Number = SupportDocument, IssueDate = at.Date, Record = record };

        AddExpense(data, NewPurchase, Gladys, new DateTime(2027, 2, 4), "Huevos de gallina campesina", [Line("Huevos AA, panal x 30", 12, 19_500m, "CO:excluded")],
            PaymentMethod.Cash, string.Empty);
    }

    private static Expense AddExpense(CompanyData data, string id, string supplierId, DateTime on, string what, LineItem[] lines, PaymentMethod method, string reference)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        var net = InvoiceMath.Subtotal(lines);
        var parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, code => catalog.Resolve(code, on), pricesIncludeTax: false);
        var tax = TaxPartMath.Tax(parts);
        var expense = new Expense
        {
            Id = id,
            SupplierId = supplierId,
            Date = on,
            Description = what,
            LineItems = [.. lines],
            Quantity = 1,
            UnitPrice = net,
            Amount = net,
            TaxAmount = tax,
            TaxAmountUSD = tax,
            TaxRate = InvoiceMath.CodedTaxRate(net, tax, false),
            TaxParts = parts,
            Total = net + tax,
            TotalUSD = net + tax,
            OriginalCurrency = "COP",
            ReferenceNumber = reference,
            PaymentMethod = method,
            PaidDate = on
        };
        data.Expenses.Add(expense);
        return expense;
    }

    #endregion

    #region Payroll

    private static void Payroll(CompanyData data, CoStage stage)
    {
        data.Settings.Company.CoPayroll = new CoPayrollSetup
        {
            Exempt1141 = true,
            Caja = "Comfama",
            Arl = "ARL SURA",
            PilaOperator = "Aportes en Línea",
            Frequency = PayFrequency.Monthly,
            PayDay = 0,
            NominaPrefix = "NE",
            NextNominaNumber = stage == CoStage.BeforeRun ? 307 : 313,
            AdjustmentPrefix = "NA",
            NextAdjustmentNumber = stage == CoStage.Adjusted ? 2 : 1,
            SendDay = 3
        };

        Employee(data, Valentina, "Valentina Restrepo Gómez", "43876512", "Administradora", new DateTime(2022, 5, 2), 6_500_000m, 2, "EPS SURA", "Protección", "Protección",
            "valentina.restrepo@hornodelaureles.co", "24518730916", 6_000_000m);
        Employee(data, Jhon, "Jhon Fredy Ospina Cardona", "71654908", "Maestro panadero", new DateTime(2019, 8, 12), 2_650_000m, 2, "EPS SURA", "Protección", "Protección",
            "jhonfredy.ospina@gmail.com", "24509128733", 2_699_095m, nightHours: 44);
        Employee(data, Andres, "Andrés Felipe Cardona Ríos", "1036654221", "Panadero", new DateTime(2024, 2, 5), 1_927_746m, 2, "Nueva EPS", "Porvenir", "Porvenir",
            "andresf.cardona@gmail.com", "36182044519", 2_000_000m, nightHours: 44);
        Employee(data, Daniela, "Daniela Zapata Múnera", "1017245873", "Vendedora", new DateTime(2025, 6, 16), 1_927_746m, 2, "Sanitas", "Protección", "Protección",
            "danizapata.m@hotmail.com", "52073318820", 2_000_000m);
        Employee(data, Luisa, "Luisa Fernanda Arango Vélez", "1128402556", "Pastelera", new DateTime(2023, 3, 1), 2_300_000m, 2, "EPS SURA", "Porvenir", "Porvenir",
            "luisaf.arango@gmail.com", "24577302185", 2_349_095m);
        Employee(data, Kevin, "Kevin Alexis Muñoz Tabares", "1000392718", "Domiciliario", new DateTime(2025, 9, 1), 2_000_000m, 4, "Nueva EPS", "Colpensiones",
            "Fondo Nacional del Ahorro", "kevin.munoz.t@gmail.com", "91240075563", 2_099_095m, workCentre: "Domicilios", rodamiento: 250_000m);

        if (stage == CoStage.BeforeRun)
            return;

        var inputs = data.Employees.ToDictionary(e => e.Id, e => new CoPayInputs
        {
            Days = 30,
            NightHours = e.Co!.UsualNightHours,
            HolidayHours = e.Id == Andres ? 16m : 0m,
            OvertimeHours = e.Id == Luisa ? 6m : 0m,
            CesantiasInterest = CoPayrollCalculator.CesantiasInterest(e.Co.OpeningCesantias, e.Co.OpeningDays)
        });
        var run = CoPayrollService.Build(data, January, PayDay, inputs, CoPayrollRates.Y2027);
        CoPayrollService.Approve(data, run, RunDay.AddHours(16).AddMinutes(20));

        var records = data.CoPayrollFilings = new CoPayrollFilingRecords();
        var number = 307;
        foreach (var line in run.Lines)
        {
            var issued = new DateTimeOffset(new DateTime(2027, 2, 3, 9, 14, 2 + (number - 307) * 3), Bogota);
            var document = new CoNominaDocument
            {
                Number = "NE" + number++,
                Kind = CoNominaKind.Individual,
                Month = January,
                EmployeeId = line.EmployeeId,
                EmployeeName = line.EmployeeName,
                DocumentNumber = line.EmployeeId == Jhon ? MistypedCedula : data.Employees.Single(e => e.Id == line.EmployeeId).Co!.DocumentNumber,
                Earned = line.Co!.Earned,
                Deductions = line.Co.Deductions,
                Status = CoNominaStatus.Accepted,
                IssuedAt = issued,
                AcceptedAt = issued.AddSeconds(4),
                RunId = run.Id
            };
            document.Cune = CoPayrollService.CuneFor(document, Nit, SoftwarePin, production: true);
            records.Documents.Add(document);
        }

        if (stage != CoStage.Adjusted)
            return;
        var replaced = records.Documents.Single(d => d.EmployeeId == Jhon);
        var issuedAt = new DateTimeOffset(new DateTime(2027, 2, 4, 10, 5, 3), Bogota);
        var adjustment = replaced with
        {
            Number = "NA1",
            Kind = CoNominaKind.Replace,
            DocumentNumber = "71654908",
            Status = CoNominaStatus.Accepted,
            IssuedAt = issuedAt,
            AcceptedAt = issuedAt.AddSeconds(4),
            Adjusts = replaced.Number,
            AdjustsCune = replaced.Cune,
            Reason = "Cédula mal digitada en NE308."
        };
        adjustment.Cune = CoPayrollService.CuneFor(adjustment, Nit, SoftwarePin, production: true);
        replaced.Status = CoNominaStatus.Replaced;
        records.Documents.Add(adjustment);
    }

    private static void Employee(CompanyData data, string id, string name, string cedula, string job, DateTime start, decimal salary, int riskClass, string eps,
        string pension, string cesantias, string email, string account, decimal openingCesantias, decimal nightHours = 0m, string? workCentre = null,
        decimal rodamiento = 0m) =>
        data.Employees.Add(new Employee
        {
            Id = id,
            Name = name,
            StartDate = start,
            Province = "ANT",
            PayType = PayType.Salary,
            PayFrequency = PayFrequency.Monthly,
            PayRate = salary * 12m,
            Co = new CoEmployee
            {
                DocumentType = "13",
                DocumentNumber = cedula,
                JobTitle = job,
                Contract = CoContract.Indefinite,
                MonthlySalary = salary,
                RiskClass = riskClass,
                WorkCentre = workCentre,
                Eps = eps,
                PensionFund = pension,
                CesantiasFund = cesantias,
                UsualNightHours = nightHours,
                NonSalaryAmount = rodamiento,
                NonSalaryName = rodamiento > 0 ? "Auxilio de rodamiento" : null,
                Bank = "Bancolombia",
                AccountType = "Ahorros",
                AccountNumber = account,
                Email = email,
                WorkCity = "05001",
                OpeningYear = 2026,
                OpeningCesantias = openingCesantias,
                OpeningDays = 360
            },
            CreatedAt = new DateTime(2026, 12, 15),
            UpdatedAt = new DateTime(2026, 12, 15)
        });

    #endregion
}
