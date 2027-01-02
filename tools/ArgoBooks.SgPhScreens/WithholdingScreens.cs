using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.ViewModels;
using static ArgoBooks.SgPhScreens.SampleData;

namespace ArgoBooks.SgPhScreens;

/// <summary>The studio's expanded withholding screens: the supplier and expense windows, the BIR window's reports and the printed 2307 and 1601-EQ.</summary>
internal static class WithholdingScreens
{
    private static readonly DateTime Today = new(2027, 1, 1);

    private static readonly DateTime PrintedAt = new(2027, 1, 1, 9, 14, 0);

    private static readonly DateTime LastQuarter = new(2026, 10, 1);

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    public static void Register(ScreenList list)
    {
        list.Add("35-supplier-withholds-tax", "Supplier window: the studio withholds 5% expanded withholding tax from its office landlord's rent (WC100)",
            context => OpenSupplierAsync(context, "SUP-001"));
        list.Add("35b-supplier-withholds-tax-person", "Supplier window: a freelance illustrator, withheld from at 5% as a person (WI010), with her name as BIR lists it",
            context => OpenSupplierAsync(context, "SUP-005"));
        list.Add("36-expense-withholding-card", "Expense window: December's office rent entered as a bill, with the tax to withhold and what the landlord is paid", OpenRentAsync);
        list.Add("37-bir-reports-withholding", "BIR reports: the quarter's 2307s, 1601-EQ and alphalist of payees", OpenReportsAsync);
        list.AddDocument("38-form-2307-printed", "BIR Form 2307 for October to December 2026, one page for each payee", Print2307Async);
        list.AddDocument("38b-form-1601-eq-printed", "BIR Form 1601-EQ for October to December 2026, item by item for eBIRForms", Print1601EqAsync);
    }

    /// <summary>The studio withholds from its landlord, its print shop and its freelance illustrator, and each bill records the tax kept back.</summary>
    public static void Apply(CompanyData data)
    {
        Withhold(data, "SUP-001", "WC100");
        Withhold(data, "SUP-004", "WC120");
        Withhold(data, "SUP-005", "WI010", ("Lorenzo", "Bea", "Manalo"));
        foreach (var expense in data.Expenses)
        {
            if (data.GetSupplier(expense.SupplierId ?? string.Empty) is { Philippines.Withholds: true } supplier)
                expense.BirEwt = BirWithholding.Work(BirAtcs.Find(supplier.Philippines.Atc)!, expense.Total, expense.TaxAmount);
        }
    }

    private static void Withhold(CompanyData data, string supplierId, string atc, (string Last, string First, string Middle)? person = null)
    {
        var supplier = data.GetSupplier(supplierId)!;
        supplier.Philippines = new SupplierPhilippines
        {
            Withholds = true, Atc = atc, LastName = person?.Last, FirstName = person?.First, MiddleName = person?.Middle
        };
    }

    private static async Task ShowPageAsync(ScreenContext context, string page)
    {
        context.Use(SampleBusiness.Studio);
        context.ShowAppPage(page);
        await context.WaitAsync(800);
    }

    private static async Task OpenSupplierAsync(ScreenContext context, string supplierId)
    {
        await ShowPageAsync(context, "Suppliers");
        var modal = App.SupplierModalsViewModel!;
        modal.OpenEditModal(new SupplierDisplayItem { Id = supplierId });
        context.OnDone(modal.CloseEditModal);
        await context.WaitAsync(700);
        context.ScrollTo("BIR", 60);
    }

    private static async Task OpenRentAsync(ScreenContext context)
    {
        await ShowPageAsync(context, "Expenses");
        var modal = App.ExpenseModalsViewModel!;
        // A posted BIR bill can only be voided, so the card is drawn on the same rent entered as a new bill on its date.
        modal.OpenDuplicateModal(new ExpenseDisplayItem { Id = "EXP-PH-RENT-202612" });
        modal.ModalDate = new DateTimeOffset(new DateTime(2026, 12, 5));
        context.OnDone(() => modal.IsAddEditModalOpen = false);
        await context.WaitAsync(1200);
        context.ScrollTo("Expanded withholding tax", 160);
    }

    private static async Task OpenReportsAsync(ScreenContext context)
    {
        await ShowPageAsync(context, "SalesTax");
        var bir = App.SalesTaxModalsViewModel!.Bir;
        bir.AsOf = Today;
        bir.Open(3);
        await context.WaitAsync(900);
        context.ScrollTo($"BIR Form 2307 for your suppliers, {DueText.Quarter(LastQuarter).English} {LastQuarter.Year}", 120);
    }

    private static BirHeader Header => BirHeader.For(Data, Bookkeeper, PrintedAt, AppInfo.VersionNumber);

    private static async Task Print2307Async(DocumentContext document)
    {
        SgPhScreens.Session.Use(SampleBusiness.Studio);
        var quarter = new BirWithholdingQuarter(Data, LastQuarter);
        await document.SavePdfAsync(BirWithholdingDocuments.Certificates2307(Data, quarter, quarter.Payees, Header));
    }

    private static async Task Print1601EqAsync(DocumentContext document)
    {
        SgPhScreens.Session.Use(SampleBusiness.Studio);
        var quarter = new BirWithholdingQuarter(Data, LastQuarter);
        await document.SavePdfAsync(BirWithholdingDocuments.Return1601EqPdf(Data, quarter, Header, PhBirDueDates.WithholdingReturnDue(LastQuarter)));
    }
}
