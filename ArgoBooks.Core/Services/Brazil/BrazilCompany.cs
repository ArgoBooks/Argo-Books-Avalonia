using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Brazil;

/// <summary>The IBS and CBS a Simples company's NFS-e shows inside the DAS (gTribSN), which the Sefin Nacional fills from the month's effective rate.</summary>
public sealed record SimplesIbsCbs(decimal CbsPercent, decimal CbsAmount, decimal IbsPercent, decimal IbsAmount, decimal TotalPercent, decimal TotalTaxes);

/// <summary>What a Brazilian company's invoices need: its CNPJ and city, and the ISS facts LC 116/2003 sets for each invoice.</summary>
public static class BrazilCompany
{
    public static bool Is(CompanyData? data) => Countries.Find(data?.Settings.Company.Country)?.Code == "BR";

    public static BrazilEInvoiceSettings? Nfse(CompanyData data) => data.Settings.EInvoicing?.Brazil;

    public static string HomeCity(CompanyData data) => Nfse(data)?.MunicipalityCode ?? BrazilCities.SaoPaulo;

    public static string? Cnpj(CompanyData data) =>
        EInvoicing.Settings.EInvoiceSettingsDraft.HomeRegistration(data)?.Number is { } number ? Digits(number) : null;

    public static string Digits(string? value) => new((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    /// <summary>A CNPJ as 00.000.000/0000-00 or a CPF as 000.000.000-00, or the text as it is when it is neither.</summary>
    public static string FormatDocument(string? value)
    {
        var d = Digits(value);
        return d.Length switch
        {
            14 => $"{d[..2]}.{d[2..5]}.{d[5..8]}/{d[8..12]}-{d[12..]}",
            11 => $"{d[..3]}.{d[3..6]}.{d[6..9]}-{d[9..]}",
            _ => value ?? string.Empty
        };
    }

    /// <summary>A phone number's area code and number, without Brazil's +55, which the app's phone box puts in front.</summary>
    public static string NationalPhone(string? value)
    {
        var d = Digits(value);
        return d.Length is 12 or 13 && d.StartsWith("55", StringComparison.Ordinal) ? d[2..] : d;
    }

    /// <summary>A phone number as (11) 3067-4120 or (11) 98765-4321, or the text as it is when it is neither.</summary>
    public static string FormatPhone(string? value)
    {
        var d = NationalPhone(value);
        return d.Length switch
        {
            10 => $"({d[..2]}) {d[2..6]}-{d[6..]}",
            11 => $"({d[..2]}) {d[2..7]}-{d[7..]}",
            _ => string.IsNullOrWhiteSpace(value) ? "-" : value
        };
    }

    public static bool IsCompany(Customer? customer) => Digits(customer?.TaxNumber).Length == 14;

    public static string CityOf(Customer? customer) => customer?.Brazil?.MunicipalityCode ?? string.Empty;

    /// <summary>
    /// The invoice's NFS-e facts for a service at a place: ISS is due where the provider is established except for the services LC 116/2003 art. 3
    /// sends elsewhere, and a company customer withholds it on the services art. 6 § 2º II lists, at the rate of the month before (LC 123/2006 art. 21 § 4º).
    /// </summary>
    public static InvoiceBrazil Facts(CompanyData data, Invoice invoice, string serviceCode, string? placeCode)
    {
        var customer = data.GetCustomer(invoice.CustomerId);
        var service = BrazilServices.Find(serviceCode);
        var home = HomeCity(data);
        var place = string.IsNullOrEmpty(placeCode) ? home : placeCode;
        var issCity = service?.IssPlace switch
        {
            IssPlace.Event => place,
            IssPlace.Customer when CityOf(customer) is { Length: 7 } customerCity => customerCity,
            _ => home
        };
        var withheld = service?.CompanyCustomerWithholds == true && IsCompany(customer) && customer?.Brazil?.WithholdsIss != false;
        var facts = new InvoiceBrazil
        {
            ServiceCode = serviceCode,
            Nbs = string.IsNullOrEmpty(service?.Nbs) ? null : service.Nbs,
            PlaceCode = place,
            IssCityCode = issCity,
            IssWithheld = withheld,
            Competence = new DateTime(invoice.IssueDate.Year, invoice.IssueDate.Month, 1),
        };
        if (withheld)
        {
            facts.IssRate = SimplesNacional.WithholdingRate(data, invoice.IssueDate);
            facts.IssAmount = Math.Round(invoice.Subtotal * facts.IssRate.Value / 100m, 2, MidpointRounding.AwayFromZero);
        }
        return facts;
    }

    /// <summary>The Simples figures the NFS-e prints for IBS and CBS and for the approximate taxes, from the effective rate of the invoice's month.</summary>
    public static SimplesIbsCbs SimplesFigures(CompanyData data, Invoice invoice)
    {
        var month = SimplesNacional.For(data, invoice.IssueDate.Year, invoice.IssueDate.Month);
        decimal Percent(string tax) => month.Taxes.FirstOrDefault(t => t.Tax == tax)?.EffectivePercent ?? 0m;
        decimal Amount(decimal percent) => Math.Round(invoice.Subtotal * percent, 2, MidpointRounding.AwayFromZero);
        var cbs = Percent("CBS");
        var ibs = Percent("IBS");
        return new SimplesIbsCbs(cbs * 100m, Amount(cbs), ibs * 100m, Amount(ibs), month.EffectiveRate * 100m, Amount(month.EffectiveRate));
    }
}
