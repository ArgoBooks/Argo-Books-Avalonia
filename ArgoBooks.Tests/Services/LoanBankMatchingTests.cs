using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Bank statement lines matched to loan entries: a deposit to a borrowing, a withdrawal to a payment.
/// </summary>
public class LoanBankMatchingTests : ModalViewModelTestBase
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private Loan AddLoan(string id = "LOAN-00001", string name = "Truck loan")
    {
        var loan = new Loan { Id = id, Name = name, Currency = Company.Settings.Localization.Currency };
        Company.Loans.Add(loan);
        return loan;
    }

    private LoanEntry AddEntry(string id, Loan loan, LoanEntryKind kind, decimal amount, DateTime date, decimal interest = 0m)
    {
        var entry = new LoanEntry { Id = id, LoanId = loan.Id, Kind = kind, Amount = amount, Interest = interest, Date = date };
        Company.LoanEntries.Add(entry);
        return entry;
    }

    private static BankStatementLine Line(decimal amount, DateTime date, string description = "LOAN PAYMENT") => new()
    {
        Id = "L1", Date = date, Amount = amount, Description = description
    };

    private void AddSession(BankStatementLine line) =>
        Company.BankImportSessions.Add(new BankImportSession { Id = "S", Lines = [line] });

    [Fact]
    public void Deposit_SuggestsTheBorrowing()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 10000m, new DateTime(2026, 1, 1));
        var line = Line(10000m, new DateTime(2026, 1, 2));

        var result = new BankMatchingService().MatchDeterministic([line], Company, new BankMatchingOptions());

        Assert.Equal(BankLineMatchStatus.Suggested, line.MatchStatus);
        var top = result.CandidatesByLineId[line.Id][0];
        Assert.Equal(BookRecordType.Loan, top.RecordType);
        Assert.Equal("LNE-00001", top.RecordId);
        Assert.Equal(10000m, top.RecordAmount);
        Assert.Equal("Loan", top.RecordTypeName);
    }

    [Fact]
    public void Withdrawal_SuggestsThePayment_NotItsInterestExpense()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Opening, 5000m, new DateTime(2026, 1, 1));
        LoanBook.AddEntry(Company, new LoanEntry
        {
            LoanId = loan.Id, Kind = LoanEntryKind.Payment, Amount = 600m, Interest = 100m, Date = new DateTime(2026, 3, 1)
        });
        var interestIds = LoanBook.InterestExpenseIds(Company);
        Assert.NotEmpty(interestIds);
        var line = Line(-600m, new DateTime(2026, 3, 2));
        var service = new BankMatchingService();

        var candidates = service.FindCandidates(line, Company, new BankMatchingOptions());

        Assert.Contains(candidates, c => c.RecordType == BookRecordType.Loan);
        Assert.DoesNotContain(candidates, c => c.RecordType == BookRecordType.Expense);
        Assert.DoesNotContain(service.GetManualMatchOptions(line, Company, new BankMatchingOptions()),
            c => c.RecordType == BookRecordType.Expense && interestIds.Contains(c.RecordId));
        Assert.Equal(-600m, candidates.First(c => c.RecordType == BookRecordType.Loan).RecordAmount);
    }

    [Fact]
    public void OpeningEntry_IsNeverACandidate()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Opening, 5000m, new DateTime(2026, 1, 1));
        var line = Line(5000m, new DateTime(2026, 1, 1));
        var service = new BankMatchingService();

        Assert.Empty(service.FindCandidates(line, Company, new BankMatchingOptions()));
        Assert.DoesNotContain(service.GetManualMatchOptions(line, Company, new BankMatchingOptions()),
            c => c.RecordType == BookRecordType.Loan);
    }

    [Fact]
    public void InterestExpense_IsNotInTheMissingList()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Opening, 5000m, new DateTime(2026, 1, 1));
        LoanBook.AddEntry(Company, new LoanEntry
        {
            LoanId = loan.Id, Kind = LoanEntryKind.Payment, Amount = 600m, Interest = 100m, Date = new DateTime(2026, 3, 1)
        });
        var line = Line(-9m, new DateTime(2026, 3, 2), "COFFEE");

        var result = new BankMatchingService().MatchDeterministic([line], Company, new BankMatchingOptions());

        Assert.DoesNotContain(result.UnmatchedBookRecords, r => r.Type == BookRecordType.Expense);
        Assert.Single(result.UnmatchedBookRecords, r => r.Type == BookRecordType.Loan);
        Assert.DoesNotContain(result.UnmatchedBookRecords, r => r.Id == "LNE-00001");
    }

    [Fact]
    public void RecordAsLoan_Payment_CreatesAndMatches_UndoRemovesBoth()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Opening, 5000m, new DateTime(2026, 1, 1));
        var line = Line(-600m, new DateTime(2026, 3, 2), "Truck loan pmt");
        AddSession(line);
        var modals = new LoanModalsViewModel();
        var vm = new BankMatchingPageViewModel { LoanModals = modals };

        vm.RecordAsLoanCommand.Execute(vm.Lines.Single());

        Assert.True(modals.IsEntryFormOpen);
        Assert.Equal(LoanEntryKind.Payment, modals.EntryKind);
        Assert.Equal(loan, modals.SelectedLoan);
        Assert.Equal(new DateTime(2026, 3, 2), modals.EntryDate!.Value.Date);
        Assert.Equal("Truck loan pmt", modals.EntryDescription);
        Assert.Single(Company.LoanEntries);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);

        modals.EntryInterestText = "100";
        modals.SaveEntryCommand.Execute(null);

        Assert.Equal(2, Company.LoanEntries.Count);
        var entry = Company.LoanEntries.Single(e => e.Kind == LoanEntryKind.Payment);
        Assert.Equal(600m, entry.Amount);
        Assert.Equal(100m, entry.Interest);
        Assert.Equal("Bank matching", entry.ImportSource);
        Assert.NotNull(entry.InterestExpenseId);
        Assert.True(entry.BankMatched);
        Assert.Equal("L1", entry.BankMatchedLineId);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal(BookRecordType.Loan, line.MatchedRecordType);
        Assert.Equal(entry.Id, line.MatchedRecordId);
        Assert.Equal($"Record loan payment '{entry.Id}'", App.UndoRedoManager.UndoDescription);
        Assert.Equal(1, App.UndoRedoManager.UndoCount);

        Undo();
        Assert.Single(Company.LoanEntries);
        Assert.Empty(Company.Expenses);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
        Assert.Null(line.MatchedRecordId);

        Redo();
        Assert.Contains(entry, Company.LoanEntries);
        Assert.Single(Company.Expenses);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal(entry.Id, line.MatchedRecordId);
        Assert.Equal("L1", entry.BankMatchedLineId);
    }

    [Fact]
    public void RecordAsLoan_ClosingTheFormUnsaved_RecordsNothing()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Opening, 5000m, new DateTime(2026, 1, 1));
        var line = Line(-600m, new DateTime(2026, 3, 2));
        AddSession(line);
        var modals = new LoanModalsViewModel();
        var vm = new BankMatchingPageViewModel { LoanModals = modals };

        vm.RecordAsLoanCommand.Execute(vm.Lines.Single());
        modals.CloseEntryFormCommand.Execute(null);

        Assert.Single(Company.LoanEntries);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
        Assert.Equal(0, App.UndoRedoManager.UndoCount);
    }

    [Fact]
    public void RecordAsLoan_Deposit_OpensABorrowing()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Opening, 5000m, new DateTime(2026, 1, 1));
        var line = Line(2000m, new DateTime(2026, 3, 2), "Advance");
        AddSession(line);
        var modals = new LoanModalsViewModel();
        var vm = new BankMatchingPageViewModel { LoanModals = modals };

        vm.RecordAsLoanCommand.Execute(vm.Lines.Single());
        modals.SaveEntryCommand.Execute(null);

        var entry = Company.LoanEntries.Single(e => e.Kind == LoanEntryKind.Borrowed);
        Assert.Equal(2000m, entry.Amount);
        Assert.Equal($"Record loan borrowing '{entry.Id}'", App.UndoRedoManager.UndoDescription);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
    }

    [Fact]
    public void DeletingAMatchedPayment_ReleasesTheLine_UndoRematches()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Opening, 5000m, new DateTime(2026, 1, 1));
        var entry = AddEntry("LNE-00002", loan, LoanEntryKind.Payment, 600m, new DateTime(2026, 3, 1));
        var line = Line(-600m, new DateTime(2026, 3, 2));
        AddSession(line);
        var service = new BankMatchingService();
        var options = new BankMatchingOptions();
        service.ConfirmMatch(line, Assert.Single(service.FindCandidates(line, Company, options)), Company);
        Assert.True(entry.BankMatched);

        DeleteConfirmed(m => m.DeleteEntry(entry));

        Assert.DoesNotContain(entry, Company.LoanEntries);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
        Assert.Null(line.MatchedRecordId);

        Undo();
        Assert.Contains(entry, Company.LoanEntries);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal(BookRecordType.Loan, line.MatchedRecordType);
        Assert.Equal("LNE-00002", line.MatchedRecordId);
        service.MatchDeterministic([line], Company, options);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal("L1", entry.BankMatchedLineId);

        Redo();
        Assert.DoesNotContain(entry, Company.LoanEntries);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
    }

    [Fact]
    public void DeletingALoan_ReleasesItsLines_UndoRematches()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Opening, 5000m, new DateTime(2026, 1, 1));
        var entry = AddEntry("LNE-00002", loan, LoanEntryKind.Borrowed, 2000m, new DateTime(2026, 3, 1));
        var line = Line(2000m, new DateTime(2026, 3, 2));
        AddSession(line);
        var service = new BankMatchingService();
        var options = new BankMatchingOptions();
        service.ConfirmMatch(line, Assert.Single(service.FindCandidates(line, Company, options)), Company);

        DeleteConfirmed(m => m.DeleteLoan(loan));

        Assert.Empty(Company.Loans);
        Assert.Empty(Company.LoanEntries);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
        Assert.Null(line.MatchedRecordId);

        Undo();
        Assert.Single(Company.Loans);
        Assert.Equal(2, Company.LoanEntries.Count);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal("LNE-00002", line.MatchedRecordId);
        Assert.Equal("L1", entry.BankMatchedLineId);

        Redo();
        Assert.Empty(Company.LoanEntries);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
    }

    private static void DeleteConfirmed(Func<LoanModalsViewModel, Task> delete)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = delete(new LoanModalsViewModel());
            if (dialog.IsOpen)
                dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }
}
