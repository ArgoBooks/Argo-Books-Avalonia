using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.Accountant;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>Emails a donor their receipt as a PDF, through the same service and sender settings as invoice emails.</summary>
public static class NonprofitEmail
{
    /// <summary>Errors every later email would meet too, such as no connection or no Premium key, so a batch stops at the first.</summary>
    private static readonly HashSet<string> StopsTheRest = new(StringComparer.Ordinal)
    {
        "NOT_CONFIGURED", "UNAUTHORIZED", AccountantCopyMode.EmailOffCode, "CANCELLED", "NETWORK_ERROR", "TIMEOUT", "429", "RATE_LIMITED"
    };

    public static bool StopsBatch(IEmailApiResponse response) => !response.Success && response.ErrorCode is { } code && StopsTheRest.Contains(code);

    /// <summary>The message as email HTML: each line kept, nothing in it read as markup.</summary>
    public static string Html(string message)
    {
        var paragraphs = message.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(p => "<p>" + WebUtility.HtmlEncode(p.Trim('\n')).Replace("\n", "<br>") + "</p>");
        return "<!DOCTYPE html><html><body style=\"font-family:Arial,Helvetica,sans-serif;font-size:14px;line-height:1.5;color:#1f2937\">"
               + string.Concat(paragraphs) + "</body></html>";
    }

    public static InvoiceEmailRequest Request(CompanyData data, Customer donor, string number, string subject, string message, byte[] pdf, string fileName)
    {
        var settings = data.Settings.InvoiceEmail;
        var organization = ReceiptIssuer.From(data.Settings, null).Name;
        return new InvoiceEmailRequest
        {
            To = donor.Email?.Trim() ?? string.Empty,
            ToName = donor.Name,
            From = settings.FromEmail,
            FromName = string.IsNullOrWhiteSpace(settings.FromName) ? organization : settings.FromName,
            ReplyTo = string.IsNullOrWhiteSpace(settings.ReplyToEmail) ? data.Settings.Company.Email : settings.ReplyToEmail,
            Bcc = string.IsNullOrWhiteSpace(settings.BccEmail) ? null : settings.BccEmail,
            Subject = subject.Trim(),
            Html = Html(message),
            Text = message,
            InvoiceId = number,
            PdfAttachment = Convert.ToBase64String(pdf),
            PdfFilename = fileName
        };
    }

    public static Task<InvoiceEmailResponse> SendAsync(ArgoEmailClient client, InvoiceEmailRequest request, CancellationToken cancellationToken = default) =>
        client.SendAsync<InvoiceEmailRequest, InvoiceEmailResponse>(InvoiceEmailSettings.ApiEndpoint, request, EmailAuth.LicenseKey,
            cancellationToken: cancellationToken);
}
