using System.Globalization;
using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.Services.Pakistan;

/// <summary>A Pakistani sales tax invoice or debit note as it prints, in English, which section 23(1) allows alongside Urdu.</summary>
public static class FbrInvoiceHtml
{
    private static readonly CultureInfo Pk = CultureInfo.GetCultureInfo("en-PK");

    public static string Money(decimal value) => "Rs " + value.ToString("N2", Pk);

    private static string Number(decimal value) => value.ToString("N2", Pk);

    private static string Quantity(decimal value) => value.ToString(value == decimal.Truncate(value) ? "N0" : "N2", Pk);

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string Date(DateTime date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>A time the app keeps in UTC, as the clock reads it in Pakistan, which has no summer time.</summary>
    public static DateTime PakistanTime(DateTime at) => at.Kind == DateTimeKind.Utc ? at.AddHours(5) : at;

    /// <summary>Whether the invoice prints in FBR's layout: the company posts to FBR for its date, or the invoice already went to FBR.</summary>
    public static bool PrintsAsFbr(CompanyData data, Invoice invoice) =>
        PakistanRelease.IsOn(data) && (invoice.EInvoice?.Country == EInvoicing.EInvoiceCountry.Pakistan
                                       || FbrDigitalInvoicing.SettingsOf(data)?.Covers(invoice.IssueDate) == true);

    /// <summary>Whether a correction note prints as FBR's debit note or charge-more invoice.</summary>
    public static bool PrintsAsFbr(CompanyData data, CorrectionNote note, Invoice original) =>
        PakistanRelease.IsOn(data) && (note.EInvoice?.Country == EInvoicing.EInvoiceCountry.Pakistan || PrintsAsFbr(data, original));

    /// <summary>A posted record that counts as FBR's: a sandbox post is only a test and prints as not yet posted.</summary>
    public static EInvoiceRecord? Posted(EInvoiceRecord? record) =>
        record is { Status: EInvoiceStatus.Accepted, Environment: EInvoiceEnvironment.Production } ? record : null;

    public static string Render(CompanyData data, Invoice invoice)
    {
        var customer = data.GetCustomer(invoice.CustomerId);
        var buyer = FbrDigitalInvoicing.BuyerTypeOf(invoice, customer);
        var posted = Posted(invoice.EInvoice);
        var lines = FbrDigitalInvoicing.Lines(invoice, buyer);
        var html = Start(posted == null ? "Sales tax invoice (preview)" : "Sales tax invoice");
        if (posted?.Ids.FbrCancelledInIrisAt != null)
            html.Append("<div class=\"mark\">CANCELLED IN IRIS</div>");
        Header(html, data, invoice.EInvoice, "SALES TAX INVOICE");
        List<(string, string)> facts =
        [
            ("Invoice no.", posted == null && string.IsNullOrEmpty(invoice.InvoiceNumber) ? "Given when posted" : invoice.InvoiceNumber),
            ("Date of issue", Date(invoice.IssueDate)),
            ("Tax period", invoice.IssueDate.ToString("MMMM yyyy", CultureInfo.InvariantCulture)),
            ("Sale type", invoice.Pakistan?.SaleType ?? FbrDigitalInvoicing.StandardSaleType)
        ];
        if (FbrDigitalInvoicing.NeedsSro(invoice.Pakistan?.SaleType) && invoice.Pakistan is { } pakistan)
            facts.Add(("Schedule / S.R.O., item", $"{pakistan.SroSchedule}, {pakistan.SroItem}"));
        Facts(html, [.. facts]);
        Parties(html, data, customer, invoice.Pakistan?.BuyerProvince ?? customer?.Pakistan?.Province, buyer);
        Items(html, lines);
        Totals(html, lines, invoice.Pakistan?.Withheld ?? 0m, "Value including tax");
        Footer(html, data, invoice, invoice.EInvoice);
        return End(html);
    }

    /// <summary>
    /// A note against a posted invoice: a debit note that takes value off, printed with the invoice it cites, or the new sales tax
    /// invoice FBR takes for a charge on top.
    /// </summary>
    public static string RenderDebitNote(CompanyData data, CorrectionNote note, Invoice original)
    {
        var customer = data.GetCustomer(original.CustomerId);
        var buyer = FbrDigitalInvoicing.BuyerTypeOf(original, customer);
        var lines = FbrDigitalInvoicing.Lines(original, buyer, FbrDigitalInvoicing.NoteLines(note, original));
        var debitNote = EInvoicing.Pakistani.FbrPayload.IsDebitNote(note);

        var html = Start(debitNote ? "Debit note" : "Sales tax invoice");
        Header(html, data, note.EInvoice, debitNote ? "DEBIT NOTE" : "SALES TAX INVOICE");
        Facts(html,
            (debitNote ? "Debit note no." : "Invoice no.", note.Number),
            ("Date of issue", Date(note.Date)),
            ("Tax period", note.Date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)),
            debitNote ? ("Reason", note.FbrReason ?? "Others") : ("Sale type", original.Pakistan?.SaleType ?? FbrDigitalInvoicing.StandardSaleType));
        html.Append("<table class=\"box ref\"><tr>");
        Cell(html, debitNote ? "Against sales tax invoice" : "Charged on top of sales tax invoice", $"{original.InvoiceNumber} of {Date(original.IssueDate)}");
        Cell(html, "FBR invoice no. of that invoice", note.OriginalSystemId ?? original.EInvoice?.Ids.FbrInvoiceNumber ?? "-", mono: true);
        html.Append("</tr>");
        if (!string.IsNullOrWhiteSpace(note.ReasonText))
            html.Append($"<tr><td colspan=\"2\"><span class=\"l\">Remarks</span>{E(note.ReasonText)}</td></tr>");
        html.Append("</table>");
        Parties(html, data, customer, original.Pakistan?.BuyerProvince ?? customer?.Pakistan?.Province, buyer);
        Items(html, lines);
        Totals(html, lines, 0m, debitNote ? "Taken off the invoice" : "Value including tax");
        Footer(html, data, null, note.EInvoice);
        return End(html);
    }

    /// <summary>What the printout says at the top and at the foot while it has no FBR number of its own.</summary>
    private static (string Top, string Foot) Waiting(EInvoiceRecord? record) => record switch
    {
        { AwaitsOwner: true } => ("POSTED TO FBR · no answer yet",
            "Posted to FBR, which didn't answer. FBR's number and QR code print once the invoice is found in IRIS."),
        { Status: EInvoiceStatus.Accepted, Environment: EInvoiceEnvironment.Test } => ("FBR SANDBOX TEST · not posted to FBR",
            "Posted to FBR's sandbox as a test. It doesn't count for sales tax and has no FBR number."),
        { Offline: true, Status: not (EInvoiceStatus.Accepted or EInvoiceStatus.Rejected) } => ("ISSUED IN OFFLINE MODE · to be posted to FBR",
            "Issued in offline mode while FBR's system could not be reached. It is posted to FBR within 24 hours of the system coming back, and FBR then gives its number and QR code (rule 150XC)."),
        _ => ("PREVIEW · not yet posted to FBR", "This is a preview. FBR gives the invoice its number and QR code when it is posted.")
    };

    private static StringBuilder Start(string title)
    {
        var html = new StringBuilder();
        html.Append($$"""
            <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>{{E(title)}}</title><style>
            @page { size: A4; margin: 9mm; }
            * { box-sizing: border-box; }
            body { margin: 0; background: #fff; color: #1a1a1a; font-family: 'Segoe UI', Arial, sans-serif; font-size: 8.4pt; line-height: 1.3; }
            .page { position: relative; width: 192mm; max-width: 100%; margin: 0 auto; background: #fff; }
            table { width: 100%; border-collapse: collapse; }
            .top td { vertical-align: top; }
            .seller { font-size: 14pt; font-weight: 700; color: #0f2f57; letter-spacing: -0.2pt; }
            .muted { color: #555; }
            .title { margin: 4mm 0 3mm; text-align: center; font-size: 13pt; font-weight: 700; letter-spacing: 2pt; border-top: 1.4pt solid #0f2f57; border-bottom: 1.4pt solid #0f2f57; padding: 1.6mm 0; }
            .di { display: inline-block; width: 30mm; height: 25.4mm; background: #0b4a8f; color: #fff; border-radius: 2mm; text-align: center; padding-top: 3.4mm; vertical-align: top; }
            .di b { display: block; font-size: 17pt; letter-spacing: 1pt; }
            .di span { display: block; font-size: 6.2pt; font-weight: 700; letter-spacing: 0.4pt; margin-top: 1.4mm; line-height: 1.25; }
            .qr { display: inline-block; width: 25.4mm; height: 25.4mm; margin-left: 2.5mm; vertical-align: top; }
            .qr img { width: 25.4mm; height: 25.4mm; display: block; }
            .qr .wait { width: 25.4mm; height: 25.4mm; border: 0.8pt dashed #999; color: #777; font-size: 6.6pt; text-align: center; padding-top: 8mm; }
            .fbrno { font-family: Consolas, 'Courier New', monospace; font-size: 8.6pt; font-weight: 700; margin-top: 1.2mm; text-align: right; }
            .box td { border: 0.6pt solid #9aa5b1; padding: 1.2mm 1.8mm; vertical-align: top; }
            .box + .box, .ref { margin-top: 2mm; }
            .l { display: block; font-size: 6.4pt; color: #5b6673; text-transform: uppercase; letter-spacing: 0.3pt; margin-bottom: 0.3mm; }
            .v { font-weight: 600; }
            .mono { font-family: Consolas, 'Courier New', monospace; font-weight: 700; }
            .party { width: 50%; }
            .party .name { font-size: 10pt; font-weight: 700; }
            .items { margin-top: 3mm; }
            .items th { background: #e8eef5; color: #0f2f57; font-size: 6.6pt; text-transform: uppercase; letter-spacing: 0.2pt; font-weight: 700; border: 0.6pt solid #9aa5b1; padding: 1.2mm 1mm; text-align: left; vertical-align: bottom; }
            .items td { border: 0.6pt solid #c3cbd4; padding: 1.2mm 1mm; vertical-align: top; }
            .items .r { text-align: right; white-space: nowrap; }
            .items th.r { white-space: normal; }
            .items .c { text-align: center; }
            .sum { width: 86mm; margin: 2.5mm 0 0 auto; }
            .sum td { padding: 0.9mm 1.8mm; }
            .sum .r { text-align: right; white-space: nowrap; }
            .sum .grand td { border-top: 1.2pt solid #0f2f57; font-size: 10pt; font-weight: 700; padding-top: 1.6mm; }
            .words { margin-top: 2mm; font-style: italic; }
            .foot { margin-top: 5mm; border-top: 0.6pt solid #9aa5b1; padding-top: 2mm; font-size: 7.4pt; color: #333; }
            .foot p { margin: 0 0 1.2mm; }
            .preview { color: #b45309; font-weight: 700; }
            .mark { position: absolute; left: 0; right: 0; top: 110mm; text-align: center; font-size: 46pt; font-weight: 700; color: rgba(190, 0, 0, 0.15); transform: rotate(-24deg); }
            </style></head><body><div class="page">
            """);
        return html;
    }

    private static string End(StringBuilder html) => html.Append("</div></body></html>").ToString();

    private static void Header(StringBuilder html, CompanyData data, EInvoiceRecord? record, string title)
    {
        var posted = Posted(record);
        var company = data.Settings.Company;
        var fbr = FbrDigitalInvoicing.SettingsOf(data);
        html.Append("<table class=\"top\"><tr><td>");
        html.Append($"<div class=\"seller\">{E(fbr?.RegisteredName ?? company.Name)}</div>");
        html.Append($"<div>{E(company.Address)}, {E(company.City)}, {E(FbrDigitalInvoicing.ProvinceName(fbr?.Province ?? company.ProvinceState))}</div>");
        html.Append($"<div class=\"muted\">Phone {E(company.Phone)} · {E(company.Email)}</div>");
        html.Append($"<div style=\"margin-top:1.4mm;\"><span class=\"v\">NTN / sales tax registration no.</span> {E(fbr?.Ntn ?? FbrDigitalInvoicing.SellerNtn(data))}</div>");
        if (FbrDigitalInvoicing.SoftwareRegistrationNumber is { Length: > 0 } software)
            html.Append($"<div class=\"muted\">Software registration no. {E(software)}</div>");
        html.Append("</td><td style=\"width:60mm;text-align:right;\">");
        html.Append("<div class=\"di\"><b>FBR</b><span>DIGITAL INVOICING<br>SYSTEM</span></div>");
        html.Append("<div class=\"qr\">");
        html.Append(posted?.Ids.FbrInvoiceNumber is { } number
            ? $"<img src=\"data:image/png;base64,{Convert.ToBase64String(QrCodes.Png(number, 8))}\" alt=\"QR\">"
            : "<div class=\"wait\">QR code once<br>FBR accepts it</div>");
        html.Append("</div>");
        html.Append(posted?.Ids.FbrInvoiceNumber is { } printed
            ? $"<div class=\"l\" style=\"margin-top:1.4mm;text-align:right;\">FBR invoice no.</div><div class=\"fbrno\" style=\"margin-top:0;\">{E(printed)}</div>"
            : $"<div class=\"preview\" style=\"margin-top:1.4mm;text-align:right;\">{E(Waiting(record).Top)}</div>");
        html.Append("</td></tr></table>");
        html.Append($"<div class=\"title\">{E(title)}</div>");
    }

    private static void Facts(StringBuilder html, params (string Label, string Value)[] facts)
    {
        html.Append("<table class=\"box\"><tr>");
        foreach (var (label, value) in facts)
            Cell(html, label, value);
        html.Append("</tr></table>");
    }

    private static void Cell(StringBuilder html, string label, string value, bool mono = false) =>
        html.Append($"<td><span class=\"l\">{E(label)}</span><span class=\"{(mono ? "mono" : "v")}\">{E(value)}</span></td>");

    private static void Parties(StringBuilder html, CompanyData data, Customer? customer, string? buyerProvince, FbrBuyerType buyer)
    {
        var fbr = FbrDigitalInvoicing.SettingsOf(data);
        var name = customer == null ? "-" : string.IsNullOrWhiteSpace(customer.CompanyName) ? customer.Name : customer.CompanyName!;
        var number = customer?.TaxNumber;
        var isCnic = number != null && number.Count(char.IsDigit) == 13;
        html.Append("<table class=\"box\"><tr><td class=\"party\"><span class=\"l\">Buyer</span>");
        html.Append($"<div class=\"name\">{E(name)}</div>");
        html.Append($"<div>{E(customer?.Address.Street)}, {E(customer?.Address.City)}</div>");
        html.Append($"<div style=\"margin-top:1mm;\"><span class=\"v\">{(isCnic ? "CNIC" : "NTN")}</span> {E(string.IsNullOrWhiteSpace(number) ? "not given" : number)}");
        html.Append($" · <span class=\"v\">{(buyer == FbrBuyerType.Registered ? "Registered" : "Unregistered")}</span></div>");
        html.Append("</td><td><span class=\"l\">Supply</span>");
        html.Append($"<div>From <span class=\"v\">{E(FbrDigitalInvoicing.ProvinceName(fbr?.Province))}</span> to <span class=\"v\">{E(FbrDigitalInvoicing.ProvinceName(buyerProvince))}</span></div>");
        html.Append(buyer == FbrBuyerType.Unregistered
            ? $"<div class=\"muted\" style=\"margin-top:1mm;\">Further tax of {FbrDigitalInvoicing.FurtherTaxRate:0}% is charged because the buyer is not registered for sales tax (section 3(1A)).</div>"
            : "<div class=\"muted\" style=\"margin-top:1mm;\">The buyer is registered for sales tax and may claim the sales tax as input tax.</div>");
        html.Append("</td></tr></table>");
    }

    private static void Items(StringBuilder html, IReadOnlyList<FbrLine> lines)
    {
        var further = lines.Any(l => l.FurtherTax != 0);
        var rate = lines.FirstOrDefault()?.RateText ?? "18%";
        html.Append("<table class=\"items\"><tr><th class=\"c\" style=\"width:5mm;\">#</th><th>Description, count and construction</th><th style=\"width:16mm;\">HS code</th>"
                    + "<th class=\"r\" style=\"width:14mm;\">Quantity</th><th style=\"width:10mm;\">Unit</th><th class=\"r\" style=\"width:15mm;\">Rate (Rs)</th>"
                    + $"<th class=\"r\" style=\"width:21mm;\">Value excl. sales tax</th><th class=\"r\" style=\"width:18mm;\">{(rate == "Exempt" ? "Sales tax (exempt)" : "Sales tax " + rate)}</th>");
        if (further)
            html.Append("<th class=\"r\" style=\"width:16mm;\">Further tax 4%</th>");
        html.Append("<th class=\"r\" style=\"width:22mm;\">Value incl. tax</th></tr>");
        var n = 0;
        foreach (var line in lines)
        {
            html.Append($"<tr><td class=\"c\">{++n}</td><td>{E(line.Item.Description)}</td><td>{E(line.Item.HsnCode)}</td>"
                        + $"<td class=\"r\">{Quantity(line.Item.Quantity)}</td><td>{E(line.Item.Unit)}</td><td class=\"r\">{Number(line.Item.UnitPrice)}</td>"
                        + $"<td class=\"r\">{Number(line.Value)}</td><td class=\"r\">{Number(line.SalesTax)}</td>");
            if (further)
                html.Append($"<td class=\"r\">{Number(line.FurtherTax)}</td>");
            html.Append($"<td class=\"r\">{Number(line.Total)}</td></tr>");
        }
        html.Append("</table>");
    }

    private static void Totals(StringBuilder html, IReadOnlyList<FbrLine> lines, decimal withheld, string totalLabel)
    {
        var value = lines.Sum(l => l.Value);
        var tax = lines.Sum(l => l.SalesTax);
        var further = lines.Sum(l => l.FurtherTax);
        var retail = lines.Sum(l => l.RetailValue);
        var total = value + tax + further;
        var rate = lines.FirstOrDefault()?.RateText ?? "18%";
        html.Append("<table class=\"sum\">");
        html.Append($"<tr><td>Value excluding sales tax</td><td class=\"r\">{Money(value)}</td></tr>");
        if (retail != 0)
            html.Append($"<tr><td>Retail value, on which the tax is charged</td><td class=\"r\">{Money(retail)}</td></tr>");
        html.Append(rate == "Exempt"
            ? $"<tr><td>Sales tax (exempt)</td><td class=\"r\">{Money(tax)}</td></tr>"
            : $"<tr><td>Sales tax at {E(rate)}</td><td class=\"r\">{Money(tax)}</td></tr>");
        if (further != 0)
            html.Append($"<tr><td>Further tax at {FbrDigitalInvoicing.FurtherTaxRate:0}%</td><td class=\"r\">{Money(further)}</td></tr>");
        html.Append($"<tr><td>Sales tax withheld at source</td><td class=\"r\">{(withheld == 0 ? "Nil" : Money(withheld))}</td></tr>");
        html.Append($"<tr class=\"grand\"><td>{E(totalLabel)}</td><td class=\"r\">{Money(total)}</td></tr>");
        html.Append("</table>");
        html.Append($"<div class=\"words\">{E(IndiaInvoiceHtml.InWords(total, "PKR"))}</div>");
    }

    private static void Footer(StringBuilder html, CompanyData data, Invoice? invoice, EInvoiceRecord? record)
    {
        var posted = Posted(record);
        html.Append("<div class=\"foot\">");
        if (invoice != null && invoice.DueDate != default && posted?.Ids.FbrCancelledInIrisAt == null)
            html.Append($"<p><b>Payment due {Date(invoice.DueDate)}.</b> {E(data.InvoiceTemplates.FirstOrDefault()?.PaymentInstructions)}</p>");
        html.Append(posted?.DecidedAt is { } decided && PakistanTime(decided) is var at
            ? $"<p>Posted to FBR Digital Invoicing through PRAL on {Date(at)} at {at.ToString("HH:mm", CultureInfo.InvariantCulture)}. Scan the QR code or enter the FBR invoice number to check it with FBR.</p>"
            : $"<p class=\"preview\">{E(Waiting(record).Foot)}</p>");
        html.Append("<p class=\"muted\">Computer-generated document. No signature is required.</p>");
        html.Append("</div>");
    }
}
