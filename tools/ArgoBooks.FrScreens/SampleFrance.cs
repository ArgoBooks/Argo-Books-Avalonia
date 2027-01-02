using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.FrScreens;

internal enum SampleBusiness
{
    /// <summary>Plomberie Fourvière SARL, a plumbing firm in Lyon on the monthly réel normal, invoicing businesses and households.</summary>
    Lyon,
    /// <summary>Camille Roussel EI, a consultant in Paris under the franchise en base.</summary>
    Paris
}

/// <summary>
/// The design's two businesses, with every figure the screens show. Amounts add up line by line; the SIRENs and SIRETs pass
/// the Luhn check and the VAT numbers carry the right key, but every name, address and number is made up.
/// </summary>
internal static class SampleFrance
{
    /// <summary>Tuesday 12 October 2027, when the Lyon firm has sent e-invoices for six weeks.</summary>
    public static readonly DateTime Today = new(2027, 10, 12);

    public static readonly DateTime Now = Today.AddHours(10).AddMinutes(42);

    /// <summary>Friday 20 August 2027, when the Paris consultant tries the connection before her first e-invoice is due.</summary>
    public static readonly DateTime ParisSetUpDay = new DateTime(2027, 8, 20).AddHours(15).AddMinutes(8);

    public const string HotelsId = "CUS-FR-01";
    public const string LemanId = "CUS-FR-02";
    public const string MainInvoiceId = "FA-2027-0305";
    public const string ForeignInvoiceId = "FA-2027-0307";
    public const string RefusedInvoiceId = "FA-2027-0302";
    public const string RejectedInvoiceId = "FA-2027-0303";
    public const string ParisInvoiceId = "FA-2027-0041";
    public const string DistrisanitNumber = "FAC-778412";

    private const string Standard = "FR:standard";
    private const string Intermediate = "FR:intermediate";
    private const string Franchise = "FR:franchise";
    private const string ReverseCharge = "FR:reverse-charge-sale";

    private static byte[]? _mainFile;
    private static byte[]? _supplierFile;

    public static void Apply(CompanyData data, SampleBusiness business)
    {
        data.Customers.Clear();
        data.Expenses.RemoveAll(e => e.Id.StartsWith("EXP-FR", StringComparison.Ordinal));
        data.Products.RemoveAll(p => p.Id.StartsWith("PRD-FR", StringComparison.Ordinal));
        data.Suppliers.RemoveAll(s => s.Id.StartsWith("SUP-FR", StringComparison.Ordinal));
        data.Invoices.Clear();
        data.Payments.RemoveAll(p => !string.IsNullOrEmpty(p.InvoiceId));
        data.IncomingEInvoices = [];
        AddProducts(data);
        if (business == SampleBusiness.Lyon)
            ApplyLyon(data);
        else
            ApplyParis(data);
        foreach (var template in data.InvoiceTemplates)
            template.ShowLogo = false;
        for (var i = 0; i < data.Customers.Count; i++)
            data.Customers[i].CreatedAt = new DateTime(2025, 2, 3).AddDays(i * 37);
        data.InvalidateLookupCaches();
    }

    private static void ApplyLyon(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = "Plomberie Fourvière SARL";
        company.BusinessType = Core.Models.CompanyInfo.LimitedCompany;
        company.Country = "France";
        company.ProvinceState = null;
        company.City = "Lyon";
        company.Address = "12 rue des Artisans";
        company.PostalCode = "69007";
        company.Email = "contact@plomberie-fourviere.fr";
        company.Phone = "04 78 61 23 45";
        company.SalesTaxRegistrations = [Registration("FR65912345675", "regular", SalesTaxFrequency.Monthly)];
        company.EInvoicing = new CompanyEInvoiceIdentity
        {
            LegalRegistrationId = "912345675", FranceSiret = "91234567500017", Iban = "FR7612548029980001234567818", Bic = "AXABFRPP"
        };

        data.Settings.EInvoicing = new EInvoicingSettings
        {
            France = new FranceEInvoiceSettings
            {
                Enabled = true, StartDate = new DateTime(2027, 9, 1), Environment = EInvoiceEnvironment.Production,
                Platform = FrenchPlatform.SuperPdp, ClientId = "app_6f2c9a41e7b3d805", PlatformCompanyName = "PLOMBERIE FOURVIERE",
                Verification = FrenchVerification.Verified, ReceivingAddress = "0225:912345675", ReceivingSince = new DateTime(2026, 8, 27),
                Size = FrenchCompanySize.Micro, VatRegime = FrenchVatRegime.MonthlyReal, VatOnDebits = false,
                LegalLine = "SARL au capital de 8 000 € · RCS Lyon 912 345 675 · APE 4322A",
                SendReportsAutomatically = true, LastConnectedAt = Today.AddDays(-34).AddHours(9), LastAcceptedAt = Now.AddMinutes(-52),
                LastFetchedAt = Now.AddMinutes(-14), Reports = LyonReports()
            },
            Credentials = new EInvoiceCredentials { FrenchPlatformSecret = "spdp_sk_4Lq8Vt2Xn7Rb9Kc3Wm6Hd1Zf" }
        };

        data.Customers.AddRange(LyonCustomers());
        data.Customers.Single(c => c.Id == HotelsId).Phone = "+33 143573120";
        data.Suppliers.AddRange(Suppliers());
        var invoices = LyonInvoices();
        data.Invoices.AddRange(invoices);
        data.Payments.AddRange(LyonPayments(invoices));
        _mainFile ??= FileFor(data, invoices.Single(i => i.Id == MainInvoiceId));
        invoices.Single(i => i.Id == MainInvoiceId).EInvoice!.File = _mainFile;
        data.IncomingEInvoices = LyonIncoming();
        data.Expenses.AddRange(LyonExpenses());
    }

    private static List<Expense> LyonExpenses() =>
    [
        Expense("EXP-FR-0412", "SUP-FR-02", "Électricité atelier, septembre", "RE-2027-09-4471", new DateTime(2027, 9, 30), 74.50m, 89.40m, new DateTime(2027, 10, 1, 8, 5, 0)),
        Expense("EXP-FR-0415", "SUP-FR-03", "Location fourgon, 1 au 7 octobre", "LOC-10552", new DateTime(2027, 10, 1), 380.00m, 456.00m, new DateTime(2027, 10, 1, 17, 40, 0))
    ];

    private static Expense Expense(string id, string supplier, string description, string reference, DateTime date, decimal net, decimal total, DateTime added) => new()
    {
        Id = id, SupplierId = supplier, Description = description, ReferenceNumber = reference, Date = date, Amount = net, UnitPrice = net, TaxRate = 20m,
        TaxAmount = total - net, Total = total, OriginalCurrency = "EUR", TotalUSD = Math.Round(total * 1.09m, 2), PaymentMethod = PaymentMethod.BankTransfer,
        CreatedAt = added, UpdatedAt = added
    };

    private static void ApplyParis(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = "Camille Roussel EI";
        company.BusinessType = Core.Models.CompanyInfo.SoleProprietorship;
        company.Country = "France";
        company.ProvinceState = null;
        company.City = "Paris";
        company.Address = "27 rue Keller";
        company.PostalCode = "75011";
        company.Email = "camille@roussel-conseil.fr";
        company.Phone = "06 52 18 74 90";
        company.SalesTaxRegistrations = [Registration("FR14987654324", "franchise", SalesTaxFrequency.Yearly)];
        company.EInvoicing = new CompanyEInvoiceIdentity
        {
            LegalRegistrationId = "987654324", FranceSiret = "98765432400019", Iban = "FR7630027175330002054137148", Bic = "CMCIFRPP"
        };

        data.Settings.EInvoicing = new EInvoicingSettings
        {
            France = new FranceEInvoiceSettings
            {
                Enabled = true, StartDate = new DateTime(2027, 9, 1), Environment = EInvoiceEnvironment.Production,
                Platform = FrenchPlatform.SuperPdp, ClientId = "app_3b8e51c2d9f4a706", PlatformCompanyName = "ROUSSEL CAMILLE",
                Verification = FrenchVerification.Verified, ReceivingAddress = "0225:987654324", ReceivingSince = new DateTime(2026, 7, 2),
                Size = FrenchCompanySize.Micro, VatRegime = FrenchVatRegime.Franchise,
                LegalLine = "Entrepreneur individuel · Dispensée d'immatriculation au RCS et au RM",
                SendReportsAutomatically = true, LastConnectedAt = new DateTime(2027, 8, 31, 17, 20, 0), LastAcceptedAt = new DateTime(2027, 10, 5, 11, 2, 0)
            },
            Credentials = new EInvoiceCredentials { FrenchPlatformSecret = "spdp_sk_2Nf7Yc4Rw9Kp3Xm8Lt5Vd6Hq" }
        };

        data.Customers.AddRange(ParisCustomers());
        var invoices = ParisInvoices();
        data.Invoices.AddRange(invoices);
        data.Payments.AddRange(ParisPayments(invoices));
    }

    private static TaxRegistration Registration(string number, string method, SalesTaxFrequency frequency) => new()
    {
        Id = "REG-FR", Country = "FR", AgencyId = "fr-dgfip", IsHome = true, Number = number, FilingMethodId = method, Frequency = frequency
    };

    private static void AddProducts(CompanyData data)
    {
        data.Products.Add(new Product { Id = "PRD-FR-01", Name = "Main-d'œuvre plomberie", ItemType = "Service", UnitPrice = 58m, TaxRate = 20m });
        data.Products.Add(new Product { Id = "PRD-FR-02", Name = "Fourniture et pose", ItemType = "Service", TaxRate = 20m });
        data.Products.Add(new Product { Id = "PRD-FR-03", Name = "Déplacement", ItemType = "Service", UnitPrice = 45m, TaxRate = 20m });
        data.Products.Add(new Product { Id = "PRD-FR-04", Name = "Conseil", ItemType = "Service", UnitPrice = 650m });
    }

    // Lyon ---------------------------------------------------------------------------------------------------------------------

    private static FrenchDirectoryEntry Whole(string siren, string name, string street, string postCode, string city, DateTime checkedAt) => new()
    {
        Identifier = FrenchIds.DirectoryAddress(siren), IsActive = true, Name = name, Address = street, PostCode = postCode, City = city, CheckedAt = checkedAt
    };

    /// <summary>What the national directory holds for Hôtels Presqu'île: the whole company, and the Lyon hotel as its own address.</summary>
    public static IReadOnlyList<FrenchDirectoryEntry> HotelsDirectory(DateTime checkedAt) =>
    [
        Whole("534072194", "Hôtels Presqu'île SAS", "31 boulevard Voltaire", "75011", "Paris", checkedAt),
        new()
        {
            Identifier = "0225:534072194_53407219400044", IsActive = true, Name = "Hôtel Presqu'île Bellecour", Address = "9 rue Gasparin",
            PostCode = "69002", City = "Lyon", CheckedAt = checkedAt
        }
    ];

    private static Customer Business(string id, string person, string company, string street, string postCode, string city, string siren, string? siret,
        FrenchDirectoryEntry? entry, string email) => new()
    {
        Id = id, Name = person, CompanyName = company, Email = email, TaxNumber = FrenchIds.VatNumber(siren),
        Address = new Address { Street = street, ZipCode = postCode, City = city, Country = "France" },
        EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, LegalId = siren, FranceSiret = siret, FranceDirectory = entry }
    };

    private static Customer Household(string id, string name, string street, string postCode, string city) => new()
    {
        Id = id, Name = name, Email = $"{Slug(name)}@exemple.fr",
        Address = new Address { Street = street, ZipCode = postCode, City = city, Country = "France" },
        EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true }
    };

    private static string Slug(string name) =>
        new string(name.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD).Where(c => c is >= 'a' and <= 'z' or ' ').ToArray()).Replace(' ', '.');

    private static List<Customer> LyonCustomers()
    {
        var checkedOn = new DateTime(2027, 10, 4, 8, 55, 0);
        return
        [
            Business(HotelsId, "Margaux Lefèvre", "Hôtels Presqu'île SAS", "31 boulevard Voltaire", "75011", "Paris", "534072194", "53407219400044",
                HotelsDirectory(checkedOn)[1], "comptabilite@hotels-presquile.fr"),
            new()
            {
                Id = LemanId, Name = "Olivier Besson", CompanyName = "Léman Immobilier SA", Email = "o.besson@leman-immobilier.ch",
                TaxNumber = "CHE-109.322.551 TVA", Address = new Address { Street = "Rue du Rhône 62", ZipCode = "1204", City = "Genève", Country = "Switzerland" },
                EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false }
            },
            Household("CUS-FR-03", "Julien Moreau", "14 rue Chevreul", "69007", "Lyon"),
            Household("CUS-FR-04", "Sophie Garnier", "3 place Sathonay", "69001", "Lyon"),
            Household("CUS-FR-05", "Bernard Colin", "22 chemin de Montessuy", "69300", "Caluire-et-Cuire"),
            Household("CUS-FR-06", "Claire Mathieu", "5 rue Vaubecour", "69002", "Lyon"),
            Household("CUS-FR-07", "Nathalie Roux", "40 cours Gambetta", "69007", "Lyon"),
            Household("CUS-FR-08", "Thomas Girard", "9 rue de Marseille", "69007", "Lyon"),
            Household("CUS-FR-09", "Amélie Dubois", "61 avenue des Frères Lumière", "69008", "Lyon"),
            Business("CUS-FR-10", "Hélène Masson", "Boulangerie Masson & Fils SARL", "88 avenue Jean Jaurès", "69007", "Lyon", "809217367", null,
                Whole("809217367", "Boulangerie Masson & Fils SARL", "88 avenue Jean Jaurès", "69007", "Lyon", new DateTime(2027, 9, 9, 8, 40, 0)),
                "boulangerie.masson@exemple.fr"),
            Business("CUS-FR-11", "Isabelle Verdier", "Cabinet dentaire Verdier SELARL", "5 place Jean Macé", "69007", "Lyon", "819342064", null,
                Whole("819342064", "Cabinet dentaire Verdier SELARL", "5 place Jean Macé", "69007", "Lyon", new DateTime(2027, 9, 24, 14, 5, 0)),
                "cabinet.verdier@exemple.fr"),
            Business("CUS-FR-12", "Karim Benali", "Régie Saône Habitat SARL", "27 quai Saint-Vincent", "69001", "Lyon", "731520482", null,
                Whole("731520482", "Régie Saône Habitat SARL", "27 quai Saint-Vincent", "69001", "Lyon", new DateTime(2027, 9, 14, 11, 30, 0)),
                "factures@saone-habitat.fr"),
            Business("CUS-FR-13", "Aurélie Chevalier", "Crèche Les Petits Canuts", "2 rue d'Austerlitz", "69004", "Lyon", "447182908", null,
                Whole("447182908", "Crèche Les Petits Canuts", "2 rue d'Austerlitz", "69004", "Lyon", new DateTime(2027, 9, 16, 9, 10, 0)),
                "gestion@petits-canuts.fr")
        ];
    }

    private sealed record Line(string Description, decimal Quantity, decimal Price, string Code, string Product = "PRD-FR-02", string Unit = "");

    private static decimal RateOf(string code) => code switch
    {
        Standard => 20m,
        Intermediate => 10m,
        _ => 0m
    };

    private static Invoice Invoice(string id, string number, string customerId, DateTime issued, int dueDays, params Line[] lines)
    {
        var items = lines.Select(l => new LineItem
        {
            Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Price, TaxCodeId = l.Code, TaxRate = RateOf(l.Code),
            ProductId = l.Product, Unit = l.Unit
        }).ToList();
        var parts = lines.GroupBy(l => RateOf(l.Code)).Where(g => g.Key > 0).Select(g =>
        {
            var taxable = g.Sum(l => l.Quantity * l.Price);
            return new RecordedTaxPart
            {
                AgencyId = "fr-dgfip", PartId = g.Key == 20m ? "fr-tva-normal" : "fr-tva-intermediate", Name = "TVA", Percent = g.Key,
                Taxable = taxable, Amount = Math.Round(taxable * g.Key / 100m, 2, MidpointRounding.AwayFromZero)
            };
        }).ToList();
        var subtotal = lines.Sum(l => l.Quantity * l.Price);
        var tax = parts.Sum(p => p.Amount);
        return new Invoice
        {
            Id = id, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(dueDays), SupplyDate = issued,
            LineItems = items, Subtotal = subtotal, TaxAmount = tax, TaxParts = parts, Total = subtotal + tax, Balance = subtotal + tax,
            Status = InvoiceStatus.Sent, OriginalCurrency = "EUR", TotalUSD = Math.Round((subtotal + tax) * 1.09m, 2),
            CreatedAt = issued.AddHours(9), UpdatedAt = issued.AddHours(9),
            Series = new SeriesNumber { Kind = DocumentKind.Invoice, Year = issued.Year, Number = int.Parse(number[^4..], CultureInfo.InvariantCulture) }
        };
    }

    private static FrenchStatusEvent E(int code, DateTime at, string? reason = null, string? note = null, decimal? amount = null) => new()
    {
        Code = code, At = at, By = FrenchStatuses.Find(code)!.SetBy, Reason = reason, Note = note, Amount = amount
    };

    /// <summary>The platform's first four statuses, set within a minute or two of the invoice leaving Argo.</summary>
    private static IEnumerable<FrenchStatusEvent> Delivered(DateTime at) =>
    [
        E(FrenchStatuses.Deposited, at), E(FrenchStatuses.Issued, at.AddSeconds(20)),
        E(FrenchStatuses.Received, at.AddMinutes(1)), E(FrenchStatuses.MadeAvailable, at.AddMinutes(1).AddSeconds(30))
    ];

    private static void Sent(Invoice invoice, string platformId, string address, params IEnumerable<FrenchStatusEvent>[] events)
    {
        var track = new FrenchInvoiceTrack
        {
            PlatformInvoiceId = platformId, ProcessingRule = "B2B", RecipientAddress = address, Events = events.SelectMany(e => e).ToList()
        };
        invoice.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.France, Format = EInvoiceFormat.FacturX, Route = EInvoiceRouteKind.Provider,
            Environment = EInvoiceEnvironment.Production, Status = FrenchStatuses.StatusOf(track), FileName = $"Facture {invoice.InvoiceNumber}.pdf",
            IssuedAt = invoice.IssueDate.AddHours(9), SentAt = track.Events.FirstOrDefault()?.At, France = track
        };
        invoice.EInvoice.Log(invoice.IssueDate.AddHours(9), "Sent to Super PDP");
    }

    private static void Reported(Invoice invoice)
    {
        invoice.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.France, Format = EInvoiceFormat.PdfOnly, Route = EInvoiceRouteKind.Provider,
            Environment = EInvoiceEnvironment.Production, Status = EInvoiceStatus.NotNeeded, IssuedAt = invoice.IssueDate.AddHours(9)
        };
    }

    private static void PaidInFull(Invoice invoice)
    {
        invoice.AmountPaid = invoice.Total;
        invoice.Balance = 0;
        invoice.Status = InvoiceStatus.Paid;
    }

    private static List<Invoice> LyonInvoices()
    {
        var work = "PRD-FR-02";
        var labour = "PRD-FR-01";
        var travel = "PRD-FR-03";
        var leman1 = Invoice("FA-2027-0296", "FA-2027-0296", LemanId, new DateTime(2027, 9, 2), 30,
            new Line("Entretien annuel chaufferie, Résidence Le Belvédère", 1, 640m, Standard, work));
        var roux = Invoice("FA-2027-0297", "FA-2027-0297", "CUS-FR-07", new DateTime(2027, 9, 6), 0,
            new Line("Remplacement chauffe-eau 150 L, fourniture et pose", 1, 540m, Intermediate, work));
        var masson = Invoice("FA-2027-0298", "FA-2027-0298", "CUS-FR-10", new DateTime(2027, 9, 9), 30,
            new Line("Remplacement adoucisseur du fournil, fourniture et pose", 1, 980m, Standard, work),
            new Line("Main-d'œuvre", 2.5m, 58m, Standard, labour, "h"));
        var girard = Invoice("FA-2027-0299", "FA-2027-0299", "CUS-FR-08", new DateTime(2027, 9, 14), 0,
            new Line("Création d'une arrivée d'eau, cuisine neuve", 1, 890m, Standard, work));
        var creche = Invoice("FA-2027-0300", "FA-2027-0300", "CUS-FR-13", new DateTime(2027, 9, 16), 30,
            new Line("Remplacement de robinets temporisés", 4, 86m, Standard, work),
            new Line("Main-d'œuvre", 3, 58m, Standard, labour, "h"),
            new Line("Déplacement", 1, 45m, Standard, travel));
        var dubois = Invoice("FA-2027-0301", "FA-2027-0301", "CUS-FR-09", new DateTime(2027, 9, 22), 7,
            new Line("Rénovation salle de bains, lot plomberie", 1, 2150m, Intermediate, work));
        var verdier = Invoice(RefusedInvoiceId, "FA-2027-0302", "CUS-FR-11", new DateTime(2027, 9, 24), 30,
            new Line("Mise en conformité du réseau d'eau du cabinet", 1, 1680m, Standard, work),
            new Line("Déplacement", 1, 45m, Standard, travel));
        var regie = Invoice(RejectedInvoiceId, "FA-2027-0303", "CUS-FR-12", new DateTime(2027, 10, 1), 30,
            new Line("Recherche de fuite, colonne montante bâtiment B", 1, 390m, Standard, work),
            new Line("Main-d'œuvre", 4, 58m, Standard, labour, "h"));
        var moreau = Invoice("FA-2027-0304", "FA-2027-0304", "CUS-FR-03", new DateTime(2027, 10, 2), 0,
            new Line("Remplacement mitigeur cuisine, fourniture et pose", 1, 240m, Intermediate, work),
            new Line("Déplacement", 1, 45m, Intermediate, travel));
        var hotels = Invoice(MainInvoiceId, "FA-2027-0305", HotelsId, new DateTime(2027, 10, 4), 30,
            new Line("Remplacement ballon eau chaude 300 L, fourniture et pose", 1, 2480m, Standard, work),
            new Line("Main-d'œuvre", 12, 58m, Standard, labour, "h"),
            new Line("Raccords, vannes et petites fournitures", 1, 164m, Standard, work),
            new Line("Déplacement et évacuation de l'ancien ballon", 1, 90m, Standard, travel));
        var garnier = Invoice("FA-2027-0306", "FA-2027-0306", "CUS-FR-04", new DateTime(2027, 10, 6), 14,
            new Line("Remplacement WC suspendu, fourniture et pose", 1, 1240m, Intermediate, work));
        var leman2 = Invoice(ForeignInvoiceId, "FA-2027-0307", LemanId, new DateTime(2027, 10, 7), 30,
            new Line("Remplacement colonne d'eau, Résidence Le Belvédère", 1, 1512m, Standard, work),
            new Line("Main-d'œuvre", 6, 58m, Standard, labour, "h"));
        var colin = Invoice("FA-2027-0308", "FA-2027-0308", "CUS-FR-05", new DateTime(2027, 10, 8), 7,
            new Line("Installation d'un adoucisseur, maison neuve", 1, 1650m, Standard, work));
        var mathieu = Invoice("FA-2027-0309", "FA-2027-0309", "CUS-FR-06", new DateTime(2027, 10, 11), 0,
            new Line("Débouchage canalisation et curage", 1, 420m, Intermediate, work));

        var belvedere = new FrenchDeliveryAddress { Name = "Résidence Le Belvédère", Line1 = "7 montée du Gourguillon", PostCode = "69005", City = "Lyon" };
        leman1.EInvoiceDetails = new InvoiceEInvoiceDetails { FranceDelivery = belvedere };
        leman2.EInvoiceDetails = new InvoiceEInvoiceDetails { FranceDelivery = belvedere };
        hotels.EInvoiceDetails = new InvoiceEInvoiceDetails
        {
            OrderReference = "BC-2027-0917",
            FranceDelivery = new FrenchDeliveryAddress { Name = "Hôtel Presqu'île Bellecour", Line1 = "9 rue Gasparin", PostCode = "69002", City = "Lyon" }
        };

        foreach (var household in new[] { roux, girard, dubois, moreau, garnier, colin, mathieu, leman1, leman2 })
            Reported(household);

        Sent(masson, "inv_01J7H2K9QW4T8M3B5N6R0XCD", "0225:809217367",
            Delivered(new DateTime(2027, 9, 9, 9, 6, 0)),
            [E(FrenchStatuses.TakenOn, new DateTime(2027, 9, 10, 7, 48, 0)), E(FrenchStatuses.Approved, new DateTime(2027, 9, 13, 18, 2, 0)),
             E(FrenchStatuses.PaymentSent, new DateTime(2027, 9, 29, 12, 15, 0), amount: 1350m),
             E(FrenchStatuses.Cashed, new DateTime(2027, 9, 30, 9, 31, 0), amount: 1350m)]);
        masson.EInvoice!.France!.Events[^1].ByRate = [new FrenchRateAmount { Rate = 20m, Amount = 1350m }];

        Sent(creche, "inv_01J7Q5B3ZC8N2V6H4D9T1KMA", "0225:447182908",
            Delivered(new DateTime(2027, 9, 16, 16, 40, 0)),
            [E(FrenchStatuses.TakenOn, new DateTime(2027, 9, 17, 9, 12, 0)), E(FrenchStatuses.Approved, new DateTime(2027, 9, 20, 10, 5, 0))]);

        Sent(verdier, "inv_01J7Y8D4RK2P6W9F3S5Q7HNB", "0225:819342064",
            Delivered(new DateTime(2027, 9, 24, 14, 11, 0)),
            [E(FrenchStatuses.TakenOn, new DateTime(2027, 9, 25, 8, 20, 0)),
             E(FrenchStatuses.Refused, new DateTime(2027, 9, 28, 11, 20, 0), FrenchReasons.Label("MONTANTTOTAL_ERR"), "Le devis signé était de 1 450 € HT.")]);

        Sent(regie, "inv_01J8C3M6TX9B4K2R7V5W8PDE", "0225:731520482",
            [E(FrenchStatuses.Deposited, new DateTime(2027, 10, 1, 9, 12, 0)),
             E(FrenchStatuses.Rejected, new DateTime(2027, 10, 1, 9, 13, 0), "Destinataire inactif dans l'annuaire depuis le 30/09/2027")]);

        Sent(hotels, "inv_01J8F7Q2WN5D3X8K6B4T9RZA", "0225:534072194_53407219400044",
            Delivered(new DateTime(2027, 10, 4, 9, 14, 0)),
            [E(FrenchStatuses.TakenOn, new DateTime(2027, 10, 5, 8, 31, 0)), E(FrenchStatuses.Approved, new DateTime(2027, 10, 7, 14, 2, 0)),
             E(FrenchStatuses.PaymentSent, new DateTime(2027, 10, 11, 16, 47, 0), amount: 4116m)]);

        foreach (var paid in new[] { roux, masson, girard, dubois, moreau, colin, mathieu, leman1 })
            PaidInFull(paid);
        return [leman1, roux, masson, girard, creche, dubois, verdier, regie, moreau, hotels, garnier, leman2, colin, mathieu];
    }

    private static IEnumerable<Payment> LyonPayments(List<Invoice> invoices)
    {
        var paidOn = new Dictionary<string, (DateTime Day, PaymentMethod Method)>
        {
            ["FA-2027-0296"] = (new DateTime(2027, 9, 24), PaymentMethod.BankTransfer),
            ["FA-2027-0297"] = (new DateTime(2027, 9, 6), PaymentMethod.DebitCard),
            ["FA-2027-0298"] = (new DateTime(2027, 9, 30), PaymentMethod.BankTransfer),
            ["FA-2027-0299"] = (new DateTime(2027, 9, 20), PaymentMethod.BankTransfer),
            ["FA-2027-0301"] = (new DateTime(2027, 9, 29), PaymentMethod.Check),
            ["FA-2027-0304"] = (new DateTime(2027, 10, 2), PaymentMethod.DebitCard),
            ["FA-2027-0308"] = (new DateTime(2027, 10, 11), PaymentMethod.BankTransfer),
            ["FA-2027-0309"] = (new DateTime(2027, 10, 11), PaymentMethod.DebitCard)
        };
        return invoices.Where(i => paidOn.ContainsKey(i.Id)).Select(i => new Payment
        {
            Id = "PAY-" + i.Id, InvoiceId = i.Id, CustomerId = i.CustomerId, Date = paidOn[i.Id].Day, Amount = i.Total, PaymentMethod = paidOn[i.Id].Method,
            OriginalCurrency = "EUR", AmountUSD = i.TotalUSD, CreatedAt = paidOn[i.Id].Day.AddHours(18)
        });
    }

    private static List<FrenchReportSubmission> LyonReports()
    {
        FrenchReportSubmission Report(FrenchReportKind kind, DateTime from, DateTime to, DateTime sent, DateTime? accepted) => new()
        {
            Kind = kind, From = from, To = to, SentAt = sent, State = accepted == null ? FrenchReportState.Sent : FrenchReportState.Accepted,
            AnsweredAt = accepted, PlatformId = $"ert_{from:yyyyMMdd}{(kind == FrenchReportKind.Payments ? "p" : "t")}"
        };
        return
        [
            Report(FrenchReportKind.Transactions, new DateTime(2027, 9, 1), new DateTime(2027, 9, 10), new DateTime(2027, 9, 11, 6, 0, 0), new DateTime(2027, 9, 12, 9, 10, 0)),
            Report(FrenchReportKind.Transactions, new DateTime(2027, 9, 11), new DateTime(2027, 9, 20), new DateTime(2027, 9, 21, 6, 0, 0), new DateTime(2027, 9, 22, 8, 45, 0)),
            Report(FrenchReportKind.Transactions, new DateTime(2027, 9, 21), new DateTime(2027, 9, 30), new DateTime(2027, 10, 1, 6, 0, 0), new DateTime(2027, 10, 2, 10, 20, 0)),
            Report(FrenchReportKind.Transactions, new DateTime(2027, 10, 1), new DateTime(2027, 10, 10), new DateTime(2027, 10, 11, 6, 0, 0), null),
            Report(FrenchReportKind.Payments, new DateTime(2027, 9, 1), new DateTime(2027, 9, 30), new DateTime(2027, 10, 1, 6, 0, 0), new DateTime(2027, 10, 3, 7, 55, 0))
        ];
    }

    private static List<Supplier> Suppliers() =>
    [
        Supplier("SUP-FR-01", "Distrisanit Rhône SAS", "FR64398274613", "5 rue Jean Zay", "69800", "Saint-Priest"),
        Supplier("SUP-FR-02", "Rhône Énergies SA", "FR48418539201", "40 rue de la Villette", "69003", "Lyon"),
        Supplier("SUP-FR-03", "Loca-Utilitaires Lyon SARL", "FR56526401781", "112 route de Vienne", "69008", "Lyon"),
        Supplier("SUP-FR-04", "Outillage Pro Vénissieux SAS", "FR48804173565", "8 boulevard Ambroise Croizat", "69200", "Vénissieux"),
        Supplier("SUP-FR-05", "Quincaillerie Croix-Rousse", "FR15490361870", "17 boulevard de la Croix-Rousse", "69004", "Lyon")
    ];

    private static Supplier Supplier(string id, string name, string vat, string street, string postCode, string city) => new()
    {
        Id = id, Name = name, TaxNumber = vat, Address = new Address { Street = street, ZipCode = postCode, City = city, Country = "France" }
    };

    private static List<IncomingEInvoice> LyonIncoming()
    {
        FrenchInvoiceTrack Track(DateTime at, params FrenchStatusEvent[] more) => new()
        {
            ProcessingRule = "B2B", RecipientAddress = "0225:912345675", Events = [.. Delivered(at), .. more]
        };
        IncomingEInvoice Item(string supplier, string vat, string number, DateTime issued, int dueDays, decimal total, IncomingEInvoiceStatus status,
            FrenchInvoiceTrack track) => new()
        {
            Id = "INC-FR-" + number, Country = EInvoiceCountry.France, Source = IncomingEInvoiceSource.TaxSystem, ReceivedAt = track.Events[3].At,
            SupplierName = supplier, SupplierTaxId = vat, Number = number, IssueDate = issued, DueDate = issued.AddDays(dueDays), Total = total,
            Currency = "EUR", SystemId = "inv_in_" + number.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant(),
            Format = EInvoiceSourceFormat.Zugferd, Profile = "urn:cen.eu:en16931:2017", FileName = number + ".pdf", Status = status, France = track
        };

        var distrisanit = Item("Distrisanit Rhône SAS", "FR64398274613", DistrisanitNumber, new DateTime(2027, 10, 11), 30, 1842.60m,
            IncomingEInvoiceStatus.New, Track(new DateTime(2027, 10, 11, 17, 2, 0)));
        distrisanit.File = _supplierFile ??= SupplierFile();

        var energy = Item("Rhône Énergies SA", "FR48418539201", "RE-2027-09-4471", new DateTime(2027, 9, 30), 15, 89.40m,
            IncomingEInvoiceStatus.AddedAsExpense, Track(new DateTime(2027, 9, 30, 22, 14, 0),
                E(FrenchStatuses.TakenOn, new DateTime(2027, 10, 1, 8, 5, 0)), E(FrenchStatuses.Approved, new DateTime(2027, 10, 1, 8, 6, 0))));
        energy.ExpenseId = "EXP-FR-0412";

        var van = Item("Loca-Utilitaires Lyon SARL", "FR56526401781", "LOC-10552", new DateTime(2027, 10, 1), 7, 456.00m,
            IncomingEInvoiceStatus.AddedAsExpense, Track(new DateTime(2027, 10, 1, 11, 30, 0),
                E(FrenchStatuses.Approved, new DateTime(2027, 10, 1, 17, 40, 0)), E(FrenchStatuses.PaymentSent, new DateTime(2027, 10, 8, 9, 0, 0), amount: 456m)));
        van.ExpenseId = "EXP-FR-0415";

        var tools = Item("Outillage Pro Vénissieux SAS", "FR48804173565", "OPV-88213", new DateTime(2027, 10, 5), 30, 312.96m,
            IncomingEInvoiceStatus.NeedsALook, Track(new DateTime(2027, 10, 5, 15, 22, 0),
                E(FrenchStatuses.Disputed, new DateTime(2027, 10, 6, 8, 50, 0), FrenchReasons.Label("QTE_ERR"),
                    "Deux coffrets de douilles livrés sur les trois facturés.")));
        tools.Note = "Disputed with the supplier. It waits here until a corrected invoice or a credit note comes.";

        var hardware = Item("Quincaillerie Croix-Rousse", "FR15490361870", "QCR-2027-1187", new DateTime(2027, 10, 7), 30, 64.80m,
            IncomingEInvoiceStatus.Rejected, Track(new DateTime(2027, 10, 7, 10, 3, 0),
                E(FrenchStatuses.Refused, new DateTime(2027, 10, 7, 18, 12, 0), FrenchReasons.Label("DOUBLON"), "Déjà reçue sous le numéro QCR-2027-1162.")));
        hardware.RejectedReason = "Refused as a duplicate of QCR-2027-1162";

        return [distrisanit, energy, van, tools, hardware];
    }

    // Paris --------------------------------------------------------------------------------------------------------------------

    private static List<Customer> ParisCustomers() =>
    [
        Business("CUS-FR-21", "Romain Lacroix", "Atelier Numérique Bastille SAS", "11 rue de la Roquette", "75011", "Paris", "843127655", "84312765500010",
            Whole("843127655", "Atelier Numérique Bastille SAS", "11 rue de la Roquette", "75011", "Paris", new DateTime(2027, 9, 14, 10, 0, 0)),
            "compta@atelier-bastille.fr"),
        new()
        {
            Id = "CUS-FR-22", Name = "Lotte Janssens", CompanyName = "Studio Kern SRL", Email = "lotte@studiokern.be", TaxNumber = "BE0784512343",
            Address = new Address { Street = "Rue de Flandre 46", ZipCode = "1000", City = "Bruxelles", Country = "Belgium" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false }
        },
        Household("CUS-FR-23", "Lucas Bernard", "18 rue Oberkampf", "75011", "Paris"),
        Household("CUS-FR-24", "Inès Laurent", "4 rue de Charonne", "75011", "Paris")
    ];

    private static List<Invoice> ParisInvoices()
    {
        var advice = "PRD-FR-04";
        var first = Invoice("FA-2027-0038", "FA-2027-0038", "CUS-FR-21", new DateTime(2027, 9, 14), 30,
            new Line("Atelier de cadrage, parcours client", 1, 650m, Franchise, advice, "jour"));
        var workshop = Invoice("FA-2027-0039", "FA-2027-0039", "CUS-FR-23", new DateTime(2027, 9, 21), 0,
            new Line("Accompagnement reconversion, séance individuelle", 2, 90m, Franchise, advice, "h"));
        var belgian = Invoice("FA-2027-0040", "FA-2027-0040", "CUS-FR-22", new DateTime(2027, 9, 28), 30,
            new Line("Audit UX de l'application mobile", 2, 650m, ReverseCharge, advice, "jour"));
        var main = Invoice(ParisInvoiceId, "FA-2027-0041", "CUS-FR-21", new DateTime(2027, 10, 5), 30,
            new Line("Accompagnement refonte du parcours client", 4, 650m, Franchise, advice, "jour"));
        var session = Invoice("FA-2027-0042", "FA-2027-0042", "CUS-FR-24", new DateTime(2027, 10, 8), 0,
            new Line("Bilan professionnel, séance individuelle", 1, 90m, Franchise, advice, "h"));
        main.EInvoiceDetails = new InvoiceEInvoiceDetails { OrderReference = "ANB-PO-2027-118" };
        Reported(workshop);
        Reported(belgian);
        Reported(session);
        Sent(first, "inv_01J7H9C2VA6R3N8M5K4T2QXB", "0225:843127655", Delivered(new DateTime(2027, 9, 14, 17, 30, 0)),
            [E(FrenchStatuses.Approved, new DateTime(2027, 9, 16, 9, 0, 0))]);
        Sent(main, "inv_01J8G2T7KD4Y9P3W6N8B5VRC", "0225:843127655", Delivered(new DateTime(2027, 10, 5, 11, 2, 0)));
        foreach (var paid in new[] { workshop, belgian, session })
            PaidInFull(paid);
        return [first, workshop, belgian, main, session];
    }

    private static IEnumerable<Payment> ParisPayments(List<Invoice> invoices)
    {
        var paidOn = new Dictionary<string, DateTime>
        {
            ["FA-2027-0039"] = new(2027, 9, 21), ["FA-2027-0040"] = new(2027, 10, 8), ["FA-2027-0042"] = new(2027, 10, 8)
        };
        return invoices.Where(i => paidOn.ContainsKey(i.Id)).Select(i => new Payment
        {
            Id = "PAY-" + i.Id, InvoiceId = i.Id, CustomerId = i.CustomerId, Date = paidOn[i.Id], Amount = i.Total, PaymentMethod = PaymentMethod.BankTransfer,
            OriginalCurrency = "EUR", AmountUSD = i.TotalUSD, CreatedAt = paidOn[i.Id].AddHours(18)
        });
    }

    // Files --------------------------------------------------------------------------------------------------------------------

    /// <summary>The Factur-X file the French module writes for an invoice, as the platform receives it.</summary>
    public static byte[] FileFor(CompanyData data, Invoice invoice)
    {
        var document = EInvoiceBuilder.FromInvoice(data, invoice);
        var module = new FranceModule();
        module.Prepare(data, document);
        return module.Write(data, document, invoice.EInvoice ?? new EInvoiceRecord()).Content;
    }

    /// <summary>Distrisanit's invoice to the Lyon firm, written by the same French module from the supplier's side, so the incoming window reads a real Factur-X.</summary>
    private static byte[] SupplierFile()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Distrisanit Rhône SAS";
        company.Country = "France";
        company.Address = "5 rue Jean Zay";
        company.PostalCode = "69800";
        company.City = "Saint-Priest";
        company.Email = "factures@distrisanit-rhone.fr";
        company.Phone = "04 72 90 15 40";
        company.SalesTaxRegistrations = [Registration("FR64398274613", "regular", SalesTaxFrequency.Monthly)];
        company.EInvoicing = new CompanyEInvoiceIdentity
        {
            LegalRegistrationId = "398274613", FranceSiret = "39827461300015", Iban = "FR7610096000403456789012371", Bic = "CMCIFRPP"
        };
        data.Settings.Localization.Currency = "EUR";
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            France = new FranceEInvoiceSettings
            {
                Enabled = true, ReceivingAddress = "0225:398274613", VatRegime = FrenchVatRegime.MonthlyReal,
                LegalLine = "SAS au capital de 150 000 € · RCS Lyon 398 274 613"
            }
        };
        data.Customers.Add(new Customer
        {
            Id = "plomberie", Name = "Comptabilité", CompanyName = "Plomberie Fourvière SARL", TaxNumber = "FR65912345675",
            Address = new Address { Street = "12 rue des Artisans", ZipCode = "69007", City = "Lyon", Country = "France" },
            EInvoicing = new CustomerEInvoiceDetails
            {
                IsConsumer = false, LegalId = "912345675", FranceSiret = "91234567500017",
                FranceDirectory = Whole("912345675", "Plomberie Fourvière SARL", "12 rue des Artisans", "69007", "Lyon", new DateTime(2027, 10, 11, 16, 50, 0))
            }
        });
        data.Products.Add(new Product { Id = "goods", Name = "Négoce", ItemType = "Product" });
        data.Products.Add(new Product { Id = "delivery", Name = "Livraison", ItemType = "Service" });
        var invoice = Invoice("distrisanit", DistrisanitNumber, "plomberie", new DateTime(2027, 10, 11), 30,
            new Line("Ballon eau chaude thermodynamique 300 L", 1, 1180m, Standard, "goods"),
            new Line("Groupe de sécurité 3/4\"", 4, 38.50m, Standard, "goods"),
            new Line("Raccords laiton PER, lot de 20", 3, 45.50m, Standard, "goods"),
            new Line("Livraison sur chantier", 1, 65m, Standard, "goods"));
        invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { OrderReference = "CDE-PF-2027-221", FranceCategory = FrenchOperationCategory.Goods };
        data.Invoices.Add(invoice);
        return FileFor(data, invoice);
    }
}
