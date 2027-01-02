using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// A dropdown can only show a value that is in its list, and one it can't show is saved as Cash,
/// so a Stripe or Square record brought in by an import has to find its own method in the list.
/// </summary>
public class PaymentMethodEditTests : ModalViewModelTestBase
{
    [Theory]
    [InlineData(PaymentMethod.Stripe)]
    [InlineData(PaymentMethod.Square)]
    public void EditingAnExpense_OffersItsOwnMethod(PaymentMethod method)
    {
        Company.Expenses.Add(new Expense { Id = "PUR-2026-00001", Date = new DateTime(2026, 3, 1), PaymentMethod = method });

        var vm = new ExpenseModalsViewModel();
        vm.OpenEditModal(new ExpenseDisplayItem { Id = "PUR-2026-00001" });

        Assert.Contains(vm.SelectedPaymentMethod, vm.PaymentMethodOptions);
    }

    [Theory]
    [InlineData(PaymentMethod.Stripe)]
    [InlineData(PaymentMethod.Square)]
    public void EditingRevenue_OffersItsOwnMethod(PaymentMethod method)
    {
        Company.Revenues.Add(new Revenue { Id = "SAL-2026-00001", Date = new DateTime(2026, 3, 1), PaymentMethod = method });

        var vm = new RevenueModalsViewModel();
        vm.OpenEditModal(new RevenueDisplayItem { Id = "SAL-2026-00001" });

        Assert.Contains(vm.SelectedPaymentMethod, vm.PaymentMethodOptions);
    }

    [Theory]
    [InlineData(PaymentMethod.Stripe)]
    [InlineData(PaymentMethod.Square)]
    [InlineData(PaymentMethod.Razorpay)]
    public void EditingAnImportedPayment_OffersItsOwnMethod(PaymentMethod method)
    {
        Company.Payments.Add(new Payment { Id = "PAY-001", Date = new DateTime(2026, 3, 1), Amount = 50m, PaymentMethod = method });

        var vm = new PaymentModalsViewModel();
        vm.OpenEditModal(new PaymentDisplayItem { Id = "PAY-001" });

        Assert.Contains(vm.ModalPaymentMethod, vm.ModalPaymentMethodOptions);
    }

    [Fact]
    public void AddingAfterEditingAStripeExpense_DoesNotOfferStripe()
    {
        Company.Expenses.Add(new Expense { Id = "PUR-2026-00001", Date = new DateTime(2026, 3, 1), PaymentMethod = PaymentMethod.Stripe });
        var vm = new ExpenseModalsViewModel();
        vm.OpenEditModal(new ExpenseDisplayItem { Id = "PUR-2026-00001" });

        vm.OpenAddModal();

        Assert.DoesNotContain("Stripe", vm.PaymentMethodOptions);
    }
}
