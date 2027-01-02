using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Printing;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.Services.Colombia;

/// <summary>What a Colombian company's documents add to the template: the Spanish wording and peso amounts, the NIT with its check digit and the fiscal responsibilities the graphic representation of Resolución 000165 de 2023 article 11 asks for.</summary>
public static class ColombiaInvoiceHtml
{
    public const string SupportDocumentName = "Documento soporte";

    private static readonly NumberFormatInfo Numbers = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };

    private static readonly HashSet<string> FactoryHeadings = new(StringComparer.Ordinal) { "INVOICE", "Invoice", "SALES RECEIPT" };

    private static readonly HashSet<string> FactoryFooters = new(StringComparer.Ordinal) { "Thank you for your business!", "Thank you for your business." };

    public static readonly DocumentWording Wording = new()
    {
        Language = "es",
        BillTo = "Adquiriente",
        SoldTo = "Adquiriente",
        IssueDate = "Fecha de emisión",
        Date = "Fecha",
        Issued = "Emitida",
        Due = "Vence",
        ReceiptDate = "Fecha",
        Overdue = "Vencida",
        Description = "Descripción",
        Quantity = "Cant.",
        Price = "Valor unitario",
        Rate = "Valor unitario",
        UnitPrice = "Valor unitario",
        Amount = "Valor",
        Subtotal = "Subtotal",
        Shipping = "Envío",
        SecurityDeposit = "Depósito",
        Discount = "Descuento",
        AmountPaid = "Abonado",
        Paid = "Pagado",
        Credit = "Nota crédito",
        WrittenOff = "Castigado",
        Total = "Total",
        AmountToPay = "Total a pagar",
        PaymentInstructions = "Datos para el pago",
        TermsAndConditions = "Términos y condiciones",
        Fee = "Cargo",
        ProcessingFee = "Cargo por pago ({0})",
        PaymentProcessingFee = "Cargo por pago",
        PricesIncludeTax = "Los precios incluyen IVA.",
        TaxName = "IVA",
        TaxWords = new Words(),
        Units = new Dictionary<string, string>(StringComparer.Ordinal) { ["Box"] = "caja", ["Pack"] = "paquete", ["hr"] = "h", ["day"] = "día", ["kg"] = "kg" },
        DateFormat = "dd/MM/yyyy",
        Numbers = Numbers,
        SymbolFirst = true,
        LocalSymbol = "$",
        HomeCurrency = "COP"
    };

    // Peso amounts such as "$ 1.076.580,00" are wide, so the description column keeps a third of the table.
    private const string PageStyle = "<style>td:has(> span[data-field=\"description\"]) { width: 34%; } @media screen { .dian-every-page { display: none; } } "
        + "@media print { [data-einvoice] td:has(> img[alt=\"QR\"]) { display: none; } .dian-pages > tbody > tr > td { page-break-inside: auto !important; break-inside: auto !important; } "
        + ".dian-pages > tbody > tr > td > table[role=presentation] { background: #fff !important; } .dian-pages > tbody > tr > td > table[role=presentation] > tbody > tr > td { padding: 0 !important; } }</style>";

    /// <summary>True for a nota crédito, nota débito or documento soporte, which is settled on the day it is issued and so carries no due date.</summary>
    public static bool HasNoDueDate(DocumentLabels labels) =>
        labels.DocumentName is "Nota crédito electrónica" or "Nota débito electrónica" or "Documento soporte electrónico";

    /// <summary>The page without its due date, whichever way the template lays the date out: a table row, a paragraph or a pair of grid cells.</summary>
    public static string WithoutDueDate(string page)
    {
        foreach (var pattern in DueDatePatterns)
        {
            var cut = pattern.Replace(page, string.Empty, 1);
            if (cut.Length != page.Length)
                return cut;
        }
        return page;
    }

    private static readonly Regex[] DueDatePatterns =
    [
        new(@"<tr\b(?:(?!</?tr\b).)*?data-field=""dueDate""(?:(?!</tr>).)*?</tr>", RegexOptions.Singleline | RegexOptions.CultureInvariant),
        new(@"<p\b(?:(?!</?p\b).)*?data-field=""dueDate"".*?</p>", RegexOptions.Singleline | RegexOptions.CultureInvariant),
        new(@"<span[^>]*>[^<]*</span>\s*<span[^>]*><span data-field=""dueDate""[^>]*>[^<]*</span></span>", RegexOptions.CultureInvariant),
    ];

    /// <summary>The finished page, whose printed copy repeats the QR code and the CUFE, CUDE or CUDS at the foot of every page, as annex 1.9 section 11.7 asks.</summary>
    public static string Finish(string page, EInvoicePrintout? marks, bool dropDueDate = false)
    {
        if (dropDueDate)
            page = WithoutDueDate(page);
        var head = page.IndexOf("</head>", StringComparison.Ordinal);
        if (head < 0)
            return page;
        page = page.Insert(head, PageStyle);
        var code = marks?.Fields.FirstOrDefault(f => f.Label is "CUFE" or "CUDE" or "CUDS");
        var bodyOpen = page.IndexOf("<body", StringComparison.Ordinal);
        var bodyStart = bodyOpen < 0 ? -1 : page.IndexOf('>', bodyOpen) + 1;
        var bodyEnd = page.LastIndexOf("</body>", StringComparison.Ordinal);
        if (marks?.Codes.FirstOrDefault() is not { } qr || code == null || bodyStart <= 0 || bodyEnd < bodyStart)
            return page;

        var strip = "<tfoot class=\"dian-every-page\"><tr><td style=\"padding: 0 20px;\">"
            + "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"width: 100%; border-collapse: collapse; border-top: 1px solid #d1d5db;\"><tr>"
            + $"<td style=\"width: 92px; padding: 8px 12px 0 0; vertical-align: top;\"><img src=\"{EInvoicePrintout.DataUri(qr.Payload)}\" alt=\"QR\" width=\"80\" height=\"80\" style=\"display: block; width: 80px; height: 80px;\"></td>"
            + $"<td style=\"padding: 8px 0 0 0; vertical-align: top; font-size: 10px; color: #374151;\"><div style=\"font-weight: 600;\">{WebUtility.HtmlEncode(code.Label)}</div>"
            + $"<div style=\"font-family: monospace; font-size: 9px; overflow-wrap: anywhere;\">{WebUtility.HtmlEncode(code.Value)}</div>"
            + $"<div style=\"margin-top: 3px;\">{WebUtility.HtmlEncode(qr.Caption ?? string.Empty)}</div></td></tr></table></td></tr></tfoot>";
        return page[..bodyStart]
            + "<table class=\"dian-pages\" role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"width: 100%; border-collapse: collapse;\">" + strip + "<tbody><tr><td style=\"padding: 0;\">"
            + page[bodyStart..bodyEnd]
            + "</td></tr></tbody></table>"
            + page[bodyEnd..];
    }

    /// <summary>True for a company in Colombia once DIAN invoicing is released.</summary>
    public static bool IsOn(CompanyData data) => EInvoiceCountries.For(data) == EInvoiceCountry.Colombia;

    /// <summary>The Spanish names of a Colombian invoice, nota crédito or débito, or documento soporte.</summary>
    public static DocumentLabels Labels(DocumentLabels labels, InvoiceTemplate template, bool editable)
    {
        var wording = editable ? Wording with { Numbers = null, HomeCurrency = null, SymbolFirst = false, LocalSymbol = null } : Wording;
        var caps = DocumentLabels.IsAllCaps(labels.HeaderText ?? template.HeaderText);
        if (labels.IsQuote)
            return labels with
            {
                HeaderText = caps ? "COTIZACIÓN" : "Cotización",
                DocumentName = "Cotización",
                NumberLabel = "Cotización No.",
                ReceiptNumberLabel = "Cotización No.",
                DueDateLabel = "Válida hasta",
                DueLabelShort = "Válida hasta",
                DueLabelShortUpper = "VÁLIDA HASTA",
                TotalTaxLabel = "IVA",
                Wording = wording with { Due = "Válida hasta" }
            };

        string name = labels.DocumentName switch
        {
            CorrectionDocuments.ColombianCreditName => "Nota crédito electrónica",
            CorrectionDocuments.ColombianDebitName => "Nota débito electrónica",
            SupportDocumentName => "Documento soporte electrónico",
            _ => "Factura electrónica de venta"
        };
        bool support = labels.DocumentName == SupportDocumentName;
        string heading = caps ? name.ToUpperInvariant() : name;
        return labels with
        {
            HeaderText = labels.DocumentName == DocumentLabels.Invoice.DocumentName && labels.HeaderText == null
                         && !FactoryHeadings.Contains(template.HeaderText.Trim()) ? null : heading,
            DocumentName = name,
            NumberLabel = "No.",
            ReceiptNumberLabel = "No.",
            DueDateLabel = "Fecha de vencimiento",
            DueLabelShort = "Vence",
            DueLabelShortUpper = "VENCE",
            TotalTaxLabel = "IVA",
            ShowsSupplyDate = false,
            ShowsTaxBaseAtEveryRate = true,
            Wording = support ? wording with { BillTo = "Vendedor", SoldTo = "Vendedor" } : wording
        };
    }

    /// <summary>Fills the template's tax number, address and footer slots with the issuer's and the other party's Colombian particulars.</summary>
    public static void AddTo(Dictionary<string, object?> context, Customer? customer, CompanyData data, DocumentLabels labels)
    {
        var company = data.Settings.Company;
        var dian = data.Settings.EInvoicing?.Colombia;
        var numbers = new List<string>();
        if (!string.IsNullOrWhiteSpace(dian?.Nit))
            numbers.Add("NIT " + DianIds.Format(dian.Nit));
        numbers.AddRange((dian?.Responsibilities ?? []).Where(r => r != "R-99-PN").Select(r => DianCodes.Responsibilities.GetValueOrDefault(r, r)));
        context["CompanyTaxNumbers"] = numbers.Count > 0 ? string.Join(" \u2022 ", numbers) : null;
        if (!string.IsNullOrWhiteSpace(dian?.LegalName))
            context["CompanyName"] = dian.LegalName;

        if (CustomerLine(customer) is { } line)
            context["CustomerTaxNumberLine"] = line;
        // DIAN's buyer is the company the NIT belongs to, not the person who ordered.
        if (!string.IsNullOrWhiteSpace(customer?.CompanyName))
        {
            context["CustomerName"] = customer.CompanyName.Trim();
            context["CustomerCompanyName"] = null;
        }

        if (!string.IsNullOrWhiteSpace(company.Address))
            context["ShowCompanyAddress"] = true;
        if (!string.IsNullOrWhiteSpace(company.City))
            context["ShowCompanyCity"] = true;
        if (context["FooterOrNotes"] is string footer && FactoryFooters.Contains(footer.Trim()))
            context["FooterOrNotes"] = "Gracias por su compra.";
        if (Countries.Find(company.Country)?.Code == "CO")
            context["CompanyCountry"] = "Colombia";
    }

    /// <summary>The other party's document as it prints: NIT with its check digit, or the cédula's type and number, then the responsibilities that change how it is taxed.</summary>
    public static string? CustomerLine(Customer? customer)
    {
        if (customer == null || string.IsNullOrWhiteSpace(customer.TaxNumber))
            return null;
        var details = customer.EInvoicing;
        var type = details?.ColombiaIdType ?? "31";
        var id = type == "31" ? "NIT " + DianIds.Format(customer.TaxNumber) : $"{DianCodes.IdTypes.GetValueOrDefault(type, type)} {DianIds.FormatId(customer.TaxNumber)}";
        var parts = new List<string> { id };
        parts.AddRange((details?.ColombiaResponsibilities ?? []).Where(r => r is "O-13" or "O-15" or "O-23")
            .Select(r => DianCodes.Responsibilities[r]));
        return string.Join(" \u2022 ", parts);
    }

    /// <summary>A peso amount as Colombian documents print it, such as $ 1.076.580,00.</summary>
    public static string Money(decimal amount) => "$\u00A0" + amount.ToString("N2", Numbers);

    /// <summary>The Spanish for the tax wording the renderer prints.</summary>
    private sealed class Words : ITranslationProvider
    {
        private static readonly Dictionary<string, string> Spanish = new(StringComparer.Ordinal)
        {
            ["Exempt"] = "Excluido",
            ["Outside the scope of tax"] = "No sujeto",
            ["Zero rated"] = "Tarifa 0 %",
            ["Reverse charge"] = "Autorretención",
            ["Rate"] = "Tarifa",
            ["Net"] = "Base",
            ["Tax"] = "Impuesto",
            ["Total"] = "Total",
            ["VAT number"] = "NIT",
            ["Tax number"] = "NIT",
            ["Bank account"] = "Cuenta bancaria",
            ["Amount to pay"] = "Total a pagar",
            ["{0} in {1}"] = "{0} en {1}",
            ["Exchange rate on {0}"] = "Tasa de cambio del {0}",
            ["Tax summary"] = "Resumen de impuestos",
            ["Taxable amount"] = "Base gravable",
        };

        public string Translate(string text) => Spanish.GetValueOrDefault(text, text);
    }
}
