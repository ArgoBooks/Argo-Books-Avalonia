using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.AccountantExports;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.BrScreens;

/// <summary>
/// The design's business: Lume Comunicação Ltda., a marketing agency in São Paulo under the Simples Nacional, with its books from
/// November 2025 to 14 April 2027. Its NFS-e go through the national system from 1 November 2026, as São Paulo requires of ME and EPP.
/// </summary>
internal static class SampleBrazil
{
    public const string AgencyName = "Lume Comunicação Ltda.";
    public const string Cnpj = "34.812.576/0001-75";

    /// <summary>The sample's "today", a Wednesday in the second month of the tax reform's IBS and CBS in the DAS.</summary>
    public static readonly DateTime Today = new(2027, 4, 14);

    public const string Padaria = "CUS-BR-01";
    public const string Clinica = "CUS-BR-02";
    public const string Academia = "CUS-BR-03";
    public const string SerraAzul = "CUS-BR-04";
    public const string Agromaquinas = "CUS-BR-05";
    public const string Otica = "CUS-BR-06";

    /// <summary>A retainer issued in São Paulo, printed as the plain DANFSe.</summary>
    public const string LocalInvoice = "194";

    /// <summary>The campaign for the brewery in Curitiba, whose IBS is due at the customer's city.</summary>
    public const string OutOfTownInvoice = "197";

    /// <summary>The stand at the Campinas fair, where the customer withholds ISS for Campinas.</summary>
    public const string WithheldInvoice = "198";

    /// <summary>The photo shoot the optician cancelled two days after it was invoiced.</summary>
    public const string CancelledInvoice = "192";

    /// <summary>The April photo shoot the cancellation window is opened on.</summary>
    public const string ToCancel = "202";

    /// <summary>The bakery's April retainer the substitution window is opened on.</summary>
    public const string ToReplace = "199";

    /// <summary>The May campaign sent with a May date in April, which the Sefin Nacional refused.</summary>
    public const string RejectedInvoice = "203";

    public const string LocalDraftId = "DRAFT-BR-01";
    public const string FairDraftId = "DRAFT-BR-02";

    public const string CertificatePassword = "amostra";

    private const string ProLabore = "CAT-BR-PRO";
    private const string Salaries = "CAT-BR-SAL";
    private const string Fgts = "CAT-BR-FGTS";
    private const string Rent = "CAT-BR-RENT";
    private const string Accounting = "CAT-BR-ACC";
    private const string Software = "CAT-BR-SOFT";
    private const string Internet = "CAT-BR-NET";

    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    public static void Apply(CompanyData data)
    {
        Clear(data);
        data.Settings.Localization.Currency = "BRL";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        InvoiceTemplateFactory.EnsureDefaults(data);
        Company(data);
        Customers(data);
        Suppliers(data);
        Categories(data);
        Books(data);
        Expenses(data);
        Facts(data);
        Nfse(data);
        DasPayments(data);
        Dominio(data);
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
    }

    private static void Company(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = AgencyName;
        company.BusinessType = CompanyInfo.LimitedCompany;
        company.Country = "Brazil";
        company.ProvinceState = "SP";
        company.City = "São Paulo";
        company.Address = "Rua dos Pinheiros, 870, conj. 42 - Pinheiros";
        company.PostalCode = "05422-001";
        company.Email = "contato@lumecomunicacao.com.br";
        company.Phone = "(11) 3067-4120";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-BR", Country = "BR", AgencyId = "br-rfb", Frequency = SalesTaxFrequency.Monthly, IsHome = true, FilingMethodId = "regular",
                Number = Cnpj
            }
        ];
        company.Brazil = new CompanyBrazil
        {
            SimplesSince = new DateTime(2021, 3, 1),
            Cnae = "7311-4/00",
            FatorR = true,
            PayrollCategories = [ProLabore, Salaries, Fgts]
        };
        foreach (var template in data.InvoiceTemplates)
        {
            template.ShowLogo = false;
            template.PaymentInstructions = "Pix ou transferência: Banco do Brasil, agência 3338-2, conta corrente 41.207-5. Chave Pix: " + Cnpj + ".";
            template.DefaultNotes = string.Empty;
            template.ShowDueDateProminent = false;
        }
    }

    private static void Customers(CompanyData data)
    {
        Customer(data, Padaria, "Renata Albuquerque", "Padaria Vila Madalena Ltda.", "21.587.394/0001-04", "Rua Harmonia, 412 - Vila Madalena", "São Paulo", "SP",
            "05435-000", "financeiro@padariavilamadalena.com.br", "(11) 3814-2275", BrazilCities.SaoPaulo, "4.872.105-3");
        Customer(data, Clinica, "Marcelo Tavares", "Clínica Odontológica Sorriso Pleno Ltda.", "40.816.732/0001-79", "Av. Paulista, 1842, cj. 103 - Bela Vista",
            "São Paulo", "SP", "01310-200", "financeiro@sorrisopleno.com.br", "(11) 3288-6140", BrazilCities.SaoPaulo, "5.219.774-0");
        Customer(data, Academia, "Juliana Prado", "Academia Movimento Fitness Ltda.", "19.325.487/0001-00", "Rua Vergueiro, 2280 - Vila Mariana", "São Paulo", "SP",
            "04102-000", "adm@movimentofitness.com.br", "(11) 5081-3390", BrazilCities.SaoPaulo, "3.905.611-8");
        Customer(data, SerraAzul, "Felipe Kowalski", "Cervejaria Serra Azul Ltda.", "26.741.953/0001-02", "Rua Padre Anchieta, 1920 - Bigorrilho", "Curitiba", "PR",
            "80730-000", "marketing@cervejariaserraazul.com.br", "(41) 3335-8120", BrazilCities.Curitiba, "10.158.493-2");
        Customer(data, Agromaquinas, "Sérgio Bertolini", "Agromáquinas Vale do Atibaia Ltda.", "45.209.318/0001-15",
            "Av. John Boyd Dunlop, 3900 - Jardim Ipaussurama", "Campinas", "SP", "13060-905", "compras@agromaquinasvale.com.br", "(19) 3779-4500",
            BrazilCities.Campinas, "8.734.210");
        Customer(data, Otica, "Camila Nogueira", "Ótica Bela Vista Ltda.", "38.176.425/0001-29", "Rua Treze de Maio, 1120 - Bela Vista", "São Paulo", "SP",
            "01327-000", "contato@oticabelavista.com.br", "(11) 3251-0988", BrazilCities.SaoPaulo, "6.402.318-1");
    }

    private static void Customer(CompanyData data, string id, string name, string company, string cnpj, string street, string city, string state,
        string postal, string email, string phone, string cityCode, string municipalRegistration) =>
        data.Customers.Add(new Customer
        {
            Id = id,
            Name = name,
            CompanyName = company,
            TaxNumber = cnpj,
            Email = email,
            Phone = phone,
            Address = new Address { Street = street, City = city, State = state, ZipCode = postal, Country = "Brazil" },
            Brazil = new CustomerBrazil { MunicipalityCode = cityCode, MunicipalRegistration = municipalRegistration, WithholdsIss = true },
            CreatedAt = new DateTime(2025, 10, 20),
            UpdatedAt = new DateTime(2025, 10, 20)
        });

    private static void Suppliers(CompanyData data)
    {
        Supplier(data, "SUP-BR-01", "Teodoro Administração de Imóveis Ltda.", "29.603.817/0001-36", "Rua Teodoro Sampaio, 1550 - Pinheiros", "05406-100");
        Supplier(data, "SUP-BR-02", "Contabilidade Pinheiros Ltda.", "11.340.268/0001-99", "Rua Cardeal Arcoverde, 1749 - Pinheiros", "05407-002");
        Supplier(data, "SUP-BR-03", "Nuvem Criativa Software Ltda.", "17.482.935/0001-54", "Rua Funchal, 411 - Vila Olímpia", "04551-060");
        Supplier(data, "SUP-BR-04", "Conecta Fibra Telecom Ltda.", "33.915.274/0001-60", "Av. das Nações Unidas, 12901 - Brooklin", "04578-000");
    }

    private static void Supplier(CompanyData data, string id, string name, string cnpj, string street, string postal) =>
        data.Suppliers.Add(new Supplier
        {
            Id = id,
            Name = name,
            TaxNumber = cnpj,
            Address = new Address { Street = street, City = "São Paulo", State = "SP", ZipCode = postal, Country = "Brazil" },
            PaymentTerms = "À vista",
            CreatedAt = new DateTime(2025, 10, 20),
            UpdatedAt = new DateTime(2025, 10, 20)
        });

    private static void Categories(CompanyData data)
    {
        data.Categories.RemoveAll(c => c.Id.StartsWith("CAT-BR-", StringComparison.Ordinal));
        data.Products.RemoveAll(p => p.Id.StartsWith("PRD-BR-", StringComparison.Ordinal));
        foreach (var (id, name) in new[]
                 {
                     (ProLabore, "Pró-labore"), (Salaries, "Salários"), (Fgts, "FGTS"), (Rent, "Aluguel"), (Accounting, "Honorários contábeis"),
                     (Software, "Software e assinaturas"), (Internet, "Internet e telefone")
                 })
        {
            data.Categories.Add(new Category { Id = id, Type = CategoryType.Expense, Name = name });
            data.Products.Add(new Product
            {
                Id = "PRD-BR-" + id[7..], Name = name, CategoryId = id, ItemType = "Service", Type = CategoryType.Expense,
                CreatedAt = new DateTime(2025, 10, 20), UpdatedAt = new DateTime(2025, 10, 20)
            });
        }
    }

    #region Invoices

    private static readonly (int Year, int Month, string Customer, string What, decimal Amount)[] Projects =
    [
        (2025, 11, Agromaquinas, "Campanha de lançamento da linha 2026", 15200m),
        (2025, 12, SerraAzul, "Campanha de verão e rótulos sazonais", 19100m),
        (2026, 1, Otica, "Campanha de volta às aulas", 12800m),
        (2026, 2, SerraAzul, "Campanha de verão: planejamento e criação", 18600m),
        (2026, 3, Agromaquinas, "Catálogo digital da linha de plantadeiras", 15400m),
        (2026, 4, SerraAzul, "Lançamento da IPA Araucária: campanha digital", 21200m),
        (2026, 5, Otica, "Campanha Dia das Mães", 17900m),
        (2026, 6, Agromaquinas, "Vídeos de demonstração de produto", 16300m),
        (2026, 7, SerraAzul, "Campanha de inverno", 19800m),
        (2026, 8, Agromaquinas, "Campanha de pré-safra: peças e mídia", 22400m),
        (2026, 9, Otica, "Nova identidade das lojas: peças de PDV", 14700m),
        (2026, 10, SerraAzul, "Campanha de Oktoberfest", 20500m),
        (2026, 11, Agromaquinas, "Campanha de fim de safra", 24600m),
        (2026, 12, SerraAzul, "Campanha de Natal e Ano-Novo", 16900m),
        (2027, 1, Otica, "Liquidação de verão", 13500m),
    ];

    private static void Books(CompanyData data)
    {
        var number = 128;
        for (var month = new DateTime(2025, 11, 1); month <= new DateTime(2027, 1, 1); month = month.AddMonths(1))
        {
            PayRetainers(data, Retainers(data, month, ref number));
            var project = Projects.Single(p => p.Year == month.Year && p.Month == month.Month);
            var issued = new DateTime(month.Year, month.Month, 18);
            var invoice = AddInvoice(data, (++number).ToString(Br), project.Customer, issued, issued.AddDays(30), Line(project.What, project.Amount));
            Pay(data, invoice, issued.AddDays(27));
        }

        // February 2027: a photo shoot the optician called off two days later, and the brewery's Carnival campaign.
        PayRetainers(data, Retainers(data, new DateTime(2027, 2, 1), ref number));
        var shoot = AddInvoice(data, CancelledInvoice, Otica, new DateTime(2027, 2, 10), new DateTime(2027, 3, 12), Line("Ensaio fotográfico da coleção de outono", 3600m));
        shoot.Status = InvoiceStatus.Cancelled;
        data.Revenues.RemoveAll(r => r.InvoiceId == shoot.Id);
        var carnival = AddInvoice(data, "193", SerraAzul, new DateTime(2027, 2, 17), new DateTime(2027, 3, 19), Line("Carnaval: ativação em redes sociais", 17200m));
        Pay(data, carnival, new DateTime(2027, 3, 18));
        number = 193;

        // March 2027, the first month of IBS and CBS: an autumn campaign for Curitiba and a fair stand in Campinas, paid after the facts are worked out.
        PayRetainers(data, Retainers(data, new DateTime(2027, 3, 1), ref number));
        var autumn = AddInvoice(data, OutOfTownInvoice, SerraAzul, new DateTime(2027, 3, 10), new DateTime(2027, 4, 9),
            Line("Campanha de outono: planejamento e peças", 9800m), Line("Produção de vídeo para redes sociais", 5000m));
        Pay(data, autumn, new DateTime(2027, 4, 8));
        AddInvoice(data, WithheldInvoice, Agromaquinas, new DateTime(2027, 3, 24), new DateTime(2027, 4, 23),
            Line("Organização do estande na Feira Agrotécnica de Campinas", 9500m), Line("Recepcionistas e apoio no estande (3 dias)", 2500m));
        number = 198;

        // April 2027, up to today: nothing is paid yet.
        Retainers(data, new DateTime(2027, 4, 1), ref number);
        AddInvoice(data, ToCancel, Otica, new DateTime(2027, 4, 8), new DateTime(2027, 5, 8), Line("Ensaio fotográfico da coleção de inverno", 2800m));
        var rejected = Build(data, RejectedInvoice, RejectedInvoice, Clinica, new DateTime(2027, 5, 3), new DateTime(2027, 6, 2),
            [Line("Campanha de clareamento: planejamento e peças", 7500m)]);
        rejected.Series = new SeriesNumber { Kind = DocumentKind.Invoice, Year = 2027, Number = 203 };
        data.Invoices.Add(rejected);

        AddDraft(data, LocalDraftId, Padaria, Line("Cardápio de inverno: fotos e peças para redes sociais", 3200m));
        AddDraft(data, FairDraftId, Agromaquinas, Line("Organização do estande na Expo Agro Campinas 2027", 7600m),
            Line("Recepcionistas e apoio no estande (2 dias)", 1900m));
    }

    private static void PayRetainers(CompanyData data, List<(Invoice Invoice, int PaidOn)> retainers)
    {
        foreach (var (invoice, day) in retainers)
            Pay(data, invoice, new DateTime(invoice.IssueDate.Year, invoice.IssueDate.Month, day));
    }

    private static List<(Invoice Invoice, int PaidOn)> Retainers(CompanyData data, DateTime month, ref int number)
    {
        var issued = new DateTime(month.Year, month.Month, 5);
        var period = month.ToString("MMMM/yyyy", Br);
        var due = issued.AddDays(10);
        var padaria = AddInvoice(data, (++number).ToString(Br), Padaria, issued, due,
            Line($"Gestão de redes sociais ({period})", 4200m), Line("Produção de fotos e vídeos curtos", 2600m));
        var clinica = AddInvoice(data, (++number).ToString(Br), Clinica, issued, due, Line($"Gestão de redes sociais e anúncios ({period})", 5400m));
        var academia = AddInvoice(data, (++number).ToString(Br), Academia, issued, due, Line($"Gestão de redes sociais ({period})", 4200m));
        return [(padaria, 13), (clinica, 14), (academia, 15)];
    }

    private static LineItem Line(string description, decimal amount) =>
        new() { Description = description, Quantity = 1, UnitPrice = amount, Unit = "serviço" };

    private static Invoice Build(CompanyData data, string id, string number, string customerId, DateTime issued, DateTime due, LineItem[] lines)
    {
        var subtotal = lines.Sum(l => l.Quantity * l.UnitPrice);
        return new Invoice
        {
            Id = id,
            InvoiceNumber = number,
            CustomerId = customerId,
            IssueDate = issued,
            DueDate = due,
            LineItems = [.. lines],
            Subtotal = subtotal,
            TaxAmount = 0m,
            TaxRate = 0m,
            PricesIncludeTax = false,
            Total = subtotal,
            TotalUSD = subtotal,
            OriginalCurrency = "BRL",
            TemplateId = InvoiceTemplateFactory.DefaultFor(data)?.Id ?? string.Empty,
            PassProcessingFee = false,
            Status = InvoiceStatus.Sent,
            CreatedAt = issued,
            UpdatedAt = issued
        };
    }

    private static Invoice AddInvoice(CompanyData data, string number, string customerId, DateTime issued, DateTime due, params LineItem[] lines)
    {
        var invoice = Build(data, number, number, customerId, issued, due, lines);
        data.Invoices.Add(invoice);
        InvoiceSendService.BookRevenue(invoice, data);
        return invoice;
    }

    private static void AddDraft(CompanyData data, string id, string customerId, params LineItem[] lines)
    {
        var draft = Build(data, id, string.Empty, customerId, Today, Today.AddDays(30), lines);
        draft.Status = InvoiceStatus.Draft;
        data.Invoices.Add(draft);
    }

    private static void Pay(CompanyData data, Invoice invoice, DateTime on)
    {
        // The customer pays the service less the ISS it withholds, which it pays to the city itself.
        var amount = invoice.Subtotal - (invoice.Brazil is { IssWithheld: true } brazil ? brazil.IssAmount : 0m);
        data.Payments.Add(new Payment
        {
            Id = "PAY-" + invoice.Id,
            InvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            Date = on,
            Amount = amount,
            AmountUSD = amount,
            OriginalCurrency = "BRL",
            PaymentMethod = PaymentMethod.BankTransfer
        });
    }

    /// <summary>Works out each invoice's NFS-e facts once the books are in, since a withheld ISS rate comes from the month before.</summary>
    private static void Facts(CompanyData data)
    {
        foreach (var invoice in data.Invoices.OrderBy(i => i.IssueDate))
        {
            var fair = invoice.Id is WithheldInvoice or FairDraftId;
            invoice.Brazil = BrazilCompany.Facts(data, invoice, fair ? BrazilServices.Fairs : BrazilServices.Advertising, fair ? BrazilCities.Campinas : null);
        }
        Pay(data, data.Invoices.Single(i => i.Id == WithheldInvoice), new DateTime(2027, 4, 7));
    }

    #endregion

    #region Expenses

    private static void Expenses(CompanyData data)
    {
        for (var month = new DateTime(2025, 11, 1); month <= new DateTime(2027, 4, 1); month = month.AddMonths(1))
        {
            var tag = month.ToString("MM/yyyy", Br);
            AddExpense(data, null, month.AddDays(4), "Pró-labore dos sócios " + tag, 4500m, ProLabore, "PL " + tag);
            AddExpense(data, null, month.AddDays(4), "Folha de salários " + tag, 6000m, Salaries, "FOLHA " + tag);
            AddExpense(data, "SUP-BR-01", month.AddDays(9), "Aluguel do escritório " + tag, 3200m, Rent, "REC " + tag);
            AddExpense(data, "SUP-BR-02", month.AddDays(9), "Honorários contábeis " + tag, 890m, Accounting, "NFS-e CP " + tag);
            if (month.AddDays(14) > Today)
                continue;
            AddExpense(data, "SUP-BR-03", month.AddDays(14), "Licenças de software de criação " + tag, 420m, Software, "NC-" + month.ToString("yyMM", Br));
            AddExpense(data, null, month.AddDays(19), "FGTS " + tag, 480m, Fgts, "GFD " + tag);
            AddExpense(data, "SUP-BR-04", month.AddDays(21), "Internet e telefone " + tag, 320m, Internet, "CF-" + month.ToString("yyMM", Br));
            if (month.Month == 12)
            {
                AddExpense(data, null, month.AddDays(19), "13º salário " + month.Year, 6000m, Salaries, "13º " + month.Year);
                AddExpense(data, null, month.AddDays(19), "FGTS sobre o 13º salário " + month.Year, 480m, Fgts, "GFD 13º " + month.Year);
            }
        }
    }

    private static void AddExpense(CompanyData data, string? supplierId, DateTime on, string what, decimal amount, string category, string reference) =>
        data.Expenses.Add(new Expense
        {
            Id = $"EXP-BR-{data.Expenses.Count + 1:000}",
            SupplierId = supplierId,
            Date = on,
            Description = what,
            LineItems = [new LineItem { ProductId = "PRD-BR-" + category[7..], Description = what, Quantity = 1, UnitPrice = amount }],
            Quantity = 1,
            UnitPrice = amount,
            Amount = amount,
            Total = amount,
            TotalUSD = amount,
            OriginalCurrency = "BRL",
            ReferenceNumber = reference,
            PaymentMethod = PaymentMethod.BankTransfer
        });

    #endregion

    #region NFS-e Nacional

    private static readonly DateTime NationalStart = new(2026, 11, 1);

    /// <summary>Turns the national NFS-e on from 1 November 2026 and gives every invoice since then the record the Sefin Nacional answered with.</summary>
    private static void Nfse(CompanyData data)
    {
        var certificate = Certificate();
        var settings = new BrazilEInvoiceSettings
        {
            Enabled = true,
            StartDate = NationalStart,
            Environment = EInvoiceEnvironment.Production,
            LegalName = "LUME COMUNICAÇÃO LTDA",
            MunicipalRegistration = "7.118.432-5",
            MunicipalityCode = BrazilCities.SaoPaulo,
            Simples = BrazilSimplesOption.MeEpp,
            IbsCbs = BrazilIbsCbsRegime.InDas,
            DpsSeries = "00001",
            MainServiceCode = BrazilServices.Advertising,
            CertificateName = certificate.Name,
            CertificateValidTo = certificate.ValidTo
        };
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Brazil = settings,
            Credentials = new EInvoiceCredentials { IcpCertificate = certificate.Pfx, IcpCertificatePassword = CertificatePassword }
        };

        var cnpj = BrazilCompany.Digits(Cnpj);
        foreach (var invoice in data.Invoices.Where(i => i.Status != InvoiceStatus.Draft && i.IssueDate >= NationalStart && i.Id != RejectedInvoice)
                     .OrderBy(i => int.Parse(i.InvoiceNumber, CultureInfo.InvariantCulture)))
        {
            var dps = long.Parse(invoice.InvoiceNumber, CultureInfo.InvariantCulture);
            var nfse = dps - 176;
            var madeAt = invoice.IssueDate.AddHours(9).AddMinutes(12 + invoice.IssueDate.Day % 7 * 6 + (int)(dps % 3));
            var key = NfseKeys.AccessKey(BrazilCities.SaoPaulo, cnpj, nfse, invoice.IssueDate, settings.DpsSeries, invoice.InvoiceNumber);
            var record = new EInvoiceRecord
            {
                Country = EInvoiceCountry.Brazil,
                Format = EInvoiceFormat.NfseNacional,
                Route = EInvoiceRouteKind.Direct,
                Environment = EInvoiceEnvironment.Production,
                Status = EInvoiceStatus.Accepted,
                IssuedAt = madeAt,
                SentAt = madeAt.AddSeconds(2),
                DecidedAt = madeAt.AddSeconds(5),
                Ids = new EInvoiceIdentifiers
                {
                    NfseNumber = nfse.ToString(CultureInfo.InvariantCulture),
                    NfseKey = key,
                    DpsId = NfseKeys.DpsId(BrazilCities.SaoPaulo, cnpj, settings.DpsSeries, dps),
                    QrUrl = NfseKeys.PublicLookupUrl(key)
                },
                FileName = $"NFSe_{key}.xml",
            };
            record.File = Encoding.UTF8.GetBytes(Xml(data, invoice, record));
            record.Log(madeAt, "DPS " + invoice.InvoiceNumber + " signed with the e-CNPJ certificate");
            record.Log(madeAt.AddSeconds(2), "Sent to the Sefin Nacional");
            record.Log(madeAt.AddSeconds(5), $"NFS-e nº {nfse} issued by the Sefin Nacional");
            if (invoice.Id == CancelledInvoice)
            {
                var cancelledAt = new DateTime(2027, 2, 12, 10, 41, 22);
                record.Ids.NfseCancelledAt = cancelledAt;
                record.Log(cancelledAt.AddSeconds(-3), "Cancellation (e101101) sent, motive 2, Serviço não prestado: \"Ensaio adiado pela cliente; a nova data ainda não foi marcada.\"");
                record.Log(cancelledAt, "Cancellation registered by the Sefin Nacional");
            }
            invoice.EInvoice = record;
        }

        var refused = data.Invoices.Single(i => i.Id == RejectedInvoice);
        var sentAt = new DateTime(2027, 4, 12, 16, 8, 41);
        var rejected = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Brazil,
            Format = EInvoiceFormat.NfseNacional,
            Route = EInvoiceRouteKind.Direct,
            Environment = EInvoiceEnvironment.Production,
            Status = EInvoiceStatus.Rejected,
            IssuedAt = sentAt.AddSeconds(-2),
            SentAt = sentAt,
            DecidedAt = sentAt.AddSeconds(3),
            Ids = new EInvoiceIdentifiers { DpsId = NfseKeys.DpsId(BrazilCities.SaoPaulo, cnpj, settings.DpsSeries, 203) }
        };
        rejected.Log(sentAt.AddSeconds(-2), "DPS 203 signed with the e-CNPJ certificate");
        rejected.Log(sentAt, "Sent to the Sefin Nacional");
        rejected.Log(sentAt.AddSeconds(3), "Refused by the Sefin Nacional, rule E0015", EInvoiceHistoryState.Failed);
        rejected.Problems.Add(new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = "E0015",
            Meaning = "The invoice is dated 03/05/2027, so its competence is May 2027. The Sefin Nacional doesn't issue an NFS-e for a month that hasn't started yet.",
            WhatToDo =
            [
                "Date the invoice today or earlier and send it again, or wait until 3 May and send it then.",
                "It keeps DPS number 203, because no NFS-e was issued for it."
            ],
            Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Invoice, Name = "IssueDate" }
        });
        refused.EInvoice = rejected;

        settings.LastAcceptedAt = data.Invoices.Where(i => i.EInvoice is { Status: EInvoiceStatus.Accepted }).Max(i => i.EInvoice!.DecidedAt);
        settings.LastConnectedAt = rejected.DecidedAt;
    }

    /// <summary>The NFS-e the Sefin Nacional returns, cut down to the parts a reader of the saved file looks for.</summary>
    private static string Xml(CompanyData data, Invoice invoice, EInvoiceRecord record)
    {
        var facts = invoice.Brazil!;
        var customer = data.GetCustomer(invoice.CustomerId)!;
        var value = invoice.Subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        var net = (invoice.Subtotal - (facts.IssWithheld ? facts.IssAmount : 0m)).ToString("0.00", CultureInfo.InvariantCulture);
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <NFSe versao="1.02" xmlns="http://www.sped.fazenda.gov.br/nfse">
              <infNFSe Id="NFS{record.Ids.NfseKey}">
                <xLocEmi>São Paulo</xLocEmi>
                <xLocPrestacao>{BrazilCities.Find(facts.PlaceCode)?.Name}</xLocPrestacao>
                <nNFSe>{record.Ids.NfseNumber}</nNFSe>
                <cLocIncid>{facts.IssCityCode}</cLocIncid>
                <ambGer>2</ambGer>
                <tpEmis>1</tpEmis>
                <procEmi>1</procEmi>
                <cStat>100</cStat>
                <dhProc>{record.DecidedAt:yyyy-MM-ddTHH:mm:ss}-03:00</dhProc>
                <valores><vLiq>{net}</vLiq></valores>
                <DPS versao="1.02">
                  <infDPS Id="{record.Ids.DpsId}">
                    <tpAmb>1</tpAmb>
                    <dhEmi>{record.IssuedAt:yyyy-MM-ddTHH:mm:ss}-03:00</dhEmi>
                    <serie>00001</serie>
                    <nDPS>{invoice.InvoiceNumber}</nDPS>
                    <dCompet>{facts.Competence:yyyy-MM-dd}</dCompet>
                    <prest><CNPJ>{BrazilCompany.Digits(Cnpj)}</CNPJ><regTrib><opSimpNac>3</opSimpNac><regApTribSN>1</regApTribSN></regTrib></prest>
                    <toma><CNPJ>{BrazilCompany.Digits(customer.TaxNumber)}</CNPJ><xNome>{customer.CompanyName}</xNome></toma>
                    <serv><cServ><cTribNac>{facts.ServiceCode}</cTribNac><cNBS>{facts.Nbs}</cNBS></cServ></serv>
                    <valores><vServPrest><vServ>{value}</vServ></vServPrest><trib><tribMun><tribISSQN>1</tribISSQN><tpRetISSQN>{(facts.IssWithheld ? 2 : 1)}</tpRetISSQN></tribMun></trib></valores>
                  </infDPS>
                </DPS>
              </infNFSe>
            </NFSe>
            """;
    }

    private sealed record SampleCertificate(string Name, DateTime ValidTo, byte[] Pfx);

    /// <summary>A certificate made on the spot in the shape of an ICP-Brasil e-CNPJ A1, so the settings tab reads a real file.</summary>
    private static SampleCertificate Certificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=LUME COMUNICACAO LTDA:34812576000175, OU=Certificado PJ A1, OU=Presencial, O=ICP-Brasil, L=SAO PAULO, S=SP, C=BR",
            key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var from = new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.FromHours(-3));
        using var certificate = request.CreateSelfSigned(from, from.AddYears(1));
        return new SampleCertificate(certificate.GetNameInfo(X509NameType.SimpleName, false), certificate.NotAfter,
            certificate.Export(X509ContentType.Pkcs12, CertificatePassword));
    }

    #endregion

    #region Simples Nacional and Domínio

    /// <summary>The DAS the agency paid for November 2026 to February 2027, each a couple of days before it was due.</summary>
    private static void DasPayments(CompanyData data)
    {
        var company = data.Settings.Company.Brazil!;
        foreach (var (year, month, paidOn) in new[]
                 {
                     (2026, 11, new DateTime(2026, 12, 18)), (2026, 12, new DateTime(2027, 1, 19)), (2027, 1, new DateTime(2027, 2, 19)),
                     (2027, 2, new DateTime(2027, 3, 18))
                 })
            company.DasPayments.Add(new DasPayment { Year = year, Month = month, PaidOn = paidOn, Amount = SimplesNacional.For(data, year, month).Total });
    }

    /// <summary>The contador's acumuladores and códigos reduzidos, as the agency typed them in after its first export.</summary>
    private static void Dominio(CompanyData data)
    {
        var codes = (data.Settings.AccountantExports ??= new AccountantExportSettings()).Dominio;
        codes.Species = "39";
        codes.Accumulator = "10";
        codes.AccumulatorWithheld = "11";
        codes.Accounts.Clear();
        codes.Accounts[DatevAccountKeys.Bank] = "7";
        codes.Accounts[BookAccountKeys.Receivables] = "112";
        codes.Accounts[DominioExport.IssWithheldKey] = "289";
        codes.Accounts[DominioExport.DasKey] = "180";
        codes.Accounts[BookAccountKeys.Expense(ProLabore)] = "368";
        codes.Accounts[BookAccountKeys.Expense(Salaries)] = "370";
        codes.Accounts[BookAccountKeys.Expense(Fgts)] = "374";
        codes.Accounts[BookAccountKeys.Expense(Rent)] = "402";
        codes.Accounts[BookAccountKeys.Expense(Accounting)] = "411";
        codes.Accounts[BookAccountKeys.Expense(Internet)] = "421";
        codes.Accounts[BookAccountKeys.Expense(Software)] = "425";
    }

    #endregion
}
