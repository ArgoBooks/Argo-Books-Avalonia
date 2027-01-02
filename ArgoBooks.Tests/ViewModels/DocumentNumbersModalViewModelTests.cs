using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.ViewModels;
using Xunit;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Opening, saving, closing and undoing the Document numbers window, on the sample shop after its December invoices.</summary>
public class DocumentNumbersModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime Today = new(2027, 1, 15);

    public DocumentNumbersModalViewModelTests()
    {
        Company.Settings.Company.Country = "India";
        for (var n = 398; n <= 461; n++)
        {
            var printed = DocumentNumbering.Format("INV/{FY}/{0000}", 2026, n);
            Company.Invoices.Add(new Invoice
            {
                Id = printed,
                InvoiceNumber = printed,
                IssueDate = new DateTime(2026, 12, 20),
                Status = InvoiceStatus.Sent,
                Series = new SeriesNumber { Kind = DocumentKind.TaxInvoice, Year = 2026, Number = n }
            });
        }
    }

    private static DocumentNumbersModalViewModel Window() => new(() => Today);

    private string NextInvoice => new DocumentNumbering(Company).Peek(DocumentKind.TaxInvoice, Today);

    [Fact]
    public void Opening_ShowsTheCompanysSeries()
    {
        var window = Window();

        window.Open();

        Assert.True(window.IsOpen);
        Assert.Equal("INV/26-27/0462", window.Editor!.Rows[0].NextNumber);
    }

    [Fact]
    public void Saving_ChangesTheNumbersAndCloses()
    {
        var window = Window();
        var saved = false;
        window.Open(() => saved = true);
        window.Editor!.Rows[0].NextText = "500";

        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.True(saved);
        Assert.Equal("INV/26-27/0500", NextInvoice);
        Assert.True(Company.ChangesMade);
    }

    [Fact]
    public void UndoAndRedo_TakeTheChangeBackAndMakeItAgain()
    {
        var window = Window();
        window.Open();
        window.Editor!.Rows[0].Pattern = "DH/{FY}/{0000}";
        window.SaveCommand.Execute(null);

        Undo();
        Assert.Equal("INV/26-27/0462", NextInvoice);

        Redo();
        Assert.Equal("DH/26-27/0462", NextInvoice);
    }

    [Fact]
    public void SavingWithAProblem_KeepsTheWindowOpen()
    {
        var window = Window();
        window.Open();
        window.Editor!.Rows[0].Pattern = "INVOICE/{FY}/{0000}";

        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal("INV/26-27/0462", NextInvoice);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void SavingWithNothingChanged_ClosesWithoutAnUndoStep()
    {
        var window = Window();
        window.Open();

        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void Cancelling_LeavesTheNumbersAlone()
    {
        var window = Window();
        window.Open();
        window.Editor!.Rows[0].Pattern = "DH/{FY}/{0000}";

        window.CloseCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal("INV/26-27/0462", NextInvoice);
    }

    [Fact]
    public void TheInvoicesPage_OffersTheWindowToAnIndianCompanyOnly()
    {
        var page = new InvoicesPageViewModel();
        Assert.True(page.UsesDocumentSeries);
        page.Cleanup();

        Company.Settings.Company.Country = "Canada";
        page = new InvoicesPageViewModel();
        Assert.False(page.UsesDocumentSeries);
        page.Cleanup();
    }
}
