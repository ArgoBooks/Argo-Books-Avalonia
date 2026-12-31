using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>S11: sharing INV/26-27/0438 with Café Mocha saves its PDF, then opens WhatsApp with the message, and sends nothing itself.</summary>
public class ShareOnWhatsAppViewModelTests : ModalViewModelTestBase
{
    private const string PortalLink = "https://argorobots.com/invoice/9c4e7a1b2d3f6a8e0b5c7d9f1a2e4b6c8d0f2a4c6e8b1d3f";

    private const string SampleMessage =
        "Hello Café Mocha Hospitality LLP,\nInvoice INV/26-27/0438 for ₹42,480.00 is due on 05-01-2027.\n"
        + $"Pay by UPI to deshmukhhome@hdfcbank or online here:\n{PortalLink}\n\nThank you,\nDeshmukh Home Furnishings";

    private readonly CompanyData _books = Books();
    private readonly List<string> _steps = [];

    private ShareOnWhatsAppViewModel Window(string phone = "+91 98220 45123")
    {
        var invoice = CafeMocha(_books);
        invoice.PortalUrl = PortalLink;
        _books.Invoices.Add(invoice);
        _books.GetCustomer(Cafe)!.Phone = phone;
        var vm = new ShareOnWhatsAppViewModel(() => _books,
            (saved, _) =>
            {
                _steps.Add("pdf " + saved.Id);
                return Task.FromResult<string?>(@"C:\Users\me\Downloads\INV-26-27-0438.pdf");
            },
            link =>
            {
                _steps.Add(link);
                return true;
            });
        vm.Open(invoice.Id);
        return vm;
    }

    [Fact]
    public void TheWindowOpensWithTheCustomersNumberAndTheMessage()
    {
        var vm = Window();

        Assert.True(vm.IsOpen);
        Assert.Equal("+91 98220 45123", vm.Number);
        Assert.Equal(SampleMessage, vm.Message);
    }

    [Fact]
    public async Task ThePdfIsSavedBeforeWhatsAppOpensWithTheMessage()
    {
        var vm = Window();

        await vm.ShareCommand.ExecuteAsync(null);

        Assert.Equal(["pdf INV/26-27/0438", "https://wa.me/919822045123?text=" + Uri.EscapeDataString(SampleMessage)], _steps);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public async Task TheOwnersChangesToTheMessageAreWhatWhatsAppGets()
    {
        var vm = Window();
        vm.Message = "Hello,\r\nyour invoice is attached.";

        await vm.ShareCommand.ExecuteAsync(null);

        Assert.Equal("https://wa.me/919822045123?text=Hello%2C%0Ayour%20invoice%20is%20attached.", _steps[1]);
    }

    [Fact]
    public async Task ANumberTypedForACustomerWithoutOneIsSavedToThem()
    {
        var vm = Window(phone: "");
        Assert.Equal("", vm.Number);
        vm.Number = "98220 45123";

        await vm.ShareCommand.ExecuteAsync(null);

        Assert.Equal("+91 98220 45123", _books.GetCustomer(Cafe)!.Phone);
    }

    [Fact]
    public async Task ACustomersOwnNumberIsLeftAlone()
    {
        var vm = Window(phone: "020 2565 1234");
        vm.Number = "98220 45123";

        await vm.ShareCommand.ExecuteAsync(null);

        Assert.Equal("020 2565 1234", _books.GetCustomer(Cafe)!.Phone);
    }

    [Fact]
    public async Task ANumberThatCannotBeDialledStopsTheShare()
    {
        var vm = Window();
        vm.Number = "45123";

        await vm.ShareCommand.ExecuteAsync(null);

        Assert.NotEmpty(vm.NumberError);
        Assert.Empty(_steps);
        Assert.True(vm.IsOpen);
    }

    [Fact]
    public async Task WithNoNumberWhatsAppAsksWhichChat()
    {
        var vm = Window(phone: "");

        await vm.ShareCommand.ExecuteAsync(null);

        Assert.StartsWith("https://wa.me/?text=Hello%20Caf%C3%A9", _steps[1]);
    }

    [Fact]
    public async Task ACanadianCompanysCustomerIsDialledWithCanadasCode()
    {
        _books.Settings.Company.Country = "Canada";
        var vm = Window(phone: "416 555 0100");
        Assert.Equal("+1 (416) 555-0100", vm.Number);

        await vm.ShareCommand.ExecuteAsync(null);

        Assert.StartsWith("https://wa.me/14165550100?text=", _steps[1]);
    }
}
