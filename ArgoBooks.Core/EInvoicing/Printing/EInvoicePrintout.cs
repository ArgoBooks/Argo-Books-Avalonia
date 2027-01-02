using System.Net;
using System.Text;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Printing;

/// <summary>A labelled value the customer's copy carries, such as a JIR or a MARK.</summary>
public sealed record PrintedField(string Label, string Value);

/// <summary>A QR code the customer's copy carries, with the words printed under it.</summary>
public sealed record PrintedQr(string Payload, string? Caption);

/// <summary>What the copy of an e-invoice given to the customer must carry by law: notices, labelled values and QR codes.</summary>
public sealed class EInvoicePrintout
{
    /// <summary>The printed width of each QR code in CSS pixels, about 3.2 cm, above Croatia's 2 cm and Mexico's 2.75 cm minimums.</summary>
    public const int QrSize = 120;

    public List<string> Notices { get; } = [];
    public List<PrintedField> Fields { get; } = [];
    public List<PrintedQr> Codes { get; } = [];

    /// <summary>Values too long for the fields table, such as a CFDI's seals, printed across the full width under it.</summary>
    public List<PrintedField> Texts { get; } = [];

    /// <summary>Breaks a long value only where it would overflow, so a Spanish field such as a date and time stays whole; otherwise it breaks anywhere.</summary>
    public bool BreakOnlyWhenNeeded { get; init; }

    private string Wrap => BreakOnlyWhenNeeded ? "overflow-wrap: anywhere;" : "word-break: break-all;";

    public bool IsEmpty => Notices.Count == 0 && Fields.Count == 0 && Codes.Count == 0 && Texts.Count == 0;

    public EInvoicePrintout Notice(string text)
    {
        Notices.Add(text);
        return this;
    }

    public EInvoicePrintout Field(string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            Fields.Add(new PrintedField(label, value.Trim()));
        return this;
    }

    public EInvoicePrintout Qr(string? payload, string? caption)
    {
        if (!string.IsNullOrWhiteSpace(payload))
            Codes.Add(new PrintedQr(payload, caption));
        return this;
    }

    public EInvoicePrintout Text(string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            Texts.Add(new PrintedField(label, value.Trim()));
        return this;
    }

    /// <summary>The block the invoice templates print under the totals, in the template's text colour.</summary>
    public string Html(string textColor)
    {
        static string E(string text) => WebUtility.HtmlEncode(text);
        var color = E(textColor);
        var sb = new StringBuilder();
        sb.Append($"<table data-einvoice=\"1\" role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"width: 100%; margin: 14px 0 0 0; border-collapse: collapse; color: {color}; page-break-inside: avoid; break-inside: avoid;\"><tr>");
        sb.Append("<td style=\"vertical-align: top; padding: 0;\">");
        foreach (var notice in Notices)
            sb.Append($"<p style=\"margin: 0 0 6px 0; font-size: 13px; font-weight: 700; color: {color};\">{E(notice)}</p>");
        if (Fields.Count > 0)
        {
            sb.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse: collapse;\">");
            foreach (var field in Fields)
                sb.Append($"<tr><td style=\"padding: 1px 14px 1px 0; font-size: 12px; font-weight: 600; color: {color}; vertical-align: top; white-space: nowrap;\">{E(field.Label)}</td>"
                    + $"<td style=\"padding: 1px 0; font-size: 12px; color: {color}; vertical-align: top; {Wrap}\">{E(field.Value)}</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("</td>");
        // With long texts under the fields, the QR codes sit beside those texts, so the fields keep the full width.
        if (Texts.Count == 0)
            AppendCodes(sb, color);
        sb.Append("</tr>");
        if (Texts.Count > 0)
        {
            sb.Append($"<tr><td style=\"vertical-align: top; padding: 8px 0 0 0;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"width: 100%; border-collapse: collapse;\"><tr>");
            AppendCodes(sb, color, before: true);
            sb.Append("<td style=\"vertical-align: top; padding: 0;\">");
            foreach (var text in Texts)
                sb.Append($"<div style=\"margin: 0 0 2px 0; font-size: 11px; font-weight: 600; color: {color};\">{E(text.Label)}</div>"
                    + $"<div style=\"margin: 0 0 8px 0; font-size: 9px; line-height: 1.35; font-family: monospace; color: {color}; word-break: break-all; overflow-wrap: anywhere;\">{E(text.Value)}</div>");
            sb.Append("</td></tr></table></td></tr>");
        }
        sb.Append("</table>");
        return sb.ToString();
    }

    /// <summary>The same as lines of text, for the plain-text email, which shows each QR code as the address it holds.</summary>
    public IEnumerable<string> TextLines(ITranslationProvider t)
    {
        foreach (var notice in Notices)
            yield return notice;
        foreach (var field in Fields)
            yield return $"{field.Label}: {field.Value}";
        foreach (var text in Texts)
            yield return $"{text.Label}: {text.Value}";
        foreach (var code in Codes)
            yield return string.IsNullOrWhiteSpace(code.Caption)
                ? $"{t.Translate("QR code")}: {code.Payload}"
                : $"{t.Translate("QR code")} ({code.Caption}): {code.Payload}";
    }

    private void AppendCodes(StringBuilder sb, string color, bool before = false)
    {
        var padding = before ? "0 12px 0 0" : "0 0 0 12px";
        foreach (var code in Codes)
        {
            sb.Append($"<td style=\"vertical-align: top; text-align: center; width: {QrSize + 16}px; padding: {padding};\">");
            sb.Append($"<img src=\"{DataUri(code.Payload)}\" alt=\"QR\" width=\"{QrSize}\" height=\"{QrSize}\" style=\"display: block; width: {QrSize}px; height: {QrSize}px; margin: 0 auto; background-color: #ffffff;\">");
            if (!string.IsNullOrWhiteSpace(code.Caption))
                sb.Append($"<div style=\"margin-top: 3px; font-size: 10px; font-family: monospace; color: {color}; {Wrap}\">{WebUtility.HtmlEncode(code.Caption)}</div>");
            sb.Append("</td>");
        }
    }

    internal static string DataUri(string payload) => "data:image/png;base64," + Convert.ToBase64String(QrCodes.Png(payload, pixelsPerModule: 8));
}
