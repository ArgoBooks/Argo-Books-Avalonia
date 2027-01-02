using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.France.FrenchKit;

namespace ArgoBooks.Tests.EInvoicing.France;

/// <summary>The French parts of the Send, details and incoming windows.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class FrenchWindowsTests : IDisposable
{
    private static readonly DateTime Now = new(2027, 10, 20, 12, 0, 0, DateTimeKind.Utc);

    private readonly EInvoicingScope _scope = new();
    private readonly FakePlatform _platform = new();
    private readonly CompanyData _data = Company();
    private readonly List<(string Description, Action Undo, Action Redo)> _undo = [];

    public FrenchWindowsTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.France, true);
        FrenchPlatformApis.Override = _ => _platform;
        _platform.Directory = FrenchCall<IReadOnlyList<FrenchDirectoryEntry>>.Done(
            [new FrenchDirectoryEntry { Identifier = "534072194", IsActive = true, Name = "HOTELS PRESQU'ILE SAS", PostCode = "75011", City = "Paris" }]);
    }

    public void Dispose()
    {
        FrenchPlatformApis.Override = null;
        _scope.Dispose();
    }

    private Invoice Invoice => _data.Invoices.Single(i => i.Id == InvoiceId);

    private CustomerEInvoiceDetails Hotels => _data.Customers.Single(c => c.Id == HotelsId).EInvoicing!;

    [Fact]
    public async Task TheAddressLookedUp_GoesOnTheCustomer_OnlyWhenTheInvoiceIsSent()
    {
        var window = new FrenchSendModalViewModel(() => _data);

        var asked = window.ConfirmAsync(Invoice);

        Assert.True(window.IsOpen);
        Assert.Equal("534072194", window.RecipientAddress);
        Assert.Null(Hotels.FranceDirectory);
        window.SendCommand.Execute(null);
        Assert.True(await asked);
        Assert.Equal("534072194", Hotels.FranceDirectory!.Identifier);
    }

    [Fact]
    public async Task ClosingTheSendWindow_LeavesTheCustomerAsItWas()
    {
        var window = new FrenchSendModalViewModel(() => _data);

        var asked = window.ConfirmAsync(Invoice);
        window.CloseCommand.Execute(null);

        Assert.False(await asked);
        Assert.Null(Hotels.FranceDirectory);
    }

    [Fact]
    public async Task MarkAsPaid_OpensThePaymentWindow_AndRecordsNothingItself()
    {
        Delivered(_data);
        var opened = new List<string>();
        var window = new EInvoiceDetailsModalViewModel(() => Now)
        {
            SaveFile = (_, _) => Task.FromResult(true), OpenFile = (_, _) => Task.CompletedTask, CopyText = _ => Task.FromResult(true),
            RenderQr = _ => null, RunOutbox = () => Task.CompletedTask, OpenPaymentWindow = opened.Add
        };
        window.Open(_data, Invoice);

        var mark = Assert.Single(window.Actions, a => a.Key == EInvoiceDetailsModalViewModel.MarkCashed);
        Assert.Equal(("Mark as paid", true), (mark.Text, mark.IsPrimary));
        await window.RunCommand.ExecuteAsync(mark);

        Assert.Equal([InvoiceId], opened);
        Assert.Empty(_data.Payments);
        Assert.Empty(_platform.Statuses);

        Pay(_data, 4116m, new DateTime(2027, 10, 15), "PAY-1");
        window.Open(_data, Invoice);
        Assert.DoesNotContain(window.Actions, a => a.Key == EInvoiceDetailsModalViewModel.MarkCashed);
    }

    [Fact]
    public async Task RefusingAnInvoiceAddedAsAnExpense_RemovesTheExpense_InOneUndoStep()
    {
        _data.Expenses.Add(new Expense { Id = "EXP-1", SupplierId = "SUP-1", Total = 546m, Date = new DateTime(2027, 10, 12) });
        var item = new IncomingEInvoice
        {
            Country = EInvoiceCountry.France, Source = IncomingEInvoiceSource.TaxSystem, SupplierName = "Distrisanit", Number = "DS-27-10482", Total = 546m,
            SystemId = "77310", Status = IncomingEInvoiceStatus.AddedAsExpense, ExpenseId = "EXP-1",
            France = new FrenchInvoiceTrack { PlatformInvoiceId = "77310", Events = [new FrenchStatusEvent { Code = FrenchStatuses.MadeAvailable, At = new DateTime(2027, 10, 12) }] }
        };
        _data.IncomingEInvoices = [item];
        var sent = new List<FrenchStatusEvent>();
        var window = new IncomingEInvoicesModalViewModel(() => _data)
        {
            Now = () => Now, MarkChanged = _ => { }, RecordUndo = (description, undo, redo) => _undo.Add((description, undo, redo)),
            CheckNow = () => Task.CompletedTask,
            SendFrenchStatus = (_, _, status) =>
            {
                sent.Add(status);
                return Task.FromResult<string?>(null);
            }
        };
        window.Open(() => { });
        window.SelectedRow = window.Rows.Single();

        window.OpenFrenchReason(FrenchStatuses.Refused);
        Assert.True(window.HasRefusedExpense && window.CanRemoveRefusedExpense && window.RemoveRefusedExpense);
        await window.SendFrenchReasonCommand.ExecuteAsync(null);

        Assert.Equal(FrenchStatuses.Refused, Assert.Single(sent).Code);
        Assert.Empty(_data.Expenses);
        Assert.Equal((IncomingEInvoiceStatus.Rejected, null), (item.Status, item.ExpenseId));
        var step = Assert.Single(_undo);
        Assert.Equal("Remove expense EXP-1 of refused invoice DS-27-10482", step.Description);

        step.Undo();
        Assert.Equal("EXP-1", Assert.Single(_data.Expenses).Id);
        Assert.Equal("EXP-1", item.ExpenseId);
        step.Redo();
        Assert.Empty(_data.Expenses);
    }

    [Fact]
    public void RefusingAnInvoiceMatchedToYourOwnExpense_OnlyWarns()
    {
        _data.Expenses.Add(new Expense { Id = "EXP-2", SupplierId = "SUP-1", Total = 546m, Date = new DateTime(2027, 10, 12) });
        _data.IncomingEInvoices =
        [
            new IncomingEInvoice
            {
                Country = EInvoiceCountry.France, Source = IncomingEInvoiceSource.TaxSystem, SupplierName = "Distrisanit", Number = "DS-27-10483", Total = 546m,
                SystemId = "77311", Status = IncomingEInvoiceStatus.MatchedToExpense, ExpenseId = "EXP-2",
                France = new FrenchInvoiceTrack { PlatformInvoiceId = "77311" }
            }
        ];
        var window = new IncomingEInvoicesModalViewModel(() => _data) { Now = () => Now, MarkChanged = _ => { }, CheckNow = () => Task.CompletedTask };
        window.Open(() => { });
        window.SelectedRow = window.Rows.Single();

        window.OpenFrenchReason(FrenchStatuses.Refused);

        Assert.True(window.HasRefusedExpense);
        Assert.False(window.CanRemoveRefusedExpense || window.RemoveRefusedExpense);
    }
}
