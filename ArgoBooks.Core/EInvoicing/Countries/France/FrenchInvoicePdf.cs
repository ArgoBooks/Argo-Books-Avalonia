using System.Globalization;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>Draws a French facture from the e-invoice's own data, in French, with the mentions of CGI annexe II art. 242 nonies A.</summary>
public static class FrenchInvoicePdf
{
    public static byte[] Render(EInvoiceDocument document, GermanInvoicePdf.Look look, FranceEInvoiceSettings? settings, bool pdfA)
    {
        QuestPdfSetup.Apply();
        var drawing = new Drawing(document, look, settings);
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

    /// <summary>An amount as a French invoice prints it, such as 4 116,00 €.</summary>
    public static string Money(decimal amount)
    {
        var french = (NumberFormatInfo)CultureInfo.GetCultureInfo("fr-FR").NumberFormat.Clone();
        // A plain no-break space prints in every font, where the narrow one France uses is missing from some.
        french.NumberGroupSeparator = "\u00A0";
        return amount.ToString("N2", french) + "\u00A0€";
    }

    public static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static string Rate(decimal rate) => rate.ToString("0.##", CultureInfo.GetCultureInfo("fr-FR")) + "\u00A0%";

    private sealed class Drawing(EInvoiceDocument d, GermanInvoicePdf.Look look, FranceEInvoiceSettings? settings)
    {
        private readonly Models.Invoices.InvoiceTemplate _template = look.Template;
        private readonly EInvoiceFranceData _france = d.Country.France ?? new EInvoiceFranceData();

        private Color Primary => ColorOf(_template.PrimaryColor, Colors.Blue.Darken2);
        private Color Secondary => ColorOf(_template.SecondaryColor, Colors.Grey.Lighten2);
        private Color Accent => ColorOf(_template.AccentColor, Colors.Green.Darken1);
        private static Color Muted => Colors.Grey.Darken1;

        public string Title => d.TypeCode switch
        {
            EInvoiceTypeCodes.CreditNote => "Avoir",
            EInvoiceTypeCodes.Corrected => "Facture rectificative",
            _ => "Facture"
        };

        public void Compose(IDocumentContainer container) => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(s => s.FontSize(9.5f).FontColor(Colors.Grey.Darken4).FontFamily("Lato"));
            page.Header().Element(Header);
            page.Content().PaddingTop(16).Column(column =>
            {
                column.Spacing(14);
                column.Item().Element(Parties);
                column.Item().Element(Details);
                column.Item().Element(Lines);
                column.Item().Element(Totals);
                column.Item().Element(Mentions);
                column.Item().Element(Payment);
            });
            page.Footer().Element(Footer);
        });

        private void Header(IContainer container) => container.Column(c =>
        {
            c.Item().Row(row =>
            {
                if (Logo() is { } logo)
                    row.ConstantItem(Math.Clamp(_template.LogoWidth, 40, 180) * 0.75f).AlignMiddle().Image(logo).FitArea();
                else
                    row.RelativeItem().AlignMiddle().Text(d.Seller.Name).FontSize(14).Bold().FontColor(Primary);
                row.RelativeItem().AlignRight().AlignMiddle().Column(title =>
                {
                    title.Item().AlignRight().Text(Title.ToUpper(CultureInfo.GetCultureInfo("fr-FR"))).FontSize(24).Bold().FontColor(Primary);
                    title.Item().AlignRight().Text($"N° {d.Number}").FontSize(11).SemiBold();
                });
            });
            c.Item().PaddingTop(8).LineHorizontal(2).LineColor(Accent);
        });

        private void Parties(IContainer container) => container.Row(row =>
        {
            row.RelativeItem().Element(c => Party(c, "Émetteur", d.Seller, _france.SellerSiret, seller: true));
            row.ConstantItem(24);
            row.RelativeItem().Element(c => Party(c, "Client", d.Buyer, _france.BuyerSiret, seller: false));
        });

        private void Party(IContainer container, string label, EInvoiceParty party, string? siret, bool seller) => container.Column(c =>
        {
            c.Item().Text(label.ToUpperInvariant()).FontSize(8).SemiBold().FontColor(Primary);
            c.Item().Text(party.Name).SemiBold();
            foreach (var line in AddressLines(party.Address))
                c.Item().Text(line);
            if (party.LegalRegistrationId is { Value.Length: 9 } siren && FrenchIds.IsSiren(siren.Value))
                c.Item().PaddingTop(3).Text($"SIREN : {FrenchIds.Spaced(siren.Value)}");
            if (FrenchIds.IsSiret(siret))
                c.Item().Text($"SIRET : {FrenchIds.Spaced(siret)}");
            if (!string.IsNullOrWhiteSpace(party.VatId))
                c.Item().Text($"N° TVA intracommunautaire : {party.VatId}");
            if (seller && party.Contact is { } contact)
                foreach (var value in new[] { contact.Phone, contact.Email }.Where(v => !string.IsNullOrWhiteSpace(v)))
                    c.Item().Text(value!).FontColor(Muted);
        });

        private void Details(IContainer container) => container.Background(Lighter(_template.SecondaryColor)).Padding(10).Row(row =>
        {
            var pairs = new List<(string Label, string Value)>
            {
                ("Date de facture", Date(d.IssueDate)),
                ("Catégorie d'opération", FrenchMentions.Category(_france.Category ?? FrenchOperationCategory.Services))
            };
            if (d.DueDate is { } due)
                pairs.Add(("Date d'échéance", Date(due)));
            if (d.Delivery?.Date is { } delivered)
                pairs.Add((_france.Category == FrenchOperationCategory.Goods ? "Date de livraison" : "Date d'exécution", Date(delivered)));
            if (!string.IsNullOrWhiteSpace(d.OrderReference))
                pairs.Add(("Votre commande", d.OrderReference));
            if (!string.IsNullOrWhiteSpace(d.BuyerReference) && d.BuyerReference != d.Number)
                pairs.Add(("Votre référence", d.BuyerReference));
            foreach (var preceding in d.PrecedingInvoices)
                pairs.Add(("Facture d'origine", preceding.IssueDate is { } on ? $"{preceding.Number} du {Date(on)}" : preceding.Number));

            foreach (var group in pairs.Chunk((pairs.Count + 1) / 2))
            {
                row.RelativeItem().Column(c =>
                {
                    foreach (var (label, value) in group)
                    {
                        c.Item().Text(label).FontSize(7.5f).FontColor(Muted);
                        c.Item().PaddingBottom(4).Text(value).SemiBold();
                    }
                });
            }

            if (_france.Delivery is { } delivery)
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text("Adresse de livraison").FontSize(7.5f).FontColor(Muted);
                    if (!string.IsNullOrWhiteSpace(delivery.Name))
                        c.Item().Text(delivery.Name).SemiBold();
                    c.Item().Text(delivery.Line1);
                    c.Item().Text($"{delivery.PostCode} {delivery.City}");
                });
            }
        });

        private void Lines(IContainer container) => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(5.2f);
                columns.RelativeColumn(1.1f);
                columns.RelativeColumn(1.9f);
                columns.RelativeColumn(1.1f);
                columns.RelativeColumn(1.9f);
            });

            table.Header(header =>
            {
                header.Cell().Element(Head).Text("Désignation");
                header.Cell().Element(Head).AlignRight().Text("Qté");
                header.Cell().Element(Head).AlignRight().Text("Prix unit. HT");
                header.Cell().Element(Head).AlignRight().Text("TVA");
                header.Cell().Element(Head).AlignRight().Text("Montant HT");
            });

            foreach (var line in d.Lines)
            {
                table.Cell().Element(Cell).Column(c =>
                {
                    c.Item().Text(line.Name).SemiBold();
                    if (_template.ShowItemDescriptions && !string.IsNullOrWhiteSpace(line.Description) && line.Description != line.Name)
                        c.Item().Text(line.Description).FontSize(8).FontColor(Muted);
                    foreach (var charge in line.AllowancesCharges)
                        c.Item().Text($"{Label(charge)} {Money(charge.IsCharge ? charge.Amount : -charge.Amount)}").FontSize(8).FontColor(Muted);
                });
                table.Cell().Element(Cell).AlignRight().Text(line.Quantity.ToString("0.##", CultureInfo.GetCultureInfo("fr-FR")));
                table.Cell().Element(Cell).AlignRight().Text(Money(line.NetPrice));
                table.Cell().Element(Cell).AlignRight().Text(line.VatCategory is "S" or "Z" ? Rate(line.VatRate ?? 0m) : "–");
                table.Cell().Element(Cell).AlignRight().Text(Money(line.NetAmount));
            }
        });

        private void Totals(IContainer container) => container.Row(row =>
        {
            row.RelativeItem();
            row.ConstantItem(250).Column(c =>
            {
                if (d.AllowancesCharges.Count > 0)
                {
                    Total(c, "Total des lignes HT", d.Totals.LineNetTotal);
                    foreach (var charge in d.AllowancesCharges)
                        Total(c, Label(charge), charge.IsCharge ? charge.Amount : -charge.Amount);
                }
                Total(c, "Total HT", d.Totals.TaxExclusive);
                foreach (var vat in d.VatBreakdown.Where(v => v.Category is "S" or "Z"))
                    Total(c, $"TVA {Rate(vat.Rate)} sur {Money(vat.TaxableAmount)}", vat.TaxAmount);
                if (d.VatBreakdown.All(v => v.Category is not ("S" or "Z")))
                    Total(c, "TVA", 0m);
                c.Item().PaddingVertical(3).LineHorizontal(1).LineColor(Primary);
                Total(c, "Total TTC", d.Totals.TaxInclusive, strong: true);
                if (d.Totals.Prepaid != 0)
                {
                    Total(c, "Acompte versé", -d.Totals.Prepaid);
                    Total(c, "Net à payer", d.Totals.Payable, strong: true);
                }
            });
        });

        private static string Label(EInvoiceAllowanceCharge charge) => charge.ReasonCode switch
        {
            "95" => "Remise",
            "FC" => "Frais de port",
            _ => string.IsNullOrWhiteSpace(charge.Reason) || charge.Reason is "Fee" or "Discount"
                ? (charge.IsCharge ? "Frais" : "Remise")
                : (charge.IsCharge ? "Frais : " : "Remise : ") + charge.Reason.Trim()
        };

        private void Total(ColumnDescriptor column, string label, decimal amount, bool strong = false) =>
            column.Item().PaddingVertical(1.5f).Row(row =>
            {
                var left = row.RelativeItem().Text(label);
                var right = row.ConstantItem(90).AlignRight().Text(Money(amount));
                if (strong)
                {
                    left.Bold().FontColor(Primary);
                    right.Bold().FontColor(Primary);
                }
            });

        private void Mentions(IContainer container) => container.Column(c =>
        {
            var lines = new List<string>();
            foreach (var reason in d.VatBreakdown.Select(b => b.ExemptionReason).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct())
                lines.Add(reason!);
            if (settings is { VatOnDebits: true })
                lines.Add(FrenchMentions.VatOnDebits);
            foreach (var note in d.Notes.Select(n => n.Text.Trim()).Where(n => n.Length > 0 && !lines.Contains(n)))
                lines.Add(note);
            if (lines.Count == 0)
                return;
            c.Item().Text("MENTIONS").FontSize(8).SemiBold().FontColor(Primary);
            foreach (var line in lines)
                c.Item().Text(line);
        });

        private void Payment(IContainer container) => container.Column(c =>
        {
            c.Item().Text("CONDITIONS DE PAIEMENT").FontSize(8).SemiBold().FontColor(Primary);
            if (d.DueDate is { } due)
                c.Item().Text(!string.IsNullOrWhiteSpace(d.PaymentTerms) ? $"{d.PaymentTerms.Trim()} : au plus tard le {Date(due)}." : $"Payable au plus tard le {Date(due)}.");
            foreach (var transfer in d.PaymentInstructions.SelectMany(i => i.CreditTransfers))
                c.Item().Text(string.IsNullOrWhiteSpace(transfer.ProviderId)
                    ? $"Virement : IBAN {Iban(transfer.AccountId)}"
                    : $"Virement : IBAN {Iban(transfer.AccountId)}, BIC {transfer.ProviderId}");
            if (!d.Buyer.IsConsumer)
            {
                c.Item().PaddingTop(4).Text(FrenchMentions.LatePenalties).FontSize(8).FontColor(Muted);
                c.Item().Text(FrenchMentions.RecoveryFee).FontSize(8).FontColor(Muted);
                c.Item().Text(FrenchMentions.NoDiscount).FontSize(8).FontColor(Muted);
            }
        });

        private void Footer(IContainer container) => container.Column(c =>
        {
            c.Item().LineHorizontal(0.75f).LineColor(Secondary);
            c.Item().PaddingTop(4).Row(row =>
            {
                var legal = string.IsNullOrWhiteSpace(settings?.LegalLine) ? d.Seller.Name : $"{d.Seller.Name}, {settings.LegalLine.Trim()}";
                row.RelativeItem().Text(legal).FontSize(8).FontColor(Muted);
                row.ConstantItem(70).AlignRight().Text(text =>
                {
                    text.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
                    text.Span("Page ");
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

        private static string Iban(string iban) =>
            string.Join(" ", Enumerable.Range(0, (iban.Length + 3) / 4).Select(i => iban.Substring(i * 4, Math.Min(4, iban.Length - i * 4))));

        private static IEnumerable<string> AddressLines(EInvoiceAddress address)
        {
            foreach (var line in new[] { address.Line1, address.Line2, address.Line3 }.Where(l => !string.IsNullOrWhiteSpace(l)))
                yield return line!.Trim();
            var city = string.Join(" ", new[] { address.PostCode, address.City }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()));
            if (city.Length > 0)
                yield return city;
            if (!string.IsNullOrWhiteSpace(address.CountryCode) && !string.Equals(address.CountryCode, "FR", StringComparison.OrdinalIgnoreCase))
                yield return CountryName(address.CountryCode);
        }

        private static string CountryName(string code) => code.ToUpperInvariant() switch
        {
            "CH" => "Suisse",
            "BE" => "Belgique",
            "DE" => "Allemagne",
            "ES" => "Espagne",
            "IT" => "Italie",
            "LU" => "Luxembourg",
            "GB" => "Royaume-Uni",
            _ => Data.Countries.Find(code)?.Name ?? code
        };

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
