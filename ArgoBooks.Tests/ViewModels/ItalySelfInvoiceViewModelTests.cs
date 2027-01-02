using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.EInvoicing.Italian;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ItalySelfInvoiceViewModelTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly bool _pec = EInvoicingRelease.ItalyPec;
    private int _saves;
    private bool _unsaved;

    public ItalySelfInvoiceViewModelTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Italy, true);
        EInvoicingRelease.ItalyPec = false;
        EInvoiceModules.Override(EInvoiceCountry.Italy, ItalyTestData.Module());
    }

    public void Dispose()
    {
        EInvoicingRelease.ItalyPec = _pec;
        EInvoiceModules.Override(EInvoiceCountry.Italy, null);
        _scope.Dispose();
    }

    private static (CompanyData Data, Expense Purchase) Purchase(string supplierCountry = "France")
    {
        var (data, _) = ItalyTestData.Company();
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = "Cloudy SAS", TaxNumber = supplierCountry == "France" ? "FR40303265045" : string.Empty,
            Address = new Address { Street = "1 rue de Rivoli", City = "Paris", ZipCode = "75001", Country = supplierCountry }
        });
        var purchase = new Expense
        {
            Id = "EXP-1", SupplierId = "SUP-1", Date = new DateTime(2027, 3, 3), ReferenceNumber = "F-2027-118", OriginalCurrency = "EUR",
            TaxCodeId = "IT:reverse-charge-purchase", Amount = 100m, Total = 100m,
            LineItems = [new LineItem { Description = "Hosting marzo", Quantity = 1, UnitPrice = 100m }]
        };
        data.Expenses.Add(purchase);
        return (data, purchase);
    }

    private ItalySelfInvoiceViewModel Card(CompanyData data, Expense? saved, Expense form)
    {
        var card = new ItalySelfInvoiceViewModel(() => data, () => saved, () => form, () => _unsaved)
        {
            Rules = ItalyTestData.Rules,
            Save = () => { _saves++; return Task.CompletedTask; },
            RunOutbox = () => Task.CompletedTask,
            Now = () => new DateTime(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc)
        };
        card.Refresh();
        return card;
    }

    [Fact]
    public async Task Issue_SendsTheSelfInvoiceAndShowsWhereItStands()
    {
        var (data, purchase) = Purchase();
        var card = Card(data, purchase, purchase);
        Assert.True(card.IsShown);
        Assert.True(card.CanIssue);
        Assert.Equal("TD17", card.SelectedType!.Value);
        Assert.Contains("15", card.Intro);

        await card.IssueCommand.ExecuteAsync(null);

        Assert.Equal("AF/2027/0001", purchase.SelfInvoice!.Number);
        Assert.Equal(1, _saves);
        Assert.False(card.CanIssue);
        Assert.True(card.CanSaveFile);
        Assert.True(card.CanMarkSent);
        Assert.Contains("AF/2027/0001", card.Status);

        await card.MarkSentCommand.ExecuteAsync(null);

        Assert.NotEqual(EInvoiceStatus.Exported, purchase.SelfInvoice.Record!.Status);
        Assert.False(card.CanMarkSent);
    }

    [Fact]
    public async Task Issue_WaitsForUnsavedChangesToBeSaved()
    {
        var (data, purchase) = Purchase();
        var card = Card(data, purchase, purchase);
        _unsaved = true;

        await card.IssueCommand.ExecuteAsync(null);

        Assert.Null(purchase.SelfInvoice);
        Assert.NotNull(card.SaveFirst);
    }

    [Fact]
    public void Card_AsksToSaveANewExpenseFirst()
    {
        var (data, purchase) = Purchase();

        var card = Card(data, null, purchase);

        Assert.True(card.IsShown);
        Assert.False(card.CanIssue);
        Assert.NotNull(card.SaveFirst);
    }

    [Fact]
    public void Card_IsHiddenForAnItalianSupplierAndOutsideItaly()
    {
        var (data, purchase) = Purchase("Italy");
        Assert.False(Card(data, purchase, purchase).IsShown);

        var canada = new CompanyData();
        canada.Settings.Company.Country = "Canada";
        canada.Suppliers.Add(new Supplier { Id = "SUP-1", Name = "Cloudy SAS", Address = new Address { Country = "France" } });
        var expense = new Expense { Id = "EXP-1", SupplierId = "SUP-1", Date = new DateTime(2027, 3, 3) };
        Assert.False(Card(canada, expense, expense).IsShown);
    }
}
