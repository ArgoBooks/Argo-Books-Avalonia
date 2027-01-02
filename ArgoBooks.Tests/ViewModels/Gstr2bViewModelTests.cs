using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.ViewModels;
using Xunit;
using Sample = ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Import GSTR-2B window (S18) and the Purchase matching tab (S19) on December's GSTR-2B for the sample shop, on 15 January 2027.</summary>
public class Gstr2bViewModelTests : ModalViewModelTestBase
{
    private readonly List<string> _mails = [];
    private bool _confirms = true;

    private static CompanyData Use(CompanyData data)
    {
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        return data;
    }

    private static ImportGstr2bModalViewModel Import(CompanyData data, Func<bool>? allowed = null, Action? blocked = null) =>
        new(() => data, () => Sample.Today, () => Task.FromResult<string?>(null), allowed ?? (() => true), blocked ?? (() => { }));

    private PurchaseMatchingViewModel Matching(CompanyData data)
    {
        var matching = new PurchaseMatchingViewModel(() => data, () => Sample.Today, () => Sample.Reg(data), (_, _) => Task.FromResult(_confirms), _mails.Add);
        matching.Reload();
        return matching;
    }

    private static Gstr2bReadResult Read(Gstr2bStatement statement) =>
        Gstr2bReader.Read(Encoding.UTF8.GetBytes(Gstr2bSample.Json(statement)), statement.FileName);

    private static List<Gstr2bRowItem> Rows(PurchaseMatchingViewModel matching) => matching.MatchRows.OfType<Gstr2bRowItem>().ToList();

    private static Gstr2bRowItem Row(PurchaseMatchingViewModel matching, int tab, string document)
    {
        matching.MatchTab = tab;
        return Rows(matching).Single(r => r.Document == document);
    }

    private static void Run(Gstr2bRowItem row, int figures, string action) =>
        row.Figures[figures].Actions.Single(a => a.Text == action).Command.Execute(null);

    [Fact(DisplayName = "S18: the steps name December 2026-27, and the chosen file reads as 14 documents from 8 suppliers with ₹90,900.00 of GST")]
    public void S18_TheChosenFileIsShownBeforeItIsImported()
    {
        var data = Use(Gstr2bSample.Books());
        var window = Import(data);

        window.Open();
        window.Load(Read(Gstr2bSample.Statement()), "returns_14012027_R2B_27AKXPD4821M1ZM.zip");

        Assert.True(window.IsOpen);
        Assert.Equal("On gst.gov.in, open Returns Dashboard, choose 2026-27 and December, and open GSTR-2B.", window.Steps[0].Text);
        Assert.Equal("returns_14012027_R2B_27AKXPD4821M1ZM.zip", window.FileName);
        Assert.Equal("GSTR-2B for December 2026, made on 14/01/2027", window.PreviewTitle);
        Assert.Equal("14 documents from 8 suppliers · ₹90,900.00 GST", window.PreviewDetail);
        Assert.False(window.HasAgainNote);
        Assert.False(window.HasError);
        Assert.True(window.ImportCommand.CanExecute(null));
    }

    [Fact(DisplayName = "S18: GSTR-2A, another GSTIN's file and anything else are refused with the design's words")]
    public void S18_FilesThatCantBeImported()
    {
        var data = Use(Gstr2bSample.Books());
        var window = Import(data);
        window.Open();

        window.Load(new Gstr2bReadResult(null, Gstr2bReadError.IsGstr2a), "returns_R2A.json");
        Assert.Equal("This looks like GSTR-2A. Download GSTR-2B instead; it's the one GSTR-3B uses.", window.Error);

        window.Load(new Gstr2bReadResult(null, Gstr2bReadError.NotGstr2b), "sales.csv");
        Assert.Equal("This isn't a GSTR-2B download.", window.Error);

        var other = Gstr2bSample.Statement();
        other.Gstin = "29AAGCB7383J1Z4";
        window.Load(new Gstr2bReadResult(other, Gstr2bReadError.None), "returns_R2B_29AAGCB7383J1Z4.json");
        Assert.Equal("This file is for GSTIN 29AAGCB7383J1Z4, not this company's 27AKXPD4821M1ZM.", window.Error);
        Assert.False(window.ImportCommand.CanExecute(null));
    }

    [Fact(DisplayName = "S18: Import keeps the GSTR-2B with undo and redo; importing December again says what it keeps")]
    public void S18_Import_WithUndo_AndAgain()
    {
        var data = Use(Gstr2bSample.Books());
        var window = Import(data);
        Gstr2bStatement? shown = null;
        window.AfterImport = s => shown = s;
        window.Open();
        window.Load(Read(Gstr2bSample.Statement()), "returns_14012027_R2B_27AKXPD4821M1ZM.zip");

        window.ImportCommand.Execute(null);

        Assert.False(window.IsOpen);
        var imported = Assert.Single(data.Gstr2bStatements!);
        Assert.Same(imported, shown);
        Assert.Equal(("G2B-001", new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), 14), (imported.Id, imported.PeriodStart, imported.PeriodEnd, imported.Documents.Count));
        Undo();
        Assert.Null(data.Gstr2bStatements);
        Redo();
        Assert.Same(imported, Assert.Single(data.Gstr2bStatements!));

        window.Open();
        window.Load(Read(Gstr2bSample.Statement()), "returns_16012027_R2B_27AKXPD4821M1ZM.zip");
        Assert.Equal("You imported December's GSTR-2B on 15/01/2027. Importing again keeps your choices for documents that haven't changed.", window.AgainNote);
    }

    [Fact(DisplayName = "S18: without Premium, Import GSTR-2B opens the upgrade window")]
    public void S18_IsPremium()
    {
        var data = Use(Gstr2bSample.Books());
        var blocked = 0;
        var window = Import(data, () => false, () => blocked++);

        window.Open();

        Assert.False(window.IsOpen);
        Assert.Equal(1, blocked);
    }

    [Fact(DisplayName = "S19: the cards, tabs and partly matched document as the design draws them")]
    public void S19_CardsTabsAndThePartlyMatchedDocument()
    {
        var (data, _) = Gstr2bSample.Imported();
        Use(data);

        var matching = Matching(data);

        Assert.Equal(["December 2026"], matching.Months);
        Assert.Equal(("14", "₹90,900 GST"), (matching.InGstr2bCount, matching.InGstr2bDetail));
        Assert.Equal(("11", "₹79,020 GST"), (matching.MatchedCount, matching.MatchedDetail));
        Assert.Equal(("4", "3 in GSTR-2B, 1 only in books"), (matching.ToCheckCount, matching.ToCheckDetail));
        Assert.Equal(("₹88,308", "Matched, at the lower figure"), (matching.ClaimableNow, matching.ClaimableDetail));
        Assert.Equal("0", matching.ToRejectCount);
        Assert.Equal(("Matched (11)", "Partly matched (1)", "Missing in books (2)", "Missing in GSTR-2B (1)"),
            (matching.MatchedTabText, matching.PartlyMatchedTabText, matching.MissingInBooksTabText, matching.MissingInGstr2bTabText));
        Assert.Equal(1, matching.MatchTab);

        var row = Assert.Single(Rows(matching));
        Assert.Equal(("Mahalaxmi Timber Mart", "27ABMPM5521C1ZT", "MTM/26-27/0702", "28/12/2026"), (row.Supplier, row.Gstin, row.Document, row.Date));
        Assert.Equal(("GSTR-2B", "52,000.00", "4,680.00", "4,680.00", "", "Expense, 28/12/2026"),
            (row.Figures[0].Source, row.Figures[0].Taxable, row.Figures[0].Cgst, row.Figures[0].Sgst, row.Figures[0].Igst, row.Figures[0].InBooks));
        Assert.Equal(["Use GSTR-2B figures"], row.Figures[0].Actions.Select(a => a.Text));
        Assert.Equal(("Books", "51,600.00", "4,644.00"), (row.Figures[1].Source, row.Figures[1].Taxable, row.Figures[1].Cgst));
        Assert.Equal(["Keep mine", "Ask supplier"], row.Figures[1].Actions.Select(a => a.Text));
        Assert.Equal("Until this is settled, Argo Books claims the lower figure: ₹9,288.00.", matching.MatchRows.OfType<Gstr2bNoteItem>().Single().Text);
    }

    [Fact(DisplayName = "S19: the other three lists with their actions and the note on waiting")]
    public void S19_TheOtherLists()
    {
        var (data, _) = Gstr2bSample.Imported();
        Use(data);
        var matching = Matching(data);

        matching.MatchTab = 0;
        Assert.Equal(11, Rows(matching).Count);
        var gfw = Rows(matching)[0];
        Assert.Equal(("GFW/1182", "1,40,000.00", "25,200.00", "Expense, 02/12/2026"), (gfw.Document, gfw.Figures[0].Taxable, gfw.Figures[0].Igst, gfw.Figures[0].InBooks));
        Assert.Equal(["Unmatch"], gfw.Figures[0].Actions.Select(a => a.Text));

        matching.MatchTab = 2;
        Assert.Equal(["SSH/1502", "PPC/26-27/251"], Rows(matching).Select(r => r.Document));
        Assert.Equal(["Add to books", "Link to an expense", "Reject in IMS"], Rows(matching)[0].Figures[0].Actions.Select(a => a.Text));
        Assert.Equal(("Not in your books", false), (Rows(matching)[0].Figures[0].InBooks, Rows(matching)[0].Figures[0].IsInBooks));

        matching.MatchTab = 3;
        var missing = Assert.Single(Rows(matching));
        Assert.Equal(("Shree Sai Hardware", "SSH/1488", "25,000.00", "2,250.00"), (missing.Supplier, missing.Document, missing.Figures[0].Taxable, missing.Figures[0].Sgst));
        Assert.Equal(["Ask supplier", "Wait"], missing.Figures[0].Actions.Select(a => a.Text));
        Assert.Equal("You can't claim this credit until the supplier reports it. Argo Books checks again when you import January's GSTR-2B.",
            matching.MatchRows.OfType<Gstr2bNoteItem>().Single().Text);
    }

    [Fact(DisplayName = "S19: Keep mine, Reject in IMS and Wait settle what is to check, each with undo and redo")]
    public void S19_Choices_WithUndo()
    {
        var (data, statement) = Gstr2bSample.Imported();
        Use(data);
        var matching = Matching(data);

        Run(Row(matching, 1, "MTM/26-27/0702"), 1, "Keep mine");
        Assert.Equal("3", matching.ToCheckCount);
        Assert.Equal(("Keeping yours", "Check again"), (Rows(matching)[0].Figures[1].InBooks, Rows(matching)[0].Figures[1].Actions[0].Text));
        Undo();
        Assert.Equal("4", matching.ToCheckCount);
        Redo();
        Assert.Equal("3", matching.ToCheckCount);

        Run(Row(matching, 2, "SSH/1502"), 0, "Reject in IMS");
        Assert.Equal(("1", "2"), (matching.ToRejectCount, matching.ToCheckCount));
        Assert.Equal("Don't reject", Row(matching, 2, "SSH/1502").Figures[0].Actions[^1].Text);

        Run(Row(matching, 3, "SSH/1488"), 0, "Wait");
        Assert.Equal("1", matching.ToCheckCount);
        Assert.Contains(statement.Choices, c => c.Kind == Gstr2bChoiceKind.Wait && c.Key == "exp:EXP-13");
        Undo();
        Assert.Equal("2", matching.ToCheckCount);
    }

    [Fact(DisplayName = "S19: Use GSTR-2B figures changes the expense after the confirmation, with undo and redo")]
    public async Task S19_UseFigures_WithUndo()
    {
        var (data, _) = Gstr2bSample.Imported();
        Use(data);
        var matching = Matching(data);
        var expense = data.Expenses.Single(e => e.Gst?.SupplierInvoiceNumber == "MTM/26-27/0702");

        _confirms = false;
        await matching.UseFiguresAsync(Row(matching, 1, "MTM/26-27/0702").Item);
        Assert.Equal(60_888m, expense.Total);

        _confirms = true;
        await matching.UseFiguresAsync(Row(matching, 1, "MTM/26-27/0702").Item);
        Assert.Equal((61_360m, 9_360m), (expense.Total, expense.TaxAmount));
        Assert.Equal(("12", "3", "₹88,380"), (matching.MatchedCount, matching.ToCheckCount, matching.ClaimableNow));

        Undo();
        Assert.Equal((60_888m, 9_288m, 51_600m), (expense.Total, expense.TaxAmount, expense.LineItems.Single().UnitPrice));
        Assert.Equal("4", matching.ToCheckCount);
        Redo();
        Assert.Equal((61_360m, 52_000m), (expense.Total, expense.LineItems.Single().UnitPrice));
    }

    [Fact(DisplayName = "S19: Ask supplier opens the design's email to the supplier")]
    public void S19_AskSupplier()
    {
        var (data, _) = Gstr2bSample.Imported();
        Use(data);
        var matching = Matching(data);

        Run(Row(matching, 1, "MTM/26-27/0702"), 1, "Ask supplier");

        var mail = Assert.Single(_mails);
        Assert.StartsWith("mailto:accounts2%40example.com?subject=", mail);
        Assert.Contains(Uri.EscapeDataString("GST invoice MTM/26-27/0702 doesn't match"), mail);
        Assert.Contains(Uri.EscapeDataString("GSTR-2B shows a taxable value of ₹52,000.00; your invoice shows ₹51,600.00. Please correct it in your GSTR-1."), mail);
    }

    [Fact(DisplayName = "S19: Link to an expense matches the document and fills in the expense's supplier invoice number, with undo")]
    public void S19_Link_WithUndo()
    {
        var (data, _) = Gstr2bSample.Imported();
        Use(data);
        var unnumbered = Gstr2bSample.Purchase(data, 2, null, new DateTime(2026, 12, 24), 9_000m, 18m);
        var matching = Matching(data);

        matching.Link(Row(matching, 2, "SSH/1502").Item, unnumbered.Id);

        Assert.Equal("SSH/1502", unnumbered.Gst?.SupplierInvoiceNumber);
        Assert.Equal("12", matching.MatchedCount);
        Undo();
        Assert.Null(unnumbered.Gst);
        Assert.Equal("11", matching.MatchedCount);
        Redo();
        Assert.Equal("SSH/1502", unnumbered.Gst?.SupplierInvoiceNumber);
    }

    [Fact(DisplayName = "S19: Add to books adds a supplier the books don't have from the GSTIN and trade name, with undo")]
    public void S19_AddToBooks_AddsTheSupplier()
    {
        var (data, statement) = Gstr2bSample.Imported();
        statement.Documents.Add(new Gstr2bDocument
        {
            SupplierGstin = "29AAGCB7383J1Z4", SupplierName = "Bengaluru Brass Co.", Number = "BBC/77", Date = new DateTime(2026, 12, 20),
            Taxable = 2_000m, Igst = 360m
        });
        Use(data);
        var matching = Matching(data);

        Run(Row(matching, 2, "BBC/77"), 0, "Add to books");

        var supplier = data.Suppliers.Single(s => s.Name == "Bengaluru Brass Co.");
        Assert.Equal(("29AAGCB7383J1Z4", "AAGCB7383J", "Karnataka"), (supplier.India!.Gstin, supplier.India.Pan, supplier.Address.State));
        Undo();
        Assert.DoesNotContain(data.Suppliers, s => s.Name == "Bengaluru Brass Co.");
    }

    [Fact(DisplayName = "S19: Add to books opens the expense window with SSH/1502's supplier, date, ₹9,000 and 9% CGST and SGST")]
    public void S19_AddToBooks_FillsTheExpenseWindow()
    {
        Use(Gstr2bSample.Books());
        var form = new ExpenseModalsViewModel(SalesTaxTestRules.Service("IN"));

        form.OpenFromGstr2b(Gstr2bSample.Document(2, "SSH/1502", new DateTime(2026, 12, 24), 9_000m, 18m), "SUP-3");

        Assert.True(form.IsAddEditModalOpen);
        Assert.Equal(("SUP-3", "IN:cgst-sgst-18", 1_620m), (form.SelectedSupplier?.Id, form.ModalTaxCodeId, form.ModalTaxAmount));
        Assert.Equal(new DateTime(2026, 12, 24), form.ModalDate?.Date);
        Assert.Equal("SSH/1502", form.IndiaExpense.SupplierInvoiceNumber);
    }

    [Fact(DisplayName = "S19: a month with no GSTR-2B imported asks for it")]
    public void S19_NothingImported()
    {
        var data = Use(Gstr2bSample.Books());

        var matching = Matching(data);

        Assert.Equal(["December 2026"], matching.Months);
        Assert.False(matching.HasStatement);
        Assert.Equal(("—", "Not imported yet"), (matching.InGstr2bCount, matching.InGstr2bDetail));
        Assert.Equal("Import December's GSTR-2B from the GST portal to match it with your purchases.", matching.EmptyMessage);
        Assert.Empty(matching.MatchRows);
    }

    [Fact]
    public async Task S19_AnInvoiceDecembersGstr2bAmends_IsSettledInNovember_AndKeepsTheAmendedFigures()
    {
        var data = Use(Gstr2bSample.Books());
        var reg = Sample.Reg(data);
        Gstr2bSample.Purchase(data, 2, "SSH/1399", new DateTime(2026, 11, 20), 14_000m, 18m);
        var november = new Gstr2bStatement { Gstin = Gstr2bSample.Gstin, ReturnPeriod = "112026", FileName = "november.json" };
        november.Documents.Add(Gstr2bSample.Document(2, "SSH/1399", new DateTime(2026, 11, 20), 14_000m, 18m));
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, reg, november, Sample.Today);
        var december = Gstr2bSample.Statement();
        december.Documents.Add(Gstr2bSample.Document(2, "SSH/1399", new DateTime(2026, 11, 20), 15_000m, 18m) with { Section = "b2ba", OriginalNumber = "SSH/1399" });
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, reg, december, Sample.Today);
        var matching = Matching(data);
        await matching.UseFiguresAsync(Row(matching, 1, "SSH/1399").Item);

        matching.MonthIndex = 1;
        var row = Row(matching, 1, "SSH/1399");

        Assert.Equal("0", matching.ToCheckCount);
        Assert.Empty(row.Figures[0].Actions);
        Assert.Equal(("Amended in December's GSTR-2B", 0), (row.Figures[1].InBooks, row.Figures[1].Actions.Count));
    }
}
