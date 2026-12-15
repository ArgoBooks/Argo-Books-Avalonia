using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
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
}
