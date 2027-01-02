using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Spain;

namespace ArgoBooks.EsScreens;

internal enum SpanishBusiness { Designer, Shop }

/// <summary>
/// The design's two businesses and their 2026: Lucía Ferrer Puig, a graphic designer in València in her second year as an autónoma,
/// and Tostadores del Rastro S.L., a coffee roaster's shop in Madrid. Every figure the returns show comes from these books.
/// </summary>
internal static class SampleSpain
{
    public const string DesignerName = "Lucía Ferrer Puig";
    public const string DesignerNif = "24587316V";
    public const string ShopName = "Tostadores del Rastro S.L.";
    public const string ShopNif = "B82417692";

    public const string Editorial = "CUS-ES-01";
    public const string Horchateria = "CUS-ES-02";
    public const string Cooperativa = "CUS-ES-03";
    public const string Marta = "CUS-ES-04";
    public const string Joan = "CUS-ES-05";
    public const string Pilar = "CUS-ES-06";
    public const string Botanico = "CUS-ES-11";
    public const string Tostada = "CUS-ES-12";

    /// <summary>The designer's unpaid December invoice, which the printed invoice shows.</summary>
    public const string PrintedInvoice = "F2026-0016";

    /// <summary>The invoice whose record the AEAT accepted with errors.</summary>
    public const string ErrorInvoice = "F2026-0014";

    /// <summary>The invoice the rectifying invoice corrects.</summary>
    public const string CorrectedInvoice = "F2026-0015";

    public const string RectifyingNote = "R2026-0001";

    /// <summary>The invoice the rectifying-invoice window is opened on.</summary>
    public const string ToCorrect = "F2026-0013";

    public const string DraftId = "DRAFT-ES-0001";

    public const string ShopPrintedInvoice = "F2026-0023";

    public const string Iban = "ES91 2100 0418 4502 0005 1332";

    private static readonly SalesTaxRulesService Rules = SalesTaxRulesService.Shared;
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    public static void Apply(CompanyData data, SpanishBusiness business)
    {
        Clear(data);
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        InvoiceTemplateFactory.EnsureDefaults(data);
        if (business == SpanishBusiness.Designer)
            Designer(data);
        else
            Shop(data);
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
        data.SpainFiledReturns = [];
        data.EInvoiceOutbox = [];
    }

    #region Lucía Ferrer Puig

    private static void Designer(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = DesignerName;
        company.BusinessType = CompanyInfo.SoleProprietorship;
        company.Country = "Spain";
        company.ProvinceState = null;
        company.City = "València";
        company.Address = "Carrer de Sueca, 41, 3.º 2.ª";
        company.PostalCode = "46006";
        company.Email = "hola@luciaferrerpuig.es";
        company.Phone = "963 41 27 85";
        company.SalesTaxRegistrations = [Registration(DesignerNif)];
        company.Spain = new CompanySpain
        {
            IncomeTax = SpainIncomeTax.DirectSimplified,
            Professional = true,
            ActivityStart = new DateTime(2025, 5, 5),
            NewProfessional = true,
            LastYearNetIncome = 6850m,
            ActivityKey = "A05",
            IaeHeading = "399",
            DebitIban = Iban.Replace(" ", "")
        };
        Templates(data, "Pago por transferencia a " + Iban + ".");

        Customer(data, Editorial, "Núria Vidal Camps", "Editorial Mar de Fons S.L.", "B46921474", "Carrer de Cirilo Amorós, 18", "València", "46004",
            "administracio@marfons.es", withholds: true);
        Customer(data, Horchateria, "Vicent Martí Roig", "Horchatería La Vall S.L.", "B98374150", "Avinguda de l'Horta, 7", "Alboraia", "46120",
            "comptes@horchaterialavall.es", withholds: true);
        Customer(data, Cooperativa, "Amparo Lluch Sanz", "Cooperativa Agrícola Sant Vicent Coop. V.", "F46023180", "Carrer Major, 52", "Llíria", "46160",
            "oficina@coopsantvicent.es", withholds: true);
        Customer(data, Marta, "Marta Soler Ribes", null, "53219874J", "Carrer de Cuba, 12, 2.º", "València", "46006", "marta.soler@correu.es", withholds: false);
        Customer(data, Joan, "Joan Puig Sanchis", null, "20418735W", "Passeig de les Germanies, 30", "Gandia", "46701", "joanpuig@correu.es", withholds: false);
        Customer(data, Pilar, "Pilar Giner Mas", null, "44872019P", "Carrer de Sant Valerià, 9", "Torrent", "46900", "pilar.giner@correu.es", withholds: false);

        Supplier(data, "SUP-ES-01", "Espai Coworking Russafa S.L.", "B46138921", "Carrer de Puerto Rico, 21", "València", "46006");
        Supplier(data, "SUP-ES-02", "Assessoria Benimaclet S.L.", "B97284319", "Carrer de Emili Baró, 44", "València", "46020");
        Supplier(data, "SUP-ES-03", "Telefonia Túria S.L.", "B98117254", "Avinguda del Port, 120", "València", "46023");
        Supplier(data, "SUP-ES-04", "Llicències Creatives S.L.", "B98402183", "Carrer de Colón, 60", "València", "46004");

        (string Number, int Month, int Day, string Customer, string What, decimal Amount)[] invoices =
        [
            ("F2026-0001", 1, 12, Editorial, "Cubiertas de la colección Primavera", 1200m),
            ("F2026-0002", 2, 3, Horchateria, "Rediseño de la etiqueta de horchata", 850m),
            ("F2026-0003", 2, 20, Marta, "Invitaciones de boda, diseño", 380m),
            ("F2026-0004", 3, 16, Cooperativa, "Identidad visual de la cooperativa", 1500m),
            ("F2026-0005", 4, 8, Editorial, "Maquetación de «Camins d'aigua»", 1400m),
            ("F2026-0006", 5, 5, Horchateria, "Carta de temporada", 600m),
            ("F2026-0007", 5, 27, Cooperativa, "Etiquetas de aceite", 900m),
            ("F2026-0008", 6, 18, Joan, "Álbum de fotos familiar, diseño", 450m),
            ("F2026-0009", 7, 10, Editorial, "Cubiertas de la colección Otoño", 2100m),
            ("F2026-0010", 9, 4, Horchateria, "Vasos y servilletas, diseño", 950m),
            ("F2026-0011", 9, 24, Cooperativa, "Folleto de la feria de Llíria", 700m),
            ("F2026-0012", 10, 6, Editorial, "Catálogo de novedades 2027", 1800m),
            ("F2026-0013", 10, 22, Horchateria, "Campaña de invierno: carteles y redes", 1100m),
            ("F2026-0014", 11, 12, Cooperativa, "Cajas regalo de Navidad", 1250m),
            ("F2026-0015", 12, 1, Pilar, "Felicitaciones de Navidad personalizadas", 320m),
            ("F2026-0016", 12, 18, Editorial, "Maquetación de «La mar de fons»", 800m),
        ];
        foreach (var (number, month, day, customer, what, amount) in invoices)
        {
            var issued = new DateTime(2026, month, day);
            var lines = number == PrintedInvoice
                ? new[] { Line("Maquetación", 16, 50m, "ES:standard", "páginas") }
                : number == CorrectedInvoice
                    ? new[] { Line("Felicitación navideña", 1, 240m, "ES:standard"), Line("Variantes de color", 2, 40m, "ES:standard") }
                    : new[] { Line(what, 1, amount, "ES:standard") };
            var invoice = AddInvoice(data, number, customer, issued, issued.AddDays(30), lines);
            if (number != PrintedInvoice)
                Pay(data, invoice, issued.AddDays(number == CorrectedInvoice ? 10 : 21));
        }

        AddDraft(data, Horchateria, new DateTime(2027, 1, 1),
            Line("Diseño de la carta de primavera", 1, 650m, "ES:standard"),
            Line("Adaptación para redes sociales", 6, 35m, "ES:standard"));

        for (var month = 1; month <= 12; month++)
        {
            var on = new DateTime(2026, month, 1);
            AddExpense(data, "SUP-ES-01", on.AddDays(1), "Puesto fijo en el coworking", 250m, "ES:standard", $"CW-{month:00}/26");
            AddExpense(data, "SUP-ES-03", on.AddDays(4), "Fibra y móvil", 35m, "ES:standard", $"TT-26{month:00}-5521");
            AddExpense(data, "SUP-ES-04", on.AddDays(2), "Licencias de software de diseño", 45m, "ES:standard", $"LC-{month:00}-0931");
            AddExpense(data, "SUP-ES-02", on.AddDays(9), "Asesoría fiscal y contable", 60m, "ES:standard", $"AB-2026/{month * 7:000}");
            // The flat rate for a new autónoma ends after her first twelve months.
            AddExpense(data, null, on.AddMonths(1).AddDays(-1), "Cuota de autónomos (RETA)", month <= 4 ? 80m : 294m, null, $"TGSS {month:00}/2026");
        }

        Verifactu(data, "FERRER PUIG LUCIA", new DateTime(2026, 9, 1), problemOn: ErrorInvoice, withNote: true);

        Filed(data, "303", 1, new DateTime(2026, 4, 14), "3032616543210");
        Filed(data, "130", 1, new DateTime(2026, 4, 14), "1302616543218");
        Filed(data, "303", 2, new DateTime(2026, 7, 13), "3032628807715");
        Filed(data, "130", 2, new DateTime(2026, 7, 13), "1302628807723");
        Filed(data, "303", 3, new DateTime(2026, 10, 15), "3032640019386");
        Filed(data, "130", 3, new DateTime(2026, 10, 15), "1302640019394");
    }

    #endregion

    #region Tostadores del Rastro S.L.

    private static void Shop(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = ShopName;
        company.BusinessType = CompanyInfo.LimitedCompany;
        company.Country = "Spain";
        company.ProvinceState = null;
        company.City = "Madrid";
        company.Address = "Calle de Embajadores, 61";
        company.PostalCode = "28012";
        company.Email = "tienda@tostadoresdelrastro.es";
        company.Phone = "914 67 30 82";
        company.SalesTaxRegistrations = [Registration(ShopNif)];
        company.Spain = new CompanySpain { IncomeTax = SpainIncomeTax.Company, ActivityKey = "A03", IaeHeading = "647.1" };
        Templates(data, "Pago por transferencia a " + Iban + " o por domiciliación bancaria.");

        Customer(data, Botanico, "Irene Castaño Ruiz", "Café Botánico S.L.", "B87520938", "Calle de Alfonso XII, 38", "Madrid", "28014",
            "pedidos@cafebotanico.es", withholds: false);
        Customer(data, Tostada, "Samuel Ortega León", "La Tostada de Lavapiés S.L.", "B86120375", "Calle del Ave María, 15", "Madrid", "28012",
            "hola@latostadalavapies.es", withholds: false);

        Supplier(data, "SUP-ES-11", "Cafés del Estrecho S.A.", "A11048279", "Avenida de la Hispanidad, 6", "Algeciras", "11207");
        Supplier(data, "SUP-ES-12", "Patrimonial Ribera de Curtidores S.L.", "B87943122", "Calle de la Ribera de Curtidores, 29", "Madrid", "28005");
        Supplier(data, "SUP-ES-13", "Álvaro Medina Cuesta", "50394127T", "Calle de Toledo, 88, 4.º B", "Madrid", "28005");
        Supplier(data, "SUP-ES-14", "Nerea Campos Villalba", "29381046H", "Calle de la Fe, 11", "Madrid", "28012");
        Supplier(data, "SUP-ES-15", "Eléctrica Centro S.A.", "A86730157", "Paseo de la Castellana, 141", "Madrid", "28046");
        Supplier(data, "SUP-ES-16", "Envases Arganzuela S.L.", "B85304715", "Calle de Méndez Álvaro, 56", "Madrid", "28045");

        decimal[] coffee = [6420m, 6180m, 7050m, 7310m, 7640m, 6890m, 5120m, 4380m, 7260m, 8200m, 8900m, 11400m];
        decimal[] merch = [380m, 310m, 420m, 460m, 510m, 440m, 290m, 240m, 470m, 520m, 780m, 1460m];
        decimal[] botanico = [1120m, 1090m, 1180m, 1210m, 1260m, 1150m, 960m, 840m, 1190m, 1180m, 1230m, 1240m];
        decimal[] tostada = [290m, 280m, 300m, 310m, 330m, 300m, 250m, 220m, 310m, 310m, 320m, 340m];
        var number = 0;
        for (var month = 1; month <= 12; month++)
        {
            var end = new DateTime(2026, month, 1).AddMonths(1).AddDays(-1);
            if (month == 12)
                DecemberTakings(data);
            else
                AddTakings(data, $"REV-ES-{month:00}", end, "Ventas de la tienda, " + end.ToString("MMMM", new CultureInfo("es-ES")),
                    $"TPV {month:00}/2026", PaymentMethod.CreditCard, coffee[month - 1], merch[month - 1]);

            var issued = new DateTime(2026, month, 5);
            var invoice = AddInvoice(data, $"F2026-{++number:0000}", Botanico, issued, issued.AddDays(30),
                Line("Café Embajadores", botanico[month - 1] / 20m, 20m, "ES:reduced", "kg"));
            if (month < 12)
                Pay(data, invoice, issued.AddDays(28));
            issued = new DateTime(2026, month, 12);
            invoice = AddInvoice(data, $"F2026-{++number:0000}", Tostada, issued, issued.AddDays(30),
                Line("Café Huila", tostada[month - 1] / 20m, 20m, "ES:reduced", "kg"));
            Pay(data, invoice, issued.AddDays(20));

            var on = new DateTime(2026, month, 1);
            AddExpense(data, "SUP-ES-12", on, "Alquiler del local", 1800m, "ES:standard", $"Recibo {month:00}/2026",
                new ExpenseSpain { Kind = SpainWithholdingKind.Rent, Rate = 19m, Base = 1800m, Amount = 342m, CadastralReference = "9826104VK4792F0001PT" });
            AddExpense(data, "SUP-ES-13", on.AddDays(27), "Gestoría: contabilidad e impuestos", 250m, "ES:standard", $"AMC-2026-{month:000}",
                new ExpenseSpain { Kind = SpainWithholdingKind.Professional, Rate = 15m, Base = 250m, Amount = 37.5m });
            AddExpense(data, "SUP-ES-15", on.AddDays(14), "Electricidad del obrador", month is >= 6 and <= 8 ? 340m : 310m, "ES:standard", $"ECC{month:00}26-88413");
            if (month % 3 == 1)
            {
                AddExpense(data, "SUP-ES-11", on.AddDays(8), "Café verde: Colombia, Etiopía y Brasil", 5200m, "ES:reduced", $"ICE-26/{month * 41:0000}");
                AddExpense(data, "SUP-ES-16", on.AddDays(10), "Bolsas con válvula y cajas", 640m, "ES:standard", $"EA-{month:00}-2026");
            }
        }
        AddExpense(data, "SUP-ES-14", new DateTime(2026, 12, 18), "Fotografía de producto para la tienda online", 900m, "ES:standard", "NC-2026/31",
            new ExpenseSpain { Kind = SpainWithholdingKind.Professional, Rate = 15m, Base = 900m, Amount = 135m });

        Verifactu(data, "TOSTADORES DEL RASTRO SL", new DateTime(2026, 10, 1), problemOn: null, withNote: false);

        foreach (var (quarter, filed) in new[] { (1, new DateTime(2026, 4, 17)), (2, new DateTime(2026, 7, 16)), (3, new DateTime(2026, 10, 16)) })
        {
            Filed(data, "303", quarter, filed, $"30326{quarter}7715330{quarter}");
            Filed(data, "111", quarter, filed, $"11126{quarter}7715331{quarter}");
            Filed(data, "115", quarter, filed, $"11526{quarter}7715332{quarter}");
        }
    }

    // December's card takings are booked as the till settles them, so each matches its TPV credit on the Norma 43 statement.
    private static void DecemberTakings(CompanyData data)
    {
        (int Day, decimal Coffee, decimal Merch)[] card = [(1, 920m, 80m), (4, 1240m, 120m), (8, 1380m, 150m), (15, 1590m, 210m), (18, 1820m, 260m), (22, 1610m, 240m), (29, 840m, 90m)];
        for (var i = 0; i < card.Length; i++)
        {
            var on = new DateTime(2026, 12, card[i].Day);
            AddTakings(data, $"REV-ES-12-{i + 1}", on, $"Ventas con tarjeta, {on:dd/MM/yyyy}", "TPV 48173602", PaymentMethod.CreditCard, card[i].Coffee, card[i].Merch);
        }
        AddTakings(data, "REV-ES-12-8", new DateTime(2026, 12, 31), "Ventas en efectivo, diciembre", "Caja 12/2026", PaymentMethod.Cash, 2000m, 310m);
    }

    private static void AddTakings(CompanyData data, string id, DateTime end, string description, string reference, PaymentMethod method, decimal coffee, decimal merch)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        var parts = TaxPartMath.Compute(catalog.Resolve("ES:reduced", end)!, coffee, amountIncludesTax: false)
            .Concat(TaxPartMath.Compute(catalog.Resolve("ES:standard", end)!, merch, amountIncludesTax: false)).ToList();
        var tax = TaxPartMath.Tax(parts);
        data.Revenues.Add(new Revenue
        {
            Id = id,
            Date = end,
            Description = description,
            OriginalCurrency = "EUR",
            Subtotal = coffee + merch,
            Total = coffee + merch + tax,
            TotalUSD = coffee + merch + tax,
            TaxAmount = tax,
            TaxAmountUSD = tax,
            TaxParts = parts,
            ReferenceNumber = reference,
            PaymentMethod = method
        });
    }

    #endregion

    #region Building blocks

    private static TaxRegistration Registration(string nif) => new()
    {
        Id = "REG-ES", Country = "ES", AgencyId = "es-aeat", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, FilingMethodId = "regular", Number = nif
    };

    private static void Templates(CompanyData data, string payment)
    {
        foreach (var template in data.InvoiceTemplates)
        {
            template.ShowLogo = false;
            template.PaymentInstructions = payment;
            template.DefaultNotes = string.Empty;
            template.ShowDueDateProminent = false;
        }
    }

    private static void Customer(CompanyData data, string id, string name, string? company, string nif, string street, string city, string postal,
        string email, bool withholds) =>
        data.Customers.Add(new Customer
        {
            Id = id,
            Name = name,
            CompanyName = company,
            TaxNumber = nif,
            Email = email,
            Phone = string.Empty,
            Address = new Address { Street = street, City = city, ZipCode = postal, Country = "Spain" },
            Spain = withholds ? new CustomerSpain { WithholdsIrpf = true } : null,
            CreatedAt = new DateTime(2025, 11, 3),
            UpdatedAt = new DateTime(2025, 11, 3)
        });

    private static void Supplier(CompanyData data, string id, string name, string nif, string street, string city, string postal) =>
        data.Suppliers.Add(new Supplier
        {
            Id = id,
            Name = name,
            TaxNumber = nif,
            Address = new Address { Street = street, City = city, ZipCode = postal, Country = "Spain" },
            PaymentTerms = "30 días",
            CreatedAt = new DateTime(2025, 11, 3),
            UpdatedAt = new DateTime(2025, 11, 3)
        });

    private static LineItem Line(string description, decimal quantity, decimal unitPrice, string codeId, string unit = "") =>
        new() { Description = description, Quantity = Math.Round(quantity, 2), UnitPrice = unitPrice, TaxCodeId = codeId, Unit = unit };

    private static Invoice Build(CompanyData data, string id, string number, string customerId, DateTime issued, DateTime due, LineItem[] lines)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        var subtotal = InvoiceMath.Subtotal(lines);
        var parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, code => catalog.Resolve(code, issued), pricesIncludeTax: false);
        var tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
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
            OriginalCurrency = "EUR",
            TemplateId = InvoiceTemplateFactory.DefaultFor(data)?.Id ?? string.Empty,
            PassProcessingFee = false,
            Status = InvoiceStatus.Sent,
            CreatedAt = issued,
            UpdatedAt = issued
        };
        invoice.Spain = SpainCompany.Withholding(data, invoice);
        return invoice;
    }

    private static Invoice AddInvoice(CompanyData data, string number, string customerId, DateTime issued, DateTime due, params LineItem[] lines)
    {
        var invoice = Build(data, number, number, customerId, issued, due, lines);
        data.Invoices.Add(invoice);
        InvoiceSendService.BookRevenue(invoice, data);
        return invoice;
    }

    private static void AddDraft(CompanyData data, string customerId, DateTime issued, params LineItem[] lines)
    {
        var draft = Build(data, DraftId, string.Empty, customerId, issued, issued.AddDays(30), lines);
        draft.Status = InvoiceStatus.Draft;
        data.Invoices.Add(draft);
    }

    private static void Pay(CompanyData data, Invoice invoice, DateTime on)
    {
        var amount = SpainCompany.AmountToPay(invoice);
        data.Payments.Add(new Payment
        {
            Id = "PAY-" + invoice.Id,
            InvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            Date = on,
            Amount = amount,
            AmountUSD = amount,
            OriginalCurrency = "EUR",
            PaymentMethod = PaymentMethod.BankTransfer
        });
    }

    private static void AddExpense(CompanyData data, string? supplierId, DateTime on, string what, decimal net, string? codeId, string reference,
        ExpenseSpain? withheld = null)
    {
        var parts = codeId == null
            ? []
            : TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, on)!, net, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        data.Expenses.Add(new Expense
        {
            Id = $"EXP-ES-{data.Expenses.Count + 1:000}",
            SupplierId = supplierId,
            Date = on,
            Description = what,
            Quantity = 1,
            UnitPrice = net,
            Amount = net,
            TaxAmount = tax,
            TaxAmountUSD = tax,
            TaxRate = parts.Count > 0 ? parts[0].Percent : 0m,
            TaxCodeId = codeId,
            TaxParts = parts,
            Total = net + tax,
            TotalUSD = net + tax,
            OriginalCurrency = "EUR",
            ReferenceNumber = reference,
            PaymentMethod = PaymentMethod.BankTransfer,
            Spain = withheld
        });
    }

    private static void Filed(CompanyData data, string model, int quarter, DateTime on, string receipt)
    {
        var period = SpainReturns.For(data, 2026).Single(p => p.Code == model && p.Quarter == quarter);
        var result = SpainReturns.Build(data, period, Services.LanguageServiceTranslationProvider.Instance).Result;
        data.SpainFiledReturns!.Add(new SpainFiledReturn { Model = model, Year = 2026, Quarter = quarter, FiledOn = on, Result = result, Receipt = receipt });
    }

    #endregion

    #region VERI*FACTU

    /// <summary>
    /// Turns VERI*FACTU on from the given day and issues each invoice from then on through the app's own issuing, at the time it was made,
    /// so every record is chained as the engine chains it; the AEAT's answers are then copied on as the route would.
    /// </summary>
    private static void Verifactu(CompanyData data, string legalName, DateTime from, string? problemOn, bool withNote)
    {
        var nif = SpainCompany.Nif(data)!;
        var certificate = Certificate(data.Settings.Company.Name!, nif);
        var spain = new SpainEInvoiceSettings
        {
            Enabled = true,
            StartDate = from,
            Environment = EInvoiceEnvironment.Production,
            LegalName = legalName,
            InstallationNumber = "01",
            CertificateName = certificate.Name,
            CertificateValidTo = certificate.ValidTo
        };
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Spain = spain,
            Credentials = new EInvoiceCredentials { AeatCertificate = certificate.Pfx, AeatCertificatePassword = CertificatePassword }
        };
        data.Verifactu = null;

        var documents = data.Invoices.Where(i => i.Status != InvoiceStatus.Draft && i.IssueDate >= from)
            .Select(i => (Date: i.IssueDate, Invoice: i, Note: (CorrectionNote?)null)).ToList();
        if (withNote)
        {
            var note = RectifyingNoteFor(data);
            documents.Add((note.Date, data.Invoices.Single(i => i.Id == note.InvoiceId), note));
        }

        var clock = typeof(EInvoiceIssuer).GetProperty("Clock", Any)!;
        var producer = typeof(VerifactuDeclaration).GetProperty(nameof(VerifactuDeclaration.ProducerIdNumber))!;
        var realClock = clock.GetValue(null);
        // The records carry the producer's passport number, which the owner adds before release, so a stand-in is used for the sample only.
        producer.SetValue(null, "SAMPLE0001");
        try
        {
            foreach (var (date, invoice, note) in documents.OrderBy(d => d.Date))
            {
                var madeAt = date.AddHours(10).AddMinutes(date.Day * 3 % 50);
                clock.SetValue(null, new FixedClock(new DateTimeOffset(madeAt, Madrid.GetUtcOffset(madeAt))));
                if (note == null)
                {
                    var number = int.Parse(invoice.InvoiceNumber[^4..], CultureInfo.InvariantCulture);
                    invoice.Series = new SeriesNumber { Kind = DocumentKind.Invoice, Year = invoice.IssueDate.Year, Number = number };
                }
                else
                {
                    data.CorrectionNotes!.Add(note);
                }
                var issue = (note == null ? EInvoiceIssuer.Begin(data, invoice) : EInvoiceIssuer.BeginCorrection(data, invoice, note))
                            ?? throw new InvalidOperationException($"{note?.Number ?? invoice.InvoiceNumber} didn't go through VERI*FACTU.");
                if (issue.Stopped)
                    throw new InvalidOperationException($"{note?.Number ?? invoice.InvoiceNumber} was stopped: " + string.Join("; ", issue.Problems.Select(p => p.Meaning)));
                issue.Complete();
            }
        }
        finally
        {
            clock.SetValue(null, realClock);
            producer.SetValue(null, null);
        }

        foreach (var link in data.Verifactu!)
        {
            var answeredAt = link.MadeAt.AddMinutes(1).AddSeconds(4);
            link.SentAt = link.MadeAt.AddMinutes(1);
            link.AnsweredAt = answeredAt;
            link.Csv = Csv(link.Huella);
            link.Status = link.Number == problemOn ? VerifactuLinkStatus.AcceptedWithErrors : VerifactuLinkStatus.Accepted;
            if (link.Status == VerifactuLinkStatus.AcceptedWithErrors)
            {
                link.ErrorCode = "2001";
                link.ErrorText = "El NIF del bloque Destinatarios no está identificado en el censo de la AEAT.";
            }
            var record = link.DocumentKind == EInvoiceDocumentKind.CorrectionNote
                ? data.CorrectionNotes!.Single(n => n.Id == link.DocumentId).EInvoice!
                : data.Invoices.Single(i => i.Id == link.DocumentId).EInvoice!;
            EInvoiceResults.Apply(record, VerifactuRoute.ResultFor(link, cancellation: false), answeredAt, link.IssueDate);
        }
        data.EInvoiceOutbox = [];
        spain.LastAcceptedAt = data.Verifactu.Max(l => l.AnsweredAt);
        spain.LastConnectedAt = spain.LastAcceptedAt;
    }

    private static readonly TimeZoneInfo Madrid = TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    // The AEAT's receipt is a secure verification code of 16 letters and digits.
    private static string Csv(string huella)
    {
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = SHA256.HashData(Encoding.ASCII.GetBytes(huella));
        return new string(bytes.Take(16).Select(b => letters[b % letters.Length]).ToArray());
    }

    /// <summary>A factura rectificativa by differences for the Christmas cards: one colour variant was dropped, so 40 € comes off.</summary>
    private static CorrectionNote RectifyingNoteFor(CompanyData data)
    {
        var original = data.Invoices.Single(i => i.InvoiceNumber == CorrectedInvoice);
        var catalog = new TaxCodeCatalog(data, Rules);
        var date = new DateTime(2026, 12, 10);
        var parts = TaxPartMath.Compute(catalog.Resolve("ES:standard", date)!, 40m, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        return new CorrectionNote
        {
            Id = "CN-ES-0001",
            Number = RectifyingNote,
            Series = new SeriesNumber { Kind = DocumentKind.CorrectiveInvoice, Year = 2026, Number = 1 },
            Kind = DocumentKind.CreditNote,
            Correction = CorrectionKind.CreditPart,
            Date = date,
            InvoiceId = original.Id,
            CustomerId = original.CustomerId,
            Lines = [new CorrectionNoteLine { LineIndex = 1, Description = "Variante de color", Quantity = 1, Taxable = 40m, TaxCodeId = "ES:standard" }],
            Taxable = 40m,
            TaxParts = parts,
            Tax = tax,
            Total = 40m + tax,
            ReasonText = "Se entrega una variante de color menos de las facturadas.",
            Status = CorrectionNoteStatus.Issued,
            Settlement = CorrectionNoteSettlement.RefundNow,
            SentAt = date
        };
    }

    public const string CertificatePassword = "muestra";

    private sealed record SampleCertificate(string Name, DateTime ValidTo, byte[] Pfx);

    /// <summary>A certificate made on the spot in the shape of an FNMT one, so the settings tab reads a real file.</summary>
    private static SampleCertificate Certificate(string holder, string nif)
    {
        using var key = RSA.Create(2048);
        var name = char.IsAsciiDigit(nif[0])
            ? $"CN=FERRER PUIG LUCIA - {nif}, SERIALNUMBER=IDCES-{nif}, G=LUCIA, SN=FERRER PUIG, C=ES"
            : $"CN={nif} {holder.ToUpperInvariant().Replace(".", "")} (R: 50394127T), SERIALNUMBER=IDCES-50394127T, O={holder.ToUpperInvariant()}, C=ES";
        var request = new CertificateRequest(name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var from = new DateTimeOffset(2025, 4, 28, 9, 0, 0, TimeSpan.FromHours(2));
        using var certificate = request.CreateSelfSigned(from, from.AddYears(4));
        return new SampleCertificate(certificate.GetNameInfo(X509NameType.SimpleName, false), certificate.NotAfter,
            certificate.Export(X509ContentType.Pkcs12, CertificatePassword));
    }

    #endregion
}
