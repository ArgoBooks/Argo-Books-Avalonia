using System.Globalization;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.EInvoicing.German;

/// <summary>
/// Draws the readable invoice from the e-invoice's own data, in the invoice template's layout, colours and logo, so the
/// picture and the XML can't disagree (Factur-X BR-HYBRID-17 and 18).
/// </summary>
public static class GermanInvoicePdf
{
    /// <summary>The look the invoice is drawn with.</summary>
    public sealed record Look(InvoiceTemplate Template, string? LogoBase64);

    /// <param name="pdfA">Draws a PDF/A-3b file, which a ZUGFeRD invoice has to be.</param>
    /// <param name="translations">Translates the labels; the invoice templates print in English, so the default leaves them so.</param>
    public static byte[] Render(EInvoiceDocument document, Look look, bool pdfA, ITranslationProvider? translations = null)
    {
        QuestPdfSetup.Apply();
        var drawing = new Drawing(document, look, translations ?? DefaultTranslationProvider.Instance);
        var pdf = Document.Create(drawing.Compose)
            .WithMetadata(new DocumentMetadata
            {
                Title = $"{drawing.Title} {document.Number}",
                Author = document.Seller.Name,
                Subject = $"{drawing.Title} {document.Number}",
                Creator = "Argo Books",
                Producer = "Argo Books"
            });
        if (pdfA)
            pdf = pdf.WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_3B });
        return pdf.GeneratePdf();
    }

    private sealed class Drawing(EInvoiceDocument d, Look look, ITranslationProvider t)
    {
        private readonly InvoiceTemplate _template = look.Template;
        private readonly CurrencyInfo _currency = CurrencyInfo.GetByCode(string.IsNullOrWhiteSpace(d.Currency) ? "EUR" : d.Currency);

        private Color Primary => ColorOf(_template.PrimaryColor, Colors.Blue.Darken2);
        private Color Secondary => ColorOf(_template.SecondaryColor, Colors.Grey.Lighten2);
        private Color Accent => ColorOf(_template.AccentColor, Colors.Green.Darken1);
        private Color HeaderBand => ColorOf(string.IsNullOrWhiteSpace(_template.HeaderColor) ? _template.PrimaryColor : _template.HeaderColor, Primary);
        private Color Ink => ColorOf(_template.TextColor, Colors.Grey.Darken4);

        public string Title => d.TypeCode switch
        {
            EInvoiceTypeCodes.CreditNote => Cased(T("Credit note")),
            EInvoiceTypeCodes.Corrected => Cased(T("Corrected invoice")),
            EInvoiceTypeCodes.DebitNote => Cased(T("Debit note")),
            _ => string.IsNullOrWhiteSpace(_template.HeaderText) ? Cased(T("Invoice")) : _template.HeaderText.Trim()
        };

        public void Compose(IDocumentContainer container) => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.PageColor(ColorOf(_template.BackgroundColor, Colors.White));
            page.DefaultTextStyle(s => s.FontSize(9.5f).FontColor(Ink).FontFamily(Fonts()));
            page.Header().Element(Header);
            page.Content().PaddingTop(16).Column(column =>
            {
                column.Spacing(14);
                column.Item().Element(Parties);
                column.Item().Element(Details);
                column.Item().Element(Lines);
                column.Item().Element(Totals);
                column.Item().Element(Payment);
                if (d.Notes.Count > 0 || d.CorrectionReason != null)
                    column.Item().Element(Notes);
            });
            page.Footer().Element(Footer);
        });

        private void Header(IContainer container)
        {
            switch (_template.BaseTemplate)
            {
                case InvoiceTemplateType.Professional:
                    container.Background(HeaderBand).Padding(14).Row(row =>
                    {
                        if (Logo() is { } logo)
                            row.ConstantItem(Math.Clamp(_template.LogoWidth, 40, 180) * 0.75f).AlignMiddle().Image(logo).FitArea();
                        row.RelativeItem().AlignRight().AlignMiddle().Column(c =>
                        {
                            c.Item().AlignRight().Text(Title).FontSize(22).Bold().FontColor(Colors.White);
                            c.Item().AlignRight().Text(d.Seller.Name).FontColor(Colors.White);
                        });
                    });
                    break;
                case InvoiceTemplateType.Classic:
                    container.BorderBottom(1.5f).BorderTop(1.5f).BorderColor(Secondary).PaddingVertical(10).Column(c =>
                    {
                        if (Logo() is { } logo)
                            c.Item().AlignCenter().Width(Math.Clamp(_template.LogoWidth, 40, 180) * 0.75f).Image(logo).FitWidth();
                        c.Item().AlignCenter().Text(d.Seller.Name).FontSize(13).SemiBold();
                        c.Item().AlignCenter().Text(Title).FontSize(18).Bold().FontColor(Primary);
                    });
                    break;
                case InvoiceTemplateType.Elegant:
                    container.BorderTop(4).BorderColor(Accent).PaddingTop(12).Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(Title).FontSize(24).Light().LetterSpacing(0.15f).FontColor(Primary);
                            c.Item().Text(d.Seller.Name).Italic();
                        });
                        if (Logo() is { } logo)
                            row.ConstantItem(Math.Clamp(_template.LogoWidth, 40, 180) * 0.75f).AlignRight().AlignMiddle().Image(logo).FitArea();
                    });
                    break;
                case InvoiceTemplateType.Ribbon:
                    container.Row(row =>
                    {
                        row.ConstantItem(8).Background(Accent);
                        row.RelativeItem().Background(HeaderBand).PaddingVertical(12).PaddingHorizontal(14).Row(inner =>
                        {
                            inner.RelativeItem().AlignMiddle().Text(Title).FontSize(20).Bold().FontColor(Colors.White);
                            if (Logo() is { } logo)
                                inner.ConstantItem(Math.Clamp(_template.LogoWidth, 40, 160) * 0.7f).AlignRight().AlignMiddle().Image(logo).FitArea();
                        });
                    });
                    break;
                default:
                    container.Column(c =>
                    {
                        c.Item().Row(row =>
                        {
                            if (Logo() is { } logo)
                                row.ConstantItem(Math.Clamp(_template.LogoWidth, 40, 180) * 0.75f).AlignMiddle().Image(logo).FitArea();
                            row.RelativeItem().AlignRight().AlignMiddle().Text(Title).FontSize(26).Bold().FontColor(Primary);
                        });
                        c.Item().PaddingTop(8).LineHorizontal(2).LineColor(Accent);
                    });
                    break;
            }
        }

        private void Parties(IContainer container) => container.Row(row =>
        {
            row.RelativeItem().Element(c => Party(c, T("From"), d.Seller, seller: true));
            row.ConstantItem(24);
            row.RelativeItem().Element(c => Party(c, T("Bill to"), d.Buyer, seller: false));
        });

        private void Party(IContainer container, string label, EInvoiceParty party, bool seller) => container.Column(c =>
        {
            c.Item().Text(label.ToUpperInvariant()).FontSize(8).SemiBold().FontColor(Primary);
            c.Item().Text(party.Name).SemiBold();
            foreach (var line in AddressLines(party.Address))
                c.Item().Text(line);
            if (!string.IsNullOrWhiteSpace(party.VatId))
                c.Item().Text($"{T("VAT ID")}: {party.VatId}");
            if (!string.IsNullOrWhiteSpace(party.TaxRegistrationId))
                c.Item().Text($"{T("Tax number")}: {party.TaxRegistrationId}");
            if (party.LegalRegistrationId is { Value.Length: > 0 } legal)
                c.Item().Text($"{T("Registration")}: {legal.Value}");
            if (seller && party.Contact is { } contact)
            {
                foreach (var value in new[] { contact.Name, contact.Phone, contact.Email }.Where(v => !string.IsNullOrWhiteSpace(v)))
                    c.Item().Text(value!).FontColor(Colors.Grey.Darken1);
            }
        });

        private void Details(IContainer container) => container.Background(Lighter(_template.SecondaryColor)).Padding(10).Row(row =>
        {
            var pairs = new List<(string Label, string Value)>
            {
                (T("Invoice number"), d.Number),
                (T("Invoice date"), Date(d.IssueDate))
            };
            if (d.Delivery?.Date is { } delivered)
                pairs.Add((T("Date of supply"), Date(delivered)));
            if (d.InvoicePeriod is { Start: { } start, End: { } end })
                pairs.Add((T("Service period"), $"{Date(start)} - {Date(end)}"));
            if (d.DueDate is { } due)
                pairs.Add((T("Due date"), Date(due)));
            if (!string.IsNullOrWhiteSpace(d.BuyerReference))
                pairs.Add((T("Your reference"), d.BuyerReference));
            if (!string.IsNullOrWhiteSpace(d.OrderReference))
                pairs.Add((T("Your order"), d.OrderReference));
            if (!string.IsNullOrWhiteSpace(d.ContractReference))
                pairs.Add((T("Contract"), d.ContractReference));
            foreach (var preceding in d.PrecedingInvoices)
                pairs.Add((T("Corrects invoice"), preceding.IssueDate is { } on ? $"{preceding.Number} ({Date(on)})" : preceding.Number));

            foreach (var group in pairs.Chunk((pairs.Count + 2) / 3))
            {
                row.RelativeItem().Column(c =>
                {
                    foreach (var (label, value) in group)
                    {
                        c.Item().Text(label).FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                        c.Item().PaddingBottom(4).Text(value).SemiBold();
                    }
                });
            }
        });

        private void Lines(IContainer container) => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(22);
                columns.RelativeColumn(5);
                columns.RelativeColumn(1.6f);
                columns.RelativeColumn(1.8f);
                columns.RelativeColumn(1.1f);
                columns.RelativeColumn(1.9f);
            });

            table.Header(header =>
            {
                header.Cell().Element(Head).Text("#");
                header.Cell().Element(Head).Text(T("Description"));
                header.Cell().Element(Head).AlignRight().Text(T("Quantity"));
                header.Cell().Element(Head).AlignRight().Text(T("Unit price"));
                header.Cell().Element(Head).AlignRight().Text(T("VAT"));
                header.Cell().Element(Head).AlignRight().Text(T("Amount"));
            });

            foreach (var line in d.Lines)
            {
                table.Cell().Element(Cell).Text(line.Id);
                table.Cell().Element(Cell).Column(c =>
                {
                    c.Item().Text(line.Name).SemiBold();
                    if (_template.ShowItemDescriptions && !string.IsNullOrWhiteSpace(line.Description) && line.Description != line.Name)
                        c.Item().Text(line.Description).FontSize(8).FontColor(Colors.Grey.Darken1);
                    if (line.Period is { Start: { } start, End: { } end })
                        c.Item().Text($"{Date(start)} - {Date(end)}").FontSize(8).FontColor(Colors.Grey.Darken1);
                    if (!string.IsNullOrWhiteSpace(line.Note))
                        c.Item().Text(line.Note).FontSize(8).FontColor(Colors.Grey.Darken1);
                    foreach (var charge in line.AllowancesCharges)
                        c.Item().Text($"{(charge.IsCharge ? T("Charge") : T("Discount"))}{(string.IsNullOrWhiteSpace(charge.Reason) ? "" : ": " + charge.Reason)} {Money(charge.IsCharge ? charge.Amount : -charge.Amount)}")
                            .FontSize(8).FontColor(Colors.Grey.Darken1);
                });
                table.Cell().Element(Cell).AlignRight().Text(Quantity(line));
                table.Cell().Element(Cell).AlignRight().Text(Money(line.NetPrice, places: Math.Max(_currency.DecimalPlaces, Places(line.NetPrice))));
                table.Cell().Element(Cell).AlignRight().Text(Rate(line.VatCategory, line.VatRate));
                table.Cell().Element(Cell).AlignRight().Text(Money(line.NetAmount));
            }
        });

        private void Totals(IContainer container) => container.Row(row =>
        {
            row.RelativeItem().Column(c =>
            {
                foreach (var reason in d.VatBreakdown.Where(b => !string.IsNullOrWhiteSpace(b.ExemptionReason) || !string.IsNullOrWhiteSpace(b.ExemptionReasonCode)))
                    c.Item().PaddingRight(16).Text(reason.ExemptionReason ?? EInvoiceCodeLists.VatexName(reason.ExemptionReasonCode!)).FontSize(8.5f).Italic();
            });
            row.ConstantItem(230).Column(c =>
            {
                Total(c, T("Net total"), d.Totals.LineNetTotal);
                foreach (var charge in d.AllowancesCharges)
                    Total(c, string.IsNullOrWhiteSpace(charge.Reason) ? (charge.IsCharge ? T("Charge") : T("Discount")) : charge.Reason,
                        charge.IsCharge ? charge.Amount : -charge.Amount);
                if (d.AllowancesCharges.Count > 0)
                    Total(c, T("Total before VAT"), d.Totals.TaxExclusive);
                if (_template.ShowTaxBreakdown || d.VatBreakdown.Count > 1)
                {
                    foreach (var vat in d.VatBreakdown)
                        Total(c, $"{T("VAT")} {Rate(vat.Category, vat.Rate)} {T("on")} {Money(vat.TaxableAmount)}", vat.TaxAmount);
                }
                else
                    Total(c, T("VAT"), d.Totals.TaxTotal);
                c.Item().PaddingVertical(3).LineHorizontal(1).LineColor(Primary);
                Total(c, T("Total"), d.Totals.TaxInclusive, strong: true);
                if (d.Totals.Prepaid != 0)
                    Total(c, T("Already paid"), -d.Totals.Prepaid);
                if (d.Totals.Rounding != 0)
                    Total(c, T("Rounding"), d.Totals.Rounding);
                if (d.Totals.Prepaid != 0 || d.Totals.Rounding != 0 || d.Totals.Payable != d.Totals.TaxInclusive)
                    Total(c, T("Amount due"), d.Totals.Payable, strong: true);
                if (d.TaxCurrency is { } taxCurrency && d.Totals.TaxTotalInTaxCurrency is { } inTaxCurrency)
                    Total(c, $"{T("VAT")} ({taxCurrency})", inTaxCurrency, currency: taxCurrency);
            });
        });

        private void Total(ColumnDescriptor column, string label, decimal amount, bool strong = false, string? currency = null) =>
            column.Item().PaddingVertical(1.5f).Row(row =>
            {
                var left = row.RelativeItem().Text(label);
                var right = row.ConstantItem(90).AlignRight().Text(currency == null ? Money(amount) : CurrencyInfo.GetByCode(currency).Format(amount));
                if (strong)
                {
                    left.Bold().FontColor(Primary);
                    right.Bold().FontColor(Primary);
                }
            });

        private void Payment(IContainer container) => container.Column(c =>
        {
            var lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(d.PaymentTerms))
                lines.Add(d.PaymentTerms.Trim());
            foreach (var instruction in d.PaymentInstructions)
            {
                foreach (var transfer in instruction.CreditTransfers)
                {
                    var account = $"IBAN {transfer.AccountId}";
                    if (!string.IsNullOrWhiteSpace(transfer.ProviderId))
                        account += $", BIC {transfer.ProviderId}";
                    if (!string.IsNullOrWhiteSpace(transfer.AccountName))
                        account += $", {transfer.AccountName}";
                    lines.Add(account);
                }
                if (!string.IsNullOrWhiteSpace(instruction.RemittanceInformation))
                    lines.Add($"{T("Payment reference")}: {instruction.RemittanceInformation}");
                if (!string.IsNullOrWhiteSpace(instruction.DirectDebitMandate))
                    lines.Add($"{T("Direct debit mandate")}: {instruction.DirectDebitMandate}");
            }
            if (_template.ShowPaymentInstructions && !string.IsNullOrWhiteSpace(_template.PaymentInstructions))
                lines.Add(_template.PaymentInstructions.Trim());
            if (lines.Count == 0)
                return;

            c.Item().Text(T("Payment").ToUpperInvariant()).FontSize(8).SemiBold().FontColor(Primary);
            foreach (var line in lines)
                c.Item().Text(line);
        });

        private void Notes(IContainer container) => container.Column(c =>
        {
            c.Item().Text(T("Notes").ToUpperInvariant()).FontSize(8).SemiBold().FontColor(Primary);
            if (!string.IsNullOrWhiteSpace(d.CorrectionReason))
                c.Item().Text(d.CorrectionReason);
            foreach (var note in d.Notes.Where(n => !string.IsNullOrWhiteSpace(n.Text)))
                c.Item().Text(note.Text.Trim());
        });

        private void Footer(IContainer container) => container.Column(c =>
        {
            c.Item().LineHorizontal(0.75f).LineColor(Secondary);
            c.Item().PaddingTop(4).Row(row =>
            {
                row.RelativeItem().Text(string.IsNullOrWhiteSpace(_template.FooterText) ? d.Seller.Name : _template.FooterText.Trim())
                    .FontSize(8).FontColor(Colors.Grey.Darken1);
                row.ConstantItem(90).AlignRight().Text(text =>
                {
                    text.DefaultTextStyle(s => s.FontSize(8).FontColor(Colors.Grey.Darken1));
                    text.Span(T("Page") + " ");
                    text.CurrentPageNumber();
                    text.Span(" / ");
                    text.TotalPages();
                });
            });
        });

        private IContainer Head(IContainer container) => container.Background(Primary).PaddingVertical(5).PaddingHorizontal(4)
            .DefaultTextStyle(s => s.FontColor(Colors.White).SemiBold().FontSize(8.5f));

        private IContainer Cell(IContainer container) => container.BorderBottom(0.5f).BorderColor(Secondary).PaddingVertical(5).PaddingHorizontal(4);

        private byte[]? Logo()
        {
            if (!_template.ShowLogo || string.IsNullOrWhiteSpace(look.LogoBase64))
                return null;
            var value = look.LogoBase64.Trim();
            var comma = value.IndexOf(',');
            if (value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0)
                value = value[(comma + 1)..];
            try
            {
                return Convert.FromBase64String(value);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private string[] Fonts()
        {
            var families = _template.FontFamily.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(f => f.Trim('"', '\''))
                .Where(f => f is not ("serif" or "sans-serif" or "monospace" or "cursive"))
                .ToList();
            families.Add("Lato");
            return [.. families.Distinct()];
        }

        private string T(string text) => t.Translate(text);

        // The template's heading sets the casing, so "INVOICE" goes with "CREDIT NOTE" and "Invoice" with "Credit note".
        private string Cased(string title) =>
            _template.HeaderText is { Length: > 0 } header && header.Any(char.IsLetter) && header.Where(char.IsLetter).All(char.IsUpper)
                ? title.ToUpper(CultureInfo.CurrentCulture)
                : title;

        private string Money(decimal amount, int? places = null) =>
            places is { } p && p != _currency.DecimalPlaces
                ? MoneyFormat.Format(amount, _currency.Code, _currency.Symbol, p)
                : _currency.Format(amount);

        private string Quantity(EInvoiceLine line)
        {
            var amount = line.Quantity.ToString("0.####", CultureInfo.InvariantCulture);
            return line.UnitCode is UnitCodes.One or "H87" or "EA" or "" ? amount : $"{amount} {T(UnitCodes.Name(line.UnitCode))}";
        }

        private string Rate(string? category, decimal? rate) => category is "S" or "Z" or "L" or "M" or null
            ? (rate ?? 0m).ToString("0.##", CultureInfo.InvariantCulture) + "%"
            : T(EInvoiceCodeLists.CategoryName(category));

        private static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

        private static int Places(decimal value) => Math.Min(4, (decimal.GetBits(value)[3] >> 16) & 0xFF);

        private static IEnumerable<string> AddressLines(EInvoiceAddress address)
        {
            foreach (var line in new[] { address.Line1, address.Line2, address.Line3 }.Where(l => !string.IsNullOrWhiteSpace(l)))
                yield return line!.Trim();
            var city = string.Join(" ", new[] { address.PostCode, address.City }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()));
            if (city.Length > 0)
                yield return city;
            if (!string.IsNullOrWhiteSpace(address.CountryCode) && !string.Equals(address.CountryCode, "DE", StringComparison.OrdinalIgnoreCase))
                yield return Data.Countries.Find(address.CountryCode)?.Name ?? address.CountryCode;
        }

        private static Color ColorOf(string? hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex))
                return fallback;
            try
            {
                return Color.FromHex(hex.Trim());
            }
            catch (ArgumentException)
            {
                return fallback;
            }
        }

        // A tint of the template's secondary colour, light enough for black text to read on it.
        private static Color Lighter(string? color)
        {
            var hex = (color ?? string.Empty).Trim().TrimStart('#');
            if (hex.Length == 3)
                hex = string.Concat(hex.Select(c => $"{c}{c}"));
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                return Colors.Grey.Lighten4;
            static byte Mix(int channel) => (byte)(channel + (255 - channel) * 0.7);
            return Color.FromRGB(Mix((rgb >> 16) & 0xFF), Mix((rgb >> 8) & 0xFF), Mix(rgb & 0xFF));
        }
    }
}
