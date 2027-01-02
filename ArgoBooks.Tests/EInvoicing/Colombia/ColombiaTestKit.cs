using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;

namespace ArgoBooks.Tests.EInvoicing.Colombia;

/// <summary>Switches Colombia's invoicing and payroll on for a test and puts every switch back afterwards.</summary>
internal sealed class ColombiaScope : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly bool _payroll = CoPayrollRelease.Ready;

    public ColombiaScope()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Colombia, true);
        CoPayrollRelease.Ready = true;
        _scope.Clock.Now = ColombiaTestKit.SentAt;
    }

    public ManualClock Clock => _scope.Clock;

    public void Dispose()
    {
        CoPayrollRelease.Ready = _payroll;
        _scope.Dispose();
    }
}

/// <summary>
/// Stands in for Dataico's invoicing and nómina APIs. Calls are keyed by method and path without the API's base, such as
/// "POST /invoices" or "GET /payroll-entries/NE/307"; anything without an answer gets Dataico's 404.
/// </summary>
internal sealed class FakeDataico : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<Func<(HttpStatusCode Status, string Body)>>> _answers = new(StringComparer.Ordinal);

    public List<(string Call, Uri Uri, string Body, string? Token)> Requests { get; } = [];

    public HttpClient Client() => new(this) { Timeout = TimeSpan.FromSeconds(60) };

    public FakeDataico On(string call, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        if (!_answers.TryGetValue(call, out var queue))
            _answers[call] = queue = new Queue<Func<(HttpStatusCode, string)>>();
        queue.Enqueue(() => (status, body));
        return this;
    }

    public FakeDataico On(string call, JsonNode body, HttpStatusCode status = HttpStatusCode.OK) => On(call, body.ToJsonString(), status);

    public FakeDataico Fail(string call)
    {
        _answers[call] = new Queue<Func<(HttpStatusCode, string)>>([() => throw new HttpRequestException("Connection refused")]);
        return this;
    }

    public IEnumerable<(string Call, Uri Uri, string Body, string? Token)> To(string call) => Requests.Where(r => r.Call == call);

    public JsonObject BodyOf(string call) => JsonNode.Parse(To(call).Last().Body)!.AsObject();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var path = request.RequestUri!.AbsolutePath.Replace("/dataico_api/v2", string.Empty, StringComparison.Ordinal)
            .Replace("/payroll-api/v2", string.Empty, StringComparison.Ordinal);
        var call = request.Method.Method + " " + path;
        var token = request.Headers.TryGetValues("auth-token", out var values) ? values.Single() : null;
        Requests.Add((call, request.RequestUri, body, token));
        if (!_answers.TryGetValue(call, out var queue) || queue.Count == 0)
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"errors\":[{\"error\":\"Not found\"}]}", Encoding.UTF8, "application/json") };
        var (status, text) = (queue.Count > 1 ? queue.Dequeue() : queue.Peek())();
        return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
}

/// <summary>
/// The design's bakery, Panadería Horno de Laureles S.A.S. in Medellín: IVA responsable, invoicing hotels and cafés through its own Dataico
/// account, buying fruit from a farmer who doesn't invoice, with six staff on monthly payroll. The figures are the design's and the screens'.
/// </summary>
internal static class ColombiaTestKit
{
    public const string Nit = "901482736";
    public const string Token = "dataico-test-token";
    public const string AccountId = "7c1e4a92-3b58-4f0d-9e26-58a1d3c7f40b";
    public const string Hotel = "CUS-CO-01";
    public const string Cafe = "CUS-CO-02";
    public const string Ceiba = "CUS-CO-03";
    public const string Rubiel = "SUP-CO-01";
    public const string Andres = "EMP-CO-03";
    public const string Kevin = "EMP-CO-06";

    public static readonly DateTime January = new(2027, 1, 1);
    public static readonly DateTime PayDay = new(2027, 1, 29);
    public static readonly DateTimeOffset SentAt = new(2027, 1, 29, 15, 42, 18, TimeSpan.Zero);

    public static readonly SalesTaxRulesService Rules = SalesTaxRulesService.Shared;

    public static EInvoiceBuildOptions Options => new() { Rules = Rules };

    public static CompanyData Company(bool live = true)
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "COP";
        InvoiceTemplateFactory.EnsureDefaults(data);
        var company = data.Settings.Company;
        company.Name = "Panadería Horno de Laureles S.A.S.";
        company.BusinessType = CompanyInfo.Corporation;
        company.Country = "Colombia";
        company.ProvinceState = "Antioquia";
        company.City = "Medellín";
        company.Address = "Carrera 76 # 39B-24, Laureles";
        company.PostalCode = "050031";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration { Id = "REG-CO", Country = "CO", AgencyId = "co-dian", Frequency = SalesTaxFrequency.FourMonthly, IsHome = true, FilingMethodId = "regular", Number = Nit }
        ];
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Colombia = new ColombiaEInvoiceSettings
            {
                Enabled = true,
                StartDate = new DateTime(2026, 3, 2),
                Environment = live ? EInvoiceEnvironment.Production : EInvoiceEnvironment.Test,
                LegalName = "PANADERÍA HORNO DE LAURELES S.A.S.",
                Nit = Nit,
                Responsibilities = ["O-48"],
                Municipality = "05001",
                Provider = "Dataico",
                AccountId = AccountId,
                Resolutions = [InvoiceRange(), SupportRange()],
                SendsPayroll = true
            },
            Credentials = new EInvoiceCredentials { DataicoToken = Token }
        };
        Customer(data, Hotel, "Natalia Restrepo Gil", "Hotel Los Almendros S.A.S.", "900318452", "Calle 10 # 43D-12, El Poblado", "05001", "compras@hotellosalmendros.co");
        Customer(data, Cafe, "Juan Camilo Arango", "Café Aromas del Sur S.A.S.", "901156207", "Calle 37 Sur # 43A-21", "05266", "pedidos@cafearomasdelsur.co");
        Customer(data, Ceiba, "Diana Marcela Zapata", "Alimentos La Ceiba S.A.S.", "900774319", "Carrera 50 # 48-17", "05360", string.Empty);
        data.Suppliers.Add(new Supplier
        {
            Id = Rubiel, Name = "Rubiel Antonio Gómez Arango", TaxNumber = "15435872", ContractorKind = ContractorKind.Person,
            Address = new Address { Street = "Vereda La Mosquita, finca El Recreo", City = "Guarne", State = "Antioquia", ZipCode = "054050", Country = "Colombia" }
        });
        return data;
    }

    public static DianResolution InvoiceRange() => new()
    {
        Document = DianResolutionKind.Invoice, Number = "18764083215790", Date = new DateTime(2026, 3, 2), Prefix = "FEHL", From = 1, To = 5000,
        ValidFrom = new DateTime(2026, 3, 2), ValidTo = new DateTime(2028, 3, 2), TechnicalKey = "fc8eac422eba16e22ffd8c6f94b3f40a6e38162c", Next = 1288
    };

    public static DianResolution SupportRange() => new()
    {
        Document = DianResolutionKind.SupportDocument, Number = "18764083216012", Date = new DateTime(2026, 3, 2), Prefix = "DSHL", From = 1, To = 1000,
        ValidFrom = new DateTime(2026, 3, 2), ValidTo = new DateTime(2028, 3, 2), Next = 46
    };

    private static void Customer(CompanyData data, string id, string contact, string company, string nit, string street, string municipality, string email) =>
        data.Customers.Add(new Customer
        {
            Id = id, Name = contact, CompanyName = company, TaxNumber = nit, Email = email,
            Address = new Address { Street = street, City = "Medellín", State = "Antioquia", Country = "Colombia" },
            EInvoicing = new CustomerEInvoiceDetails { ColombiaIdType = "31", ColombiaPersonType = "1", ColombiaResponsibilities = ["O-48"], ColombiaMunicipality = municipality }
        });

    public static LineItem Line(string description, decimal quantity, decimal price, string code) =>
        new() { Description = description, Quantity = quantity, UnitPrice = price, TaxCodeId = code };

    /// <summary>FEHL1287 to the hotel on 29 January: bread excluded from IVA, pandebono at 5% and cake and biscuits at 19%, 1,076,580 in all.</summary>
    public static Invoice Fehl1287(CompanyData data) => Invoice(data, "FEHL1287", Hotel, new DateTime(2027, 1, 29), 30,
        Line("Pan tajado integral 600 g", 40, 7_500m, "CO:excluded"), Line("Pandebono", 120, 1_800m, "CO:reduced"),
        Line("Torta de zanahoria, 12 porciones", 4, 68_000m, "CO:standard"), Line("Galletas de mantequilla, paquete x 12", 20, 9_500m, "CO:standard"));

    public static Invoice Invoice(CompanyData data, string number, string customerId, DateTime issued, int days, params LineItem[] lines)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        var subtotal = InvoiceMath.Subtotal(lines);
        var parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, code => catalog.Resolve(code, issued), pricesIncludeTax: false);
        var tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(days),
            LineItems = [.. lines], Subtotal = subtotal, TaxAmount = tax, TaxRate = InvoiceMath.CodedTaxRate(subtotal, tax, false), TaxParts = parts,
            Total = subtotal + tax, TotalUSD = subtotal + tax, Balance = subtotal + tax, OriginalCurrency = "COP", Status = InvoiceStatus.Sent,
            TemplateId = InvoiceTemplateFactory.DefaultFor(data)?.Id ?? string.Empty,
            EInvoiceDetails = new InvoiceEInvoiceDetails { PaymentMeansCode = "47" }
        };
        data.Invoices.Add(invoice);
        return invoice;
    }

    /// <summary>The invoice built, with its record and request file, as the issuer leaves it waiting to send.</summary>
    public static EInvoiceSubmission Submission(CompanyData data, Invoice invoice)
    {
        var document = EInvoiceBuilder.FromInvoice(data, invoice, Options);
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Colombia, Format = EInvoiceFormat.DianUbl21, Route = EInvoiceRouteKind.Provider, Status = EInvoiceStatus.WaitingToSend,
            Environment = data.Settings.EInvoicing!.Colombia!.Environment, IssuedAt = SentAt.UtcDateTime, SentAt = SentAt.UtcDateTime, FileCount = 1
        };
        var file = new ColombiaModule().Write(data, document, record);
        record.File = file.Content;
        record.FileName = file.FileName;
        invoice.EInvoice = record;
        return new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = invoice.Id, Record = record, Document = document, File = file };
    }

    public static JsonObject Body(EInvoiceFile file) => JsonNode.Parse(file.Content)!.AsObject();

    public static IEInvoiceRoute Route(CompanyData data, FakeDataico fake, TimeProvider clock) =>
        new ColombiaModule().CreateRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Colombia, fake.Client(), clock))!;

    /// <summary>A document as Dataico's GET or POST gives it back.</summary>
    public static JsonObject Answer(string status, string? cufe = null, string uuid = "4f0c9d7e-21a8-4b3e-9c55-1f7a2e6b8d90", JsonObject? extra = null)
    {
        var document = new JsonObject { ["uuid"] = uuid, ["number"] = "1287", ["dian_status"] = status };
        if (cufe != null)
            document["cufe"] = cufe;
        foreach (var (key, value) in extra ?? [])
            document[key] = value?.DeepClone();
        return document;
    }

    #region Payroll

    /// <summary>The bakery's six staff and January's approved run, paid on the 29th.</summary>
    public static PayRun Payroll(CompanyData data)
    {
        data.Settings.Company.CoPayroll = new CoPayrollSetup
        {
            Exempt1141 = true, Caja = "Comfama", Arl = "ARL SURA", PilaOperator = "Aportes en Línea", Frequency = PayFrequency.Monthly,
            NominaPrefix = "NE", NextNominaNumber = 307, AdjustmentPrefix = "NA", NextAdjustmentNumber = 1, SendDay = 3
        };
        Employee(data, "EMP-CO-01", "Valentina Restrepo Gómez", "43876512", "Administradora", new DateTime(2022, 5, 2), 6_500_000m, 2, "EPS SURA", "Protección", "Protección", 6_000_000m);
        Employee(data, "EMP-CO-02", "Jhon Fredy Ospina Cardona", "71654908", "Maestro panadero", new DateTime(2019, 8, 12), 2_650_000m, 2, "EPS SURA", "Protección", "Protección", 2_699_095m, nightHours: 44);
        Employee(data, Andres, "Andrés Felipe Cardona Ríos", "1036654221", "Panadero", new DateTime(2024, 2, 5), 1_927_746m, 2, "Nueva EPS", "Porvenir", "Porvenir", 2_000_000m, nightHours: 44);
        Employee(data, "EMP-CO-04", "Daniela Zapata Múnera", "1017245873", "Vendedora", new DateTime(2025, 6, 16), 1_927_746m, 2, "Sanitas", "Protección", "Protección", 2_000_000m);
        Employee(data, "EMP-CO-05", "Luisa Fernanda Arango Vélez", "1128402556", "Pastelera", new DateTime(2023, 3, 1), 2_300_000m, 2, "EPS SURA", "Porvenir", "Porvenir", 2_349_095m);
        Employee(data, Kevin, "Kevin Alexis Muñoz Tabares", "1000392718", "Domiciliario", new DateTime(2025, 9, 1), 2_000_000m, 4, "Nueva EPS", "Colpensiones", "Fondo Nacional del Ahorro",
            2_099_095m, rodamiento: 250_000m);

        var inputs = data.Employees.ToDictionary(e => e.Id, e => new CoPayInputs
        {
            Days = 30,
            NightHours = e.Co!.UsualNightHours,
            HolidayHours = e.Id == Andres ? 16m : 0m,
            OvertimeHours = e.Id == "EMP-CO-05" ? 6m : 0m,
            CesantiasInterest = CoPayrollCalculator.CesantiasInterest(e.Co.OpeningCesantias, e.Co.OpeningDays)
        });
        var run = CoPayrollService.Build(data, January, PayDay, inputs, CoPayrollRates.Y2027);
        CoPayrollService.Approve(data, run, PayDay.AddHours(16));
        return run;
    }

    private static void Employee(CompanyData data, string id, string name, string cedula, string job, DateTime start, decimal salary, int riskClass, string eps,
        string pension, string cesantias, decimal openingCesantias, decimal nightHours = 0m, decimal rodamiento = 0m) =>
        data.Employees.Add(new Employee
        {
            Id = id, Name = name, StartDate = start, Province = "ANT", PayType = PayType.Salary, PayFrequency = PayFrequency.Monthly, PayRate = salary * 12m,
            Address = new Address { Street = "Calle 44 # 80-12", City = "Medellín", Country = "Colombia" },
            Co = new CoEmployee
            {
                DocumentType = "13", DocumentNumber = cedula, JobTitle = job, Contract = CoContract.Indefinite, MonthlySalary = salary, RiskClass = riskClass,
                Eps = eps, PensionFund = pension, CesantiasFund = cesantias, UsualNightHours = nightHours, NonSalaryAmount = rodamiento,
                NonSalaryName = rodamiento > 0 ? "Auxilio de rodamiento" : null, Bank = "Bancolombia", AccountType = "Ahorros", AccountNumber = "24518730916",
                Email = id == Andres ? "andresf.cardona@gmail.com" : string.Empty, WorkCity = "05001", OpeningYear = 2026, OpeningCesantias = openingCesantias, OpeningDays = 360
            }
        });

    /// <summary>A nómina electrónica accepted as Dataico's payroll API gives it back.</summary>
    public static JsonObject NominaAnswer(string status, string cune = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718") =>
        new() { ["cune"] = cune, ["dian-status"] = status, ["xml"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("<NominaIndividual/>")) };

    #endregion
}
