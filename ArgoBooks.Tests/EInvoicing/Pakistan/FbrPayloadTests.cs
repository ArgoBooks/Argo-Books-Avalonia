using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Pakistani;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.Pakistan;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Pakistan.PakistanTestKit;

namespace ArgoBooks.Tests.EInvoicing.Pakistan;

/// <summary>The JSON Argo posts in the layout of DI API v1.12, FBR's answers as its samples show them, and FBR's error table in plain words.</summary>
public sealed class FbrPayloadTests
{
    [Fact]
    public void ASaleInvoice_HasTheFieldsInTheOrderTheDiApiLists()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 4000));

        var body = FbrPayload.For(data, invoice, null, null);

        Assert.Equal(
            ["invoiceType", "invoiceDate", "sellerNTNCNIC", "sellerBusinessName", "sellerProvince", "sellerAddress", "buyerNTNCNIC", "buyerBusinessName",
             "buyerProvince", "buyerAddress", "buyerRegistrationType", "invoiceRefNo", "items"],
            body.Select(p => p.Key));
        Assert.Equal(("Sale Invoice", "2027-02-06", "4821736", "ZARNIGAR TEXTILES", "PUNJAB", "Shop 27, Block C, Azam Cloth Market, Lahore"),
            (Text(body, "invoiceType"), Text(body, "invoiceDate"), Text(body, "sellerNTNCNIC"), Text(body, "sellerBusinessName"), Text(body, "sellerProvince"),
                Text(body, "sellerAddress")));
        Assert.Equal(("5172460", "Seaview Uniforms (Pvt) Ltd", "SINDH", "Registered", ""),
            (Text(body, "buyerNTNCNIC"), Text(body, "buyerBusinessName"), Text(body, "buyerProvince"), Text(body, "buyerRegistrationType"), Text(body, "invoiceRefNo")));

        var item = Assert.Single(body["items"]!.AsArray())!.AsObject();
        Assert.Equal(
            ["hsCode", "productDescription", "rate", "uoM", "quantity", "totalValues", "valueSalesExcludingST", "fixedNotifiedValueOrRetailPrice",
             "salesTaxApplicable", "salesTaxWithheldAtSource", "extraTax", "furtherTax", "sroScheduleNo", "fedPayable", "discount", "saleType", "sroItemSerialNo"],
            item.Select(p => p.Key));
        Assert.Equal(("5209.3200", "18%", "Meter", FbrDigitalInvoicing.StandardSaleType, ""),
            (Text(item, "hsCode"), Text(item, "rate"), Text(item, "uoM"), Text(item, "saleType"), Text(item, "sroScheduleNo")));
        Assert.Equal((4000m, 1_384_000m, 249_120m, 0m, 0m, 1_633_120m),
            (Number(item, "quantity"), Number(item, "valueSalesExcludingST"), Number(item, "salesTaxApplicable"), Number(item, "furtherTax"),
                Number(item, "salesTaxWithheldAtSource"), Number(item, "totalValues")));
    }

    [Fact]
    public void AnUnregisteredBuyer_GoesWithTheCnicsDigits_AndFurtherTax()
    {
        var data = Company();
        var invoice = Draft(data, Bilal, IssueDay, Line(data, Lawn, 300), Line(data, Drill, 250, 310m));

        var body = FbrPayload.For(data, invoice, null, null);

        Assert.Equal(("3520244178935", "Unregistered"), (Text(body, "buyerNTNCNIC"), Text(body, "buyerRegistrationType")));
        Assert.Equal([5_040m, 3_100m], body["items"]!.AsArray().Select(i => Number(i!.AsObject(), "furtherTax")));
    }

    [Fact]
    public void ADebitNote_CitesTheInvoicesFbrNumber_AndOnlyWhatComesOff()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, new DateTime(2027, 1, 19), Line(data, Sheeting, 1000));
        invoice.EInvoice = new EInvoiceRecord { Ids = new EInvoiceIdentifiers { FbrInvoiceNumber = "4821736DI1800342732096" } };
        var after = Line(data, Sheeting, 850);
        var note = new CorrectionNote
        {
            Kind = DocumentKind.CreditNote, Date = new DateTime(2027, 2, 3), Before = [invoice.LineItems[0].Clone()], After = [after],
            FbrReason = "Goods returned", ReasonText = "150 m of PC sheeting returned."
        };

        var body = FbrPayload.For(data, invoice, note, null);

        Assert.Equal(("Debit Note", "2027-02-03", "4821736DI1800342732096"), (Text(body, "invoiceType"), Text(body, "invoiceDate"), Text(body, "invoiceRefNo")));
        Assert.Equal(("Goods returned", "150 m of PC sheeting returned."), (Text(body, "reason"), Text(body, "reasonRemarks")));
        var item = Assert.Single(body["items"]!.AsArray())!.AsObject();
        Assert.Equal((150m, 42_750m, 7_695m), (Number(item, "quantity"), Number(item, "valueSalesExcludingST"), Number(item, "salesTaxApplicable")));
    }

    [Fact]
    public void TheScenario_GoesOnlyWhenOneIsGiven()
    {
        var data = Company(production: false);
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 10));

        Assert.Equal("SN001", Text(FbrPayload.For(data, invoice, null, "SN001"), "scenarioId"));
        Assert.False(FbrPayload.For(data, invoice, null, null).ContainsKey("scenarioId"));
    }

    [Fact]
    public void FbrsValidAnswer_GivesTheNumberAndEachItemsNumber()
    {
        var response = FbrResponse.Read(JsonNode.Parse(FakePral.Valid(FakePral.Number, 2)))!;

        Assert.True(response.Valid);
        Assert.Equal(FakePral.Number, response.InvoiceNumber);
        Assert.Equal([FakePral.Number + "-1", FakePral.Number + "-2"], response.Items.Select(i => i.InvoiceNo));
        Assert.Equal(new DateTime(2027, 2, 6, 16, 20, 7), response.ReceivedInPakistan);
    }

    [Fact]
    public void ARefusal_OfTheInvoiceOrOfOneItem_IsNotValid()
    {
        var header = FbrResponse.Read(JsonNode.Parse(FakePral.HeaderRefused("0052", "Provide proper HS Code with invoice no. null")))!;
        var item = FbrResponse.Read(JsonNode.Parse(FakePral.ItemRefused("0046", "Provide rate.")))!;

        Assert.Equal((false, "01", "0052"), (header.Valid, header.StatusCode, header.ErrorCode));
        Assert.Equal((false, "00"), (item.Valid, item.StatusCode));
        Assert.Equal(("0046", 1), (item.Items.Single().ErrorCode, item.Items.Single().Line));
        Assert.Null(FbrResponse.Read(JsonNode.Parse("""{"message": "Service unavailable"}""")));
    }

    [Fact]
    public void EveryCodeInFbrsSalesTable_HasAMeaningAndSteps()
    {
        var known = Enumerable.Range(1, 999).Select(i => i.ToString("0000")).Where(FbrErrors.IsKnown).ToList();

        Assert.Equal(86, known.Count);
        Assert.All(known, code => Assert.NotEmpty(FbrErrors.Steps(code)));
    }

    [Fact]
    public void Error0106_SaysBothWaysOut_AndPointsAtTheCustomersBuyerType()
    {
        var problem = FbrErrors.Problem("0106", "The Buyer is not registered for sales tax. Please provide a valid registration/NTN.");

        Assert.Equal((EInvoiceProblemSource.TaxSystem, "0106"), (problem.Source, problem.Code));
        Assert.Equal([FbrErrors.BuyerRegisteredStep, FbrErrors.BuyerUnregisteredStep], problem.WhatToDo);
        Assert.Equal((EInvoiceFieldTarget.Customer, "BuyerType", (int?)null), (problem.Field!.Target, problem.Field.Name, problem.Field.LineIndex));
    }

    [Fact]
    public void AnItemsRefusal_PointsAtItsLine()
    {
        var problem = FbrErrors.Problem("0052", "Provide proper HS Code", line: 1);

        Assert.Equal((EInvoiceFieldTarget.Product, "HsCode", (int?)1), (problem.Field!.Target, problem.Field.Name, problem.Field.LineIndex));
    }

    [Fact]
    public void ACodeFbrsTableDoesNotList_KeepsFbrsWords()
    {
        var problem = FbrErrors.Problem("0999", "Something new");

        Assert.Equal(("0999", "Something new", FbrErrors.Unknown), (problem.Code, problem.SystemText, problem.Meaning));
        Assert.Equal([FbrErrors.UnknownStep], problem.WhatToDo);
    }

    private static string? Text(JsonObject body, string key) => body[key]?.GetValue<string>();

    private static decimal Number(JsonObject body, string key) => body[key]!.GetValue<decimal>();
}
