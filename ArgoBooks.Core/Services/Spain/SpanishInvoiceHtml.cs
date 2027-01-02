using System.Globalization;
using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.Services.Spain;

/// <summary>What a Spanish invoice adds to the template: the Spanish wording, amounts and dates, the particulars RD 1619/2012 asks for, the IRPF withheld and the VERI*FACTU QR code at the top of the page.</summary>
public static class SpanishInvoiceHtml
{
    // Spanish writes "2.904,00 €".
    private static readonly NumberFormatInfo Numbers = SpanishNumbers();

    private static readonly HashSet<string> FactoryHeadings = new(StringComparer.Ordinal) { "INVOICE", "Invoice", "SALES RECEIPT" };

    private static readonly HashSet<string> FactoryFooters = new(StringComparer.Ordinal) { "Thank you for your business!", "Thank you for your business." };

    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["Box"] = "caja", ["Pack"] = "paquete", ["hr"] = "h", ["day"] = "día"
    };

    public static readonly DocumentWording Wording = Spanish();

    /// <summary>The labels a Spanish company's invoice, quote or factura rectificativa prints with.</summary>
    /// <param name="editable">True for the editor's paper, whose own script reads and writes its amounts in the app's format, so only its words and dates turn Spanish.</param>
    public static DocumentLabels Labels(DocumentLabels labels, InvoiceTemplate template, bool editable)
    {
        var wording = editable ? Wording with { Numbers = null, HomeCurrency = null } : Wording;
        var caps = DocumentLabels.IsAllCaps(labels.HeaderText ?? template.HeaderText);
        if (labels.IsQuote)
            return labels with
            {
                HeaderText = caps ? "PRESUPUESTO" : "Presupuesto",
                DocumentName = "Presupuesto",
                NumberLabel = "Nº de presupuesto",
                ReceiptNumberLabel = "Nº de presupuesto",
                DueDateLabel = "Válido hasta",
                DueLabelShort = "Válido hasta",
                DueLabelShortUpper = "VÁLIDO HASTA",
                TotalTaxLabel = "IVA",
                Wording = wording with { Due = "Válido hasta" }
            };

        var invoice = labels.DocumentName == DocumentLabels.Invoice.DocumentName && labels.NumberLabel == DocumentLabels.Invoice.NumberLabel;
        var name = invoice ? "Factura" : "Factura rectificativa";
        return labels with
        {
            HeaderText = !invoice ? caps ? name.ToUpperInvariant() : name
                : labels.HeaderText ?? (FactoryHeadings.Contains(template.HeaderText.Trim()) ? caps ? "FACTURA" : "Factura" : null),
            DocumentName = name,
            NumberLabel = "Nº de factura",
            ReceiptNumberLabel = "Nº de factura",
            DueDateLabel = "Vencimiento",
            DueLabelShort = "Vencimiento",
            DueLabelShortUpper = "VENCIMIENTO",
            TotalTaxLabel = "IVA",
            Wording = wording
        };
    }

    /// <summary>Fills the template's tax number, address, withholding and top slots with a Spanish business's particulars.</summary>
    public static void AddTo(Dictionary<string, object?> context, Invoice invoice, Customer? customer, CompanyData data, DocumentLabels labels, bool editable)
    {
        var w = labels.Wording;
        var company = data.Settings.Company;
        if (SpainCompany.Nif(data) is { } nif)
            context["CompanyTaxNumbers"] = "NIF: " + nif;
        if (!string.IsNullOrWhiteSpace(customer?.TaxNumber))
            context["CustomerTaxNumberLine"] = "NIF: " + customer.TaxNumber.Trim();
        if (customer?.Address is { } address && CustomerAddress(address) is { } customerAddress)
            context["CustomerAddress"] = customerAddress;
        // RD 1619/2012 article 6.1.d names the recipient by its razón social, so a company customer prints under the company's name alone.
        if (!string.IsNullOrWhiteSpace(customer?.CompanyName))
        {
            context["CustomerName"] = customer.CompanyName.Trim();
            context["CustomerCompanyName"] = null;
        }

        // RD 1619/2012 article 6.1.e wants both addresses, so the template's switches cannot hide the issuer's.
        if (!string.IsNullOrWhiteSpace(company.Address))
            context["ShowCompanyAddress"] = true;
        if (!string.IsNullOrWhiteSpace(company.City))
        {
            context["ShowCompanyCity"] = true;
            context["ShowCompanyProvinceState"] = false;
            context["ShowCompanyCountry"] = false;
            if (!string.IsNullOrWhiteSpace(company.PostalCode))
                context["CompanyCity"] = $"{company.PostalCode.Trim()} {company.City.Trim()}";
        }

        if (context["TaxNotes"] is List<Dictionary<string, object?>> taxNotes)
            foreach (var taxNote in taxNotes.Where(n => n["NoteText"] as string == InvoiceHtmlRenderer.ReverseChargeNote))
                taxNote["NoteText"] = "Inversión del sujeto pasivo (artículo 84.Uno.2º de la Ley del IVA).";

        if (context["FooterOrNotes"] is string footer && FactoryFooters.Contains(footer.Trim()))
            context["FooterOrNotes"] = "Gracias por su confianza.";

        if (editable)
            return;

        var symbol = context["CurrencySymbol"] as string ?? "€";
        string Money(decimal amount) => w.Money(amount, symbol, 2, invoice.OriginalCurrency);

        string Signed(decimal amount) => amount < 0 ? "-" + Money(-amount) : Money(amount);

        var note = data.CorrectionNotes?.FirstOrDefault(n => n.Id == invoice.Id);
        if (note?.Kind == DocumentKind.CreditNote)
            Negate(context);
        if (note is { IrpfChange: not 0 } && data.Invoices.FirstOrDefault(i => i.Id == note.InvoiceId)?.Spain is { } corrected)
        {
            context["ShowTotal"] = true;
            context["WithholdingRows"] = new List<Dictionary<string, object?>>
            {
                new() { ["WithholdingLabel"] = $"Retención IRPF {w.Percent(corrected.IrpfRate)}", ["WithholdingAmount"] = Signed(-note.IrpfChange) }
            };
            context["AmountToPay"] = Signed(NoteSign(note) * note.Total - note.IrpfChange) + w.CodeSuffix(invoice.OriginalCurrency);
        }
        else if (note == null && !labels.IsQuote && invoice.Spain is { IrpfAmount: > 0 } irpf)
        {
            context["ShowTotal"] = true;
            context["WithholdingRows"] = new List<Dictionary<string, object?>>
            {
                new() { ["WithholdingLabel"] = $"Retención IRPF {w.Percent(irpf.IrpfRate)}", ["WithholdingAmount"] = "-" + Money(irpf.IrpfAmount) }
            };
        }

        var record = note?.EInvoice ?? invoice.EInvoice;
        if (record is { Country: EInvoiceCountry.Spain } && record.Status is not (EInvoiceStatus.Rejected or EInvoiceStatus.NotNeeded)
            && EInvoiceCountries.Of(data) == EInvoiceCountry.Spain)
        {
            var total = note == null ? invoice.Total : NoteSign(note) * note.Total;
            var url = record.Ids.QrUrl ?? Verifactu.QrUrl(SpainCompany.Nif(data) ?? "", invoice.InvoiceNumber, invoice.IssueDate, total, record.Environment);
            context["ShowTopMarks"] = true;
            context["TopMarksHtml"] = QrHtml(url);
        }
    }

    // Spanish addresses keep the number with the street and put the postcode before the town, as in "Calle Mayor, 5" over "28013 Madrid".
    private static string? CustomerAddress(Models.Common.Address address)
    {
        var town = string.Join(" ", new[] { address.ZipCode, address.City }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));
        var country = address.Country?.Trim() ?? "";
        var abroad = country.Length > 0 && !country.Equals("Spain", StringComparison.OrdinalIgnoreCase)
            && !country.Equals("España", StringComparison.OrdinalIgnoreCase) && !country.Equals("ES", StringComparison.OrdinalIgnoreCase);
        var lines = new[] { address.Street, town, address.State, abroad ? country : null }
            .Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => WebUtility.HtmlEncode(l!.Trim())).ToList();
        return lines.Count == 0 ? null : string.Join("<br>", lines);
    }

    private static decimal NoteSign(CorrectionNote note) => note.Kind == DocumentKind.CreditNote ? -1m : 1m;

    // A factura rectificativa por diferencias that takes an amount off prints its figures below zero.
    private static void Negate(Dictionary<string, object?> context)
    {
        foreach (var key in new[] { "Subtotal", "Total", "TaxAmount" })
            if (context[key] is string value)
                context[key] = "-" + value;
        if (context["TaxPartRows"] is List<Dictionary<string, object?>> parts)
            foreach (var part in parts)
                part["PartAmount"] = "-" + part["PartAmount"];
        if (context["LineItems"] is List<Dictionary<string, object?>> lines)
            foreach (var line in lines)
            {
                line["UnitPrice"] = "-" + line["UnitPrice"];
                line["Amount"] = "-" + line["Amount"];
            }
    }

    /// <summary>Orden HAC/1177/2024 article 21: the QR code, 30 to 40 mm wide (30 here, to leave room for the invoice), centred at the start of the invoice, with "QR tributario:" above it and "VERI*FACTU" below in type no smaller than the rest of the invoice.</summary>
    public static string QrHtml(string url)
    {
        static string E(string text) => WebUtility.HtmlEncode(text);
        var s = new StringBuilder();
        s.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse: collapse; margin: 0 auto;\"><tr><td style=\"text-align: center;\">");
        s.Append($"<div style=\"font-size: 14px; color: #111827; padding-bottom: 2px;\">{E(Verifactu.QrHeading)}</div>");
        s.Append($"<img src=\"{IndiaInvoiceHtml.QrDataUri(url)}\" alt=\"QR tributario\" style=\"display: block; width: 30mm; height: 30mm; margin: 0 auto;\">");
        s.Append($"<div style=\"font-size: 14px; font-weight: 700; color: #111827; letter-spacing: 0.4px; padding-top: 2px;\">{E(Verifactu.QrMark)}</div>");
        s.Append("</td></tr></table>");
        return s.ToString();
    }

    private static DocumentWording Spanish() => new()
    {
        Language = "es",
        BillTo = "Cliente",
        SoldTo = "Cliente",
        IssueDate = "Fecha de expedición",
        Date = "Fecha",
        Issued = "Expedida",
        Due = "Vencimiento",
        ReceiptDate = "Fecha",
        Overdue = "Vencida",
        Description = "Concepto",
        Quantity = "Cant.",
        Price = "Precio",
        Rate = "Precio",
        UnitPrice = "Precio unitario",
        Amount = "Importe",
        Subtotal = "Base imponible",
        Shipping = "Envío",
        SecurityDeposit = "Fianza",
        Discount = "Descuento",
        AmountPaid = "Pagado",
        Paid = "Pagado",
        Credit = "Abonado",
        WrittenOff = "Incobrable",
        Total = "Total factura",
        AmountToPay = "Total a pagar",
        PaymentInstructions = "Forma de pago",
        TermsAndConditions = "Condiciones",
        Fee = "Recargo",
        ProcessingFee = "Comisión de pago ({0})",
        PaymentProcessingFee = "Comisión de pago",
        PricesIncludeTax = "Precios con IVA incluido.",
        TaxName = "IVA",
        TaxWords = new Words(),
        Units = Units,
        DateFormat = "dd/MM/yyyy",
        Numbers = Numbers,
        HomeCurrency = "EUR"
    };

    private static NumberFormatInfo SpanishNumbers()
    {
        var numbers = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        numbers.NumberGroupSeparator = ".";
        numbers.NumberDecimalSeparator = ",";
        return NumberFormatInfo.ReadOnly(numbers);
    }

    /// <summary>The Spanish for the tax wording the renderer prints.</summary>
    private sealed class Words : ITranslationProvider
    {
        private static readonly Dictionary<string, string> Common = new(StringComparer.Ordinal)
        {
            ["Reverse charge"] = "Inversión del sujeto pasivo",
            ["Exempt"] = "Exento",
            ["Outside the scope of tax"] = "No sujeto",
            ["Rate"] = "Tipo",
            ["Net"] = "Base",
            ["{0} in {1}"] = "{0} en {1}",
            ["Exchange rate on {0}"] = "Tipo de cambio del {0}",
            ["VAT number"] = "NIF",
            ["Tax number"] = "NIF",
            ["Date of supply"] = "Fecha de operación",
            ["Corrects invoice"] = "Factura rectificada",
            ["Reason"] = "Motivo de la rectificación"
        };

        public string Translate(string text) => Common.GetValueOrDefault(text, text);
    }
}
