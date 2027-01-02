using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services.Brazil;

namespace ArgoBooks.Core.EInvoicing.Brazilian;

/// <summary>The NFS-e a substitute DPS replaces (subst), with the motive code 01 to 05 or 99 and the reason.</summary>
public sealed record NfseSubstitution(string ReplacedKey, string Motive, string? Reason);

/// <summary>What one DPS says: its number and time, the service value and description, the NFS-e facts and the NFS-e it replaces.</summary>
public sealed record DpsFacts(
    string Number,
    DateTimeOffset IssuedAt,
    decimal Value,
    string Description,
    InvoiceBrazil Facts,
    Customer? Customer,
    decimal SimplesPercent,
    NfseSubstitution? Substitution = null);

/// <summary>A street line split the way the DPS asks for it: street, number, complement and neighbourhood (bairro).</summary>
public sealed record BrazilStreet(string Street, string Number, string? Complement, string? District);

/// <summary>What an NFS-e returned by the Sefin Nacional says, read from its XML.</summary>
public sealed record NfseIssued(string Key, string Number, DateTime? ProcessedAt, string? DpsId);

/// <summary>The NFS-e Nacional's XML, layout 1.02: the DPS Argo signs and sends, the cancellation request, and the NFS-e that comes back.</summary>
public static partial class NfseXml
{
    public static readonly XNamespace Ns = "http://www.sped.fazenda.gov.br/nfse";
    public const string Version = "1.02";
    public const string CancellationEvent = "101101";

    /// <summary>Brasília time, which has had no daylight saving since 2019.</summary>
    public static readonly TimeSpan Brasilia = TimeSpan.FromHours(-3);

    public static string AppVersion
    {
        get
        {
            var text = "ArgoBooks " + (typeof(NfseXml).Assembly.GetName().Version?.ToString(3) ?? "2.0");
            return text.Length > 20 ? text[..20] : text;
        }
    }

    /// <summary>The DPS for an invoice or a substitute, unsigned, as Anexo I of the layout lays it out.</summary>
    public static XDocument Dps(CompanyData data, DpsFacts dps)
    {
        var settings = BrazilCompany.Nfse(data) ?? new BrazilEInvoiceSettings();
        var city = settings.MunicipalityCode ?? string.Empty;
        var cnpj = BrazilCompany.Digits(BrazilCompany.Cnpj(data));
        var number = long.Parse(dps.Number, CultureInfo.InvariantCulture);
        var facts = dps.Facts;
        var competence = facts.Competence ?? dps.IssuedAt.ToOffset(Brasilia).Date;

        var info = new XElement(Ns + "infDPS", new XAttribute("Id", NfseKeys.DpsId(city, cnpj, settings.DpsSeries, number)),
            E("tpAmb", settings.Environment == EInvoiceEnvironment.Production ? "1" : "2"),
            E("dhEmi", Time(dps.IssuedAt)),
            E("verAplic", AppVersion),
            E("serie", settings.DpsSeries),
            E("nDPS", number.ToString(CultureInfo.InvariantCulture)),
            E("dCompet", competence.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            E("tpEmit", "1"),
            E("finNFSe", "0"),
            E("cLocEmi", city),
            dps.Substitution is { } substitution
                ? new XElement(Ns + "subst", E("chSubstda", substitution.ReplacedKey), E("cMotivo", substitution.Motive), Optional("xMotivo", Text(substitution.Reason, 255)))
                : null,
            Provider(data, settings, cnpj),
            Taker(dps.Customer),
            E("indDest", "0"),
            Service(facts, dps.Description),
            Values(dps, settings),
            IbsCbs(dps, competence));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), new XElement(Ns + "DPS", new XAttribute("versao", Version), info));
    }

    /// <summary>The request to cancel an NFS-e (pedRegEvento with e101101), unsigned.</summary>
    public static XDocument Cancellation(CompanyData data, string key, string motive, string reason, DateTimeOffset at)
    {
        var settings = BrazilCompany.Nfse(data) ?? new BrazilEInvoiceSettings();
        var info = new XElement(Ns + "infPedReg", new XAttribute("Id", "PRE" + key + CancellationEvent),
            E("tpAmb", settings.Environment == EInvoiceEnvironment.Production ? "1" : "2"),
            E("verAplic", AppVersion),
            E("dhEvento", Time(at)),
            E("CNPJAutor", BrazilCompany.Digits(BrazilCompany.Cnpj(data))),
            E("chNFSe", key),
            new XElement(Ns + "e" + CancellationEvent, E("xDesc", "Cancelamento de NFS-e"), E("cMotivo", motive), E("xMotivo", Text(reason, 255) ?? string.Empty)));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), new XElement(Ns + "pedRegEvento", new XAttribute("versao", Version), info));
    }

    /// <summary>The number, key and time of an NFS-e the Sefin Nacional returned, or null when the XML isn't one.</summary>
    public static NfseIssued? ReadNfse(string xml)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
        var info = document.Root?.Element(Ns + "infNFSe");
        var id = info?.Attribute("Id")?.Value;
        var number = info?.Element(Ns + "nNFSe")?.Value;
        if (id is not { Length: 53 } || !id.StartsWith("NFS", StringComparison.Ordinal) || string.IsNullOrEmpty(number))
            return null;
        DateTime? processed = DateTimeOffset.TryParse(info!.Element(Ns + "dhProc")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at.UtcDateTime
            : null;
        var dpsId = info.Element(Ns + "DPS")?.Element(Ns + "infDPS")?.Attribute("Id")?.Value;
        return new NfseIssued(id[3..], number, processed, dpsId);
    }

    /// <summary>Splits a street line such as "Rua dos Pinheiros, 870, conj. 42 - Pinheiros" into its parts, with S/N when there is no number.</summary>
    public static BrazilStreet? SplitStreet(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;
        var text = line.Trim();
        string? district = null;
        var dash = text.LastIndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            district = text[(dash + 3)..].Trim();
            text = text[..dash].Trim();
        }
        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;
        var number = parts.Length > 1 ? parts[1] : "S/N";
        var complement = parts.Length > 2 ? string.Join(", ", parts.Skip(2)) : null;
        return new BrazilStreet(Text(parts[0], 255)!, Text(number, 60)!, Text(complement, 156), Text(district, 60));
    }

    private static XElement Provider(CompanyData data, BrazilEInvoiceSettings settings, string cnpj)
    {
        var company = data.Settings.Company;
        var phone = BrazilCompany.Digits(BrazilCompany.NationalPhone(company.Phone));
        var simples = settings.Simples == BrazilSimplesOption.MeEpp;
        // The provider that issues its own DPS gives no name or address, which the Sefin Nacional takes from its register (E0121, E0129).
        return new XElement(Ns + "prest",
            E("CNPJ", cnpj),
            Optional("IM", Registration(settings.MunicipalRegistration)),
            phone.Length is >= 6 and <= 20 ? E("fone", phone) : null,
            Optional("email", Text(company.Email, 80)),
            new XElement(Ns + "regTrib",
                E("opSimpNac", ((int)settings.Simples).ToString(CultureInfo.InvariantCulture)),
                simples ? E("regApTribSN", "1") : null,
                E("regEspTrib", "0")));
    }

    private static XElement? Taker(Customer? customer)
    {
        if (customer == null)
            return null;
        var document = BrazilCompany.Digits(customer.TaxNumber);
        if (document.Length is not (11 or 14))
            return null;
        return new XElement(Ns + "toma",
            E(document.Length == 14 ? "CNPJ" : "CPF", document),
            Optional("IM", Registration(customer.Brazil?.MunicipalRegistration)),
            E("xNome", Text(string.IsNullOrWhiteSpace(customer.CompanyName) ? customer.Name : customer.CompanyName, 300)!),
            Address(customer),
            BrazilCompany.Digits(BrazilCompany.NationalPhone(customer.Phone)) is { Length: >= 6 and <= 20 } phone ? E("fone", phone) : null,
            Optional("email", Text(customer.Email, 80)));
    }

    /// <summary>The customer's national address, or null when its city, CEP, street or neighbourhood is missing.</summary>
    public static XElement? Address(Customer customer)
    {
        var city = customer.Brazil?.MunicipalityCode;
        var cep = BrazilCompany.Digits(customer.Address?.ZipCode);
        if (BrazilCities.Find(city) == null || cep.Length != 8 || SplitStreet(customer.Address?.Street) is not { District: { Length: > 0 } district } street)
            return null;
        return new XElement(Ns + "end",
            new XElement(Ns + "endNac", E("cMun", city!), E("CEP", cep)),
            E("xLgr", street.Street), E("nro", street.Number), Optional("xCpl", street.Complement), E("xBairro", district));
    }

    private static XElement Service(InvoiceBrazil facts, string description) =>
        new(Ns + "serv",
            new XElement(Ns + "locPrest", E("cLocPrestacao", string.IsNullOrEmpty(facts.PlaceCode) ? facts.IssCityCode : facts.PlaceCode)),
            new XElement(Ns + "cServ",
                E("cTribNac", facts.ServiceCode),
                Optional("cNBS", BrazilCompany.Digits(facts.Nbs) is { Length: 9 } nbs ? nbs : null),
                E("xDescServ", Text(description, 2000) ?? BrazilServices.Find(facts.ServiceCode)?.ShortName ?? facts.ServiceCode)));

    private static XElement Values(DpsFacts dps, BrazilEInvoiceSettings settings)
    {
        var facts = dps.Facts;
        var withheld = facts.IssWithheld && settings.Simples != BrazilSimplesOption.Mei;
        var simples = settings.Simples == BrazilSimplesOption.MeEpp;
        // A Simples provider states the ISS rate only when the customer withholds; otherwise the DAS carries it.
        var rate = withheld && simples && facts.IssRate is { } r ? r : (decimal?)null;
        XElement total = settings.Simples switch
        {
            BrazilSimplesOption.MeEpp => E("pTotTribSN", Decimal(Math.Min(dps.SimplesPercent, 99.99m))),
            _ => E("indTotTrib", "0")
        };
        return new XElement(Ns + "valores",
            new XElement(Ns + "vServPrest", E("vServ", Decimal(dps.Value))),
            new XElement(Ns + "trib",
                new XElement(Ns + "tribMun",
                    E("tribISSQN", "1"),
                    E("tpRetISSQN", withheld ? "2" : "1"),
                    rate is { } pAliq ? E("pAliq", Decimal(pAliq)) : null),
                new XElement(Ns + "totTrib", total)));
    }

    private static XElement? IbsCbs(DpsFacts dps, DateTime competence)
    {
        // CBS and IBS are declared from March 2027, when they start; the months before were a test with nothing charged.
        if (competence < SimplesNacional.ReformStart)
            return null;
        var facts = dps.Facts;
        return new XElement(Ns + "IBSCBS",
            E("indFinal", dps.Customer?.Brazil?.FinalConsumer == true ? "1" : "0"),
            E("cIndOp", facts.OperationIndicator),
            new XElement(Ns + "valores",
                new XElement(Ns + "trib",
                    E("CST", facts.Cst),
                    E("cClassTrib", facts.ClassTrib))));
    }

    private static XElement E(string name, string value) => new(Ns + name, value);

    private static XElement? Optional(string name, string? value) => string.IsNullOrWhiteSpace(value) ? null : new XElement(Ns + name, value);

    private static string Decimal(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Time(DateTimeOffset at)
    {
        var local = at.ToOffset(Brasilia);
        return new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, local.Minute, local.Second, Brasilia).ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
    }

    private static string? Registration(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : new string(value.Where(char.IsAsciiLetterOrDigit).ToArray()) is { Length: > 0 and <= 15 } clean ? clean : null;

    /// <summary>The text with its spaces tidied and cut to the layout's limit, or null when empty.</summary>
    public static string? Text(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var text = Spaces().Replace(value.Trim(), " ");
        return text.Length > max ? text[..max].TrimEnd() : text;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
