using System.Text;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>A Mexican business's received CFDIs, listed and turned into expenses while stamping through Facturapi stays off.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class RecvIncomingTests : IDisposable
{
    private const string OtherUuid = "5D0C9B8A-7E6F-4A1B-9C2D-3E4F5A6B7C8D";

    private readonly EInvoicingScope _scope = new();
    private readonly bool _receivedWasOn = EInvoicingRelease.MexicoReceived;

    public RecvIncomingTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, false);
        EInvoicingRelease.MexicoReceived = true;
    }

    public void Dispose()
    {
        EInvoicingRelease.MexicoReceived = _receivedWasOn;
        _scope.Dispose();
    }

    private static IncomingEInvoice Added(Core.Data.CompanyData data, string file)
    {
        IncomingEInvoices.AddFiles(data, [(file, RecvKit.File(file))], RecvKit.ReceivedAt);
        return IncomingEInvoices.All(data).Single(i => i.FileName == file);
    }

    [Fact]
    public void AMexicanCompany_HasItsIncomingWindow_WhileStampingIsOff()
    {
        var data = RecvKit.Company();

        Assert.False(EInvoicingRelease.Mexico);
        Assert.Null(EInvoiceCountries.For(data));
        Assert.Equal(EInvoiceCountry.Mexico, IncomingEInvoices.CountryOf(data));
        Assert.True(IncomingEInvoices.Shows(data));
        Assert.False(IncomingEInvoices.CanReject(data));

        EInvoicingRelease.MexicoReceived = false;
        Assert.False(IncomingEInvoices.Shows(data));
    }

    [Fact]
    public void AddingACfdi_ListsItWithItsFolioFiscal()
    {
        var data = RecvKit.Company();

        var added = IncomingEInvoices.AddFiles(data, [(RecvKit.FibraFile, RecvKit.File(RecvKit.FibraFile))], RecvKit.ReceivedAt);

        Assert.Equal((1, 0, 0), (added.Added, added.AlreadyThere, added.NotInvoices));
        var item = Assert.Single(IncomingEInvoices.All(data));
        Assert.Equal((EInvoiceCountry.Mexico, IncomingEInvoiceSource.File, IncomingEInvoiceStatus.New), (item.Country, item.Source, item.Status));
        Assert.Equal(("Fibra Occidente, S.A. de C.V.", RecvKit.FibraRfc, "F-20931"), (item.SupplierName, item.SupplierTaxId, item.Number));
        Assert.Equal((RecvKit.FibraUuid, EInvoiceSourceFormat.Cfdi, "CFDI 4.0"), (item.SystemId, item.Format, item.Profile));
        Assert.Equal((1682m, "MXN"), (item.Total, item.Currency));
        Assert.Equal((new DateTime(2026, 12, 28), new DateTime(2027, 1, 12)), (item.IssueDate, item.DueDate));
        Assert.Null(item.Note);
        Assert.Null(item.SatStatus);
    }

    [Fact]
    public void TheSameCfdiTwice_IsListedOnce_EvenSavedAgainByAnotherProgram()
    {
        var data = RecvKit.Company();
        var original = RecvKit.File(RecvKit.FibraFile);
        var resaved = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(original, 3, original.Length - 3).Replace("\n", "\r\n").Replace(RecvKit.FibraUuid, RecvKit.FibraUuid.ToLowerInvariant()));
        IncomingEInvoices.AddFiles(data, [("F-20931.xml", original)], RecvKit.ReceivedAt);

        var again = IncomingEInvoices.AddFiles(data, [("F-20931.xml", original), ("copia.xml", resaved)], RecvKit.ReceivedAt);

        Assert.Equal((0, 2), (again.Added, again.AlreadyThere));
        Assert.Single(IncomingEInvoices.All(data));
    }

    [Fact]
    public void AnEgreso_AndCfdisThatAreNoBills_AreListedToLookAt_SayingWhatTheyAre()
    {
        var data = RecvKit.Company();

        IncomingEInvoices.AddFiles(data,
        [
            ("nc.xml", RecvKit.File("cfdi40-egreso.xml")),
            ("pago.xml", RecvKit.File("cfdi40-pago.xml")),
            ("traslado.xml", RecvKit.Cfdi("T", "11111111-2222-4333-8444-555555555555")),
            ("nomina.xml", RecvKit.Cfdi("N", "22222222-3333-4444-8555-666666666666")),
            ("sin-timbre.xml", RecvKit.Cfdi("I", null))
        ], RecvKit.ReceivedAt);

        var items = IncomingEInvoices.All(data).ToDictionary(i => i.FileName);
        Assert.Equal(5, items.Count);
        Assert.All(items.Values, i => Assert.Equal(IncomingEInvoiceStatus.NeedsALook, i.Status));
        Assert.Equal(MexicoIncoming.CreditNoteNote, items["nc.xml"].Note);
        Assert.Equal(MexicoIncoming.PaymentNote, items["pago.xml"].Note);
        Assert.Equal((1682m, "MXN"), (items["pago.xml"].Total, items["pago.xml"].Currency));
        Assert.Equal(MexicoIncoming.TransferNote, items["traslado.xml"].Note);
        Assert.Equal(MexicoIncoming.PayrollNote, items["nomina.xml"].Note);
        Assert.Equal(MexicoIncoming.UnstampedNote, items["sin-timbre.xml"].Note);
        Assert.Null(items["sin-timbre.xml"].SystemId);
    }

    [Fact]
    public void TheReceiverRfc_IsComparedWithTheCompanys()
    {
        var fibra = CfdiReader.Facts(RecvKit.File(RecvKit.FibraFile))!;
        var other = CfdiReader.Facts(RecvKit.Cfdi("I", OtherUuid, receiver: "XYZ010101AAA"))!;
        var publico = CfdiReader.Facts(RecvKit.Cfdi("I", OtherUuid, receiver: "XAXX010101000"))!;

        Assert.Equal(CfdiAddressee.Company, MexicoIncoming.ReceiverOf(RecvKit.Company(), fibra));
        Assert.Equal(CfdiAddressee.Company, MexicoIncoming.ReceiverOf(RecvKit.Company("eku-900317 3c9"), fibra));
        Assert.Equal(CfdiAddressee.OtherRfc, MexicoIncoming.ReceiverOf(RecvKit.Company(), other));
        Assert.Equal(CfdiAddressee.GeneralPublic, MexicoIncoming.ReceiverOf(RecvKit.Company(), publico));
        Assert.Equal(CfdiAddressee.Company, MexicoIncoming.ReceiverOf(RecvKit.Company(rfc: null), other));
    }

    [Fact]
    public void AddAsExpense_MatchesTheSupplierByRfc_AndChargesIva16()
    {
        var data = RecvKit.Company();
        data.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Fibra Occidente", TaxNumber = RecvKit.FibraRfc });
        var item = Added(data, RecvKit.FibraFile);

        var suggested = IncomingExpenses.Suggest(data, item, IncomingEInvoices.Read(item), RecvKit.Rules);
        var result = IncomingExpenses.Add(data, item, suggested, RecvKit.Rules, (_, _) => 0.055m);

        Assert.Equal(("SUP-001", "MX:iva"), (suggested.SupplierId, suggested.TaxCodeId));
        Assert.Null(result.NewSupplier);
        var expense = result.Expense;
        Assert.Equal(("SUP-001", "MX:iva", "F-20931", "MXN"), (expense.SupplierId, expense.TaxCodeId, expense.ReferenceNumber, expense.OriginalCurrency));
        Assert.Equal((1450m, 232m, 0m, 1682m), (expense.Amount, expense.TaxAmount, expense.Fee, expense.Total));
        Assert.Equal(new DateTime(2027, 1, 12), expense.DueDate);
        Assert.EndsWith(RecvKit.FibraUuid, expense.Notes);
        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, item.Status);
    }

    [Fact]
    public void AddAsExpense_GivesEachLineTheCodeForItsRate()
    {
        var data = RecvKit.Company();
        var item = Added(data, "cfdi33-abarrotes.xml");

        var suggested = IncomingExpenses.Suggest(data, item, IncomingEInvoices.Read(item), RecvKit.Rules);
        var result = IncomingExpenses.Add(data, item, suggested, RecvKit.Rules, (_, _) => 0.055m);

        Assert.Null(suggested.TaxCodeId);
        Assert.Equal(("Abarrotes del Bajío", "ABA0505052T4"), (result.NewSupplier!.Name, result.NewSupplier.TaxNumber));
        Assert.Equal(["MX:zero", "MX:iva", "MX:exempt"], result.Expense.LineItems.Select(l => l.TaxCodeId));
        Assert.Equal((2400m, 80m, 2480m), (result.Expense.Amount, result.Expense.TaxAmount, result.Expense.Total));
    }

    [Fact]
    public void AddAsExpense_KeepsIepsInTheCost_AndWithheldTaxesOutOfTheExpense()
    {
        var data = RecvKit.Company();
        var ieps = Added(data, "cfdi40-ieps.xml");
        var fees = Added(data, "cfdi40-honorarios.xml");

        var snacks = IncomingExpenses.Add(data, ieps, IncomingExpenses.Suggest(data, ieps, IncomingEInvoices.Read(ieps), RecvKit.Rules), RecvKit.Rules, (_, _) => 0.055m).Expense;
        var advice = IncomingExpenses.Add(data, fees, IncomingExpenses.Suggest(data, fees, IncomingEInvoices.Read(fees), RecvKit.Rules), RecvKit.Rules, (_, _) => 0.055m).Expense;

        Assert.Equal(("MX:iva", 16200m, 2592m, 18792m), (snacks.TaxCodeId, snacks.Amount, snacks.TaxAmount, snacks.Total));
        Assert.Equal(9533.33m, fees.Total);
        Assert.Equal(("MX:iva", 10000m, 1600m, 11600m), (advice.TaxCodeId, advice.Amount, advice.TaxAmount, advice.Total));
    }
}
