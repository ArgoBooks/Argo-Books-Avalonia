using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.German;

/// <summary>The "Save as e-invoice" window for a German invoice saved as ZUGFeRD.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public class GermanWindowTests
{
    private int _saves;

    private GermanEInvoiceModalViewModel Window(GermanTestData test)
    {
        EInvoicingKit.Issue(test.Data, test.Invoice);
        var vm = new GermanEInvoiceModalViewModel(() => test.Data, () =>
        {
            _saves++;
            return Task.CompletedTask;
        });
        vm.Open(test.Invoice);
        return vm;
    }

    private static GermanFormatOption Option(GermanEInvoiceModalViewModel vm, GermanEInvoiceFormat format) =>
        vm.Formats.Single(f => f.Format == format);

    [Fact]
    public void TheWindowShowsTheSavedFileAndWhatWasChecked()
    {
        using var scope = new EInvoicingScope();
        using var test = new GermanTestData();

        var vm = Window(test);

        Assert.True(vm.IsOpen);
        Assert.Equal([GermanEInvoiceFormat.Zugferd, GermanEInvoiceFormat.XRechnungUbl, GermanEInvoiceFormat.XRechnungCii, GermanEInvoiceFormat.PdfOnly],
            vm.Formats.Select(f => f.Format));
        Assert.Equal(GermanEInvoiceFormat.Zugferd, Assert.Single(vm.Formats, f => f.IsSelected).Format);
        Assert.Equal(GermanEInvoiceFormat.Zugferd, Assert.Single(vm.Formats, f => f.IsDefault).Format);
        Assert.Equal(GermanEInvoiceFormat.PdfOnly, Assert.Single(vm.Formats, f => f.IsNotEInvoice).Format);
        Assert.StartsWith("Allowed for this customer until ", Option(vm, GermanEInvoiceFormat.PdfOnly).Description);

        Assert.True(vm.IsSaved);
        Assert.True(vm.CanChangeFormat);
        Assert.Equal("Saved as ZUGFeRD", vm.SavedTitle);
        Assert.Equal($"{test.Invoice.EInvoice!.FileName}, in {test.Folder}", vm.SavedFile);
        Assert.StartsWith("Nordwind - ", vm.SavedFile);
        Assert.Equal("EN 16931", vm.ProfileText);
        Assert.Equal("factur-x.xml", vm.DataText);
        Assert.EndsWith(" KB", vm.SizeText);
        Assert.Equal("EN 16931 business rules: no errors", vm.Checks[0]);
        Assert.Contains("Seller: USt-IdNr DE123456789", vm.Checks);
        Assert.Contains("Bank details: IBAN DE89 3704 0044 0532 0130 00", vm.Checks);
        Assert.StartsWith("In a ZUGFeRD file the XML is the invoice", vm.InfoText);
    }

    [Fact]
    public async Task ChoosingXRechnung_MakesTheXmlAndKeepsTheChoice()
    {
        using var scope = new EInvoicingScope();
        using var test = new GermanTestData();
        var vm = Window(test);

        await vm.ChooseCommand.ExecuteAsync(Option(vm, GermanEInvoiceFormat.XRechnungUbl));

        Assert.Equal(string.Empty, vm.ProblemsText);
        Assert.Equal(GermanEInvoiceFormat.XRechnungUbl, Assert.Single(vm.Formats, f => f.IsSelected).Format);
        Assert.Equal("Saved as XRechnung (UBL)", vm.SavedTitle);
        Assert.Equal("XRechnung 3.0", vm.ProfileText);
        Assert.Equal("UBL 2.1", vm.DataText);
        Assert.Equal("XRechnung 3.0 rules: no errors", vm.Checks[0]);
        Assert.Contains("Buyer reference (BT-10): 04011000-12345-34", vm.Checks);
        Assert.EndsWith(" - Kunde.xml", test.Invoice.EInvoice!.FileName);
        Assert.Equal([test.Invoice.EInvoice.FileName], Directory.GetFiles(test.Folder).Select(Path.GetFileName));
        Assert.Equal(GermanEInvoiceFormat.XRechnungUbl, test.Data.Customers[0].EInvoicing!.GermanFormat);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public async Task AFormatThatFailsItsRules_IsNotChosen_AndSaysWhy()
    {
        using var scope = new EInvoicingScope();
        using var test = new GermanTestData();
        var vm = Window(test);
        test.Data.Customers[0].Email = string.Empty;

        await vm.ChooseCommand.ExecuteAsync(Option(vm, GermanEInvoiceFormat.XRechnungCii));

        Assert.StartsWith("XRechnung (CII) can't be made yet:\n\u2022 ", vm.ProblemsText);
        Assert.Equal(GermanEInvoiceFormat.Zugferd, Assert.Single(vm.Formats, f => f.IsSelected).Format);
        Assert.Equal(EInvoiceFormat.Zugferd, test.Invoice.EInvoice!.Format);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public async Task OnceEmailed_TheFormatStays()
    {
        using var scope = new EInvoicingScope();
        using var test = new GermanTestData();
        EInvoicingKit.Issue(test.Data, test.Invoice);
        GermanEInvoices.MarkEmailed(test.Data, test.Invoice);
        var vm = new GermanEInvoiceModalViewModel(() => test.Data, () => Task.CompletedTask);
        vm.Open(test.Invoice);

        Assert.False(vm.CanChangeFormat);
        Assert.Equal(GermanEInvoices.AlreadyEmailedText, vm.FormatNote);

        await vm.ChooseCommand.ExecuteAsync(Option(vm, GermanEInvoiceFormat.PdfOnly));

        Assert.Equal(GermanEInvoices.AlreadyEmailedText, vm.ProblemsText);
        Assert.Equal(EInvoiceFormat.Zugferd, test.Invoice.EInvoice!.Format);
    }

    [Fact]
    public async Task PdfOnly_HasNoSavedFileOrChecks()
    {
        using var scope = new EInvoicingScope();
        using var test = new GermanTestData();
        var vm = Window(test);

        await vm.ChooseCommand.ExecuteAsync(Option(vm, GermanEInvoiceFormat.PdfOnly));

        Assert.False(vm.IsSaved);
        Assert.Empty(vm.Checks);
        Assert.Empty(Directory.GetFiles(test.Folder));
        Assert.StartsWith("PDF only isn't an e-invoice", vm.InfoText);
    }
}
