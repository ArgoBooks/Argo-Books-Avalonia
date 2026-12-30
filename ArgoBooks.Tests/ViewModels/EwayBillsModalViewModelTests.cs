using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The E-way bills window on the sample shop's December invoices, opened on 15 January 2027 as in S12.</summary>
public class EwayBillsModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime Today = new(2027, 1, 15);
    private const string Ravi = "INV/26-27/0451";

    private readonly CompanyData _books = EwayBillsTests.December2026();
    private readonly List<string> _upgrades = [];
    private readonly List<(string Name, string Json)> _saved = [];

    public EwayBillsModalViewModelTests()
    {
        _books.Settings.Localization.DateFormat = "DD/MM/YYYY";
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(_books));
    }

    private EwayBillsModalViewModel Window(bool premium = true)
    {
        var window = new EwayBillsModalViewModel(() => Today, () => premium,
            (name, json) =>
            {
                _saved.Add((name, json));
                return Task.FromResult<string?>(name);
            },
            _upgrades.Add);
        window.Open();
        return window;
    }

    private Invoice Invoice(string number) => _books.Invoices.Single(i => i.InvoiceNumber == number);

    private static EwayBillRowViewModel RaviRow(EwayBillsModalViewModel window) => window.Rows.Single(r => r.Invoice == Ravi);

    [Fact(DisplayName = "S12: opened in January, the window shows December, with Ravi Menon's invoice ticked for the file")]
    public void Opening_ShowsDecemberWithRaviTicked()
    {
        var window = Window();

        Assert.True(window.IsOpen);
        Assert.Equal(new[] { new DateTime(2027, 1, 1), new DateTime(2026, 12, 1) }, window.Months.Select(m => m.First));
        Assert.Equal(new DateTime(2026, 12, 1), window.SelectedMonth!.First);
        Assert.Equal(new[] { "INV/26-27/0412", "INV/26-27/0445", Ravi }, window.Rows.Select(r => r.Invoice));
        Assert.Equal(new[] { "1,51,040.00", "1,21,540.00", "1,34,992.00" }, window.Rows.Select(r => r.GoodsValue));
        Assert.Equal(new[] { "Maharashtra", "Goa", "Karnataka" }, window.Rows.Select(r => r.To));
        Assert.Equal(new[] { "12", "450", "840" }, window.Rows.Select(r => r.Km));
        Assert.Equal(new[] { "Valid till 09/12/2026", "Valid till 26/12/2026", "Needs one" }, window.Rows.Select(r => r.Status));
        Assert.Equal(new[] { IndiaTone.Good, IndiaTone.Good, IndiaTone.Warning }, window.Rows.Select(r => r.Tone));
        Assert.Equal(new[] { false, false, true }, window.Rows.Select(r => r.IsSelected));
        Assert.Equal(new[] { false, false, true }, window.Rows.Select(r => r.CanSelect));
        Assert.Equal("Download file for 1 invoice", window.DownloadText);
        Assert.True(window.AllSelected);
    }

    [Fact(DisplayName = "The tick box above the table ticks and unticks every invoice that can go in the file")]
    public void AllSelected_TicksEveryInvoiceThatCanGoInTheFile()
    {
        var window = Window();

        window.AllSelected = false;
        Assert.False(RaviRow(window).IsSelected);
        Assert.False(window.CanDownload);
        Assert.Equal("Download file", window.DownloadText);

        window.AllSelected = true;
        Assert.Equal(new[] { false, false, true }, window.Rows.Select(r => r.IsSelected));
    }

    [Fact(DisplayName = "Typing the e-way bill number back unticks the invoice, and closing saves it as one step undo takes back")]
    public void TypingTheNumberAndClosing_SavesItAsOneUndoStep()
    {
        var window = Window();
        var row = RaviRow(window);

        row.Vehicle = "KA01AB1234";
        row.EwayBill = "1412 2211 3344";
        Assert.False(row.IsSelected);
        Assert.False(row.CanSelect);
        Assert.Equal("Valid till 31/12/2026", row.Status);

        window.CloseCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal("KA01AB1234", Invoice(Ravi).India!.VehicleNumber);
        Assert.Equal("1412 2211 3344", Invoice(Ravi).India!.EwayBillNumber);
        Assert.True(_books.ChangesMade);

        Undo();
        Assert.Null(Invoice(Ravi).India!.VehicleNumber);
        Assert.Null(Invoice(Ravi).India!.EwayBillNumber);
        Assert.Equal(840, Invoice(Ravi).India!.DistanceKm);

        Redo();
        Assert.Equal("1412 2211 3344", Invoice(Ravi).India!.EwayBillNumber);
    }

    [Fact(DisplayName = "A window left open when its company closes puts nothing typed in it on any invoice, and downloads nothing")]
    public void ClosingTheCompany_DropsWhatWasTyped_AndTheWindowLetsGoOfIt()
    {
        var window = Window();
        RaviRow(window).Vehicle = "KA01AB1234";

        CompanyWindows.Close(window);
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(new CompanyData()));
        window.DownloadCommand.Execute(null);
        window.CloseCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Empty(window.Rows);
        Assert.Empty(window.Months);
        Assert.Empty(_saved);
        Assert.Null(Invoice(Ravi).India!.VehicleNumber);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact(DisplayName = "Closing with nothing typed leaves no undo step")]
    public void ClosingWithNothingTyped_LeavesNoUndoStep()
    {
        var window = Window();

        window.CloseCommand.Execute(null);

        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact(DisplayName = "Another month keeps what was typed and shows that month's invoices")]
    public void ChangingTheMonth_KeepsWhatWasTyped()
    {
        var window = Window();
        RaviRow(window).Vehicle = "KA01AB1234";

        window.SelectedMonth = window.Months[0];

        Assert.Empty(window.Rows);
        Assert.False(window.HasRows);
        Assert.Equal("KA01AB1234", Invoice(Ravi).India!.VehicleNumber);
    }

    [Fact(DisplayName = "Without Premium the download button opens the upgrade window and saves nothing")]
    public async Task DownloadingWithoutPremium_OpensTheUpgradeWindow()
    {
        var window = Window(premium: false);

        await window.DownloadCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "gst-return-file" }, _upgrades);
        Assert.Empty(_saved);
    }

    [Fact(DisplayName = "A ticked invoice the portal would refuse is named, and no file is saved")]
    public async Task DownloadingWithAProblem_SaysWhatToFix()
    {
        var window = Window();

        await window.DownloadCommand.ExecuteAsync(null);

        Assert.Empty(_saved);
        Assert.True(window.MessageIsError);
        Assert.Equal("INV/26-27/0451: type the vehicle number, or put the transporter's GSTIN on the invoice.", window.Message);

        _books.Settings.Company.PostalCode = "";
        RaviRow(window).Vehicle = "KA01AB1234";
        await window.DownloadCommand.ExecuteAsync(null);

        Assert.Empty(_saved);
        Assert.Equal("Add your business's PIN code in Edit Company, so the file can say where the goods leave from.", window.Message);
    }

    [Fact(DisplayName = "The file for the ticked invoice is saved with the vehicle typed in the window")]
    public async Task Downloading_SavesTheFile()
    {
        var window = Window();
        RaviRow(window).Vehicle = "KA01AB1234";

        await window.DownloadCommand.ExecuteAsync(null);

        var (name, json) = Assert.Single(_saved);
        Assert.Equal("e-way-bills-2026-12.json", name);
        using var file = JsonDocument.Parse(json);
        var bill = Assert.Single(file.RootElement.GetProperty("billLists").EnumerateArray());
        Assert.Equal(Ravi, bill.GetProperty("docNo").GetString());
        Assert.Equal("KA01AB1234", bill.GetProperty("vehicleNo").GetString());
        Assert.False(window.MessageIsError);
        Assert.Equal("Saved e-way-bills-2026-12.json. Upload it on the e-way bill portal.", window.Message);
        Assert.Equal("KA01AB1234", Invoice(Ravi).India!.VehicleNumber);
    }

    [Fact(DisplayName = "The Invoices page offers the window to a GST-registered shop with goods only")]
    public void TheInvoicesPage_OffersTheWindowToAShopWithGoods()
    {
        var page = new InvoicesPageViewModel();
        Assert.True(page.ShowsEwayBills);
        page.Cleanup();

        _books.Products.RemoveAll(p => p.ItemType != "Service");
        page = new InvoicesPageViewModel();
        Assert.False(page.ShowsEwayBills);
        page.Cleanup();
    }
}
