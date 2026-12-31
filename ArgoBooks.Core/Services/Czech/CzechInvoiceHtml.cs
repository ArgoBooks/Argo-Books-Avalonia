using System.Globalization;
using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>What a Czech invoice adds to the template: the Czech wording, amounts and dates, the particulars the VAT Act and the Civil Code ask for, and the QR Platba code.</summary>
public static class CzechInvoiceHtml
{
    /// <summary>The line a reverse-charge invoice must carry, word for word, under § 29(2)(c) of the VAT Act.</summary>
    public const string ReverseChargeNote = "daň odvede zákazník";

    // Czech writes "12 500,00"; the space is a non-breaking one so an amount never wraps across two lines.
    private static readonly NumberFormatInfo Numbers = CzechNumbers();

    private static readonly HashSet<string> FactoryHeadings = new(StringComparer.Ordinal) { "INVOICE", "Invoice", "SALES RECEIPT" };

    private static readonly HashSet<string> FactoryFooters = new(StringComparer.Ordinal) { "Thank you for your business!", "Thank you for your business." };

    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["L"] = "l", ["mL"] = "ml", ["Box"] = "krab.", ["Pack"] = "bal.", ["hr"] = "hod", ["day"] = "den"
    };

    private static readonly DocumentWording PayerWording = Czech(payer: true);
    private static readonly DocumentWording NonPayerWording = Czech(payer: false);

    /// <summary>The Czech wording, amounts and dates, for a VAT payer, whose supply date is the date of the taxable supply, or for a business that is not one.</summary>
    public static DocumentWording Wording(bool vatPayer) => vatPayer ? PayerWording : NonPayerWording;

    /// <summary>The labels a Czech company's document prints with: Czech for an invoice or quote when the template prints in Czech, and the tax summary a VAT payer owes in either language.</summary>
    /// <param name="editable">True for the editor's paper, whose own script reads and writes its amounts in the app's format, so only its words and dates turn Czech.</param>
    public static DocumentLabels Labels(DocumentLabels labels, InvoiceTemplate template, CompanyData data, bool editable)
    {
        var payer = CzechIds.IsVatPayer(data);
        var invoice = labels.DocumentName == DocumentLabels.Invoice.DocumentName && labels.NumberLabel == DocumentLabels.Invoice.NumberLabel;
        labels = labels with { ShowsTaxBaseAtEveryRate = payer };
        if (!template.PrintInCzech || !(invoice || labels.IsQuote))
            return labels;

        var wording = editable ? Wording(payer) with { Numbers = null, HomeCurrency = null } : Wording(payer);
        if (labels.IsQuote)
            return labels with
            {
                HeaderText = DocumentLabels.IsAllCaps(labels.HeaderText) ? "NABÍDKA" : "Nabídka",
                DocumentName = "Nabídka",
                NumberLabel = "Číslo nabídky",
                ReceiptNumberLabel = "Číslo nabídky",
                DueDateLabel = "Platnost do",
                DueLabelShort = "Platnost do",
                DueLabelShortUpper = "PLATNOST DO",
                TotalTaxLabel = "DPH celkem",
                Wording = wording with { Due = "Platnost do" }
            };

        return labels with
        {
            HeaderText = labels.HeaderText ?? (FactoryHeadings.Contains(template.HeaderText.Trim())
                ? DocumentLabels.IsAllCaps(template.HeaderText) ? "FAKTURA" : "Faktura"
                : null),
            DocumentName = "Faktura",
            NumberLabel = "Číslo faktury",
            ReceiptNumberLabel = "Číslo faktury",
            DueDateLabel = "Datum splatnosti",
            DueLabelShort = "Splatnost",
            DueLabelShortUpper = "SPLATNOST",
            TotalTaxLabel = "DPH celkem",
            Wording = wording
        };
    }

    /// <summary>Fills the template's tax number, note, address, line and payment slots with a Czech business's particulars.</summary>
    public static void AddTo(Dictionary<string, object?> context, Invoice invoice, InvoiceTemplate template, Customer? customer, CompanyData data,
        DocumentLabels labels, bool editable, SalesTaxRulesService rules, ITranslationProvider t)
    {
        var w = labels.Wording;
        var inCzech = w.Language == "cs";
        var company = data.Settings.Company;
        var czech = company.Czech;
        var payer = CzechIds.IsVatPayer(data);
        var dic = CzechIds.Dic(data);
        var numbers = new List<string>();
        if (CzechIds.CleanIco(czech?.Ico) is { Length: 8 } ico)
            numbers.Add("IČO: " + ico);
        if (dic != null)
            numbers.Add("DIČ: " + dic);
        context["CompanyTaxNumbers"] = numbers.Count > 0 ? string.Join(" \u2022 ", numbers) : null;

        if (CustomerLine(customer) is { } customerLine)
            context["CustomerTaxNumberLine"] = customerLine;
        else if (inCzech && !string.IsNullOrWhiteSpace(customer?.TaxNumber))
            context["CustomerTaxNumberLine"] = "DIČ: " + customer.TaxNumber.Trim();

        // § 29(4)(c) of the VAT Act and § 435(1) of the Civil Code both want the registered office, so the template's switches cannot hide it.
        if (!string.IsNullOrWhiteSpace(company.Address))
            context["ShowCompanyAddress"] = true;
        if (!string.IsNullOrWhiteSpace(company.City))
        {
            context["ShowCompanyCity"] = true;
            if (!string.IsNullOrWhiteSpace(company.PostalCode))
                context["CompanyCity"] = $"{company.PostalCode.Trim()} {company.City.Trim()}";
        }

        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(czech?.RegisterEntry))
            notes.Add(czech.RegisterEntry.Trim());
        if (!payer)
            notes.Add(CzechIds.NotVatPayerLine);
        if (context["TaxNotes"] is List<Dictionary<string, object?>> taxNotes)
        {
            foreach (var note in taxNotes.Where(n => n["NoteText"] as string == InvoiceHtmlRenderer.ReverseChargeNote))
                note["NoteText"] = ReverseChargeNote;
            taxNotes.InsertRange(0, notes.Select(n => new Dictionary<string, object?> { ["NoteText"] = n }));
            context["ShowTaxNotes"] = taxNotes.Count > 0 || context["ShowTaxNotes"] is true;
        }

        if (!editable)
            AddLineNotes(context, invoice, data, w, payer, inCzech, rules);

        if (inCzech && context["FooterOrNotes"] is string footer && FactoryFooters.Contains(footer.Trim()))
            context["FooterOrNotes"] = "Děkujeme za spolupráci.";

        if (inCzech)
        {
            if (CzechIds.IsCzechia(company.Country))
                context["CompanyCountry"] = CountryName;
            if (CzechIds.IsCzechia(customer?.Address?.Country) && context["CustomerAddress"] is string address)
                context["CustomerAddress"] = string.Join("<br>", address.Split("<br>").Select(part => part == WebUtility.HtmlEncode(customer!.Address!.Country) ? CountryName : part));
        }

        if (labels.HidePaymentDetails || PaymentHtml(invoice, template, data, t, w) is not { } payment)
            return;
        var marks = context["EInvoiceMarksHtml"] as string;
        context["EInvoiceMarksHtml"] = (marks ?? "") + payment;
        context["ShowEInvoiceMarks"] = true;
    }

    // § 29(1)(i) asks for each unit price without VAT and any discount the unit price does not already hold.
    private static void AddLineNotes(Dictionary<string, object?> context, Invoice invoice, CompanyData data, DocumentWording w, bool payer, bool inCzech,
        SalesTaxRulesService rules)
    {
        if (context["LineItems"] is not List<Dictionary<string, object?>> rows)
            return;

        var symbol = context["CurrencySymbol"] as string ?? "";
        var decimals = CurrencyInfo.GetByCode(string.IsNullOrEmpty(invoice.OriginalCurrency) ? "USD" : invoice.OriginalCurrency).DecimalPlaces;
        var catalog = new TaxCodeCatalog(data, rules);
        var taxPoint = InvoiceParticulars.TaxPoint(invoice);
        for (var i = 0; i < rows.Count && i < invoice.LineItems.Count; i++)
        {
            var line = invoice.LineItems[i];
            var notes = new List<string>();
            if (line.Discount > 0)
                notes.Add($"{w.Discount} {w.Money(line.Discount, symbol, decimals, invoice.OriginalCurrency)}");
            if (payer && invoice.PricesIncludeTax && catalog.Resolve(line.TaxCodeId, taxPoint) is { Percent: > 0 } code)
            {
                var net = Math.Round(line.UnitPrice / (1 + code.Percent / 100m), decimals, MidpointRounding.AwayFromZero);
                notes.Add($"{(inCzech ? "Cena za MJ bez DPH" : "Unit price without VAT")} {w.Money(net, symbol, decimals, invoice.OriginalCurrency)}");
            }

            if (notes.Count == 0)
                continue;
            rows[i]["ItemDescription"] = string.Join(", ", notes);
            rows[i]["ShowItemDescriptions"] = true;
        }
    }

    /// <summary>The country's name as a Czech invoice prints it.</summary>
    public const string CountryName = "Česká republika";

    // Czech amounts such as "12 500,00 Kč" are wide, so the description column keeps a third of the table and the column headings stay on one line.
    private const string DescriptionStyle = "<style>td:has(> span[data-field=\"description\"]) { width: 34%; } th, table:has(span[data-field=\"description\"]) > tbody > tr:first-child:not(:has(span[data-field])) > td { white-space: nowrap; }</style>";

    /// <summary>The page with the line descriptions given room beside Czech amounts.</summary>
    public static string WidenDescriptions(string page)
    {
        var head = page.IndexOf("</head>", StringComparison.Ordinal);
        return head < 0 ? page : page.Insert(head, DescriptionStyle);
    }

    /// <summary>The customer's IČO and DIČ as a Czech invoice prints them, or null when the customer has no IČO.</summary>
    public static string? CustomerLine(Customer? customer)
    {
        if (CzechIds.CleanIco(customer?.EInvoicing?.LegalId) is not { Length: 8 } ico)
            return null;
        return string.IsNullOrWhiteSpace(customer!.TaxNumber) ? "IČO: " + ico : $"IČO: {ico} \u2022 DIČ: {customer.TaxNumber.Trim()}";
    }

    /// <summary>The bank details and QR Platba code for what is still owed, or null when the invoice is not in crowns, nothing is owed or no account is set.</summary>
    public static string? PaymentHtml(Invoice invoice, InvoiceTemplate template, CompanyData data, ITranslationProvider t, DocumentWording? wording = null)
    {
        if (CzechBankAccounts.Parse(data.Settings.Company.Czech?.BankAccount) is not { } account
            || !string.Equals(invoice.OriginalCurrency, "CZK", StringComparison.OrdinalIgnoreCase) || invoice.Balance <= 0)
            return null;

        static string E(string text) => WebUtility.HtmlEncode(text);
        var iban = CzechBankAccounts.Iban(account);
        var symbol = QrPlatba.VariableSymbol(invoice.InvoiceNumber);
        var color = E(template.TextColor);
        var amount = wording?.Numbers != null
            ? wording.Money(invoice.Balance, CurrencyInfo.GetSymbol("CZK"), 2, "CZK")
            : invoice.Balance.ToString("N2", CultureInfo.InvariantCulture) + " CZK";
        var rows = new List<(string Label, string Value)>
        {
            (t.Translate("Bank account"), account.ToString()),
            ("IBAN", CzechBankAccounts.Grouped(iban))
        };
        if (symbol != null)
            rows.Add((t.Translate("Variable symbol"), symbol));
        rows.Add((t.Translate("Amount to pay"), amount));

        var s = new StringBuilder();
        s.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse: collapse; margin-top: 4px;\"><tr>");
        if (template.ShowQrPlatba)
        {
            var spayd = QrPlatba.Spayd(iban, invoice.Balance, symbol, invoice.DueDate, "Faktura " + invoice.InvoiceNumber);
            s.Append("<td style=\"vertical-align: top; padding-right: 16px; text-align: center;\">");
            s.Append($"<div style=\"border: 1px solid {color}; border-radius: 4px; padding: 5px 5px 3px 5px; background-color: #ffffff;\">");
            s.Append($"<img src=\"{IndiaInvoiceHtml.QrDataUri(spayd)}\" alt=\"QR Platba\" width=\"108\" height=\"108\" style=\"display: block;\">");
            s.Append($"<div style=\"font-size: 11px; font-weight: 700; color: #111827; letter-spacing: 0.3px; padding-top: 2px;\">{E(QrPlatba.Caption)}</div></div></td>");
        }
        s.Append("<td style=\"vertical-align: top;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse: collapse;\">");
        foreach (var (label, value) in rows)
            s.Append($"<tr><td style=\"padding: 2px 14px 2px 0; font-size: 12px; color: {color}; opacity: 0.75; white-space: nowrap;\">{E(label)}</td><td style=\"padding: 2px 0; font-size: 12px; font-weight: 600; color: {color}; white-space: nowrap;\">{E(value)}</td></tr>");
        s.Append("</table></td></tr></table>");
        return s.ToString();
    }

    /// <summary>The sample invoice and customer the template designer previews for a Czech company: two lines in crowns, taxed the way the company's VAT state taxes them.</summary>
    public static (Invoice Invoice, Customer Customer) PreviewSample(InvoiceTemplate template, CompanyData data, SalesTaxRulesService rules)
    {
        var inCzech = template.PrintInCzech;
        var payer = CzechIds.IsVatPayer(data);
        var today = DateTime.Today;
        var number = $"{today.Year}001";
        var codeId = payer ? "CZ:standard" : "CZ:none";
        List<LineItem> lines =
        [
            new() { Description = inCzech ? "Ukázková položka 1" : "Example Product 1", Quantity = 1, UnitPrice = 12_500m, TaxCodeId = codeId },
            new() { Description = inCzech ? "Ukázková položka 2" : "Example Product 2", Quantity = 6, UnitPrice = 950m, Unit = "hr", TaxCodeId = codeId }
        ];
        var subtotal = InvoiceMath.Subtotal(lines);
        var parts = payer && new TaxCodeCatalog(data, rules).Resolve(codeId, today) is { } code ? TaxPartMath.Compute(code, subtotal, false) : [];
        var tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = number,
            InvoiceNumber = number,
            IssueDate = today,
            DueDate = today.AddDays(14),
            OriginalCurrency = "CZK",
            LineItems = lines,
            Subtotal = subtotal,
            TaxRate = parts.Sum(p => p.Percent),
            TaxAmount = tax,
            TaxParts = parts,
            Total = subtotal + tax,
            Balance = subtotal + tax,
            Notes = template.DefaultNotes
        };
        var customer = new Customer
        {
            Name = inCzech ? "Ukázkový odběratel s.r.o." : "Example Customer s.r.o.",
            Address = new Address { Street = inCzech ? "Ukázková 1" : "1 Example Street", City = "Brno", ZipCode = "602 00", Country = "Czechia" },
            TaxNumber = "CZ12345679",
            EInvoicing = new CustomerEInvoiceDetails { LegalId = "12345679" }
        };
        return (invoice, customer);
    }

    private static DocumentWording Czech(bool payer) => new()
    {
        Language = "cs",
        BillTo = "Odběratel",
        SoldTo = "Odběratel",
        IssueDate = "Datum vystavení",
        Date = "Datum vystavení",
        Issued = "Vystaveno",
        Due = "Splatnost",
        ReceiptDate = "Datum vystavení",
        Overdue = "Po splatnosti",
        Description = "Popis",
        Quantity = "Počet",
        Price = "Cena za MJ",
        Rate = "Cena za MJ",
        UnitPrice = "Cena za MJ",
        Amount = "Celkem",
        Subtotal = "Mezisoučet",
        Shipping = "Doprava",
        SecurityDeposit = "Kauce",
        Discount = "Sleva",
        AmountPaid = "Uhrazeno",
        Paid = "Uhrazeno",
        Credit = "Dobropis",
        WrittenOff = "Odepsáno",
        Total = "Celkem",
        AmountToPay = "K úhradě",
        PaymentInstructions = "Platební údaje",
        TermsAndConditions = "Obchodní podmínky",
        Fee = "Poplatek",
        ProcessingFee = "Poplatek za platbu ({0})",
        PaymentProcessingFee = "Poplatek za platbu",
        PricesIncludeTax = "Ceny jsou uvedeny včetně DPH.",
        TaxName = "DPH",
        TaxWords = new Words(payer),
        Units = Units,
        DateFormat = "dd.MM.yyyy",
        Numbers = Numbers,
        HomeCurrency = "CZK"
    };

    private static NumberFormatInfo CzechNumbers()
    {
        var numbers = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        numbers.NumberGroupSeparator = "\u00A0";
        numbers.NumberDecimalSeparator = ",";
        return NumberFormatInfo.ReadOnly(numbers);
    }

    /// <summary>The Czech for the tax wording the renderer and the payment box print.</summary>
    private sealed class Words(bool payer) : ITranslationProvider
    {
        private static readonly Dictionary<string, string> Common = new(StringComparer.Ordinal)
        {
            ["Reverse charge"] = "PDP",
            ["Exempt"] = "Osvobozeno",
            ["Outside the scope of tax"] = "Mimo předmět DPH",
            ["Rate"] = "Sazba",
            ["Net"] = "Základ",
            ["{0} in {1}"] = "{0} v {1}",
            ["Exchange rate on {0}"] = "Kurz ze dne {0}",
            ["{0} rate on {1}"] = "Kurz {0} ze dne {1}",
            ["CNB"] = "ČNB",
            ["VAT number"] = "DIČ",
            ["Tax number"] = "DIČ",
            ["Bank account"] = "Číslo účtu",
            ["Variable symbol"] = "Variabilní symbol",
            ["Amount to pay"] = "Částka k úhradě"
        };

        // A business that is not a VAT payer makes no taxable supply, so its date is simply the date of supply.
        public string Translate(string text) => text == "Date of supply"
            ? payer ? "Datum zdanitelného plnění" : "Datum plnění"
            : Common.GetValueOrDefault(text, text);
    }
}
