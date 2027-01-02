using System.Globalization;
using System.Net;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.MadeWithScreens;

/// <summary>
/// The email a customer gets when a free-plan business sends an invoice, as the website's send_invoice_notification and
/// build_portal_email_html in api/portal/portal-helper.php write it, with the footer the design gives the free plan.
/// </summary>
internal static class InvoiceEmail
{
    public static string Html(Invoice invoice, string companyName, string customerName)
    {
        var company = WebUtility.HtmlEncode(companyName);
        var amount = "$" + invoice.Balance.ToString("N2", CultureInfo.InvariantCulture) + " " + invoice.OriginalCurrency;
        var due = invoice.DueDate.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
        var footer = $"<a href=\"{MadeWithArgoBooks.Url}\" style=\"color: {MadeWithArgoBooks.Grey}; text-decoration: none;\">{MadeWithArgoBooks.Text}</a>";

        return $$"""
<!DOCTYPE html>
<html>
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
</head>
<body style="margin: 0; padding: 0; background-color: #f3f4f6; font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, 'Helvetica Neue', Arial, sans-serif;">
    <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background-color: #f3f4f6;">
        <tr>
            <td align="center" style="padding: 40px 20px;">
                <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width: 520px; background-color: #ffffff; border-radius: 8px; overflow: hidden; box-shadow: 0 1px 3px rgba(0,0,0,0.1);">
                    <tr>
                        <td style="background: linear-gradient(135deg, #2563eb, #1e40af); padding: 28px 32px; text-align: center;">
                            <h1 style="margin: 0; color: #ffffff; font-size: 20px; font-weight: 700;">{{company}}</h1>
                        </td>
                    </tr>
                    <tr>
                        <td style="padding: 32px;">
                            <p style="margin: 0 0 20px; font-size: 16px; color: #374151; line-height: 1.5;">Hi {{WebUtility.HtmlEncode(customerName)}},</p>
                            <p style="margin: 0 0 24px; font-size: 16px; color: #374151; line-height: 1.5;">You have a new invoice from <strong>{{company}}</strong>.</p>
                            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background-color: #f9fafb; border: 1px solid #e5e7eb; border-radius: 6px; margin-bottom: 28px;">
                                <tr>
                                    <td style="padding: 20px;">
                                        <table role="presentation" width="100%" cellpadding="0" cellspacing="0">
                                            <tr>
                                                <td style="padding: 8px 0; color: #6b7280; font-size: 14px;">Invoice</td>
                                                <td style="padding: 8px 0; text-align: right; font-size: 14px; font-weight: 600; color: #111827;">{{invoice.Id}}</td>
                                            </tr>
                                            <tr>
                                                <td style="padding: 8px 0; color: #6b7280; font-size: 14px;">Amount Due</td>
                                                <td style="padding: 8px 0; text-align: right; font-size: 18px; font-weight: 700; color: #111827;">{{amount}}</td>
                                            </tr>
                                            <tr>
                                                <td style="padding: 8px 0; color: #6b7280; font-size: 14px;">Due Date</td>
                                                <td style="padding: 8px 0; text-align: right; font-size: 14px; color: #111827;">{{due}}</td>
                                            </tr>
                                        </table>
                                    </td>
                                </tr>
                            </table>
                            <table role="presentation" width="100%" cellpadding="0" cellspacing="0">
                                <tr>
                                    <td align="center">
                                        <a href="https://argorobots.com/portal/" style="display: inline-block; padding: 14px 40px; background-color: #2563eb; color: #ffffff; font-size: 16px; font-weight: 600; text-decoration: none; border-radius: 6px;">View &amp; Pay Invoice</a>
                                    </td>
                                </tr>
                            </table>
                            <p style="margin: 28px 0 0; font-size: 13px; color: #9ca3af; line-height: 1.5; text-align: center;">If you have any questions about this invoice, please contact {{company}} directly.</p>
                        </td>
                    </tr>
                    <tr>
                        <td style="padding: 20px 32px; border-top: 1px solid #e5e7eb; text-align: center;">
                            <p style="margin: 0; font-size: 12px; color: {{MadeWithArgoBooks.Grey}};">{{footer}}</p>
                        </td>
                    </tr>
                </table>
            </td>
        </tr>
    </table>
</body>
</html>
""";
    }
}
