using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;

namespace ArgoBooks.Tests.EInvoicing.German;

/// <summary>The German company from the shared test data with e-invoicing on, its files saved to a folder of the test's own.</summary>
internal sealed class GermanTestData : IDisposable
{
    public GermanTestData(GermanEInvoiceFormat? customerFormat = GermanEInvoiceFormat.Zugferd)
    {
        (Data, Invoice) = EInvoiceTestData.German();
        Data.Invoices.Clear();
        Folder = Path.Combine(Path.GetTempPath(), "ArgoBooks-Tests-DE-" + Guid.NewGuid().ToString("N"));
        Settings.Enabled = true;
        Settings.SaveFolder = Folder;
        Settings.TurnoverOverThreshold = false;
        Data.Customers[0].EInvoicing!.GermanFormat = customerFormat;
        Invoice.IssueDate = EInvoicingKit.IssueDay;
        Invoice.DueDate = EInvoicingKit.IssueDay.AddDays(30);
        Invoice.LineItems[0].UnitPrice = 500m;
        Invoice.Total = 1200m;
    }

    public CompanyData Data { get; }

    public Invoice Invoice { get; }

    public string Folder { get; }

    public GermanyEInvoiceSettings Settings => GermanFormats.Settings(Data);

    public static GermanyModule Module => new();

    /// <summary>The invoice's model built and prepared as the issuer does.</summary>
    public EInvoiceDocument Document()
    {
        var document = EInvoiceBuilder.FromInvoice(Data, Invoice, EInvoiceTestData.Options);
        Module.Prepare(Data, document);
        return document;
    }

    public void Dispose()
    {
        if (Directory.Exists(Folder))
            Directory.Delete(Folder, recursive: true);
    }
}
