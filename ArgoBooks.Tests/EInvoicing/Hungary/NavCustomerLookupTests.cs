using System.Net;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Hungary.NavTestKit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class NavCustomerLookupTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly FakeNav _nav = new();

    public NavCustomerLookupTests() => EInvoicingRelease.Set(EInvoiceCountry.Hungary, true);

    public void Dispose() => _scope.Dispose();

    private static string TaxpayerResponse() => Response("QueryTaxpayerResponse",
        "<infoDate>2027-03-10T00:00:00.000Z</infoDate><taxpayerValidity>true</taxpayerValidity><taxpayerData>" +
        "<taxpayerName>Tisza Szolgáltató Zrt.</taxpayerName><taxNumberDetail><base:taxpayerId>87654321</base:taxpayerId><base:vatCode>2</base:vatCode>" +
        "<base:countyCode>13</base:countyCode></taxNumberDetail><incorporation>ORGANIZATION</incorporation><taxpayerAddressList><taxpayerAddressItem>" +
        "<taxpayerAddressType>HQ</taxpayerAddressType><taxpayerAddress><base:countryCode>HU</base:countryCode><base:postalCode>6720</base:postalCode>" +
        "<base:city>Szeged</base:city><base:streetName>Petőfi Sándor</base:streetName><base:publicPlaceCategory>utca</base:publicPlaceCategory>" +
        "<base:number>12</base:number></taxpayerAddress></taxpayerAddressItem></taxpayerAddressList></taxpayerData>");

    [Fact]
    public async Task LookUp_FillsTheCustomerFromNav()
    {
        _nav.Answer("queryTaxpayer", TaxpayerResponse());
        var data = Company();

        Assert.True(EInvoiceCustomerLookups.Offers(data));
        var result = await EInvoiceCustomerLookups.LookUpAsync(data, "87654321-2-13", _nav.Client());

        var found = result.Found!;
        Assert.Null(result.Problem);
        Assert.Equal("Tisza Szolgáltató Zrt.", found.Name);
        Assert.Equal("87654321-2-13", found.TaxNumber);
        Assert.Equal(("Petőfi Sándor utca 12", "Szeged", "6720", "HU"), (found.Street, found.City, found.PostalCode, found.CountryCode));
        Assert.True(found.VatRegistered);
    }

    [Fact]
    public async Task LookUp_SaysWhenNavHasNoSuchTaxpayer()
    {
        _nav.Answer("queryTaxpayer", Response("QueryTaxpayerResponse", "<infoDate>2027-03-10T00:00:00.000Z</infoDate><taxpayerValidity>false</taxpayerValidity>"));

        var result = await EInvoiceCustomerLookups.LookUpAsync(Company(), "87654321", _nav.Client());

        Assert.Null(result.Found);
        Assert.Equal(EInvoiceCustomerLookups.NotFound, result.Problem);
    }

    [Fact]
    public async Task LookUp_AsksForTheLoginBeforeCallingNav()
    {
        var result = await EInvoiceCustomerLookups.LookUpAsync(Company(credentials: false), "87654321-2-13", _nav.Client());

        Assert.Equal(HungaryModule.LookUpNeedsLogin, result.Problem);
        Assert.Empty(_nav.Requests);
    }

    [Fact]
    public async Task LookUp_SaysWhenNavCannotBeReached()
    {
        _nav.Fail("queryTaxpayer", new HttpRequestException("offline", null, HttpStatusCode.ServiceUnavailable));

        var result = await EInvoiceCustomerLookups.LookUpAsync(Company(), "87654321-2-13", _nav.Client());

        Assert.Equal(EInvoiceCustomerLookups.CouldNotReach, result.Problem);
    }

    [Fact]
    public void Offers_NoLookupWhereTheTaxSystemHasNone()
    {
        Assert.False(EInvoiceCustomerLookups.Offers(EInvoicingKit.Plain("Canada")));
        Assert.False(EInvoiceCustomerLookups.Offers(EInvoicingKit.Company("Germany", EInvoiceCountry.Germany)));
    }
}
