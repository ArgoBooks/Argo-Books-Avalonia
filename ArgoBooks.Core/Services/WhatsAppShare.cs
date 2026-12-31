using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;

namespace ArgoBooks.Core.Services;

/// <summary>Sharing an invoice through WhatsApp's click-to-chat link (https://faq.whatsapp.com/5913398998672934/), which the owner sends from WhatsApp.</summary>
public static partial class WhatsAppShare
{
    public const string DefaultMessage =
        "Hello {CustomerName},\nInvoice {InvoiceNumber} for {Total} is due on {DueDate}.\n{HowToPay}\n\nThank you,\n{CompanyName}";

    private const string UpiPlaceholder = "{UpiId}";

    private static readonly string[] AllPlaceholders =
        ["{CustomerName}", "{InvoiceNumber}", "{InvoiceId}", "{CompanyName}", "{IssueDate}", "{DueDate}", "{Total}", "{Balance}", UpiPlaceholder, "{PaymentLink}", "{HowToPay}"];

    /// <summary>What a message can say, as the owner types it in Settings; only an Indian company is paid by UPI.</summary>
    public static IEnumerable<string> Placeholders(CompanyData? data) =>
        IndiaCompany.Is(data) ? AllPlaceholders : AllPlaceholders.Where(p => p != UpiPlaceholder);

    /// <summary>The full international number in digits, as WhatsApp's link wants it, with the calling code of the company's country for a number given without one; null when it can't be dialled.</summary>
    public static string? ChatNumber(string? phone, string? companyCountry)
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
        if (!international && Countries.Find(companyCountry) is { } home)
        {
            var code = CallingCode(home);
            if (code == "1")
            {
                // Every number under +1 has ten digits after it, and 011 is how those countries dial abroad.
                if (digits.StartsWith("011", StringComparison.Ordinal))
                    digits = digits[3..];
                else if (digits.Length == 10)
                    digits = code + digits;
                else if (digits.Length == 7)
                    return null;
            }
            else
            {
                var national = KeepsLeadingZero.Contains(home.Code) ? digits : digits.TrimStart('0');
                // No calling code starts with 0, so a number that does is written for calls inside the company's country.
                if (digits.StartsWith('0') || national.Length == NationalLength(home))
                    digits = code + national;
            }
        }
        return digits.Length is >= 8 and <= 15 && digits[0] != '0' ? digits : null;
    }

    /// <summary>The number as the share window shows it: one from the company's country in that country's layout, such as "+91 98220 45123", any other as it was typed.</summary>
    public static string DisplayNumber(string? phone, string? companyCountry)
    {
        if (Countries.Find(companyCountry) is { } home && ChatNumber(phone, companyCountry) is { } digits)
        {
            var code = CallingCode(home);
            if (digits.StartsWith(code, StringComparison.Ordinal) && digits.Length - code.Length == NationalLength(home))
                return $"+{code} {InLayout(home.PhoneFormat, digits[code.Length..])}";
        }
        return phone?.Trim() ?? string.Empty;
    }

    // These countries keep a number's leading 0 when it is dialled from abroad, as in +39 06 for Rome.
    private static readonly HashSet<string> KeepsLeadingZero = ["IT", "SM", "VA", "CI", "CG"];

    private static string CallingCode(CountryInfo country) => country.DialCode.TrimStart('+');

    private static int NationalLength(CountryInfo country) => country.PhoneFormat.Count(c => c == 'X');

    private static string InLayout(string layout, string digits)
    {
        var text = layout.ToCharArray();
        var next = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == 'X')
                text[i] = digits[next++];
        }
        return new string(text);
    }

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
            .Replace(UpiPlaceholder, upiId ?? string.Empty)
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
