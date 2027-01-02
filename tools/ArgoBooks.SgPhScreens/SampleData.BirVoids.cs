using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.Philippines;

namespace ArgoBooks.SgPhScreens;

internal static partial class SampleData
{
    public const string PowerBill = "EXP-PH-POWER-202612";

    private static DateTime LocalToUtc(DateTime local) => DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();

    /// <summary>December's two voids as the void store keeps them, the tax code each withholding customer uses, and the 2307s they sent for the third quarter.</summary>
    private static void StudioVoids(CompanyData data)
    {
        var ph = data.Settings.Company.Philippines!;

        var wrongClient = Invoice(data, "SI-000146", "CUS-003", new DateTime(2026, 12, 21), 30, "PH:vat", "PHP", ("Catalogue design", 1, 92000m));
        data.Revenues.RemoveAll(r => r.InvoiceId == wrongClient.Id);
        var voidedAt = LocalToUtc(new DateTime(2026, 12, 21, 9, 31, 0));
        wrongClient.Status = InvoiceStatus.Cancelled;
        wrongClient.History.Add(new InvoiceHistoryEntry { Action = "Cancelled", Timestamp = voidedAt });
        wrongClient.UpdatedAt = voidedAt;
        ph.Voids.Add(BirVoids.For(data, wrongClient, "Typed for the wrong client. Reissued to Pasig River Foods, Inc. as SI-000147.", Owner, voidedAt));

        var bill = data.Expenses.Single(e => e.Id == PowerBill);
        var estimate = Purchase(data, PowerBill + "-E", "PH:vat", bill.Amount - 900m, bill.Date, "PHP", "Electricity", "SUP-002", bill.ReferenceNumber, "PRD-CAT-PH-02",
            bill.Date.AddDays(1));
        data.Expenses.Remove(estimate);
        ph.Voids.Add(BirVoids.For(data, estimate, "Keyed from the meter estimate. Entered again from the bill.", Owner, LocalToUtc(bill.Date.AddDays(2).AddHours(11).AddMinutes(8))));

        foreach (var customer in ph.WithholdingCustomers)
            customer.Atc = "WC160";

        void Certificate(string customerId, int quarter, decimal month1, decimal month2, decimal month3, decimal withheld) => ph.Certificates2307.Add(new Bir2307
        {
            Id = $"2307-{customerId}-Q{quarter}", CustomerId = customerId, Year = 2026, Quarter = quarter, Atc = "WC160",
            Month1 = month1, Month2 = month2, Month3 = month3, TaxWithheld = withheld
        });

        Certificate("CUS-001", 3, 0m, 180000m, 180000m, 7200m);
        Certificate("CUS-002", 3, 0m, 96000m, 42000m, 2760m);
        // The bank withheld on the VAT-inclusive amount, so its certificate shows more than the books.
        Certificate("CUS-003", 3, 0m, 0m, 162400m, 3248m);
        Certificate("CUS-001", 4, 180000m, 152000m, 180000m, 10240m);
    }
}
