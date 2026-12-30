using System.Globalization;
using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.InvoiceTemplates;

/// <summary>The blocks an Indian GST document prints in place of a template's own, built once so every template prints them alike in its own colours.</summary>
public static class IndiaInvoiceHtml
{
    /// <summary>The paper width an Indian document needs for its HSN, unit and tax columns.</summary>
    public const int PaperWidth = 700;

    /// <summary>The label on each copy when a template prints three.</summary>
    public static IReadOnlyList<string> ThreeCopyLabels { get; } = ["ORIGINAL FOR RECIPIENT", "DUPLICATE FOR TRANSPORTER", "TRIPLICATE FOR SUPPLIER"];

    // Labels and other secondary text, a step lighter than any template's text colour.
    private const string Muted = "#6B7280";

    // Union territories without a legislature charge UTGST in place of SGST.
    internal static readonly HashSet<string> UtgstCodes = ["04", "26", "31", "35", "38"];

    /// <summary>The title an Indian document prints in its header.</summary>
    public static string Title(IndiaDocumentKind kind) => kind switch
    {
        IndiaDocumentKind.BillOfSupply => "BILL OF SUPPLY",
        IndiaDocumentKind.Invoice => "INVOICE",
        IndiaDocumentKind.CreditNote => "CREDIT NOTE",
        IndiaDocumentKind.DebitNote => "DEBIT NOTE",
        IndiaDocumentKind.PaymentVoucher => "PAYMENT VOUCHER",
        _ => "TAX INVOICE"
    };

    /// <summary>The copy labels to print, one document for each; a single null prints the document once with none.</summary>
    public static IReadOnlyList<string?> CopyLabels(IndiaInvoiceDetails india, InvoiceTemplate template) =>
        india.Kind switch
        {
            IndiaDocumentKind.SelfInvoice => ["SELF-INVOICE, REVERSE CHARGE"],
            IndiaDocumentKind.PaymentVoucher => [null],
            _ => template.CopyLabel switch
            {
                IndiaCopyLabel.None => [null],
                IndiaCopyLabel.ThreeCopies => [.. ThreeCopyLabels],
                _ => [ThreeCopyLabels[0]]
            }
        };

    /// <summary>The template values an Indian document fills in, added to the context the template is rendered from.</summary>
    public static void AddTo(Dictionary<string, object?> context, Invoice invoice, InvoiceTemplate template, Customer? party,
        CompanyInfo company, IndiaInvoiceDetails india, bool editable, string? copyLabel, string logoSrc)
    {
        var page = new Page(invoice, template, party, company, india, editable, copyLabel, logoSrc);
        context["IsIndia"] = true;
        context["PaperWidth"] = PaperWidth.ToString(CultureInfo.InvariantCulture);
        context["HeaderText"] = Title(india.Kind);
        context["IndiaHeaderHtml"] = page.Header();
        context["IndiaInfoHtml"] = page.Info();
        context["IndiaLinesHtml"] = page.Lines();
        context["IndiaTotalsHtml"] = page.Totals();
        // The header already carries the address and GSTIN, so the footer keeps only the thank-you and the contact details.
        context["ShowCompanyAddress"] = false;
        context["ShowCompanyCity"] = false;
        context["ShowCompanyProvinceState"] = false;
        context["ShowCompanyCountry"] = false;
        context["CompanyTaxNumbers"] = null;
        context["ShowTaxNotes"] = false;
        context["ShowPaymentInstructions"] = false;
        if (india.Kind is IndiaDocumentKind.SelfInvoice or IndiaDocumentKind.PaymentVoucher)
            context["FooterOrNotes"] = "";
    }

    /// <summary>The plain UPI payment link a QR code holds, which any UPI app can pay.</summary>
    // UPI apps read the ID with its @ as written, the way every UPI QR prints it.
    public static string UpiLink(string upiId, string payee, decimal amount, string note) =>
        "upi://pay?pa=" + Uri.EscapeDataString(upiId.Trim()).Replace("%40", "@") + "&pn=" + Uri.EscapeDataString(payee)
        + "&am=" + amount.ToString("0.00", CultureInfo.InvariantCulture) + "&cu=INR&tn=" + Uri.EscapeDataString(note);

    /// <summary>A QR code as a PNG data address an img tag can show.</summary>
    public static string QrDataUri(string payload) =>
        "data:image/png;base64," + Convert.ToBase64String(QrCodes.Png(payload, pixelsPerModule: 8));

    /// <summary>The amount in words, in the Indian system for rupees and in millions for any other currency.</summary>
    public static string InWords(decimal amount, string currency)
    {
        if (MoneyFormat.IsRupees(currency))
            return IndianNumbers.InWords(amount);

        var rounded = Math.Round(Math.Abs(amount), 2, MidpointRounding.AwayFromZero);
        var whole = decimal.Truncate(rounded);
        var cents = (int)((rounded - whole) * 100);
        var name = CurrencyInfo.GetByCode(currency).Name;
        var text = $"{name}{(name.EndsWith('s') ? "" : "s")} {MillionWords(whole)}";
        return (cents > 0 ? $"{text} and {IndianNumbers.Words(cents)} Cents" : text) + " Only";
    }

    private static string MillionWords(decimal number)
    {
        if (number == 0)
            return IndianNumbers.Words(0);
        var parts = new List<string>();
        foreach (var (size, name) in new[] { (1_000_000_000m, "Billion"), (1_000_000m, "Million"), (1_000m, "Thousand") })
        {
            var count = decimal.Truncate(number / size);
            if (count > 0)
                parts.Add($"{MillionWords(count)} {name}");
            number -= count * size;
        }
        if (number > 0)
            parts.Add(IndianNumbers.Words(number));
        return string.Join(" ", parts);
    }

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string Date(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    private static string Iso(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Percent(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    /// <summary>One tax column of the document: CGST, SGST or UTGST at half the rate, or IGST at the whole rate.</summary>
    private sealed record TaxColumn(string Name, decimal Share);

    /// <summary>One line's figures: its amount before GST, and the GST on it in each column.</summary>
    private sealed record Row(LineItem Item, IndiaLineDetails Details, decimal Taxable, decimal[] Tax);

    /// <summary>One document's figures and the HTML of its blocks.</summary>
    private sealed class Page
    {
        private readonly Invoice _invoice;
        private readonly InvoiceTemplate _template;
        private readonly Customer? _party;
        private readonly CompanyInfo _company;
        private readonly IndiaInvoiceDetails _india;
        private readonly bool _editable;
        private readonly string? _copyLabel;
        private readonly string _logoSrc;
        private readonly string _currency;
        private readonly string _text;
        private readonly string _line;
        private readonly string _primary;
        private readonly string _heading;
        private readonly IReadOnlyList<TaxColumn> _columns;
        private readonly List<Row> _rows;
        private readonly bool _inclusive;
        private readonly List<(InvoiceTcs Tcs, string Key)> _tcs;
        // The Professional template prints a coloured banner; the others print the header on the paper in their own colours.
        private readonly bool _banner;
        // The Ribbon template pads its own content beside the ribbon, so its blocks add no side padding of their own.
        private readonly string _pad;

        public Page(Invoice invoice, InvoiceTemplate template, Customer? party, CompanyInfo company, IndiaInvoiceDetails india,
            bool editable, string? copyLabel, string logoSrc)
        {
            _invoice = invoice;
            _template = template;
            _party = party;
            _company = company;
            _india = india;
            _editable = editable;
            _copyLabel = copyLabel;
            _logoSrc = logoSrc;
            _currency = string.IsNullOrEmpty(invoice.OriginalCurrency) ? "INR" : invoice.OriginalCurrency;
            _text = E(template.TextColor);
            _line = E(template.SecondaryColor);
            _primary = E(template.PrimaryColor);
            _heading = E(string.IsNullOrEmpty(template.HeaderColor) ? template.PrimaryColor : template.HeaderColor);
            _banner = template.BaseTemplate == InvoiceTemplateType.Professional;
            _pad = template.BaseTemplate == InvoiceTemplateType.Ribbon ? "0" : "30px";

            _columns = !ChargesGst ? []
                : india.PlaceOfSupply.Code == india.State.Code
                    ? [new TaxColumn("CGST", 0.5m), new TaxColumn(UtgstCodes.Contains(india.State.Code) ? "UTGST" : "SGST", 0.5m)]
                    : [new TaxColumn("IGST", 1m)];
            // Prices that include the tax are split so the taxable value and the GST add back up to what was charged.
            _inclusive = invoice.PricesIncludeTax && ChargesGst && !india.ReverseCharge;
            var rows = invoice.LineItems.Select((item, i) =>
            {
                var details = i < india.Lines.Count ? india.Lines[i] : new IndiaLineDetails("", null, 0);
                var taxable = Services.India.IndiaInvoices.Taxable(item, details.GstRate, _inclusive);
                return new Row(item, details, taxable, _columns.Select(c => TaxOn(taxable, details.GstRate, c)).ToArray());
            }).ToList();
            _rows = _inclusive ? AddingUpToTheRates(rows) : rows;
            _tcs = TcsRows();
        }

        // The editor also keeps a hidden row for each kind of TCS goods its lines carry, so typing can show one without printing the paper again.
        private List<(InvoiceTcs Tcs, string Key)> TcsRows()
        {
            if (!LiveTotals)
                return [];
            var rows = (_invoice.India?.Tcs ?? []).Where(t => t.Tcs > 0).Select(t => (t, TcsKey(t.Goods))).ToList();
            if (!_editable)
                return rows;
            foreach (var mark in _india.Lines.Select(l => l.Tcs).OfType<TcsLineMark>().DistinctBy(m => m.Goods))
            {
                if (rows.All(r => r.Item1.Goods != mark.Goods))
                    rows.Add((new InvoiceTcs { Goods = mark.Goods, Rate = mark.Rate, NoPan = mark.NoPan }, TcsKey(mark.Goods)));
            }
            return rows;
        }

        private static string TcsKey(Models.India.TcsGoods goods) => "tcs-" + goods;

        private static string TcsName(Models.India.TcsGoods goods) => goods switch
        {
            Models.India.TcsGoods.ForestProduce => "forest produce",
            Models.India.TcsGoods.Minerals => "coal, lignite or iron ore",
            Models.India.TcsGoods.MotorVehicle => "motor vehicle",
            Models.India.TcsGoods.Timber => "timber",
            _ => "scrap"
        };

        private decimal TcsTotal => _tcs.Sum(t => t.Tcs.Tcs);

        private static decimal TaxOn(decimal taxable, decimal rate, TaxColumn column) =>
            Math.Round(taxable * rate * column.Share / 100, 2, MidpointRounding.AwayFromZero);

        // Tax inside prices is taken out of the rate's whole amount and rounded once, as the books record it, so the taxable value is what is left.
        private decimal TaxOf(IEnumerable<Row> rows, decimal rate, TaxColumn column) =>
            _inclusive
                ? Math.Round(rows.Sum(r => r.Item.Subtotal) * rate * column.Share / (100 + rate), 2, MidpointRounding.AwayFromZero)
                : TaxOn(rows.Sum(r => r.Taxable), rate, column);

        // Each line's taxable value is rounded on its own, so the paisa left over against its rate's taxable value goes on the largest line.
        private List<Row> AddingUpToTheRates(List<Row> rows)
        {
            foreach (var group in rows.GroupBy(r => r.Details.GstRate).Where(g => g.Key != 0))
            {
                var taxable = group.Sum(r => r.Item.Subtotal) - _columns.Sum(c => TaxOf(group, group.Key, c));
                var leftover = taxable - group.Sum(r => r.Taxable);
                if (leftover == 0)
                    continue;
                var largest = group.MaxBy(r => r.Taxable)!;
                rows[rows.IndexOf(largest)] = largest with { Taxable = largest.Taxable + leftover };
            }
            return rows;
        }

        private bool IsExport => _india.PlaceOfSupply.Code == GstStates.OtherCountryCode;

        private bool IsNote => _india.Kind is IndiaDocumentKind.CreditNote or IndiaDocumentKind.DebitNote;

        private bool ChargesGst =>
            _india.Kind is not (IndiaDocumentKind.BillOfSupply or IndiaDocumentKind.Invoice) && !IsExport && !_india.WithoutGst;

        private bool AsksForMoney =>
            _india.Kind is IndiaDocumentKind.TaxInvoice or IndiaDocumentKind.BillOfSupply or IndiaDocumentKind.Invoice or IndiaDocumentKind.DebitNote;

        private decimal Taxable => _rows.Sum(r => r.Taxable);

        private decimal Tax => TaxRows().Sum(r => r.Amount);

        // Under reverse charge the recipient pays the GST to the government, so it stays out of what is billed.
        private decimal Billed => _india.ReverseCharge || _india.Kind == IndiaDocumentKind.PaymentVoucher ? Taxable : Taxable + Tax;

        // A saved total within a rupee of the figures is what the customer owes, so its rounding is the one printed.
        private decimal RoundOff =>
            _invoice.Total > 0 && Math.Abs(_invoice.Total - TcsTotal - Billed) < 1m ? _invoice.Total - TcsTotal - Billed
            : _template.RoundToWholeRupees && MoneyFormat.IsRupees(_currency) ? Math.Round(Billed, 0, MidpointRounding.AwayFromZero) - Billed
            : 0m;

        // TCS is collected on top of the goods and their GST, in whole rupees, so it sits outside the round-off.
        private decimal Total => Billed + RoundOff + TcsTotal;

        private decimal Balance => Math.Max(0m, Total - _invoice.AmountPaid - _invoice.AmountCredited - _invoice.AmountWrittenOff);

        private string Num(decimal amount) => MoneyFormat.Number(amount, _currency, CurrencyInfo.GetByCode(_currency).DecimalPlaces);

        private string Money(decimal amount) => (amount < 0 ? "-" : "") + CurrencyInfo.GetSymbol(_currency) + Num(Math.Abs(amount));

        private string Rupees(decimal amount) => (amount < 0 ? "-₹" : "₹") + MoneyFormat.Number(Math.Abs(amount), "INR");

        // A note's editor changes only how much each line takes off or adds; everything else comes from the invoice.
        private string Field(string name, string text, int? index = null, string? iso = null) =>
            !_editable || (IsNote && name is not ("quantity" or "amount")) ? E(text)
                : $"<span data-field=\"{name}\"{(index is { } i ? $" data-line-index=\"{i}\"" : "")}{(iso != null ? $" data-iso=\"{iso}\"" : "")}>{E(text)}</span>";

        private string Label(string text, string extra = "") =>
            $"<p style=\"margin: 0 0 6px 0; font-size: 11px; font-weight: 600; color: {Muted}; text-transform: uppercase; letter-spacing: 0.6px;{extra}\">{E(text)}</p>";

        public string Header()
        {
            var light = _banner ? "#ffffff" : _text;
            var soft = _banner ? "rgba(255,255,255,0.88)" : _text;
            var title = _banner ? "#ffffff" : _heading;
            var box = _banner
                ? $"background-color: {_primary}; padding: 20px {_pad}; border-radius: 8px 8px 0 0;"
                : $"padding: 24px {_pad} 16px {_pad}; border-bottom: 2px solid {_primary};";
            var s = new StringBuilder();
            s.Append($"<tr><td style=\"{box}\">");
            s.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\"><tr><td style=\"vertical-align: top;\">");
            s.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\"><tr>");
            if (!string.IsNullOrEmpty(_logoSrc))
            {
                s.Append("<td style=\"vertical-align: top; padding-right: 14px;\">");
                s.Append($"<img src=\"{_logoSrc}\" alt=\"Company Logo\" data-logo=\"1\" style=\"display: block; max-width: {_template.LogoWidth}px; max-height: 58px; width: auto; height: auto; object-fit: contain;\">");
                s.Append("</td>");
            }
            s.Append("<td style=\"vertical-align: top;\">");
            s.Append($"<div data-logo-slot=\"1\" style=\"font-size: 21px; font-weight: bold; color: {(_banner ? "#ffffff" : _heading)}; line-height: 1.2;\">{E(_company.Name)}</div>");
            var place = string.Join(" ", new[] { _company.City, _company.PostalCode }.Where(p => !string.IsNullOrWhiteSpace(p)));
            var lines = (_company.Address ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Append(place.Length > 0 ? $"{place}, {_india.State.Name}" : _india.State.Name)
                .Select(E);
            s.Append($"<div style=\"margin-top: 5px; font-size: 12px; line-height: 1.5; color: {soft};\">{string.Join("<br>", lines)}</div>");
            var gstin = _india.Gstin == null ? "" : $"<span style=\"font-weight: 600;\">GSTIN</span> {E(_india.Gstin)} &nbsp;&middot;&nbsp; ";
            s.Append($"<div style=\"margin-top: 3px; font-size: 12px; color: {light};\">{gstin}State {E(_india.State.Label)}</div>");
            if (_india.Kind == IndiaDocumentKind.BillOfSupply && _india.IsComposition)
                s.Append($"<div style=\"margin-top: 5px; font-size: 11.5px; font-style: italic; color: {soft};\">Composition taxable person, not eligible to collect tax on supplies</div>");
            s.Append("</td></tr></table></td>");
            s.Append("<td align=\"right\" style=\"vertical-align: top; padding-left: 16px;\">");
            var heading = Title(_india.Kind);
            // A long title such as PAYMENT VOUCHER is set smaller so the company name beside it stays on one line.
            s.Append($"<div style=\"font-size: {(heading.Length > 14 ? 20 : 24)}px; font-weight: bold; color: {title}; letter-spacing: 1px; white-space: nowrap;\">{E(heading)}</div>");
            if (_copyLabel != null)
                s.Append($"<div style=\"margin-top: 6px; font-size: 10.5px; font-weight: 600; letter-spacing: 1.2px; color: {soft}; white-space: nowrap;\">{E(_copyLabel)}</div>");
            s.Append("</td></tr></table></td></tr>");

            if (IsExport && _india.LutNumber != null)
            {
                s.Append($"<tr><td style=\"padding: 10px {_pad}; background-color: #eff6ff; border-bottom: 1px solid {_line}; font-size: 12.5px; color: {_heading};\">");
                s.Append($"Supply meant for export under LUT without payment of IGST &nbsp;&middot;&nbsp; <span style=\"font-weight: 600;\">LUT</span> {E(_india.LutNumber)}</td></tr>");
            }
            return s.ToString();
        }

        public string Info()
        {
            var s = new StringBuilder();
            s.Append($"<tr><td style=\"padding: 20px {_pad} 14px {_pad};\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\"><tr>");
            s.Append("<td style=\"vertical-align: top; width: 52%; padding-right: 24px;\">");
            s.Append(Label(_india.Kind switch
            {
                IndiaDocumentKind.SelfInvoice => "Supplier (unregistered)",
                IndiaDocumentKind.PaymentVoucher => "Paid to",
                _ => "Bill To"
            }));
            s.Append($"<p style=\"margin: 0 0 4px 0; font-size: 15px; font-weight: 600; color: {_text};\">{Field("customer", _party?.Name ?? "")}</p>");
            var address = PartyAddress();
            if (address.Count > 0)
                s.Append($"<p style=\"margin: 0; font-size: 13px; line-height: 1.5; color: {_text};\">{string.Join("<br>", address.Select(E))}</p>");
            if (_india.PartyGstin != null)
                s.Append($"<p style=\"margin: 5px 0 0 0; font-size: 13px; color: {_text};\"><span style=\"font-weight: 600;\">GSTIN</span> {E(_india.PartyGstin)}</p>");
            else if (_india.PartyPan != null)
                s.Append($"<p style=\"margin: 5px 0 0 0; font-size: 13px; color: {_text};\"><span style=\"font-weight: 600;\">PAN</span> {E(_india.PartyPan)}</p>");
            if (_india.PartyGstin == null && _india.PartyState != null)
                s.Append($"<p style=\"margin: 3px 0 0 0; font-size: 13px; color: {_text};\"><span style=\"font-weight: 600;\">State</span> {E(_india.PartyState.Label)}</p>");
            if (_india.ShipTo is { } shipTo && AddressLines(shipTo, GstStates.ForRegion(shipTo.State)?.Name) is { Count: > 0 } shipLines)
            {
                s.Append("<div style=\"height: 12px;\"></div>");
                s.Append(Label("Ship To"));
                s.Append($"<p style=\"margin: 0; font-size: 13px; line-height: 1.5; color: {_text};\">{string.Join("<br>", shipLines.Select(E))}</p>");
            }
            s.Append("</td><td style=\"vertical-align: top;\">");
            s.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin-left: auto;\">");
            foreach (var (label, value) in InfoRows())
            {
                s.Append($"<tr><td style=\"padding: 2px 16px 2px 0; font-size: 12.5px; color: {Muted}; white-space: nowrap;\">{E(label)}</td>");
                s.Append($"<td style=\"padding: 2px 0; font-size: 13px; color: {_text}; white-space: nowrap;\">{value}</td></tr>");
            }
            s.Append("</table></td></tr></table></td></tr>");
            return s.ToString();
        }

        private List<string> PartyAddress() =>
            _party?.Address is { } address ? AddressLines(address, _india.PartyState?.Name) : [];

        private static List<string> AddressLines(Address address, string? stateName)
        {
            var lines = address.Street.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
            var place = string.Join(" ", new[] { address.City, address.ZipCode }.Where(p => !string.IsNullOrWhiteSpace(p)));
            var region = stateName ?? address.State;
            var foreign = Services.India.IndiaInvoices.IsAbroad(address);
            var last = string.Join(", ", new[] { place, region, foreign ? address.Country : null }.Where(p => !string.IsNullOrWhiteSpace(p)));
            if (last.Length > 0)
                lines.Add(last);
            return lines;
        }

        private IEnumerable<(string Label, string Value)> InfoRows()
        {
            var number = $"<span style=\"font-weight: 600;\">{E(_invoice.InvoiceNumber)}</span>";
            var date = Field("issueDate", Date(_invoice.IssueDate), iso: Iso(_invoice.IssueDate));
            switch (_india.Kind)
            {
                case IndiaDocumentKind.CreditNote or IndiaDocumentKind.DebitNote:
                    yield return (_india.Kind == IndiaDocumentKind.CreditNote ? "Credit note no." : "Debit note no.", number);
                    yield return ("Date", date);
                    if (_india.OriginalNumber != null)
                        yield return ("Against invoice", E(_india.OriginalNumber));
                    if (_india.OriginalDate is { } original)
                        yield return ("Invoice date", E(Date(original)));
                    break;
                case IndiaDocumentKind.SelfInvoice:
                    yield return ("Self-invoice no.", number);
                    yield return ("Date", date);
                    break;
                case IndiaDocumentKind.PaymentVoucher:
                    yield return ("Voucher no.", number);
                    yield return ("Date", date);
                    if (_india.OriginalNumber != null)
                        yield return ("Against", E(_india.OriginalNumber));
                    if (_india.PaymentMethod != null)
                        yield return ("Paid by", E(_india.PaymentMethod));
                    yield break;
                default:
                    yield return ("Invoice no.", number);
                    yield return ("Invoice date", date);
                    if (_invoice.Balance > 0 || _editable)
                        yield return ("Due date", Field("dueDate", Date(_invoice.DueDate), iso: Iso(_invoice.DueDate)));
                    break;
            }

            yield return ("Place of supply", E(IsExport ? "Outside India (96)" : _india.PlaceOfSupply.Label));
            if (_india.Kind is not (IndiaDocumentKind.BillOfSupply or IndiaDocumentKind.Invoice) && !IsExport)
                yield return ("Reverse charge", _india.ReverseCharge ? "Yes" : "No");
            if (IsExport && _india.PortCode != null)
                yield return ("Port code", E(_india.PortCode));
            if (IsExport && _india.ShippingBillNumber != null)
                yield return ("Shipping bill", E(_india.ShippingBillNumber + (_india.ShippingBillDate is { } billed ? $" · {Date(billed)}" : "")));
            if (_india.EwayBillNumber != null)
                yield return ("E-way bill", E(_india.EwayBillNumber));
            if (_india.VehicleNumber != null)
                yield return ("Vehicle", E(_india.VehicleNumber));
            if (_india.Reason != null)
                yield return ("Reason", E(_india.Reason));
        }

        private string Head(string text, string align, string width = "") =>
            $"<td style=\"padding: 8px 6px; font-size: 10.5px; font-weight: 600; color: {_text}; text-transform: uppercase; letter-spacing: 0.3px; text-align: {align};{(width.Length > 0 ? $" width: {width};" : "")}\">{text}</td>";

        private string Cell(string html, string align, string extra = "") =>
            $"<td style=\"padding: 8px 6px; font-size: 12.5px; color: {_text}; text-align: {align}; vertical-align: top; border-bottom: 1px solid {_line};{extra}\">{html}</td>";

        public string Lines()
        {
            var s = new StringBuilder();
            s.Append($"<tr><td style=\"padding: 0 {_pad};\">");
            s.Append($"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"border-collapse: collapse;\"><tr style=\"background-color: {_line};\">");
            var noteEditor = _editable && IsNote;
            var taxed = ChargesGst;
            s.Append(Head("#", "left", "14px"));
            s.Append(Head("Description", "left"));
            s.Append(Head("HSN/SAC", "left", "52px"));
            if (_india.Kind == IndiaDocumentKind.PaymentVoucher)
            {
                s.Append(Head("Amount", "right", "110px"));
            }
            else if (noteEditor)
            {
                var add = _india.Kind == IndiaDocumentKind.DebitNote;
                s.Append(Head(add ? "Qty to add" : "Qty to credit", "right", "96px"));
                s.Append(Head(add ? "Amount to add" : "Amount to credit", "right", "116px"));
            }
            else
            {
                s.Append(Head("Qty", "right", "30px"));
                s.Append(Head("Unit", "left", "32px"));
                s.Append(Head("Rate", "right", "66px"));
                s.Append(Head(taxed ? "Taxable" : "Amount", "right", "74px"));
                if (taxed)
                {
                    s.Append(Head("GST", "right", "30px"));
                    if (!_editable)
                        s.Append(Head("Amount", "right", "78px"));
                }
            }
            s.Append("</tr>");

            foreach (var (row, i) in _rows.Select((r, i) => (r, i)))
            {
                var (item, details, taxable, tax) = row;
                s.Append("<tr>");
                s.Append(Cell((i + 1).ToString(CultureInfo.InvariantCulture), "left", $" color: {Muted};"));
                s.Append(Cell(Field("description", item.Description, i), "left"));
                s.Append(Cell(Hsn(details.Hsn, i), "left"));
                if (_india.Kind == IndiaDocumentKind.PaymentVoucher)
                {
                    s.Append(Cell(Num(item.Subtotal), "right"));
                }
                else if (noteEditor)
                {
                    var quantity = details.AmountOnly ? "&ndash;"
                        : Field("quantity", Quantity(item.Quantity), i) + (details.QuantityLeft is { } left ? $" of {Quantity(left)}" : "");
                    s.Append(Cell(quantity, "right"));
                    s.Append(Cell(Field("amount", Num(item.Subtotal), i), "right"));
                }
                else
                {
                    var dash = "&ndash;";
                    s.Append(Cell(details.AmountOnly ? dash : Field("quantity", Quantity(item.Quantity), i), "right"));
                    s.Append(Cell(details.AmountOnly ? "" : _editable && LiveTotals ? Field("gstUnit", details.GstUnit ?? "", i) : E(details.GstUnit ?? ""), "left"));
                    s.Append(Cell(details.AmountOnly ? dash : Field("rate", Num(item.UnitPrice), i), "right"));
                    var amount = _editable
                        ? $"<span data-out=\"lineAmount\" data-line-index=\"{i}\" data-line-discount=\"{Raw(item.Discount)}\" data-gst-rate=\"{Raw(details.GstRate)}\"{TcsData(details.Tcs)}>{Num(taxable)}</span>"
                        : Num(taxable);
                    s.Append(Cell(amount, "right"));
                    if (taxed)
                    {
                        s.Append(Cell(Percent(details.GstRate), "right"));
                        if (!_editable)
                            s.Append(Cell(Num(_inclusive ? item.Subtotal : taxable + (_india.ReverseCharge ? 0 : tax.Sum())), "right", " font-weight: 600;"));
                    }
                }
                s.Append("</tr>");
            }
            s.Append("</table></td></tr>");
            return s.ToString();
        }

        // A business's invoice needs an HSN code on every line, so on the editor's paper an empty one is outlined in red.
        private string Hsn(string hsn, int index)
        {
            if (!_editable || !LiveTotals)
                return E(hsn);
            var missing = string.IsNullOrWhiteSpace(hsn) && _india.PartyGstin != null && _india.Kind != IndiaDocumentKind.PaymentVoucher;
            return $"<span data-field=\"hsn\" data-line-index=\"{index}\"{(missing ? " data-missing=\"1\" style=\"outline: 2px solid #DC2626; min-width: 34px;\"" : "")}>{E(hsn)}</span>";
        }

        private static string Raw(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        private string TcsData(TcsLineMark? mark) =>
            mark == null || !LiveTotals ? ""
            : $" data-tcs=\"{TcsKey(mark.Goods)}\" data-tcs-rate=\"{Raw(mark.Rate)}\" data-tcs-gst=\"{(mark.AddsGst ? 1 : 0)}\"{(mark.UnitAbove is { } above ? $" data-tcs-above=\"{Raw(above)}\"" : "")}";

        private static string Quantity(decimal value) =>
            value.ToString(value == decimal.Truncate(value) ? "0" : "0.00#", CultureInfo.InvariantCulture);

        public string Totals()
        {
            var s = new StringBuilder();
            s.Append($"<tr><td style=\"padding: 14px {_pad} 4px {_pad};\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\"><tr>");

            // The words sit beside the totals rather than under them, so a three-line invoice still fits on one page.
            s.Append("<td style=\"vertical-align: bottom; padding-right: 28px;\">");
            if (!_editable)
            {
                s.Append(Label("Amount in words"));
                s.Append($"<p style=\"margin: 0; font-size: 13px; line-height: 1.5; color: {_text};\">{E(InWords(Total, _currency))}</p>");
                if (IsExport && _india.RupeeRate is { } rate)
                {
                    var rateText = Rupees(rate);
                    s.Append($"<p style=\"margin: 8px 0 0 0; font-size: 12.5px; color: {_text};\">Total in rupees at {rateText}: <span style=\"font-weight: 600;\">{Rupees(Math.Round(Total * rate, 2, MidpointRounding.AwayFromZero))}</span></p>");
                }
            }
            s.Append("</td><td style=\"vertical-align: top; width: 290px;\">");
            s.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\">");
            if (_india.Kind == IndiaDocumentKind.PaymentVoucher)
            {
                TotalRow(s, "Amount paid", Money(Total));
            }
            else
            {
                if (ChargesGst || _india.ReverseCharge)
                    Row(s, "Taxable value", Num(Taxable), "taxable");
                if (ChargesGst && !_india.ReverseCharge)
                {
                    foreach (var (label, amount, key) in TaxRows())
                        Row(s, label, Num(amount), key);
                }
                foreach (var (tcs, key) in _tcs)
                    Row(s, $"TCS {Percent(tcs.Rate)} ({TcsName(tcs.Goods)})", Num(tcs.Tcs), key, hidden: tcs.Tcs == 0);
                // The editor keeps the round-off row, hidden while it is nothing, so typing can show it without printing the paper again.
                if (RoundOff != 0 || (_editable && LiveTotals))
                    Row(s, "Round off", (RoundOff > 0 ? "+" : "") + Num(RoundOff), "roundOff", hidden: RoundOff == 0);
                TotalRow(s, IsExport ? $"Total ({_currency})" : "Total", Money(Total), "total");
                if ((_invoice.AmountPaid > 0 || _invoice.AmountCredited > 0 || _invoice.AmountWrittenOff > 0) && AsksForMoney)
                {
                    if (_invoice.AmountPaid > 0)
                        Row(s, "Amount paid", "-" + Num(_invoice.AmountPaid));
                    if (_invoice.AmountCredited > 0)
                        Row(s, "Credit", "-" + Num(_invoice.AmountCredited));
                    if (_invoice.AmountWrittenOff > 0)
                        Row(s, "Written off", "-" + Num(_invoice.AmountWrittenOff));
                    TotalRow(s, "Balance due", Money(Balance));
                }
            }
            s.Append("</table>");
            if (_india.ReverseCharge || _india.Kind == IndiaDocumentKind.PaymentVoucher)
                s.Append(ReverseChargeBox());
            s.Append("</td></tr></table></td></tr>");

            if (!_editable)
            {
                if (_india.Kind != IndiaDocumentKind.PaymentVoucher)
                    s.Append(HsnSummary());
                s.Append(PaymentAndSignature());
            }
            else if (LiveTotals)
            {
                s.Append(LiveTotalsScript());
            }
            return s.ToString();
        }

        // Only a sale's paper works its totals out as the owner types; a note's editor and a voucher keep their own figures.
        private bool LiveTotals => _india.Kind is IndiaDocumentKind.TaxInvoice or IndiaDocumentKind.BillOfSupply or IndiaDocumentKind.Invoice;

        private void Row(StringBuilder s, string label, string amount, string? key = null, bool hidden = false) =>
            s.Append($"<tr{(key != null ? $" data-india-row=\"{key}\"" : "")}{(hidden ? " style=\"display: none;\"" : "")}>"
                     + $"<td style=\"padding: 4px 0; font-size: 13px; color: {_text};\">{E(label)}</td>"
                     + $"<td style=\"padding: 4px 0; font-size: 13px; color: {_text}; text-align: right;\">{Out(key, amount)}</td></tr>");

        private void TotalRow(StringBuilder s, string label, string amount, string? key = null) =>
            s.Append($"<tr><td style=\"padding: 9px 0 4px 0; border-top: 2px solid {_line}; font-size: 16px; font-weight: 700; color: {_text};\">{E(label)}</td>"
                     + $"<td style=\"padding: 9px 0 4px 0; border-top: 2px solid {_line}; font-size: 17px; font-weight: 700; color: {_heading}; text-align: right;\">{Out(key, amount)}</td></tr>");

        private string Out(string? key, string amount) =>
            _editable && key != null ? $"<span data-india-out=\"{key}\">{E(amount)}</span>" : E(amount);

        /// <summary>Each tax row: CGST and SGST, or IGST, for each rate, each worked out once on the rate's whole taxable value.</summary>
        private IEnumerable<(string Label, decimal Amount, string Key)> TaxRows() =>
            _columns.SelectMany((c, ci) => _rows.GroupBy(r => r.Details.GstRate).Where(g => g.Key != 0).OrderBy(g => g.Key)
                .Select(g => ($"{c.Name} {Percent(g.Key * c.Share)}", TaxOf(g, g.Key, c), $"tax-{ci}-{Raw(g.Key)}")));

        // Works the taxable value, GST rows, round-off and total out again as quantities and rates are typed, the way the rows above were printed.
        private string LiveTotalsScript()
        {
            var shares = string.Join(",", _columns.Select(c => Raw(c.Share)));
            var round = _template.RoundToWholeRupees && MoneyFormat.IsRupees(_currency) ? "true" : "false";
            var inclusive = _invoice.PricesIncludeTax && ChargesGst && !_india.ReverseCharge ? "true" : "false";
            var locale = MoneyFormat.IsRupees(_currency) ? "en-IN" : "en-US";
            var decimals = CurrencyInfo.GetByCode(_currency).DecimalPlaces.ToString(CultureInfo.InvariantCulture);
            var symbol = System.Text.Json.JsonSerializer.Serialize(CurrencyInfo.GetSymbol(_currency));
            return "<script>(function(){"
                   + $"var cfg={{cols:[{shares}],round:{round},rc:{(_india.ReverseCharge ? "true" : "false")},incl:{inclusive},taxed:{(ChargesGst && !_india.ReverseCharge ? "true" : "false")},locale:'{locale}',dec:{decimals},sym:{symbol}}};"
                   + """
                     function num(el){return el?(parseFloat((el.textContent||'').replace(/[^0-9.\-]/g,''))||0):0;}
                     function r2(a){return Math.round(a*100)/100;}
                     function fmt(a){return a.toLocaleString(cfg.locale,{minimumFractionDigits:cfg.dec,maximumFractionDigits:cfg.dec});}
                     function set(key,text){document.querySelectorAll('[data-india-out="'+key+'"]').forEach(function(o){o.textContent=text;});}
                     function run(){
                       var taxable=0,byRate={},grossByRate={},largest={},tcs={};
                       document.querySelectorAll('[data-out="lineAmount"][data-gst-rate]').forEach(function(out){
                         var i=out.dataset.lineIndex;
                         var q=num(document.querySelector('[data-field="quantity"][data-line-index="'+i+'"]'));
                         var p=num(document.querySelector('[data-field="rate"][data-line-index="'+i+'"]'));
                         var rate=parseFloat(out.dataset.gstRate)||0;
                         var gross=r2(Math.max(0,q*p-(parseFloat(out.dataset.lineDiscount)||0)));
                         var net=cfg.incl&&rate>0?r2(gross*100/(100+rate)):gross;
                         out.textContent=fmt(net);
                         byRate[rate]=(byRate[rate]||0)+net;grossByRate[rate]=(grossByRate[rate]||0)+gross;
                         if(!largest[rate]||net>largest[rate].net){largest[rate]={out:out,net:net};}
                         var tk=out.dataset.tcs;
                         if(tk){
                           var b=cfg.incl||out.dataset.tcsGst!=='1'?gross:r2(gross+r2(gross*rate/100));
                           var above=parseFloat(out.dataset.tcsAbove)||0;
                           if(b>0&&(!above||(q>0&&b/q>above))){if(!tcs[tk]){tcs[tk]={base:0,rate:parseFloat(out.dataset.tcsRate)||0};}tcs[tk].base+=b;}
                         }
                       });
                       var tax=0;
                       Object.keys(byRate).forEach(function(rate){
                         var r=parseFloat(rate),t=0;
                         if(cfg.taxed){cfg.cols.forEach(function(share,ci){var a=cfg.incl?r2(grossByRate[rate]*r*share/(100+r)):r2(byRate[rate]*r*share/100);t+=a;set('tax-'+ci+'-'+rate,fmt(a));});}
                         var net=cfg.incl&&r>0?r2(grossByRate[rate]-t):r2(byRate[rate]);
                         var left=r2(net-byRate[rate]);
                         if(left!==0){largest[rate].out.textContent=fmt(r2(largest[rate].net+left));}
                         taxable+=net;tax+=t;
                       });
                       var billed=r2(taxable+tax);
                       var round=cfg.round?r2(Math.round(billed)-billed):0;
                       set('taxable',fmt(r2(taxable)));
                       var row=document.querySelector('[data-india-row="roundOff"]');
                       if(row){row.style.display=round===0?'none':'';}
                       set('roundOff',(round>0?'+':'')+fmt(round));
                       var collected=0;
                       document.querySelectorAll('[data-india-row^="tcs-"]').forEach(function(tr){
                         var k=tr.dataset.indiaRow,t=tcs[k],a=t?Math.round(t.base*t.rate/100):0;
                         collected+=a;tr.style.display=a===0?'none':'';set(k,fmt(a));
                       });
                       set('total',(cfg.sym||'')+fmt(r2(billed+round+collected)));
                     }
                     document.addEventListener('input',function(){setTimeout(run,0);});
                     setTimeout(run,0);
                     })();</script>
                     """;
        }

        private string ReverseChargeBox()
        {
            var parts = string.Join(" &nbsp;&middot;&nbsp; ", TaxRows().Select(r => $"{E(r.Label)} {E(Num(r.Amount))}"));
            var text = _india.Kind == IndiaDocumentKind.PaymentVoucher
                ? $"GST payable under reverse charge: <span style=\"font-weight: 600;\">{E(Rupees(Tax))}</span>"
                : $"GST of <span style=\"font-weight: 600;\">{E(Rupees(Tax))}</span> is payable by the recipient under reverse charge.";
            return $"<div style=\"margin-top: 10px; padding: 9px 12px; background-color: #f9fafb; border: 1px solid {_line}; border-radius: 6px; font-size: 12px; line-height: 1.5; color: {_text};\">"
                   + $"{text}<br><span style=\"color: {Muted};\">{parts}</span></div>";
        }

        private string HsnSummary()
        {
            var groups = _rows.GroupBy(r => (r.Details.Hsn, r.Details.GstRate))
                .Select(g =>
                {
                    var taxable = g.Sum(r => r.Taxable);
                    return (g.Key.Hsn, g.Key.GstRate, Taxable: taxable, Tax: _columns.Select(c => TaxOf(g, g.Key.GstRate, c)).ToArray());
                })
                .ToList();
            var taxed = ChargesGst;
            var s = new StringBuilder();
            s.Append($"<tr><td style=\"padding: 12px {_pad} 0 {_pad};\">");
            s.Append($"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"border-collapse: collapse; border: 1px solid {_line};\">");
            string H(string text, string align) =>
                $"<td style=\"padding: 7px 8px; font-size: 10.5px; font-weight: 600; color: {_text}; text-transform: uppercase; letter-spacing: 0.3px; text-align: {align}; background-color: {_line};\">{text}</td>";
            string C(string text, string align, bool bold = false) =>
                $"<td style=\"padding: 5px 8px; font-size: 12px; color: {_text}; text-align: {align}; border-top: 1px solid {_line};{(bold ? " font-weight: 700;" : "")}\">{E(text)}</td>";

            s.Append("<tr>").Append(H("HSN/SAC", "left")).Append(H("Taxable value", "right"));
            if (taxed)
            {
                foreach (var column in _columns)
                    s.Append(H($"{column.Name} rate", "right")).Append(H(column.Name, "right"));
                s.Append(H("Total tax", "right"));
            }
            s.Append("</tr>");
            foreach (var g in groups)
            {
                s.Append("<tr>").Append(C(g.Hsn, "left")).Append(C(Num(g.Taxable), "right"));
                if (taxed)
                {
                    foreach (var (column, ci) in _columns.Select((c, ci) => (c, ci)))
                        s.Append(C(Percent(g.GstRate * column.Share), "right")).Append(C(Num(g.Tax[ci]), "right"));
                    s.Append(C(Num(g.Tax.Sum()), "right"));
                }
                s.Append("</tr>");
            }
            s.Append("<tr>").Append(C("Total", "left", true)).Append(C(Num(Taxable), "right", true));
            if (taxed)
            {
                foreach (var ci in Enumerable.Range(0, _columns.Count))
                    s.Append(C("", "right")).Append(C(Num(groups.Sum(g => g.Tax[ci])), "right", true));
                s.Append(C(Num(groups.Sum(g => g.Tax.Sum())), "right", true));
            }
            s.Append("</tr></table></td></tr>");
            return s.ToString();
        }

        private string PaymentAndSignature()
        {
            var s = new StringBuilder();
            s.Append($"<tr><td style=\"padding: 16px {_pad} 18px {_pad};\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\"><tr>");
            s.Append("<td style=\"vertical-align: bottom; padding-right: 20px;\">");
            var paying = AsksForMoney && Balance > 0 && _template.ShowPaymentInstructions;
            if (paying)
                s.Append(PaymentBox());
            else if (_india.Kind == IndiaDocumentKind.PaymentVoucher)
                s.Append(SignatureBlock("Received by", Muted, signature: null, owner: _party?.Name));
            s.Append("</td><td style=\"vertical-align: bottom; width: 220px;\">");
            s.Append(SignatureBlock("Authorised Signatory", _text, _template.SignatureBase64, $"For {_company.Name}"));
            s.Append("</td></tr></table></td></tr>");
            return s.ToString();
        }

        private string PaymentBox()
        {
            var lines = _template.PaymentInstructions.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(E).ToList();
            if (_india.UpiId != null)
                lines.Add($"UPI {E(_india.UpiId)}");
            var showQr = _template.ShowUpiQr && _india.UpiId != null && MoneyFormat.IsRupees(_currency);
            var s = new StringBuilder();
            s.Append($"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color: #eff6ff; border-radius: 6px; border-left: 4px solid {_primary};\"><tr>");
            s.Append("<td style=\"padding: 13px 14px; vertical-align: top;\">");
            s.Append($"<p style=\"margin: 0 0 6px 0; font-size: 11px; font-weight: 600; color: {_heading}; text-transform: uppercase; letter-spacing: 0.6px;\">Payment Instructions</p>");
            s.Append($"<p style=\"margin: 0; font-size: 12px; line-height: 1.6; color: {_text}; white-space: nowrap;\">{string.Join("<br>", lines)}</p></td>");
            if (showQr)
            {
                var link = UpiLink(_india.UpiId!, _company.Name, Balance, _invoice.InvoiceNumber);
                s.Append("<td style=\"padding: 10px 14px 10px 0; vertical-align: middle; width: 1px; white-space: nowrap;\">");
                s.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\"><tr>");
                s.Append($"<td style=\"vertical-align: middle;\"><img src=\"{QrDataUri(link)}\" alt=\"UPI QR code\" width=\"84\" height=\"84\" style=\"display: block; background-color: #ffffff; padding: 4px; border-radius: 4px;\"></td>");
                s.Append($"<td style=\"vertical-align: middle; padding-left: 8px; font-size: 11.5px; line-height: 1.45; color: {_text}; white-space: nowrap;\">Scan to pay<br><span style=\"font-size: 13.5px; font-weight: 700; color: {_heading};\">{E(Money(Balance))}</span><br>with any UPI app</td>");
                s.Append("</tr></table></td>");
            }
            s.Append("</tr></table>");
            return s.ToString();
        }

        private string SignatureBlock(string caption, string color, string? signature, string? owner)
        {
            var s = new StringBuilder("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\"><tr><td style=\"text-align: center;\">");
            if (owner != null)
                s.Append($"<div style=\"font-size: 12.5px; font-weight: 600; color: {_text}; white-space: nowrap;\">{E(owner)}</div>");
            s.Append(string.IsNullOrEmpty(signature)
                ? "<div style=\"height: 50px;\"></div>"
                : $"<img src=\"data:image/png;base64,{signature}\" alt=\"Signature\" style=\"display: block; margin: 4px auto 2px auto; height: 46px; width: auto;\">");
            s.Append($"<div style=\"border-top: 1px solid #9CA3AF; padding-top: 5px; font-size: 12px; color: {color};\">{E(caption)}</div>");
            s.Append("</td></tr></table>");
            return s.ToString();
        }
    }
}
