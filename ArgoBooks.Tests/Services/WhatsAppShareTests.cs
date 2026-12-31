using ArgoBooks.Core.Services;
using Xunit;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.Services;

/// <summary>The S11 message, number and click-to-chat link for sharing an invoice on WhatsApp, with Café Mocha's INV/26-27/0438 as the Indian example.</summary>
public class WhatsAppShareTests
{
    private const string PortalLink = "https://argorobots.com/invoice/9c4e7a1b2d3f6a8e0b5c7d9f1a2e4b6c8d0f2a4c6e8b1d3f";

    [Theory]
    [InlineData("+91 98220 45123", "919822045123")]
    [InlineData("98220 45123", "919822045123")]
    [InlineData("098220-45123", "919822045123")]
    [InlineData("(+91) 98220 45123", "919822045123")]
    [InlineData("0091 98220 45123", "919822045123")]
    [InlineData("919822045123", "919822045123")]
    [InlineData("+1 (415) 555-0100", "14155550100")]
    public void TheNumberIsTheFullInternationalNumberInDigits(string phone, string expected) =>
        Assert.Equal(expected, WhatsAppShare.ChatNumber(phone, "India"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("call the office")]
    public void ANumberTooShortToDialIsNone(string? phone) => Assert.Null(WhatsAppShare.ChatNumber(phone, "India"));

    [Theory]
    [InlineData("9822045123", "+91 98220 45123")]
    [InlineData("+91 98220 45123", "+91 98220 45123")]
    [InlineData("+1 (415) 555-0100", "+1 (415) 555-0100")]
    [InlineData("", "")]
    public void TheWindowShowsAnIndianMobileWithItsCountryCode(string phone, string expected) =>
        Assert.Equal(expected, WhatsAppShare.DisplayNumber(phone, "India"));

    [Theory]
    [InlineData("United Kingdom", "07911 123456", "447911123456", "+44 7911 123456")]
    [InlineData("United Kingdom", "+44 7911 123456", "447911123456", "+44 7911 123456")]
    [InlineData("Canada", "416-555-0100", "14165550100", "+1 (416) 555-0100")]
    [InlineData("Canada", "1 416 555 0100", "14165550100", "+1 (416) 555-0100")]
    [InlineData("Germany", "0170 1234567", "491701234567", "0170 1234567")]
    [InlineData("Italy", "06 1234 5678", "390612345678", "+39 061 234 5678")]
    [InlineData("Italy", "333 123 4567", "393331234567", "+39 333 123 4567")]
    [InlineData("Ivory Coast", "07 12 34 5678", "2250712345678", "+225 07 12 34 5678")]
    [InlineData("Jamaica", "876-555-1234", "18765551234", "876-555-1234")]
    [InlineData("Canada", "011 44 7911 123456", "447911123456", "011 44 7911 123456")]
    public void ANumberWithoutACountryCodeTakesTheCompanysOwn(string country, string phone, string chat, string shown)
    {
        Assert.Equal(chat, WhatsAppShare.ChatNumber(phone, country));
        Assert.Equal(shown, WhatsAppShare.DisplayNumber(phone, country));
    }

    [Fact]
    public void ANumberUnderPlusOneWithoutItsAreaCodeIsNone() => Assert.Null(WhatsAppShare.ChatNumber("555-1234", "Jamaica"));

    [Fact]
    public void WithNoCountryANumberNeedsItsCountryCode()
    {
        Assert.Equal("447911123456", WhatsAppShare.ChatNumber("447911123456", null));
        Assert.Null(WhatsAppShare.ChatNumber("07911 123456", null));
    }

    [Fact]
    public void TheLinkIsWhatsAppsClickToChatLinkWithTheMessageEncoded() =>
        Assert.Equal("https://wa.me/919822045123?text=Hello%20Caf%C3%A9%2C%0AInvoice%20INV%2F26-27%2F0438",
            WhatsAppShare.ChatLink("919822045123", "Hello Café,\nInvoice INV/26-27/0438"));

    [Fact]
    public void WithNoNumberTheLinkLetsTheOwnerPickTheChat() =>
        Assert.Equal("https://wa.me/?text=Thank%20you", WhatsAppShare.ChatLink(null, "Thank you"));

    [Fact]
    public void TheMessageIsTheDesignsForCafeMocha()
    {
        var data = Books();
        var invoice = CafeMocha(data);
        invoice.PortalUrl = PortalLink;

        Assert.Equal(
            "Hello Café Mocha Hospitality LLP,\nInvoice INV/26-27/0438 for ₹42,480.00 is due on 05-01-2027.\n"
            + $"Pay by UPI to deshmukhhome@hdfcbank or online here:\n{PortalLink}\n\nThank you,\nDeshmukh Home Furnishings",
            WhatsAppShare.Message(data, invoice));
    }

    [Fact]
    public void AnInvoiceNotOnThePortalOffersOnlyUpi()
    {
        var data = Books();

        Assert.Equal(
            "Hello Café Mocha Hospitality LLP,\nInvoice INV/26-27/0438 for ₹42,480.00 is due on 05-01-2027.\n"
            + "Pay by UPI to deshmukhhome@hdfcbank.\n\nThank you,\nDeshmukh Home Furnishings",
            WhatsAppShare.Message(data, CafeMocha(data)));
    }

    [Fact]
    public void ACompanyWithNoUpiIdOffersOnlyThePortal()
    {
        var data = Books();
        data.Settings.Company.India!.UpiId = null;
        var invoice = RaviMenon(data);
        invoice.PortalUrl = PortalLink;

        Assert.Equal(
            "Hello Ravi Menon,\nInvoice INV/26-27/0451 for ₹1,41,600.00 is due on 05-01-2027.\n"
            + $"Pay online here:\n{PortalLink}\n\nThank you,\nDeshmukh Home Furnishings",
            WhatsAppShare.Message(data, invoice));
    }

    [Fact]
    public void WithNoWayToPayTheLineIsLeftOut()
    {
        var data = Books();
        data.Settings.Company.India!.UpiId = null;

        Assert.Equal(
            "Hello Café Mocha Hospitality LLP,\nInvoice INV/26-27/0438 for ₹42,480.00 is due on 05-01-2027.\n\nThank you,\nDeshmukh Home Furnishings",
            WhatsAppShare.Message(data, CafeMocha(data)));
    }

    [Fact]
    public void TheOwnersOwnMessageTakesTheEmailPlaceholders()
    {
        var data = Books();
        data.Settings.WhatsAppMessage = "{CompanyName}: {InvoiceId} of {IssueDate}, {Total}, {Balance} left. UPI {UpiId} {PaymentLink}";
        var invoice = CafeMocha(data);
        invoice.Balance = 20_000m;

        Assert.Equal("Deshmukh Home Furnishings: INV/26-27/0438 of 21-12-2026, ₹42,480.00, ₹20,000.00 left. UPI deshmukhhome@hdfcbank",
            WhatsAppShare.Message(data, invoice));
    }
}
