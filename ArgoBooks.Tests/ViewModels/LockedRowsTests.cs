using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Rows dated in a filed sales tax period are disabled with a reason, and bulk changes leave them alone.</summary>
public class LockedRowsTests : ModalViewModelTestBase
{
    private void FileQ1() =>
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 3, 31), DueDate = new DateTime(2026, 4, 30), PaidDate = new DateTime(2026, 4, 10),
            Currency = "USD", Unlocked = false
        });

    private Revenue AddSale(string id, DateTime date)
    {
        Company.Settings.Localization.Currency = "USD";
        var sale = new Revenue
        {
            Id = id, Date = date, OriginalCurrency = "USD", Amount = 50m, Subtotal = 50m, Total = 50m, TotalUSD = 50m,
            LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 50m }]
        };
        Company.Revenues.Add(sale);
        return sale;
    }

    private Expense AddExpense(string id, DateTime date)
    {
        Company.Settings.Localization.Currency = "USD";
        var expense = new Expense
        {
            Id = id, Date = date, OriginalCurrency = "USD", Amount = 10m, Total = 10m, TotalUSD = 10m,
            LineItems = [new LineItem { Description = "Paper", Quantity = 1, UnitPrice = 10m }]
        };
        Company.Expenses.Add(expense);
        return expense;
    }

    [Fact]
    public void RevenueRow_InFiledPeriod_IsLockedWithTooltip()
    {
        FileQ1();
        AddSale("SAL-1", new DateTime(2026, 2, 10));

        var page = new RevenuePageViewModel();
        var row = page.Revenue.Single();

        Assert.True(row.IsLocked);
        Assert.Contains("Q1 2026", row.LockedTooltip);
        Assert.Equal(row.LockedTooltip, row.EditTip);
        Assert.Equal(row.LockedTooltip, row.DeleteTip);
        page.Cleanup();
    }

    [Fact]
    public void ExpenseRow_AfterThePeriod_IsNotLocked()
    {
        FileQ1();
        AddExpense("PUR-1", new DateTime(2026, 4, 10));

        var page = new ExpensesPageViewModel();
        var row = page.Expenses.Single();

        Assert.False(row.IsLocked);
        Assert.Null(row.LockedTooltip);
        Assert.Equal("Edit", row.EditTip);
        page.Cleanup();
    }

    [Fact]
    public void BulkDelete_SkipsLockedRows_AndCountsThem()
    {
        FileQ1();
        var locked = AddSale("SAL-1", new DateTime(2026, 2, 10));
        var open = AddSale("SAL-2", new DateTime(2026, 4, 10));
        var lockedExpense = AddExpense("PUR-1", new DateTime(2026, 2, 10));
        var openExpense = AddExpense("PUR-2", new DateTime(2026, 4, 10));

        var sales = new RevenueModalsViewModel().DeleteMany([locked.Id, open.Id]);
        var purchases = new ExpenseModalsViewModel().DeleteMany([lockedExpense.Id, openExpense.Id]);

        Assert.Equal((1, 1), (sales.Changed, sales.Locked));
        Assert.Equal((1, 1), (purchases.Changed, purchases.Locked));
        Assert.Equal([locked.Id], Company.Revenues.Select(r => r.Id));
        Assert.Equal([lockedExpense.Id], Company.Expenses.Select(e => e.Id));
    }

    private void AddFiledReturn(Transaction original, string type)
    {
        Company.Settings.Localization.Currency = "USD";
        string refundId;
        if (type == "Expense")
        {
            var credit = AddExpense("PUR-CR", new DateTime(2026, 2, 10));
            credit.Total = -5m;
            refundId = credit.Id;
        }
        else
        {
            Company.Payments.Add(new Payment
            {
                Id = "PAY-1", Date = new DateTime(2026, 2, 10), Amount = -10m, AmountUSD = -10m, IsRefund = true, OriginalCurrency = "USD"
            });
            refundId = "PAY-1";
        }
        Company.Returns.Add(new Return
        {
            Id = "RET-1", OriginalTransactionId = original.Id, ReturnType = type == "Expense" ? "Expense" : "Customer",
            RefundRecordId = refundId, ReturnDate = new DateTime(2026, 5, 2)
        });
    }

    [Fact]
    public void RevenueRow_OpenSaleWithFiledReturnRefund_DeleteIsLocked()
    {
        FileQ1();
        var sale = AddSale("SAL-1", new DateTime(2026, 5, 1));
        AddFiledReturn(sale, "Customer");

        var page = new RevenuePageViewModel();
        var row = page.Revenue.Single();

        Assert.False(row.IsLocked);
        Assert.True(row.IsDeleteLocked);
        Assert.Contains("Q1 2026", row.DeleteTip);
        Assert.Equal("Edit", row.EditTip);
        page.Cleanup();
    }

    [Fact]
    public void ExpenseRow_OpenPurchaseWithFiledReturnCredit_DeleteIsLocked()
    {
        FileQ1();
        var purchase = AddExpense("PUR-1", new DateTime(2026, 5, 1));
        AddFiledReturn(purchase, "Expense");

        var page = new ExpensesPageViewModel();
        var row = page.Expenses.Single(e => e.Id == "PUR-1");

        Assert.False(row.IsLocked);
        Assert.True(row.IsDeleteLocked);
        Assert.Contains("Q1 2026", row.DeleteTip);
        page.Cleanup();
    }

    [Fact]
    public void BulkDelete_SkipsOpenSalesWithFiledReturnRefunds_AndCountsThem()
    {
        FileQ1();
        var returned = AddSale("SAL-1", new DateTime(2026, 5, 1));
        var plain = AddSale("SAL-2", new DateTime(2026, 5, 2));
        AddFiledReturn(returned, "Customer");

        var result = new RevenueModalsViewModel().DeleteMany([returned.Id, plain.Id]);

        Assert.Equal((1, 1), (result.Changed, result.Locked));
        Assert.Equal([returned.Id], Company.Revenues.Select(r => r.Id));
    }

    private Invoice AddInvoice(string id, DateTime date)
    {
        var invoice = new Invoice
        {
            Id = id, InvoiceNumber = id, CustomerId = "C1", OriginalCurrency = "USD", IssueDate = date,
            Subtotal = 50m, Total = 50m, TotalUSD = 50m
        };
        Company.Invoices.Add(invoice);
        AddSale("SAL-" + id, date).InvoiceId = id;
        return invoice;
    }

    [Fact]
    public void Invoice_OpenSaleWithFiledWriteOff_DeleteIsLocked()
    {
        FileQ1();
        AddInvoice("INV-1", new DateTime(2026, 5, 10));
        Company.Payments.Add(new Payment
        {
            Id = "PAY-1", InvoiceId = "INV-1", Date = new DateTime(2026, 2, 10), Amount = -50m, AmountUSD = -50m,
            IsRefund = true, IsBadDebt = true, OriginalCurrency = "USD"
        });

        var page = new InvoicesPageViewModel();
        var row = page.Invoices.Single();

        Assert.True(row.IsLocked);
        Assert.Contains("Q1 2026", row.DeleteTip);
        page.Cleanup();
    }

    [Fact]
    public void InvoiceRow_WithSaleInFiledPeriod_IsLocked()
    {
        FileQ1();
        AddInvoice("INV-1", new DateTime(2026, 2, 10));
        AddInvoice("INV-2", new DateTime(2026, 4, 10));

        var page = new InvoicesPageViewModel();
        var locked = page.Invoices.Single(i => i.Id == "INV-1");
        var open = page.Invoices.Single(i => i.Id == "INV-2");

        Assert.True(locked.IsLocked);
        Assert.Contains("Q1 2026", locked.LockedTooltip);
        Assert.Equal(locked.LockedTooltip, locked.DeleteTip);
        Assert.False(open.IsLocked);
        Assert.Equal("Delete", open.DeleteTip);
        page.Cleanup();
    }

    [Fact]
    public void HistoryRefundRow_InFiledPeriod_IsLocked_AfterIsNot()
    {
        FileQ1();
        var invoice = AddInvoice("INV-1", new DateTime(2026, 5, 10));
        Company.Payments.Add(new Payment
        {
            Id = "PAY-1", InvoiceId = invoice.Id, Date = new DateTime(2026, 2, 10), Amount = -5m, AmountUSD = -5m,
            IsRefund = true, OriginalCurrency = "USD"
        });
        Company.Payments.Add(new Payment
        {
            Id = "PAY-2", InvoiceId = invoice.Id, Date = new DateTime(2026, 4, 10), Amount = -5m, AmountUSD = -5m,
            IsRefund = true, OriginalCurrency = "USD"
        });
        Company.Payments.Add(new Payment
        {
            Id = "PAY-3", InvoiceId = invoice.Id, Date = new DateTime(2026, 2, 11), Amount = 5m, AmountUSD = 5m, OriginalCurrency = "USD"
        });

        var modals = new InvoiceModalsViewModel();
        modals.OpenHistoryModal(new InvoiceDisplayItem { Id = invoice.Id });

        var rows = modals.HistoryItems.Where(h => h.PaymentId != null).ToDictionary(h => h.PaymentId!);
        Assert.True(rows["PAY-1"].IsLocked);
        Assert.Contains("Q1 2026", rows["PAY-1"].DeleteTip);
        Assert.Equal(rows["PAY-1"].LockedTooltip, rows["PAY-1"].EditTip);
        Assert.False(rows["PAY-2"].IsLocked);
        Assert.False(rows["PAY-3"].IsLocked);
    }

    [Fact]
    public void ReturnRow_WithRefundInFiledPeriod_IsLocked()
    {
        FileQ1();
        var sale = AddSale("SAL-1", new DateTime(2026, 5, 1));
        Company.Payments.Add(new Payment
        {
            Id = "PAY-1", Date = new DateTime(2026, 2, 10), Amount = -10m, AmountUSD = -10m, IsRefund = true, OriginalCurrency = "USD"
        });
        Company.Returns.Add(new Return
        {
            Id = "RET-1", OriginalTransactionId = sale.Id, ReturnType = "Customer", RefundRecordId = "PAY-1",
            ReturnDate = new DateTime(2026, 5, 2)
        });

        var page = new ReturnsPageViewModel { SelectedTabIndex = 1 };
        var row = page.Returns.Single();

        Assert.True(row.IsLocked);
        Assert.Contains("Q1 2026", row.LockedTooltip);
        Assert.Equal(row.LockedTooltip, row.UndoTip);
        page.Cleanup();
    }

    [Fact]
    public void UndoReturn_OnFiledRow_IsEnabledWhenTheRefundIsInAnOpenPeriod()
    {
        FileQ1();
        var sale = AddSale("SAL-1", new DateTime(2026, 2, 10));
        Company.Payments.Add(new Payment
        {
            Id = "PAY-1", Date = new DateTime(2026, 5, 2), Amount = -10m, AmountUSD = -10m, IsRefund = true, OriginalCurrency = "USD"
        });
        Company.Returns.Add(new Return
        {
            Id = "RET-1", OriginalTransactionId = sale.Id, ReturnType = "Customer", RefundRecordId = "PAY-1",
            ReturnDate = new DateTime(2026, 5, 2)
        });

        var page = new RevenuePageViewModel();
        var row = page.Revenue.Single();

        Assert.True(row.IsLocked);
        Assert.False(row.IsUndoReturnLocked);
        Assert.Equal("Undo Return", row.UndoReturnTip);
        page.Cleanup();
    }

    [Fact]
    public void UndoReturn_OnOpenRow_IsLockedWhenTheRefundIsFiled()
    {
        FileQ1();
        var sale = AddSale("SAL-1", new DateTime(2026, 5, 1));
        Company.Payments.Add(new Payment
        {
            Id = "PAY-1", Date = new DateTime(2026, 2, 10), Amount = -10m, AmountUSD = -10m, IsRefund = true, OriginalCurrency = "USD"
        });
        Company.Returns.Add(new Return
        {
            Id = "RET-1", OriginalTransactionId = sale.Id, ReturnType = "Customer", RefundRecordId = "PAY-1",
            ReturnDate = new DateTime(2026, 5, 2)
        });

        var page = new RevenuePageViewModel();
        var row = page.Revenue.Single();

        Assert.False(row.IsLocked);
        Assert.True(row.IsUndoReturnLocked);
        Assert.Contains("Q1 2026", row.UndoReturnTip);
        page.Cleanup();
    }

    [Fact]
    public void UndoReturn_OnExpenseRow_FollowsTheSupplierCredit()
    {
        FileQ1();
        var purchase = AddExpense("PUR-1", new DateTime(2026, 2, 10));
        var credit = AddExpense("PUR-2", new DateTime(2026, 5, 3));
        credit.Total = -5m;
        Company.Returns.Add(new Return
        {
            Id = "RET-1", OriginalTransactionId = purchase.Id, ReturnType = "Expense", RefundRecordId = credit.Id,
            ReturnDate = new DateTime(2026, 5, 2)
        });

        var page = new ExpensesPageViewModel();
        var row = page.Expenses.Single(e => e.Id == "PUR-1");

        Assert.True(row.IsLocked);
        Assert.False(row.IsUndoReturnLocked);
        page.Cleanup();
    }

    // A purchase bought before a filed period with goods found lost inside it, where the loss took back tax the return reported.
    private LostDamaged AddFiledLoss()
    {
        var purchase = AddExpense("PUR-1", new DateTime(2025, 12, 20));
        var loss = new LostDamaged
        {
            Id = "LOST-001", InventoryItemId = purchase.Id, LineIndex = 0, Quantity = 1, Reason = LostDamagedReason.Lost,
            DateDiscovered = new DateTime(2026, 2, 10), ValueLost = 10m,
            ReversedTax = [new RecordedTaxPart { AgencyId = "zz-tax", PartId = "zz-vat", Name = "VAT", Percent = 20m, Taxable = 10m, Amount = 2m }]
        };
        Company.LostDamaged.Add(loss);
        return loss;
    }

    [Fact]
    public void UndoLost_IsLockedOnBothPages_WhenAFiledReturnCountedTheTaxItTookBack()
    {
        FileQ1();
        AddFiledLoss();

        var expenses = new ExpensesPageViewModel();
        var row = expenses.Expenses.Single();
        Assert.False(row.IsLocked);
        Assert.True(row.IsUndoLostLocked);
        Assert.Contains("Q1 2026", row.UndoLostTip);
        expenses.Cleanup();

        var losses = new LostDamagedPageViewModel();
        var item = losses.Items.Single();
        Assert.True(item.IsLocked);
        Assert.Contains("Q1 2026", item.UndoTip);
        losses.Cleanup();
    }

    [Fact]
    public void UndoLost_IsOpen_ForALossThatTookNoTaxBack()
    {
        FileQ1();
        AddFiledLoss().ReversedTax = null;

        var expenses = new ExpensesPageViewModel();
        var row = expenses.Expenses.Single();
        Assert.False(row.IsUndoLostLocked);
        Assert.Equal("Undo Lost / Damaged", row.UndoLostTip);
        expenses.Cleanup();

        var losses = new LostDamagedPageViewModel();
        var item = losses.Items.Single();
        Assert.False(item.IsLocked);
        Assert.Equal("Undo", item.UndoTip);
        losses.Cleanup();
    }
}
