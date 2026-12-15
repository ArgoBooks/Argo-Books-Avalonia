using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Forms that pick a date show a red label and refuse to save when the date is in a filed sales tax period.</summary>
public class FiledPeriodFormTests : ModalViewModelTestBase
{
    private void FileQ1() =>
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 3, 31), DueDate = new DateTime(2026, 4, 30), PaidDate = new DateTime(2026, 4, 10),
            Currency = "USD", Unlocked = false
        });

    private static DateTimeOffset At(int month, int day) => new(new DateTime(2026, month, day), TimeSpan.Zero);

    [Fact]
    public void FormError_WithTheNextPeriodAlsoLocked_PointsPastBoth()
    {
        FileQ1();
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-002", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 4, 1),
            PeriodEnd = new DateTime(2026, 6, 30), DueDate = new DateTime(2026, 7, 31), Currency = "USD", Unlocked = false
        });

        var message = FiledPeriodText.FormError(Company, At(2, 1));

        Assert.Contains("Q1 2026 is filed", message);
        Assert.Contains(DateFormatService.Format(new DateTime(2026, 6, 30)), message);
        Assert.DoesNotContain(DateFormatService.Format(new DateTime(2026, 3, 31)), message);
    }

    [Fact]
    public async Task SaleForm_DateInFiledPeriod_ShowsLabelAndBlocksSave()
    {
        FileQ1();
        Company.Settings.Localization.Currency = "USD";
        var vm = new RevenueModalsViewModel();
        vm.OpenAddModal();

        vm.ModalDate = At(2, 1);
        Assert.Contains("Q1 2026 is filed", vm.ModalDateError);
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Empty(Company.Revenues);

        vm.ModalDate = At(4, 1);
        Assert.Null(vm.ModalDateError);
    }

    [Fact]
    public void ExpenseForm_OpensWithLockedDefaultDate_ShowsLabel()
    {
        FileQ1();
        var vm = new ExpenseModalsViewModel();
        vm.ModalDate = At(2, 10);
        vm.OpenAddModal();
        Assert.Null(vm.ModalDateError);

        vm.ModalDate = At(3, 31);

        Assert.Contains("Q1 2026 is filed", vm.ModalDateError);
    }

    [Fact]
    public void ReturnForm_LockedDate_CannotRecord()
    {
        FileQ1();
        Company.Settings.Localization.Currency = "USD";
        var sale = new Revenue
        {
            Id = "REV-1", Date = new DateTime(2026, 1, 10), OriginalCurrency = "USD", Amount = 50m, Total = 50m, TotalUSD = 50m,
            PaymentStatus = RevenuePaymentStatus.Paid,
            LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 50m }]
        };
        Company.Revenues.Add(sale);
        var vm = new ReturnsModalsViewModel();
        vm.OpenRecordReturnModal(sale, ["Defective"]);
        vm.SelectedRecordReturnReason = "Defective";

        vm.RecordReturnDate = At(2, 1);
        Assert.Contains("Q1 2026 is filed", vm.RecordReturnDateError);
        Assert.False(vm.CanRecordReturn);
        vm.RecordReturnCommand.Execute(null);
        Assert.Empty(Company.Returns);

        vm.RecordReturnDate = At(4, 1);
        Assert.Null(vm.RecordReturnDateError);
        Assert.True(vm.CanRecordReturn);
    }

    private ArgoBooks.Core.Models.Transactions.Invoice AddInvoice()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme", Email = "a@example.com" });
        var invoice = new ArgoBooks.Core.Models.Transactions.Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1", Status = InvoiceStatus.Sent,
            IssueDate = new DateTime(2026, 1, 5), Subtotal = 100m, Total = 100m, Balance = 100m
        };
        Company.Invoices.Add(invoice);
        return invoice;
    }

    [Fact]
    public async Task WriteOff_LockedDate_CannotConfirm()
    {
        FileQ1();
        AddInvoice();
        var vm = new InvoiceModalsViewModel();
        vm.OpenWriteOffModal(new InvoiceDisplayItem { Id = "INV-1" }, null);

        vm.WriteOffDate = At(2, 1);
        Assert.Contains("Q1 2026 is filed", vm.WriteOffDateError);
        await vm.ConfirmWriteOffCommand.ExecuteAsync(null);
        Assert.Empty(Company.Payments);

        vm.WriteOffDate = At(4, 1);
        Assert.Null(vm.WriteOffDateError);
    }

    [Fact]
    public async Task SendInvoice_IssueDateInFiledPeriod_IsRefused_DraftIsSaved()
    {
        FileQ1();
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme", Email = "a@example.com" });
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.ModalIssueDate = At(2, 1);
        vm.ModalDueDate = At(5, 1);

        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);

        Assert.True(vm.HasSendError);
        Assert.Contains("Q1 2026 is filed", vm.SendErrorMessage);
        Assert.Empty(Company.Revenues);
        Assert.Empty(Company.Invoices);

        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        Assert.Equal(InvoiceStatus.Draft, Assert.Single(Company.Invoices).Status);
    }

    [Fact]
    public void InvoiceIssueDate_InFiledPeriod_ShowsLabelBeforeSend()
    {
        FileQ1();
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();

        vm.ModalIssueDate = At(2, 1);
        Assert.Contains("Q1 2026 is filed", vm.ModalIssueDateError);
        Assert.Contains("save it as a draft", vm.ModalIssueDateError);

        vm.ModalIssueDate = At(4, 1);
        Assert.Null(vm.ModalIssueDateError);
    }

    [Fact]
    public void EditForm_OpensWithFiledDate_ShowsLabel()
    {
        FileQ1();
        Company.Settings.Localization.Currency = "USD";
        Company.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = new DateTime(2026, 2, 1), OriginalCurrency = "USD", Amount = 50m, Subtotal = 50m, Total = 50m, TotalUSD = 50m,
            LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 50m }]
        });
        var vm = new RevenueModalsViewModel();
        vm.OpenEditModal(new RevenueDisplayItem { Id = "REV-1" });

        Assert.Contains("Q1 2026 is filed", vm.ModalDateError);
    }

    [Fact]
    public async Task ReceiptDate_InFiledPeriod_ShowsLabelAndBlocksCreate()
    {
        FileQ1();
        var vm = new ReceiptsModalsViewModel();

        vm.ExtractedDate = At(2, 1);
        Assert.Contains("Q1 2026 is filed", vm.ExtractedDateError);
        vm.ExtractedTotal = "20";
        await vm.CreateTransactionCommand.ExecuteAsync(null);
        Assert.Empty(Company.Expenses);
        Assert.Empty(Company.Revenues);

        vm.ExtractedDate = At(4, 1);
        Assert.Null(vm.ExtractedDateError);
    }

    [Fact]
    public void PayDate_InFiledPeriod_BlocksNext()
    {
        FileQ1();
        Company.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Dana Smith", Province = "AB", PayType = PayType.Salary, PayRate = 52000m,
            PayFrequency = PayFrequency.Biweekly
        });
        var vm = new PayRunModalsViewModel();
        vm.OpenRunModal();

        vm.PayDate = At(2, 1);
        Assert.Contains("Q1 2026 is filed", vm.PayDateError);
        vm.NextCommand.Execute(null);
        Assert.Equal(1, vm.Step);

        vm.PayDate = At(4, 1);
        Assert.Null(vm.PayDateError);
    }

    [Fact]
    public void LoanInterestEntry_InFiledPeriod_ShowsError()
    {
        FileQ1();
        Company.Settings.Localization.Currency = "USD";
        var loan = new Loan { Id = "LOAN-00001", Name = "Truck loan", Currency = "USD" };
        Company.Loans.Add(loan);
        Company.LoanEntries.Add(new LoanEntry
        {
            Id = "LNE-00001", LoanId = loan.Id, Kind = LoanEntryKind.Borrowed, Amount = 12000m, Date = new DateTime(2025, 12, 1)
        });
        var vm = new LoanModalsViewModel();
        vm.OpenRecordPayment(loan);
        vm.EntryAmountText = "500";
        vm.EntryInterestText = "40";

        vm.EntryDate = At(2, 1);
        Assert.Contains("Q1 2026 is filed", vm.EntryDateError);
        vm.SaveEntry();
        Assert.Single(Company.LoanEntries);

        vm.EntryInterestText = "0";
        Assert.Null(vm.EntryDateError);

        vm.EntryInterestText = "40";
        vm.EntryDate = At(4, 1);
        Assert.Null(vm.EntryDateError);
    }

    [Fact]
    public void RecurringStart_PickedInFiledPeriod_ShowsLabelBeforeSave()
    {
        FileQ1();
        Company.Settings.Localization.Currency = "USD";
        Company.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Landlord" });
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowNew(CategoryType.Expense);
        Assert.Equal(string.Empty, vm.ErrorMessage);

        vm.StartDate = At(3, 15);
        Assert.Contains("Q1 2026 is filed", vm.ErrorMessage);

        vm.StartDate = At(5, 15);
        Assert.Equal(string.Empty, vm.ErrorMessage);
    }

    [Fact]
    public async Task RecurringStart_WithCatchUpInFiledPeriod_IsRefused()
    {
        FileQ1();
        Company.Settings.Localization.Currency = "USD";
        Company.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Landlord" });
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowNew(CategoryType.Expense);
        vm.Amount = "2000";
        vm.SelectedCounterparty = vm.CounterpartyOptions.Single();
        vm.StartDate = At(3, 15);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Contains("Q1 2026 is filed", vm.ErrorMessage);
        Assert.Empty(Company.RecurringTransactions);
        Assert.Empty(Company.Expenses);
    }

    [Fact]
    public async Task BulkCreate_LeavesLockedReceiptsInTheList()
    {
        FileQ1();
        var vm = new ReceiptsModalsViewModel();
        BulkScanItem Item(string name, DateTime date) => new()
        {
            FileName = name, ScanFileName = name, Status = BulkScanStatus.Succeeded, IsApproved = true,
            ScanResult = new ReceiptScanResult { TotalAmount = 20m, Subtotal = 20m, TransactionDate = date, SupplierName = "Shop" }
        };
        var locked = Item("feb.jpg", new DateTime(2026, 2, 1));
        var open = Item("apr.jpg", new DateTime(2026, 4, 1));
        vm.BulkItems.Add(locked);
        vm.BulkItems.Add(open);

        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal(new DateTime(2026, 4, 1), expense.Date);
        Assert.Same(locked, Assert.Single(vm.BulkItems));
        Assert.True(vm.IsBulkReviewOpen || vm.BulkItems.Count == 1);
    }

    [Fact]
    public async Task RecurringEdit_WithFiledDatesAlreadyGenerated_Saves()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Landlord" });
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-002", Frequency = SalesTaxFrequency.Monthly, PeriodStart = new DateTime(2026, 2, 1),
            PeriodEnd = new DateTime(2026, 2, 28), DueDate = new DateTime(2026, 3, 31), PaidDate = new DateTime(2026, 3, 10),
            Currency = "USD", Unlocked = false
        });
        var schedule = new RecurringTransaction
        {
            Id = "REC-1", Type = CategoryType.Expense, Frequency = Frequency.Monthly,
            StartDate = new DateTime(2026, 2, 1), NextDate = new DateTime(2026, 2, 1),
            ExpenseTemplate = new Expense { Description = "Rent", Amount = 2000m, Total = 2000m, OriginalCurrency = "USD", SupplierId = "SUP-001" }
        };
        Company.RecurringTransactions.Add(schedule);
        Company.Expenses.Add(new Expense
        {
            Id = "EXP-1", Date = new DateTime(2026, 2, 1), OccurrenceDate = new DateTime(2026, 2, 1), RecurringScheduleId = "REC-1",
            Amount = 2000m, Total = 2000m, OriginalCurrency = "USD"
        });
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.Amount = "2100";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.DoesNotContain("is filed", vm.ErrorMessage);
        Assert.False(vm.IsOpen);
    }
}
