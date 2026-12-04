using System.Reflection;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// A quote names its customer and the products on its lines, and turns into an invoice for them, so
/// neither can be deleted while a quote still uses it.
/// </summary>
public class QuoteReferenceDeleteTests : ModalViewModelTestBase
{
    [Fact]
    public void DeletingACustomerWithAQuote_IsRefused()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        Company.Quotes.Add(new Quote { Id = "QUO-1", CustomerId = "CUS-1" });

        AnswerEachDialogWithPrimary(() =>
            new CustomerModalsViewModel().OpenDeleteConfirm(new CustomerDisplayItem { Id = "CUS-1", Name = "Acme" }));

        Assert.Single(Company.Customers);
    }

    [Fact]
    public void DeletingAProductOnAQuote_IsRefused()
    {
        Company.Products.Add(new Product { Id = "PRD-1", Name = "Chair" });
        Company.Quotes.Add(new Quote
        {
            Id = "QUO-1",
            CustomerId = "CUS-1",
            LineItems = [new LineItem { ProductId = "PRD-1", Description = "Chair", Quantity = 1, UnitPrice = 50m }]
        });

        AnswerEachDialogWithPrimary(() =>
            new ProductModalsViewModel().OpenDeleteConfirm(new ProductDisplayItem { Id = "PRD-1", Name = "Chair" }));

        Assert.Single(Company.Products);
    }

    [Fact]
    public void DeletingACustomerWithNothingOnFile_GoesAhead()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });

        AnswerEachDialogWithPrimary(() =>
            new CustomerModalsViewModel().OpenDeleteConfirm(new CustomerDisplayItem { Id = "CUS-1", Name = "Acme" }));

        Assert.Empty(Company.Customers);
    }

    /// <summary>Starts a delete and answers each dialog it shows with the primary button.</summary>
    private static void AnswerEachDialogWithPrimary(Action startDelete)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        // With no context, the delete's await resumes inline as soon as the dialog is answered.
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            startDelete();
            for (var answered = 0; answered < 3 && dialog.IsOpen; answered++)
                dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }

    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;
}
