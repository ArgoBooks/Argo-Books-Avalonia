using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Closing a company asks to save when the undo history has moved since the last save. Some edits
/// have no undo entry, so they are tracked apart, or closing would drop them without asking.
/// </summary>
public class UnsavedWithoutUndoTests : ModalViewModelTestBase
{
    [Fact]
    public void ChangeWithNoUndoEntry_LeavesTheCompanyUnsaved()
    {
        Assert.False(App.HasUnsavedCompanyChanges);

        App.CompanyManager!.MarkChangedWithoutUndo();

        Assert.True(App.HasUnsavedCompanyChanges);
    }

    [Fact]
    public void UndoingBackToTheSave_KeepsAChangeWithNoUndoEntry()
    {
        App.UndoRedoManager.RecordAction(new DelegateAction("Edit", () => { }, () => { }));
        App.CompanyManager!.MarkChangedWithoutUndo();

        Undo();

        Assert.True(App.UndoRedoManager.IsAtSavedState);
        Assert.True(App.HasUnsavedCompanyChanges);
    }

    [Fact]
    public void TypingYearEndDetails_LeavesTheCompanyUnsaved()
    {
        var modal = new YearEndModalViewModel();

        modal.AccountNumber = "123456789RP0001";

        Assert.Equal("123456789RP0001", Company.Settings.Company.PayrollAccountNumber);
        Assert.True(App.HasUnsavedCompanyChanges);
    }
}
