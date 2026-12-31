using System.Net;
using System.Text;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The incoming window for a Mexican business, showing a supplier's CFDI the way screen 11 does.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class RecvIncomingWindowTests : IDisposable
{
    private const string OtherUuid = "5D0C9B8A-7E6F-4A1B-9C2D-3E4F5A6B7C8D";
    private const string PublicUuid = "7A2B3C4D-5E6F-4A8B-9C0D-1E2F3A4B5C6D";

    private readonly EInvoicingScope _scope = new();
    private readonly bool _receivedWasOn = EInvoicingRelease.MexicoReceived;
    private readonly Core.Data.CompanyData _data = RecvKit.Company();
    private readonly RecvFakeSat _unreachable = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

    public RecvIncomingWindowTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, false);
        EInvoicingRelease.MexicoReceived = true;
    }

    public void Dispose()
    {
        EInvoicingRelease.MexicoReceived = _receivedWasOn;
        _scope.Dispose();
    }

    private IncomingEInvoicesModalViewModel Window(RecvFakeSat? sat = null)
    {
        var vm = new IncomingEInvoicesModalViewModel(() => _data)
        {
            CanTurnIntoExpenses = () => true,
            OpenUpgrade = () => { },
            Now = () => new DateTime(2026, 12, 29, 12, 0, 0),
            Rules = RecvKit.Rules,
            RateFor = (_, _) => 0.055m,
            MarkChanged = _ => { },
            RecordUndo = (_, _, _) => { },
            CheckNow = () => Task.CompletedTask,
            Http = new HttpClient(sat ?? _unreachable)
        };
        vm.Open();
        return vm;
    }

    private static IncomingEInvoiceRow Row(IncomingEInvoicesModalViewModel vm, string file) => vm.Rows.Single(r => r.Item.FileName == file);

    [Fact]
    public void WithStampingOff_ACfdiShowsAsTheScreenHasIt_AndNothingSaysFacturapi()
    {
        var vm = Window();

        vm.AddFiles([(RecvKit.FibraFile, RecvKit.File(RecvKit.FibraFile))]);
        vm.ChooseRowCommand.Execute(vm.Rows.Single());

        Assert.Equal("Added 1 invoice.", vm.Message);
        Assert.Equal("E-invoice files you add", vm.Subtitle);
        Assert.False(vm.CanCheck);
        var row = Assert.Single(vm.Rows);
        Assert.Equal(("File", "RFC FOC120115LM2", "New"), (row.Source, row.SupplierId, row.Status));
        Assert.Equal(RecvKit.FibraUuid, row.SystemId);

        Assert.Equal("Fibra Occidente, S.A. de C.V.", vm.PanelTitle);
        Assert.StartsWith("Invoice F-20931 · ", vm.PanelSubtitle);
        Assert.EndsWith(" · CFDI 4.0", vm.PanelSubtitle);
        Assert.Equal(["RFC", "Folio fiscal (UUID)", "Due"], vm.Facts.Select(f => f.Label));
        Assert.Equal((RecvKit.FibraRfc, RecvKit.FibraUuid), (vm.Facts[0].Value, vm.Facts[1].Value));
        Assert.EndsWith(", PUE, transferencia (03)", vm.Facts[2].Value);
        Assert.True(vm.IsReadable);
        var line = Assert.Single(vm.Lines);
        Assert.Equal(("Servicio de internet empresarial 200 Mbps, diciembre", "1 E48"), (line.Item, line.Quantity));
        Assert.Equal(["Subtotal", "IVA 16%", "Total"], vm.Totals.Select(t => t.Label));
        Assert.True(vm.Totals[2].IsTotal);

        Assert.Null(vm.PanelNote);
        Assert.False(vm.ShowSatStatus);
        Assert.False(vm.CanReject);
        Assert.True(vm.CanMatch);
        Assert.True(vm.CanAdd);
        Assert.True(vm.ShowTaxCode);
        Assert.Equal("MX:iva", vm.SelectedTaxCode!.Value);
        Assert.Equal("Save the file", vm.OpenFileText);
        Assert.Equal("The file is kept on the expense.", vm.FileNote);

        var shown = new[] { vm.Subtitle, vm.Message, vm.PanelTitle, vm.PanelSubtitle, vm.PanelNote, vm.PanelStatus, vm.SupplierNote, vm.TaxCodeNote, vm.FileNote }
            .Concat(vm.Facts.SelectMany(f => new[] { f.Label, f.Value }))
            .Concat(vm.Totals.Select(t => t.Label))
            .Concat(vm.SupplierOptions.Select(o => o.ToString()));
        Assert.DoesNotContain(shown, t => t?.Contains("Facturapi", StringComparison.OrdinalIgnoreCase) == true);
        Assert.Empty(_unreachable.Requests);
    }

    [Fact]
    public async Task AddAsExpense_UsesTheSupplierWithTheSameRfc()
    {
        _data.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Fibra Occidente", TaxNumber = RecvKit.FibraRfc });
        var vm = Window();
        vm.AddFiles([(RecvKit.FibraFile, RecvKit.File(RecvKit.FibraFile))]);
        vm.ChooseRowCommand.Execute(vm.Rows.Single());

        Assert.Equal(("SUP-001", "Matched by RFC"), (vm.SelectedSupplier!.Value, vm.SupplierNote));
        await vm.AddAsExpenseCommand.ExecuteAsync(null);

        var expense = Assert.Single(_data.Expenses);
        Assert.Equal(("SUP-001", "MX:iva", 1682m), (expense.SupplierId, expense.TaxCodeId, expense.Total));
        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, _data.IncomingEInvoices!.Single().Status);
        Assert.Equal($"Added invoice F-20931 as expense {expense.Id}.", vm.Message);
    }

    [Fact]
    public void ACfdiMadeOutToAnotherRfc_OrTheGeneralPublic_SaysSoPlainly()
    {
        var vm = Window();
        vm.AddFiles([("otro.xml", RecvKit.Cfdi("I", OtherUuid, receiver: "XYZ010101AAA")), ("publico.xml", RecvKit.Cfdi("I", PublicUuid, receiver: "XAXX010101000"))]);

        vm.ChooseRowCommand.Execute(Row(vm, "otro.xml"));
        Assert.Equal(string.Format(MexicoIncoming.OtherRfcWarning, "XYZ010101AAA", RecvKit.CompanyRfc), vm.PanelNote);

        vm.ChooseRowCommand.Execute(Row(vm, "publico.xml"));
        Assert.Equal(string.Format(MexicoIncoming.GeneralPublicWarning, RecvKit.CompanyRfc), vm.PanelNote);
        Assert.True(vm.CanAdd);
    }

    [Fact]
    public void AnEgreso_IsACreditNoteToMatch_NotANewExpense()
    {
        var vm = Window();
        vm.AddFiles([("nc.xml", RecvKit.File("cfdi40-egreso.xml"))]);

        vm.ChooseRowCommand.Execute(vm.Rows.Single());

        Assert.StartsWith("Credit note NC-311 · ", vm.PanelSubtitle);
        Assert.Equal(MexicoIncoming.CreditNoteNote, vm.PanelNote);
        Assert.Equal(RecvKit.FibraUuid, vm.Facts.Single(f => f.Label == "Related CFDI").Value);
        Assert.Equal("Needs a look", vm.Rows.Single().Status);
        Assert.False(vm.CanAdd);
        Assert.True(vm.CanMatch);
    }

    [Fact]
    public void APago_ShowsItsDetailsAndNote_AndCanBeMatched()
    {
        var vm = Window();
        vm.AddFiles([("pago.xml", RecvKit.File("cfdi40-pago.xml"))]);

        vm.ChooseRowCommand.Execute(vm.Rows.Single());

        Assert.False(vm.IsReadable);
        Assert.Equal(["RFC", "Folio fiscal (UUID)"], vm.Facts.Select(f => f.Label));
        Assert.Equal(MexicoIncoming.PaymentNote, vm.PanelNote);
        Assert.False(vm.CanAdd);
        Assert.True(vm.CanMatch);
    }

    [Fact]
    public async Task WithStampingOn_AnAddedCfdiIsCheckedWithTheSat_AndTheAnswerShows()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);
        var sat = RecvFakeSat.Answering(RecvFakeSat.Acuse(RecvFakeSat.Found, "Vigente", "Cancelable con aceptación"));
        var vm = Window(sat);

        vm.AddFiles([(RecvKit.FibraFile, RecvKit.File(RecvKit.FibraFile))]);
        await vm.SatChecks;
        vm.ChooseRowCommand.Execute(vm.Rows.Single());

        Assert.Single(sat.Requests);
        Assert.Equal(CfdiSatState.Current, _data.IncomingEInvoices!.Single().SatStatus!.State);
        Assert.True(vm.ShowSatStatus);
        Assert.StartsWith($"{SatStatusMessages.Current} {SatStatusMessages.CancellableWithAcceptance} Checked ", vm.SatStatusText);
        Assert.Null(vm.PanelNote);
        Assert.False(vm.CanCheck);
    }

    [Fact]
    public async Task CheckingAgain_ShowsACancellationRequest_ThenTheCancellation()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);
        var answers = new Queue<string>(
        [
            RecvFakeSat.Acuse(RecvFakeSat.Found, "Vigente", "Cancelable con aceptación"),
            RecvFakeSat.Acuse(RecvFakeSat.Found, "Vigente", "Cancelable con aceptación", "En proceso"),
            RecvFakeSat.Acuse(RecvFakeSat.Found, "Cancelado", "Cancelable con aceptación", "Cancelado plazo vencido")
        ]);
        var sat = new RecvFakeSat(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answers.Dequeue(), Encoding.UTF8, "text/xml") });
        var vm = Window(sat);
        vm.AddFiles([(RecvKit.FibraFile, RecvKit.File(RecvKit.FibraFile))]);
        await vm.SatChecks;
        vm.ChooseRowCommand.Execute(vm.Rows.Single());

        await vm.CheckSatStatusCommand.ExecuteAsync(null);
        Assert.Equal(SatStatusMessages.WaitingForAcceptance, vm.PanelNote);
        Assert.StartsWith($"{SatStatusMessages.Current} Checked ", vm.SatStatusText);

        await vm.CheckSatStatusCommand.ExecuteAsync(null);
        Assert.Equal(SatStatusMessages.CancelledWarning, vm.PanelNote);
        Assert.StartsWith($"{SatStatusMessages.Cancelled} {SatStatusMessages.CancelledAfterDeadline} Checked ", vm.SatStatusText);
        Assert.Equal(3, sat.Requests.Count);
    }

    [Fact]
    public async Task WhenTheSatCantBeReached_TheWindowSaysSo_AndKeepsTheLastAnswer()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);
        var vm = Window();
        vm.AddFiles([(RecvKit.FibraFile, RecvKit.File(RecvKit.FibraFile))]);
        await vm.SatChecks;
        vm.ChooseRowCommand.Execute(vm.Rows.Single());

        Assert.Equal(SatStatusMessages.NotChecked, vm.SatStatusText);
        await vm.CheckSatStatusCommand.ExecuteAsync(null);

        Assert.Equal(SatStatusMessages.Unreachable, vm.PanelProblem);
        Assert.Equal(SatStatusMessages.NotChecked, vm.SatStatusText);
        Assert.Equal(2, _unreachable.Requests.Count);
    }
}
