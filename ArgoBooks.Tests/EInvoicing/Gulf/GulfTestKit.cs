using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.InvoiceTemplates;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.X509;

namespace ArgoBooks.Tests.EInvoicing.Gulf;

/// <summary>One request a fake server received, with its body read out.</summary>
internal sealed record GulfCall(HttpMethod Method, string Url, string Body, string? ContentType, HttpRequestMessage Request);

/// <summary>Answers each request with what the test gives it, in turn, and keeps every request it received.</summary>
internal sealed class GulfHttp : HttpMessageHandler
{
    public List<GulfCall> Calls { get; } = [];

    /// <summary>The answers to give, one per request; the last is repeated once the others are used.</summary>
    public Queue<Func<GulfCall, HttpResponseMessage>> Answers { get; } = new();

    private Func<GulfCall, HttpResponseMessage>? _last;

    public void Answer(HttpStatusCode status, string json = "{}") =>
        Answers.Enqueue(_ => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

    public void Throw() => Answers.Enqueue(_ => throw new HttpRequestException("The connection was closed."));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var call = new GulfCall(request.Method, request.RequestUri!.ToString(), body, request.Content?.Headers.ContentType?.MediaType, request);
        Calls.Add(call);
        if (Answers.Count > 0)
            _last = Answers.Dequeue();
        return (_last ?? (_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") }))(call);
    }
}

/// <summary>The design's Riyadh perfume shop, connected to ZATCA with a key and certificate made for the test.</summary>
internal static class GulfTestKit
{
    public const string ShopName = "Nasaem Al Diriyah Perfumes Est.";
    public const string ShopNameArabic = "مؤسسة نسائم الدرعية للعطور";
    public const string ShopVat = "310482765900003";
    public const string UnitName = "Shop counter PC";

    /// <summary>Tuesday 26 January 2027 at 10:42 in Riyadh, the screens' day.</summary>
    public static readonly DateTimeOffset ScreensDay = new(2027, 1, 26, 7, 42, 0, TimeSpan.Zero);

    public static CompanyData Riyadh(bool connected = true)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = ShopName;
        company.Country = "Saudi Arabia";
        company.City = "Riyadh";
        company.Address = "Anas Ibn Malik Road";
        company.PostalCode = "13315";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-SA", Country = "SA", AgencyId = "sa-zatca", IsHome = true, Number = ShopVat, FilingMethodId = "regular",
                Frequency = SalesTaxFrequency.Quarterly
            }
        ];
        company.EInvoicing = new CompanyEInvoiceIdentity
        {
            LegalRegistrationId = "1010734582", NameArabic = ShopNameArabic, BuildingNumber = "7421", AdditionalNumber = "3188", District = "Al Sahafah"
        };
        data.Settings.Localization.Currency = "SAR";
        InvoiceTemplateFactory.EnsureDefaults(data);

        var unit = new SaudiEInvoiceSettings
        {
            Enabled = connected, StartDate = new DateTime(2027, 1, 12), Environment = EInvoiceEnvironment.Production, UnitName = UnitName,
            BranchName = "Al Sahafah showroom", Industry = "Perfume and incense retail", InvoiceTypes = ZatcaInvoiceTypes.Both,
            ConnectBy = new DateTime(2027, 2, 1)
        };
        var credentials = new EInvoiceCredentials();
        if (connected)
        {
            var key = ZatcaKeys.NewPrivateKey();
            credentials.ZatcaPrivateKey = key;
            credentials.ZatcaSecret = "unit-secret-for-tests";
            unit.Certificate = Certificate(key);
            unit.CertificateIssuedAt = new DateTime(2027, 1, 12, 9, 35, 0);
            unit.CertificateValidUntil = new DateTime(2032, 1, 11);
            unit.Counter = 33;
        }
        data.Settings.EInvoicing = new EInvoicingSettings { SaudiArabia = unit, Credentials = credentials };
        return data;
    }

    /// <summary>A certificate for the unit's key, shaped like the ones ZATCA's CA issues, signed by the key itself.</summary>
    public static string Certificate(string privateKey)
    {
        var key = ZatcaKeys.PrivateKey(privateKey);
        var publicKey = new ECPublicKeyParameters("EC", key.Parameters.G.Multiply(key.D).Normalize(), SecObjectIdentifiers.SecP256k1);
        var generator = new X509V3CertificateGenerator();
        generator.SetSerialNumber(new BigInteger("379112742831380471835263969587287663520528387"));
        generator.SetIssuerDN(new X509Name("CN=PEZEINVOICESCA4-CA, DC=extgazt, DC=gov, DC=local"));
        generator.SetSubjectDN(new X509Name("C=SA, OU=Al Sahafah showroom, O=Nasaem Al Diriyah Perfumes Est., CN=Shop counter PC"));
        generator.SetNotBefore(new DateTime(2027, 1, 12, 6, 35, 0, DateTimeKind.Utc));
        generator.SetNotAfter(new DateTime(2032, 1, 11, 0, 0, 0, DateTimeKind.Utc));
        generator.SetPublicKey(publicKey);
        return Convert.ToBase64String(generator.Generate(new Asn1SignatureFactory("SHA256WITHECDSA", key)).GetEncoded());
    }

    public static SaudiEInvoiceSettings Unit(CompanyData data) => data.Settings.EInvoicing!.SaudiArabia!;

    public static EInvoiceCredentials Credentials(CompanyData data) => data.Settings.EInvoicing!.Credentials;
}

/// <summary>Turns both Gulf switches on for one test, with a clock on the screens' day, and puts back what was there.</summary>
internal sealed class GulfScope : IDisposable
{
    private readonly Services.EInvoicing.EInvoicingScope _scope = new();

    public GulfScope(bool on = true)
    {
        _scope.Clock.Now = GulfTestKit.ScreensDay;
        EInvoicingRelease.Set(EInvoiceCountry.SaudiArabia, on);
        EInvoicingRelease.Set(EInvoiceCountry.UnitedArabEmirates, on);
    }

    public Services.EInvoicing.ManualClock Clock => _scope.Clock;

    public void Dispose() => _scope.Dispose();
}
