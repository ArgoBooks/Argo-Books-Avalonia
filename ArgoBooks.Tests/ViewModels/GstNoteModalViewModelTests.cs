using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The note window (S9) for DN/26-27/0001 to Goa Coastal Resorts, two more bar stools at ₹4,500 with IGST.</summary>
public class GstNoteModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime NoteDate = new(2027, 1, 12);
    private CompanyData Books { get; }
    private Invoice Goa { get; }

    public GstNoteModalViewModelTests()
    {
        Books = IndiaSampleBooks.Books();
        Goa = GstNotesTests.GoaInvoice(Books);
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(Books));
    }

    private GstNoteModalViewModel TwoMoreStools()
    {
        var vm = new GstNoteModalViewModel();
        vm.OpenNew(Goa.Id, DocumentKind.DebitNote);
        vm.NoteDate = new DateTimeOffset(NoteDate);
        vm.ApplyPaperEdit("quantity", 1, "2");
        return vm;
    }

    [Fact]
    public void TheWindow_ShowsWhatGoaWillOwe()
    {
        var vm = TwoMoreStools();

        Assert.Equal("This raises what Goa Coastal Resorts Pvt Ltd owes from ₹1,21,540.00 to ₹1,32,160.00.", vm.NoteEffect);
        Assert.Equal((9_000m, 1_620m, 10_620m), (vm.Note!.Taxable, vm.Note.Tax, vm.Note.Total));
        Assert.Contains("DN/26-27/0001", vm.PreviewHtml);
    }

    [Fact]
    public async Task SavingADraft_TakesTheNumberUntilUndone()
    {
        var revenues = Books.Revenues.Count;
        var vm = TwoMoreStools();

        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        var draft = Assert.Single(CorrectionNotes.All(Books));
        Assert.Equal(("DN/26-27/0001", CorrectionNoteStatus.Draft, 10_620m), (draft.Number, draft.Status, draft.Total));
        Assert.Equal(revenues, Books.Revenues.Count);
        Assert.Equal("DN/26-27/0002", new DocumentNumbering(Books).Peek(DocumentKind.DebitNote, NoteDate));

        Undo();
        Assert.Empty(CorrectionNotes.All(Books));
        Assert.Equal("DN/26-27/0001", new DocumentNumbering(Books).Peek(DocumentKind.DebitNote, NoteDate));

        Redo();
        Assert.Equal("DN/26-27/0001", Assert.Single(CorrectionNotes.All(Books)).Number);
    }

    [Fact]
    public async Task ANoteThatAddsNothing_IsNotSaved()
    {
        var vm = new GstNoteModalViewModel();
        vm.OpenNew(Goa.Id, DocumentKind.DebitNote);

        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        Assert.Equal("Type how many or how much to add on at least one line.", vm.ValidationMessage);
        Assert.Empty(CorrectionNotes.All(Books));
    }
}
