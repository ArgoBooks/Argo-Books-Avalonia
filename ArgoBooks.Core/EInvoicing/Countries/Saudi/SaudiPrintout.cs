using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Printing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>Lays out a Saudi tax invoice, simplified tax invoice or note with every label in Arabic and English, as the VAT regulations ask.</summary>
public static class SaudiPrintout
{
    public static GulfPrintout Invoice(CompanyData data, Invoice invoice)
    {
        var track = invoice.EInvoice?.Zatca;
        var customer = data.GetCustomer(invoice.CustomerId);
        var simplified = track?.Flow == ZatcaFlow.Reporting;
        var lines = invoice.LineItems.Select(l => Line(data, l.ProductId, l.Description, l.Quantity, l.UnitPrice, l.Subtotal, l.TaxRate)).ToList();
        var net = lines.Sum(l => l.Taxable);
        var vat = lines.Sum(l => l.Vat);
        var issued = Issued(invoice.EInvoice, invoice.IssueDate);

        return new GulfPrintout
        {
            Title = simplified ? "Simplified Tax Invoice" : "Tax Invoice",
            TitleArabic = simplified ? "فاتورة ضريبية مبسطة" : "فاتورة ضريبية",
            Bilingual = true,
            Seller = Seller(data),
            Buyer = simplified ? null : Buyer(customer),
            Details =
            [
                new("Invoice number", "رقم الفاتورة", invoice.InvoiceNumber),
                new("Issue date", "تاريخ الإصدار", Day(issued)),
                new("Time of issue", "وقت الإصدار", issued.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
                new("Date of supply", "تاريخ التوريد", Day(invoice.SupplyDate ?? invoice.IssueDate)),
                .. simplified ? Array.Empty<GulfField>() : [new GulfField("Due date", "تاريخ الاستحقاق", Day(invoice.DueDate))],
                .. track == null ? Array.Empty<GulfField>() : [new GulfField("Invoice counter", "عداد الفاتورة", track.Counter.ToString(CultureInfo.InvariantCulture))]
            ],
            Lines = lines,
            LinesWithVatOnly = simplified,
            Currency = "SAR",
            Totals =
            [
                new("Total excluding VAT", "الإجمالي غير شامل ضريبة القيمة المضافة", net),
                new("Total VAT 15%", "مجموع ضريبة القيمة المضافة 15%", vat),
                new(simplified ? "Total including VAT" : "Total amount due", simplified ? "الإجمالي شامل ضريبة القيمة المضافة" : "إجمالي المبلغ المستحق", net + vat, Strong: true)
            ],
            Qr = invoice.EInvoice?.Ids.QrUrl,
            QrCaption = new GulfField("Scan to check the invoice", "امسح الرمز للتحقق من الفاتورة", string.Empty),
            Footer = Footer(invoice.EInvoice?.Ids.Uuid)
        };
    }

    /// <summary>A credit or debit note, which names the invoice it relates to and ZATCA's reason for it.</summary>
    public static GulfPrintout Note(CompanyData data, CorrectionNote note, Invoice original)
    {
        var track = note.EInvoice?.Zatca;
        var credit = note.Kind == DocumentKind.CreditNote;
        var simplified = original.EInvoice?.Zatca?.Flow == ZatcaFlow.Reporting;
        var lines = note.Lines.Select(l => Line(data, l.ProductId, l.Description, l.Quantity,
            l.Quantity == 0 ? l.Taxable : Math.Round(l.Taxable / l.Quantity, 2), l.Taxable, l.GstRate / 100m)).ToList();
        var reason = ZatcaFacts.Reason(track?.Reason ?? note.ReasonCode);
        var issued = Issued(note.EInvoice, note.Date);
        var english = credit ? "Credit Note" : "Debit Note";
        var arabic = credit ? "إشعار دائن" : "إشعار مدين";

        return new GulfPrintout
        {
            Title = english,
            TitleArabic = arabic,
            Bilingual = true,
            Seller = Seller(data),
            Buyer = simplified ? null : Buyer(data.GetCustomer(note.CustomerId)),
            Details =
            [
                new("Note number", "رقم الإشعار", note.Number),
                new("Issue date", "تاريخ الإصدار", Day(issued)),
                new("Time of issue", "وقت الإصدار", issued.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
                new("Reason", "السبب", reason?.English ?? note.ReasonText ?? string.Empty),
                .. track == null ? Array.Empty<GulfField>() : [new GulfField("Invoice counter", "عداد الفاتورة", track.Counter.ToString(CultureInfo.InvariantCulture))]
            ],
            Reference = new GulfField(
                $"This {english.ToLowerInvariant()} relates to invoice {original.InvoiceNumber} issued on",
                $"هذا {arabic} يتعلق بالفاتورة رقم ({original.InvoiceNumber}) الصادرة بتاريخ {Day(original.IssueDate)}" + (reason != null ? " · " + reason.Arabic : string.Empty),
                Day(original.IssueDate)),
            Lines = lines,
            LinesWithVatOnly = simplified,
            Currency = "SAR",
            Totals =
            [
                new("Total excluding VAT", "الإجمالي غير شامل ضريبة القيمة المضافة", note.Taxable),
                new("Total VAT 15%", "مجموع ضريبة القيمة المضافة 15%", note.Tax),
                new(credit ? "Total credited" : "Total amount due", credit ? "إجمالي المبلغ المسترد" : "إجمالي المبلغ المستحق", note.Total, Strong: true)
            ],
            Qr = note.EInvoice?.Ids.QrUrl,
            QrCaption = new GulfField("Scan to check the note", "امسح الرمز للتحقق من الإشعار", string.Empty),
            Footer = Footer(note.EInvoice?.Ids.Uuid)
        };
    }

    /// <summary>The time the signed XML gives, which is Saudi time, else the record's issue time moved from UTC to Saudi time.</summary>
    private static DateTime Issued(EInvoiceRecord? record, DateTime fallback) =>
        record?.Zatca?.IssuedAt ?? (record?.IssuedAt is { } utc ? DateTime.SpecifyKind(utc.AddHours(3), DateTimeKind.Unspecified) : fallback);

    private static GulfLine Line(CompanyData data, string? productId, string description, decimal quantity, decimal unitPrice, decimal taxable, decimal rate)
    {
        var arabic = productId != null ? data.GetProduct(productId)?.NameArabic : null;
        var vat = Math.Round(taxable * rate, 2, MidpointRounding.AwayFromZero);
        return new GulfLine(description, arabic, quantity, unitPrice, taxable, rate * 100m, vat);
    }

    private static GulfParty Seller(CompanyData data)
    {
        var company = data.Settings.Company;
        var identity = company.EInvoicing ?? new();
        return new GulfParty("Seller", "المورد", company.Name, identity.NameArabic,
        [
            new("VAT number", "الرقم الضريبي", EInvoiceSettingsDraft.HomeRegistration(data)?.Number ?? string.Empty),
            new("CR number", "السجل التجاري", identity.LegalRegistrationId ?? string.Empty),
            new("Address", "العنوان", Address(identity.BuildingNumber, company.Address, identity.District)),
            new("City", "المدينة", $"{company.City} {company.PostalCode}".Trim()),
            new("Additional no.", "الرقم الإضافي", identity.AdditionalNumber ?? string.Empty)
        ]);
    }

    private static GulfParty Buyer(Customer? customer)
    {
        var details = customer?.EInvoicing ?? new();
        var address = customer?.Address ?? new();
        return new GulfParty("Buyer", "العميل", customer?.CompanyName ?? customer?.Name ?? string.Empty, details.NameArabic,
        [
            new("VAT number", "الرقم الضريبي", customer?.TaxNumber ?? string.Empty),
            new("Address", "العنوان", Address(details.BuildingNumber, address.Street, details.District)),
            new("City", "المدينة", $"{address.City} {address.ZipCode}".Trim()),
            new("Additional no.", "الرقم الإضافي", details.AdditionalNumber ?? string.Empty)
        ]);
    }

    private static string Address(string? building, string? street, string? district) =>
        string.Join(", ", new[] { string.Join(" ", new[] { building, street }.Where(s => !string.IsNullOrWhiteSpace(s))), district }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

    private static IReadOnlyList<GulfField> Footer(string? uuid) => uuid == null
        ? []
        : [new GulfField("UUID", "المعرف الفريد", uuid)];

    // ZATCA's guideline writes dates year first, which reads the same in Arabic and English.
    private static string Day(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
