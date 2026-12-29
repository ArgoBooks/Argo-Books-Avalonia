using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.India;

/// <summary>Sharing an invoice through WhatsApp's click-to-chat link (https://faq.whatsapp.com/5913398998672934/), which the owner sends from WhatsApp.</summary>
public static partial class WhatsAppShare
{
    /// <summary>India's calling code, which a 10-digit mobile number is given.</summary>
    public const string IndiaCode = "91";

    public const string DefaultMessage =
        "Hello {CustomerName},\nInvoice {InvoiceNumber} for {Total} is due on {DueDate}.\n{HowToPay}\n\nThank you,\n{CompanyName}";

    /// <summary>What a message can say, as the owner types it in Settings.</summary>
    public static readonly string[] Placeholders =
        ["{CustomerName}", "{InvoiceNumber}", "{InvoiceId}", "{CompanyName}", "{IssueDate}", "{DueDate}", "{Total}", "{Balance}", "{UpiId}", "{PaymentLink}", "{HowToPay}"];

    /// <summary>The full international number in digits, as WhatsApp's link wants it, with India's code for a number given without one; null when it can't be dialled.</summary>
    public static string? ChatNumber(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
            return null;
        var trimmed = phone.Trim();
        var international = trimmed.TrimStart('(').StartsWith('+');
        var digits = string.Concat(trimmed.Where(char.IsAsciiDigit));
        if (!international && digits.StartsWith("00", StringComparison.Ordinal))
        {
            digits = digits[2..];
            international = true;
        }
        if (!international && digits.TrimStart('0') is { Length: 10 } national)
            digits = IndiaCode + national;
        return digits.Length is >= 8 and <= 15 ? digits : null;
    }

    /// <summary>The number as the share window shows it: an Indian mobile as "+91 98220 45123", any other as it was typed.</summary>
    public static string DisplayNumber(string? phone) =>
        ChatNumber(phone) is { Length: 12 } digits && digits.StartsWith(IndiaCode, StringComparison.Ordinal)
            ? $"+{IndiaCode} {digits[2..7]} {digits[7..]}"
            : phone?.Trim() ?? string.Empty;

    /// <summary>WhatsApp's click-to-chat link with the message filled in; with no number WhatsApp asks which chat to send it to.</summary>
    public static string ChatLink(string? chatNumber, string message) =>
        $"https://wa.me/{chatNumber}?text={Uri.EscapeDataString(message.Replace("\r\n", "\n"))}";

    /// <summary>The company's message for the invoice, or Argo Books' wording when the company has none of its own.</summary>
    public static string Message(CompanyData data, Invoice invoice) =>
        Fill(string.IsNullOrWhiteSpace(data.Settings.WhatsAppMessage) ? DefaultMessage : data.Settings.WhatsAppMessage, data, invoice);

    /// <summary>The message with each placeholder filled in from the invoice; a line left empty by a missing way to pay is dropped.</summary>
    public static string Fill(string template, CompanyData data, Invoice invoice)
    {
        var currency = invoice.OriginalCurrency;
        // The UPI ID only takes rupees, so an invoice in another currency is paid online or by bank.
        var upiId = MoneyFormat.IsRupees(currency) && data.Settings.Company.India?.UpiId is { } id && !string.IsNullOrWhiteSpace(id) ? id.Trim() : null;
        var link = string.IsNullOrWhiteSpace(invoice.PortalUrl) ? null : invoice.PortalUrl.Trim();
        var howToPay = (upiId, link) switch
        {
            ({ }, { }) => $"Pay by UPI to {upiId} or online here:\n{link}",
            ({ }, null) => $"Pay by UPI to {upiId}.",
            (null, { }) => $"Pay online here:\n{link}",
            _ => string.Empty
        };

        var text = template.Replace("\r\n", "\n")
            .Replace("{CustomerName}", data.GetCustomer(invoice.CustomerId)?.Name ?? string.Empty)
            .Replace("{InvoiceNumber}", invoice.InvoiceNumber)
            .Replace("{InvoiceId}", invoice.Id)
            .Replace("{CompanyName}", data.Settings.Company.Name)
            .Replace("{IssueDate}", Date(invoice.IssueDate, data))
            .Replace("{DueDate}", Date(invoice.DueDate, data))
            .Replace("{Total}", CurrencyInfo.FormatAmount(invoice.Total, currency))
            .Replace("{Balance}", CurrencyInfo.FormatAmount(invoice.Balance, currency))
            .Replace("{UpiId}", upiId ?? string.Empty)
            .Replace("{PaymentLink}", link ?? string.Empty)
            .Replace("{HowToPay}", howToPay);
        return ExtraBlankLines().Replace(text, "\n\n").Trim();
    }

    // Indian invoices print their dates day first, so the message says them the same way.
    private static string Date(DateTime date, CompanyData data) =>
        date.ToString(IndiaCompany.Is(data) ? "dd-MM-yyyy" : "yyyy-MM-dd", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\n[ \t]*\n(?:[ \t]*\n)+")]
    private static partial Regex ExtraBlankLines();
}
