using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>One payment split across a customer's invoices is saved, edited, deleted and undone as one payment.</summary>
public class PaymentGroupModalTests : ModalViewModelTestBase
{
    private static readonly DateTime PaidOn = new(2026, 11, 20);

    public PaymentGroupModalTests()
    {
        Company.Customers.Add(new Customer { Id = "CUST-1", Name = "Acme" });
        Company.Customers.Add(new Customer { Id = "CUST-2", Name = "Globex" });

        AddInvoice("INV-019", "CUST-1", "USD", new DateTime(2026, 10, 2), 1746.13m);
        AddInvoice("INV-021", "CUST-1", "USD", new DateTime(2026, 10, 20), 3218.25m);
        AddInvoice("INV-024", "CUST-1", "USD", new DateTime(2026, 11, 8), 2665.64m);
        AddInvoice("INV-030", "CUST-1", "CAD", new DateTime(2026, 10, 12), 500m);
        AddInvoice("INV-031", "CUST-1", "USD", new DateTime(2026, 9, 1), 400m).Status = InvoiceStatus.Draft;
        var paid = AddInvoice("INV-018", "CUST-1", "USD", new DateTime(2026, 9, 15), 900m);
        AddInvoice("INV-040", "CUST-2", "USD", new DateTime(2026, 10, 5), 1200m);

        Company.Payments.Add(new Payment
        {
            Id = "PAY-018", InvoiceId = paid.Id, CustomerId = "CUST-1", Amount = 900m, AmountUSD = 900m,
            OriginalCurrency = "USD", Date = new DateTime(2026, 9, 30)
        });
        Recalc(paid);
    }

    private Invoice AddInvoice(string id, string customerId, string currency, DateTime issued, decimal total)
    {
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = id,
            CustomerId = customerId,
            OriginalCurrency = currency,
            Subtotal = total,
            Total = total,
            TotalUSD = total,
            Balance = total,
            Status = InvoiceStatus.Sent,
            IssueDate = issued,
            DueDate = issued.AddDays(30)
        };
        Company.Invoices.Add(invoice);
        return invoice;
    }

    private void Recalc(Invoice invoice) => InvoiceTotalsService.Recalculate(invoice, Company.Payments);

    private Invoice Invoice(string id) => Company.GetInvoice(id)!;

    private decimal Owes(string id) => InvoiceTotalsService.Owes(Invoice(id), Company.Payments);

    // INV-018's payment is there before every test, so "the payments" are the ones a test made.
    private List<Payment> Parts => Company.Payments.Where(p => p.Id != "PAY-018").ToList();

    private static PaymentModalsViewModel OpenFor(string invoiceId)
    {
        var vm = new PaymentModalsViewModel();
        vm.OpenAddModalForInvoice(invoiceId);
        vm.ModalDate = new DateTimeOffset(PaidOn, TimeSpan.Zero);
        vm.ModalPaymentMethod = "Check";
        vm.ModalReferenceNumber = "CHQ-4471";
        return vm;
    }

    private static string[] RowIds(PaymentModalsViewModel vm) => vm.AllocationRows.Select(r => r.InvoiceId).ToArray();

    private static decimal[] Applied(PaymentModalsViewModel vm) => vm.AllocationRows.Select(r => decimal.Parse(r.Applied)).ToArray();

    private async Task<List<Payment>> PayAllThree()
    {
        var vm = OpenFor("INV-024");
        vm.ModalAmount = "7630.02";
        await vm.SaveNewPayment();
        return Parts;
    }

    private static PaymentModalsViewModel EditOpen(string paymentId)
    {
        var vm = new PaymentModalsViewModel();
        vm.OpenEditModal(new PaymentDisplayItem { Id = paymentId });
        return vm;
    }

    private static void DeleteAnsweringPrimary(string paymentId)
    {
        var confirmation = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = confirmation.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        confirmation.SetValue(null, dialog);
        try
        {
            new PaymentModalsViewModel().OpenDeleteConfirm(new PaymentDisplayItem { Id = paymentId });
            if (dialog.IsOpen)
                dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            confirmation.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }

    [Fact]
    public void OpeningFromAnInvoice_ListsTheCustomersOtherUnpaidInvoicesOldestFirst()
    {
        var vm = OpenFor("INV-024");

        Assert.Equal(new[] { "INV-024", "INV-019", "INV-021" }, RowIds(vm));
        Assert.True(vm.ShowAllocation);
    }

    [Fact]
    public void TypingTheAmount_FillsTheStartingInvoiceThenTheOldest()
    {
        var vm = OpenFor("INV-024");

        vm.ModalAmount = "4000";

        Assert.Equal(new[] { 2665.64m, 1334.36m, 0m }, Applied(vm));
        Assert.True(vm.AllocationRows[0].IsTicked);
        Assert.True(vm.AllocationRows[1].IsTicked);
        Assert.False(vm.AllocationRows[2].IsTicked);
    }

    [Fact]
    public async Task SavingAcrossThreeInvoices_RecordsOnePartEach()
    {
        var parts = await PayAllThree();

        Assert.Equal(3, parts.Count);
        Assert.All(parts, p => Assert.Equal(parts[0].Id, p.GroupId));
        foreach (var id in new[] { "INV-019", "INV-021", "INV-024" })
        {
            Assert.Equal(InvoiceStatus.Paid, Invoice(id).Status);
            Assert.Equal(0m, Invoice(id).Balance);
        }
        Assert.All(parts, p => Assert.Equal(PaidOn, p.Date));
        Assert.All(parts, p => Assert.Equal(PaymentMethod.Check, p.PaymentMethod));
        Assert.All(parts, p => Assert.Equal("CHQ-4471", p.ReferenceNumber));
    }

    [Fact]
    public async Task UndoRemovesEveryPart_RedoBringsThemBack()
    {
        await PayAllThree();

        Undo();
        Assert.Empty(Parts);
        foreach (var id in new[] { "INV-019", "INV-021", "INV-024" })
            Assert.Equal(Invoice(id).Total, Invoice(id).Balance);

        Redo();
        Assert.Equal(3, Parts.Count);
    }

    [Fact]
    public async Task MoreThanTheInvoicesOwe_IsRefused()
    {
        var vm = OpenFor("INV-024");
        vm.ModalAmount = "8000";

        await vm.SaveNewPayment();

        Assert.Empty(Parts);
        Assert.NotNull(vm.ModalAllocationError);
    }

    [Fact]
    public async Task MoneyLeftUnapplied_IsRefused()
    {
        var vm = OpenFor("INV-024");
        vm.ModalAmount = "7630.02";
        vm.AllocationRows.Single(r => r.InvoiceId == "INV-021").IsTicked = false;

        await vm.SaveNewPayment();

        Assert.Empty(Parts);
    }

    [Fact]
    public async Task EditingAPart_OpensTheWholePayment()
    {
        var parts = await PayAllThree();

        var vm = EditOpen(parts.Single(p => p.InvoiceId == "INV-021").Id);

        Assert.Equal(7630.02m.ToString("F2"), vm.ModalAmount);
        Assert.Equal(3, vm.AllocationRows.Count);
        foreach (var row in vm.AllocationRows)
        {
            Assert.True(row.IsTicked);
            Assert.Equal(parts.Single(p => p.InvoiceId == row.InvoiceId).Amount, decimal.Parse(row.Applied));
        }
    }

    [Fact]
    public async Task EditingToALowerAmount_DropsAPart_AndUndoPutsItBack()
    {
        var parts = await PayAllThree();

        var vm = EditOpen(parts.Single(p => p.InvoiceId == "INV-019").Id);
        vm.ModalAmount = "4964.38";
        await vm.SaveEditedPayment();

        Assert.Equal(new[] { "INV-019", "INV-021" }, Parts.Select(p => p.InvoiceId).Order().ToArray());
        Assert.Equal(2665.64m, Owes("INV-024"));

        Undo();
        Assert.Equal(3, Parts.Count);
        Assert.Equal(InvoiceStatus.Paid, Invoice("INV-024").Status);
    }

    [Fact]
    public async Task DeletingAPart_DeletesTheWholePayment_AndUndoRestoresIt()
    {
        var parts = await PayAllThree();
        var groupId = parts[0].Id;

        DeleteAnsweringPrimary(parts.Single(p => p.InvoiceId == "INV-021").Id);
        Assert.Empty(Parts);

        Undo();
        Assert.Equal(3, Parts.Count);
        Assert.All(Parts, p => Assert.Equal(groupId, p.GroupId));
    }

    [Fact]
    public async Task AnInvoiceWithNoOtherOpenInvoices_WorksAsBefore()
    {
        var vm = OpenFor("INV-040");
        Assert.False(vm.ShowAllocation);

        await vm.SaveNewPayment();

        var payment = Assert.Single(Parts);
        Assert.Null(payment.GroupId);
        Assert.Equal($"Record payment '{payment.Id}'", App.UndoRedoManager.UndoDescription);
    }

    // A total with a fraction of a cent fills in rounded to the cent, which is what the invoice owes.
    [Fact]
    public async Task AnInvoiceWhoseTotalHasAFractionOfACent_TakesItsFilledInAmount()
    {
        AddInvoice("INV-041", "CUST-2", "USD", new DateTime(2026, 10, 6), 1385.72654m);

        var vm = OpenFor("INV-041");
        await vm.SaveNewPayment();

        var payments = Parts.Where(p => p.InvoiceId == "INV-041").ToList();
        Assert.Equal(1385.73m, Assert.Single(payments).Amount);
        Assert.Equal(new[] { "INV-041" }, Parts.Select(p => p.InvoiceId).ToArray());
        Assert.Equal(InvoiceStatus.Paid, Invoice("INV-041").Status);
    }

    [Fact]
    public void ARefund_IsNeverGrouped()
    {
        Company.Payments.Add(new Payment
        {
            Id = "PAY-050", InvoiceId = "INV-019", CustomerId = "CUST-1", Amount = -100m, AmountUSD = -100m,
            OriginalCurrency = "USD", Date = PaidOn, IsRefund = true
        });

        var vm = EditOpen("PAY-050");

        Assert.False(vm.ShowAllocation);
    }

    [Fact]
    public async Task EditingAMatchedPaymentIntoAGroup_KeepsTheDepositMatched()
    {
        Company.Payments.Add(new Payment
        {
            Id = "PAY-001", InvoiceId = "INV-019", CustomerId = "CUST-1", Amount = 1746.13m, AmountUSD = 1746.13m,
            OriginalCurrency = "USD", Date = PaidOn, BankMatched = true, BankMatchedDate = PaidOn, BankMatchedLineId = "L1"
        });
        Recalc(Invoice("INV-019"));

        var vm = EditOpen("PAY-001");
        vm.ModalAmount = "4964.38";
        await vm.SaveEditedPayment();

        var parts = Parts;
        Assert.Equal(2, parts.Count);
        Assert.All(parts, p => Assert.Equal("PAY-001", p.GroupId));
        Assert.All(parts, p => Assert.Equal("L1", p.BankMatchedLineId));
    }

    [Fact]
    public async Task AddingAnInvoiceToAMatchedGroup_MatchesTheNewPart()
    {
        Company.Payments.Add(new Payment
        {
            Id = "PAY-001", GroupId = "PAY-001", InvoiceId = "INV-019", CustomerId = "CUST-1", Amount = 1746.13m, AmountUSD = 1746.13m,
            OriginalCurrency = "USD", Date = PaidOn, BankMatched = true, BankMatchedDate = PaidOn, BankMatchedLineId = "L1"
        });
        Company.Payments.Add(new Payment
        {
            Id = "PAY-002", GroupId = "PAY-001", InvoiceId = "INV-021", CustomerId = "CUST-1", Amount = 3218.25m, AmountUSD = 3218.25m,
            OriginalCurrency = "USD", Date = PaidOn, BankMatched = true, BankMatchedDate = PaidOn, BankMatchedLineId = "L1"
        });
        Recalc(Invoice("INV-019"));
        Recalc(Invoice("INV-021"));

        var vm = EditOpen("PAY-001");
        vm.ModalAmount = "7630.02";
        await vm.SaveEditedPayment();

        var added = Assert.Single(Parts, p => p.InvoiceId == "INV-024");
        Assert.True(added.BankMatched);
        Assert.Equal("L1", added.BankMatchedLineId);
        Assert.Equal("PAY-001", added.GroupId);
    }

    // The deposit names the group's id, so moving the whole payment onto one other invoice keeps that id.
    [Fact]
    public async Task EditingAGroupOntoOneOtherInvoice_KeepsItsGroupAndMatch()
    {
        Company.Payments.Add(new Payment
        {
            Id = "PAY-001", GroupId = "PAY-001", InvoiceId = "INV-019", CustomerId = "CUST-1", Amount = 1000m, AmountUSD = 1000m,
            OriginalCurrency = "USD", Date = PaidOn, BankMatched = true, BankMatchedDate = PaidOn, BankMatchedLineId = "L1"
        });
        Company.Payments.Add(new Payment
        {
            Id = "PAY-002", GroupId = "PAY-001", InvoiceId = "INV-021", CustomerId = "CUST-1", Amount = 1000m, AmountUSD = 1000m,
            OriginalCurrency = "USD", Date = PaidOn, BankMatched = true, BankMatchedDate = PaidOn, BankMatchedLineId = "L1"
        });
        Recalc(Invoice("INV-019"));
        Recalc(Invoice("INV-021"));

        var vm = EditOpen("PAY-001");
        vm.SelectedInvoice = vm.InvoiceOptions.Single(o => o.Id == "INV-024");
        await vm.SaveEditedPayment();

        var moved = Assert.Single(Parts);
        Assert.Equal("INV-024", moved.InvoiceId);
        Assert.Equal(2000m, moved.Amount);
        Assert.Equal("PAY-001", moved.GroupId);
        Assert.Equal("PAY-001", PaymentGroups.RecordIdOf(moved));
        Assert.Equal("L1", moved.BankMatchedLineId);
    }

    // Older files allowed paying more than an invoice owed, so an edit that leaves the amount alone still saves.
    [Fact]
    public async Task EditingOnlyTheNotesOfAnOverpaidPayment_Saves()
    {
        AddInvoice("INV-042", "CUST-2", "USD", new DateTime(2026, 10, 7), 100m);
        Company.Payments.Add(new Payment
        {
            Id = "PAY-077", InvoiceId = "INV-042", CustomerId = "CUST-2", Amount = 120m, AmountUSD = 120m,
            OriginalCurrency = "USD", Date = PaidOn
        });
        Recalc(Invoice("INV-042"));

        var vm = EditOpen("PAY-077");
        vm.ModalNotes = "Paid at the counter";
        await vm.SaveEditedPayment();

        var payment = Company.Payments.Single(p => p.Id == "PAY-077");
        Assert.Equal("Paid at the counter", payment.Notes);
        Assert.Equal(120m, payment.Amount);
        Assert.Null(vm.ModalAllocationError);
    }

    [Fact]
    public void ACancelledInvoice_IsNotListed()
    {
        AddInvoice("INV-025", "CUST-1", "USD", new DateTime(2026, 9, 20), 800m).Status = InvoiceStatus.Cancelled;

        var vm = OpenFor("INV-024");

        Assert.Equal(new[] { "INV-024", "INV-019", "INV-021" }, RowIds(vm));
    }

    [Fact]
    public async Task ApplyingMoreThanTheAmountReceived_IsRefused()
    {
        var vm = OpenFor("INV-024");
        vm.ModalAmount = "4000";
        vm.AllocationRows.Single(r => r.InvoiceId == "INV-019").Applied = "1500.00";

        await vm.SaveNewPayment();

        Assert.Empty(Parts);
        Assert.Equal($"That's {CurrencyInfo.FormatAmount(165.64m, "USD")} more than the amount received.", vm.ModalAllocationError);
    }

    [Fact]
    public async Task DeletingAnInvoiceInAGroup_IsRefused_AndEveryPartStays()
    {
        var parts = await PayAllThree();
        var groupId = parts[0].Id;

        var dialog = new ConfirmationDialogViewModel();
        var confirmation = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;
        var priorDialog = confirmation.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        confirmation.SetValue(null, dialog);
        try
        {
            new InvoiceModalsViewModel().OpenDeleteConfirm(new InvoiceDisplayItem { Id = "INV-021", InvoiceNumber = "INV-021" });
            for (var answered = 0; answered < 3 && dialog.IsOpen; answered++)
                dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            confirmation.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }

        Assert.NotNull(Company.GetInvoice("INV-021"));
        Assert.Equal(3, Parts.Count);
        Assert.All(Parts, p => Assert.Equal(groupId, p.GroupId));
    }

    [Fact]
    public async Task PayingAYenInvoiceFromItsRow_FillsTheOwedAmountWithoutSpilling()
    {
        UseNoExchangeRates();
        AddInvoice("JA", "CUST-2", "JPY", new DateTime(2026, 10, 1), 1357.4m);
        AddInvoice("JB", "CUST-2", "JPY", new DateTime(2026, 9, 1), 5000m);

        var vm = OpenFor("JA");
        Assert.Equal("1357", vm.ModalAmount);
        await vm.SaveNewPayment();

        var part = Assert.Single(Parts);
        Assert.Equal("JA", part.InvoiceId);
        Assert.Equal(1357m, part.Amount);
        Assert.Equal(InvoiceStatus.Sent, Invoice("JB").Status);
    }

    [Fact]
    public async Task PayingAYenInvoiceFromItsRow_WithNoOtherInvoice_IsAccepted()
    {
        UseNoExchangeRates();
        AddInvoice("JA", "CUST-2", "JPY", new DateTime(2026, 10, 1), 1357.4m);

        var vm = OpenFor("JA");
        await vm.SaveNewPayment();

        Assert.Null(vm.ModalAllocationError);
        Assert.Equal(1357m, Assert.Single(Parts).Amount);
    }

    [Fact]
    public async Task EditingNotes_OfAPaymentWithManyDecimals_IsAccepted()
    {
        AddInvoice("UA", "CUST-2", "USD", new DateTime(2026, 10, 1), 100m);
        Company.Payments.Add(new Payment
        {
            Id = "PAY-009", InvoiceId = "UA", CustomerId = "CUST-2", Amount = 33.3333333333333m, AmountUSD = 33.3333333333333m,
            OriginalCurrency = "USD", Date = new DateTime(2026, 11, 1)
        });
        Recalc(Invoice("UA"));

        var vm = EditOpen("PAY-009");
        vm.ModalNotes = "Cheque 12";
        await vm.SaveEditedPayment();

        Assert.Null(vm.ModalAllocationError);
        Assert.Equal("Cheque 12", Company.Payments.Single(p => p.Id == "PAY-009").Notes);
    }

    [Fact]
    public async Task TypingAnAmountIntoAnUntickedRow_TicksItAndCountsIt()
    {
        var vm = OpenFor("INV-024");
        vm.ModalAmount = "4000";
        vm.AllocationRows.Single(r => r.InvoiceId == "INV-019").Applied = "334.36";
        var row = vm.AllocationRows.Single(r => r.InvoiceId == "INV-021");
        row.Applied = "1000.00";

        Assert.True(row.IsTicked);
        Assert.Contains(CurrencyInfo.FormatAmount(4000m, "USD"), vm.AppliedSummary);
        await vm.SaveNewPayment();
        Assert.Null(vm.ModalAllocationError);
    }

    [Fact]
    public async Task ChangingARow_ClearsTheAllocationError()
    {
        var vm = OpenFor("INV-024");
        vm.ModalAmount = "4000";
        vm.AllocationRows.Single(r => r.InvoiceId == "INV-019").Applied = "1500.00";
        await vm.SaveNewPayment();
        Assert.NotNull(vm.ModalAllocationError);

        vm.AllocationRows.Single(r => r.InvoiceId == "INV-019").Applied = "1000.00";

        Assert.Null(vm.ModalAllocationError);
    }

    [Fact]
    public async Task AGroupWithNoRate_QueuesEveryPart_AndUndoClearsThem()
    {
        UseNoExchangeRates();
        AddInvoice("INV-032", "CUST-1", "CAD", new DateTime(2026, 11, 1), 300m);

        var vm = OpenFor("INV-030");
        Assert.Equal(new[] { "INV-030", "INV-032" }, RowIds(vm));
        vm.ModalAmount = "800";
        await vm.SaveNewPayment();

        var parts = Parts;
        Assert.Equal(2, parts.Count);
        Assert.All(parts, p => Assert.True(p.IsPendingConversion));
        Assert.Equal(parts.Select(p => p.Id).Order(), Company.PendingConversions.Select(q => q.TransactionId).Order());

        Undo();
        Assert.Empty(Company.PendingConversions);
    }

    [Fact]
    public void PickingAnInvoiceAfterOpening_ListsThatCustomersInvoices()
    {
        var vm = new PaymentModalsViewModel();
        vm.OpenAddModal();

        vm.SelectedInvoice = vm.InvoiceOptions.Single(o => o.Id == "INV-024");

        Assert.Equal(new[] { "INV-024", "INV-019", "INV-021" }, RowIds(vm));
    }

    [Fact]
    public async Task APartsHistoryLine_SaysItIsPartOfALargerPayment()
    {
        await PayAllThree();

        var invoices = new InvoiceModalsViewModel();
        invoices.OpenHistoryModal(new InvoiceDisplayItem { Id = "INV-019" });

        var line = invoices.HistoryItems.Single(h => h.ActionType == "Payment");
        Assert.EndsWith($", part of a {CurrencyService.Format(7630.02m)} payment for 3 invoices", line.Description);
    }
}
