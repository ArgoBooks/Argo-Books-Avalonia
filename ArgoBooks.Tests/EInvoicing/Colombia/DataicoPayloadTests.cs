using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Colombia.ColombiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Colombia;

/// <summary>The JSON Dataico's API takes, checked against the request schemas of its published API description.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class DataicoPayloadTests : IDisposable
{
    private readonly ColombiaScope _scope = new();

    public void Dispose() => _scope.Dispose();

    private static string Text(JsonNode? node) => node!.GetValue<string>();

    private static decimal Number(JsonNode? node) => node!.GetValue<decimal>();

    [Fact]
    public void Invoice_CarriesTheResolutionTheCustomerAndEachLinesIva()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));

        var body = Body(submission.File);
        var invoice = body["invoice"]!.AsObject();

        Assert.True(body["actions"]!["send_dian"]!.GetValue<bool>());
        Assert.True(body["actions"]!["send_email"]!.GetValue<bool>());
        Assert.Equal("PRODUCCION", Text(invoice["env"]));
        Assert.Equal(AccountId, Text(invoice["dataico_account_id"]));
        Assert.Equal("1287", Text(invoice["number"]));
        Assert.Equal(("18764083215790", "FEHL", true),
            (Text(invoice["numbering"]!["resolution_number"]), Text(invoice["numbering"]!["prefix"]), invoice["numbering"]!["flexible"]!.GetValue<bool>()));
        Assert.Equal("29/01/2027 10:42:18", Text(invoice["issue_date"]));
        Assert.Equal(("FACTURA_VENTA", "CREDITO", "28/02/2027"), (Text(invoice["invoice_type_code"]), Text(invoice["payment_means_type"]), Text(invoice["payment_date"])));

        var customer = invoice["customer"]!.AsObject();
        Assert.Equal(("PERSONA_JURIDICA", "NIT", "900318452", "Hotel Los Almendros S.A.S."),
            (Text(customer["party_type"]), Text(customer["party_identification_type"]), Text(customer["party_identification"]), Text(customer["company_name"])));
        Assert.Equal(("05", "001", "compras@hotellosalmendros.co", "CO"),
            (Text(customer["department"]), Text(customer["city"]), Text(customer["email"]), Text(customer["country_code"])));

        var items = invoice["items"]!.AsArray();
        Assert.Equal([40m, 120m, 4m, 20m], items.Select(i => Number(i!["quantity"])));
        Assert.Equal([7_500m, 1_800m, 68_000m, 9_500m], items.Select(i => Number(i!["price"])));
        Assert.Null(items[0]!["taxes"]);
        Assert.Equal([5m, 19m, 19m], items.Skip(1).Select(i => Number(i!["taxes"]![0]!["tax-rate"])));
        Assert.All(items.Skip(1), i => Assert.Equal("IVA", Text(i!["taxes"]![0]!["tax-category"])));
        Assert.Equal(978_000m, items.Sum(i => Number(i!["quantity"]) * Number(i!["price"])));
    }

    [Fact]
    public void Invoice_InTheTestEnvironment_GoesToPruebasAndIsNeverEmailed()
    {
        var data = Company(live: false);
        var body = Body(Submission(data, Fehl1287(data)).File);

        Assert.Equal("PRUEBAS", Text(body["invoice"]!["env"]));
        Assert.False(body["actions"]!["send_email"]!.GetValue<bool>());
    }

    [Fact]
    public void AnInvoicePaidOnTheDay_IsDebitoAndATypedContingencyIsFacturaContingencia()
    {
        var data = Company();
        var cash = Invoice(data, "FEHL1288", Hotel, new DateTime(2027, 1, 29), 0, Line("Pandebono", 10, 1_800m, "CO:reduced"));
        cash.EInvoiceDetails!.PaymentMeansCode = "10";
        var paper = Invoice(data, "FEHL1289", Hotel, new DateTime(2027, 1, 29), 30, Line("Pandebono", 10, 1_800m, "CO:reduced"));
        paper.EInvoiceDetails!.ColombiaContingency = true;

        var onTheDay = Body(Submission(data, cash).File)["invoice"]!;
        Assert.Equal(("DEBITO", "CASH"), (Text(onTheDay["payment_means_type"]), Text(onTheDay["payment_means"])));
        Assert.Null(onTheDay["payment_date"]);
        Assert.Equal("FACTURA_CONTINGENCIA", Text(Body(Submission(data, paper).File)["invoice"]!["invoice_type_code"]));
    }

    [Fact]
    public void CreditNote_CitesTheInvoiceByItsDataicoIdAndTheReturnConcept()
    {
        var data = Company();
        var original = Invoice(data, "FEHL1279", Cafe, new DateTime(2027, 1, 21), 15, Line("Galletas de mantequilla, paquete x 12", 40, 9_500m, "CO:standard"),
            Line("Almojábana", 50, 1_600m, "CO:excluded"));
        original.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Colombia, Status = EInvoiceStatus.Accepted, Environment = EInvoiceEnvironment.Production };
        original.EInvoice.Ids.DataicoId = "9d1f6a3c-5b2e-4c7a-8e91-3f0b6d2a4c18";
        original.EInvoice.Ids.Cufe = "cufe-fehl1279";
        var note = new CorrectionNote
        {
            Id = "CN-CO-38", Number = "NC38", Kind = DocumentKind.CreditNote, Correction = CorrectionKind.CreditPart, Date = new DateTime(2027, 1, 22),
            InvoiceId = original.Id, CustomerId = Cafe, DianConcept = "1", ReasonText = "Devolución de 10 paquetes de galletas con el empaque dañado."
        };
        data.CorrectionNotes = [note];
        var after = original.LineItems.Select(l => l.Clone()).ToList();
        after[0].Quantity = 30;
        var document = EInvoiceBuilder.FromCorrection(data, original, after, EInvoiceTypeCodes.CreditNote, "NC38", note.Date, note.ReasonText, "cufe-fehl1279", Options);
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Colombia, Environment = EInvoiceEnvironment.Production, IssuedAt = SentAt.UtcDateTime };

        var body = Body(DataicoPayload.Write(data, document, record));
        var credit = body["credit_note"]!.AsObject();

        Assert.Equal(("38", "NC", "DEVOLUCION"), (Text(credit["number"]), Text(credit["numbering"]!["prefix"]), Text(credit["reason"])));
        Assert.Equal("9d1f6a3c-5b2e-4c7a-8e91-3f0b6d2a4c18", Text(credit["invoice_id"]));
        Assert.False(credit["sin_factura_referenciada"]!.GetValue<bool>());
        var item = Assert.Single(credit["items"]!.AsArray())!;
        Assert.Equal((10m, 9_500m, 19m), (Number(item["quantity"]), Number(item["price"]), Number(item["taxes"]![0]!["tax_rate"])));
        Assert.Equal(113_050m, Math.Round(Number(item["quantity"]) * Number(item["price"]) * 1.19m, 0));
    }

    [Fact]
    public void DebitNote_WithoutADataicoId_CitesTheInvoicesNumberDateAndCufe()
    {
        var data = Company();
        var original = Invoice(data, "FEHL1275", Cafe, new DateTime(2027, 1, 18), 15, Line("Pandebono", 80, 1_800m, "CO:reduced"));
        original.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Colombia, Status = EInvoiceStatus.Accepted, Environment = EInvoiceEnvironment.Production };
        original.EInvoice.Ids.Cufe = "cufe-fehl1275";
        data.CorrectionNotes =
        [
            new CorrectionNote
            {
                Id = "DN-CO-5", Number = "ND5", Kind = DocumentKind.DebitNote, Correction = CorrectionKind.ChargeMore, Date = new DateTime(2027, 1, 20),
                InvoiceId = original.Id, CustomerId = Cafe, DianConcept = "2"
            }
        ];
        var after = original.LineItems.Select(l => l.Clone()).Append(Line("Domicilio a Envigado", 1, 25_000m, "CO:standard")).ToList();
        var document = EInvoiceBuilder.FromCorrection(data, original, after, EInvoiceTypeCodes.DebitNote, "ND5", new DateTime(2027, 1, 20), null, "cufe-fehl1275", Options);
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Colombia, Environment = EInvoiceEnvironment.Production, IssuedAt = SentAt.UtcDateTime };

        var debit = Body(DataicoPayload.Write(data, document, record))["debit_note"]!.AsObject();

        Assert.Equal(("5", "ND", "GASTOS"), (Text(debit["number"]), Text(debit["numbering"]!["prefix"]), Text(debit["reason"])));
        Assert.Equal(("FEHL1275", "18/01/2027", "cufe-fehl1275"), (Text(debit["invoice_number"]), Text(debit["invoice_issue_date"]), Text(debit["invoice_cufe"])));
        Assert.Null(debit["sin_factura_referenciada"]);
        var item = Assert.Single(debit["items"]!.AsArray())!;
        Assert.Equal(29_750m, Number(item["price"]) * 1.19m);
    }

    [Fact]
    public void SupportDocument_PutsTheFarmerWhereTheCustomerGoesWithoutIva()
    {
        var data = Company();
        var moras = Purchase(data);
        moras.SelfInvoice = new EInvoiceSelfInvoice { DocumentType = ColombiaDocuments.SupportDocumentType, Number = "DSHL46", IssueDate = new DateTime(2027, 1, 26) };
        var document = ColombiaSupportDocuments.FromPurchase(data, moras, "DSHL46", new DateTime(2027, 1, 26), Rules);
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Colombia, Environment = EInvoiceEnvironment.Production, IssuedAt = SentAt.UtcDateTime };

        Assert.Equal(DianDocumentKind.SupportDocument, ColombiaDocuments.KindOf(data, document));
        var support = Body(DataicoPayload.Write(data, document, record))["support_doc"]!.AsObject();

        Assert.Equal(("DSHL", 46L, "RESIDENTE", "POR_OPERACION"),
            (Text(support["prefix"]), support["number"]!.GetValue<long>(), Text(support["resident_type"]), Text(support["generation_type"])));
        Assert.Equal("18764083216012", Text(support["numbering"]!["resolution_number"]));
        Assert.Null(support["numbering"]!["flexible"]);
        Assert.Equal("CASH", Text(support["payment_means"]));
        var seller = support["customer"]!.AsObject();
        Assert.Equal(("PERSONA_NATURAL", "CC", "15435872", "NO_RESPONSABLE_DE_IVA"),
            (Text(seller["party_type"]), Text(seller["party_identification_type"]), Text(seller["party_identification"]), Text(seller["tax_level_code"])));
        Assert.Equal(("Rubiel Antonio", "Gómez Arango", "05", "Guarne"), (Text(seller["first_name"]), Text(seller["family_name"]), Text(seller["department"]), Text(seller["city"])));
        var items = support["items"]!.AsArray();
        Assert.All(items, i => Assert.Null(i!["taxes"]));
        Assert.Equal(480_000m, items.Sum(i => Number(i!["quantity"]) * Number(i!["price"])));
    }

    [Theory]
    [InlineData("Rubiel Antonio Gómez Arango", "Rubiel Antonio", "Gómez Arango")]
    [InlineData("Gladys Valencia Ospina", "Gladys", "Valencia Ospina")]
    [InlineData("Natalia Restrepo", "Natalia", "Restrepo")]
    public void Names_TakeTheLastTwoWordsAsSurnames(string name, string first, string family) =>
        Assert.Equal((first, family), DataicoPayload.Names(name));

    internal static Expense Purchase(CompanyData data)
    {
        LineItem[] lines = [Line("Mora de Castilla, kg", 40, 7_000m, "CO:excluded"), Line("Fresa, kg", 25, 8_000m, "CO:excluded")];
        var expense = new Expense
        {
            Id = "EXP-CO-004", SupplierId = Rubiel, Date = new DateTime(2027, 1, 26), Description = "Moras y fresas para tortas", LineItems = [.. lines],
            Quantity = 1, UnitPrice = 480_000m, Amount = 480_000m, Total = 480_000m, TotalUSD = 480_000m, OriginalCurrency = "COP",
            PaymentMethod = PaymentMethod.Cash, PaidDate = new DateTime(2027, 1, 26)
        };
        data.Expenses.Add(expense);
        return expense;
    }
}
