using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class LoanModalsViewModelTests : ModalViewModelTestBase
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private static DateTimeOffset Day(int year, int month, int day) => new(new DateTime(year, month, day));

    private Loan AddLoan(string id = "LOAN-00001", decimal? rate = null, string name = "Truck loan")
    {
        var loan = new Loan { Id = id, Name = name, AnnualRatePercent = rate, Currency = Company.Settings.Localization.Currency };
        Company.Loans.Add(loan);
        return loan;
    }

    private LoanEntry AddEntry(string id, Loan loan, LoanEntryKind kind, decimal amount, DateTime date, decimal interest = 0m)
    {
        var entry = new LoanEntry { Id = id, LoanId = loan.Id, Kind = kind, Amount = amount, Interest = interest, Date = date };
        Company.LoanEntries.Add(entry);
        return entry;
    }

    private static LoanModalsViewModel NewModals() => new();

    private LoanModalsViewModel SaveNewLoan(string name, string amount, bool existing = false)
    {
        var modals = NewModals();
        modals.OpenNewLoan();
        modals.FormName = name;
        modals.FormIsExisting = existing;
        modals.FormAmountText = amount;
        modals.FormDate = Day(2026, 1, 10);
        modals.SaveLoan();
        return modals;
    }

    private LoanEntry AddFiledInterestPayment()
    {
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 3, 31), DueDate = new DateTime(2026, 4, 30), Currency = "USD", Unlocked = false
        });
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        var payment = AddEntry("LNE-00002", loan, LoanEntryKind.Payment, 300m, new DateTime(2026, 2, 10), interest: 20m);
        Company.Expenses.Add(new Expense { Id = "PUR-1", Date = new DateTime(2026, 2, 10), OriginalCurrency = "USD", Total = 20m });
        payment.InterestExpenseId = "PUR-1";
        return payment;
    }

    [Fact]
    public void LoanEntry_WithFiledInterest_DeleteIsLocked()
    {
        AddFiledInterestPayment();
        var modals = NewModals();
        modals.OpenHistory(Company.Loans[0]);

        var payment = modals.HistoryEntries.Single(e => e.Id == "LNE-00002");
        Assert.True(payment.IsLocked);
        Assert.Contains("Q1 2026", payment.DeleteTip);
        Assert.False(modals.HistoryEntries.Single(e => e.Id == "LNE-00001").IsLocked);

        var page = new LoansPageViewModel();
        var row = page.Loans.Single();
        Assert.True(row.IsLocked);
        Assert.Contains("Q1 2026", row.DeleteTip);
        page.Cleanup();
    }

    [Fact]
    public void LoanEntryEdit_MovingFiledInterestOut_ShowsLabel()
    {
        var payment = AddFiledInterestPayment();
        var modals = NewModals();
        modals.OpenEditEntry(payment);
        Assert.Contains("Q1 2026", modals.EntryDateError);

        modals.EntryInterestText = "0";
        Assert.Contains("Q1 2026", modals.EntryDateError);

        modals.EntryDate = Day(2026, 5, 1);
        Assert.Contains("Q1 2026", modals.EntryDateError);

        modals.SaveEntry();
        Assert.Equal(new DateTime(2026, 2, 10), payment.Date);
        Assert.Equal(20m, payment.Interest);
    }

    [Fact]
    public void SaveNewLoan_AddsTheLoanAndItsBorrowing()
    {
        var modals = SaveNewLoan("Truck loan", "15000");

        var loan = Assert.Single(Company.Loans);
        Assert.Equal("LOAN-00001", loan.Id);
        var entry = Assert.Single(Company.LoanEntries);
        Assert.Equal("LNE-00001", entry.Id);
        Assert.Equal(LoanEntryKind.Borrowed, entry.Kind);
        Assert.Equal(15000m, entry.Amount);
        Assert.False(modals.IsLoanFormOpen);
    }

    [Fact]
    public void SaveNewLoan_AlreadyOwed_AddsAnOpeningEntry()
    {
        SaveNewLoan("Truck loan", "8000", existing: true);

        Assert.Equal(LoanEntryKind.Opening, Assert.Single(Company.LoanEntries).Kind);
    }

    [Fact]
    public void SaveNewLoan_RequiresANameAndAnAmount()
    {
        var modals = SaveNewLoan("", "0");

        Assert.True(modals.IsLoanFormOpen);
        Assert.NotNull(modals.FormNameError);
        Assert.NotNull(modals.FormAmountError);
        Assert.Empty(Company.Loans);
        Assert.Empty(Company.LoanEntries);
    }

    [Fact]
    public void SaveNewLoan_UndoRemovesBoth_RedoRestores()
    {
        SaveNewLoan("Truck loan", "15000");

        Undo();
        Assert.Empty(Company.Loans);
        Assert.Empty(Company.LoanEntries);
        Redo();
        Assert.Single(Company.Loans);
        Assert.Single(Company.LoanEntries);
    }

    private (LoanModalsViewModel Modals, Loan Loan) OpenPayment(decimal? rate, decimal borrowed, DateTime borrowedOn)
    {
        var loan = AddLoan(rate: rate);
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, borrowed, borrowedOn);
        var modals = NewModals();
        modals.OpenRecordPayment(loan);
        return (modals, loan);
    }

    [Fact]
    public void RecordPayment_FillsInterestFromTheRate()
    {
        var (modals, _) = OpenPayment(6.5m, 12000m, new DateTime(2026, 1, 1));

        modals.EntryDate = Day(2026, 1, 31);
        modals.EntryAmountText = "500";

        Assert.Equal("64.11", modals.EntryInterestText);
        Assert.Contains("435.89", modals.PrincipalText);
        Assert.NotNull(modals.InterestHint);
    }

    [Fact]
    public void RecordPayment_KeepsTypedInterest()
    {
        var (modals, _) = OpenPayment(6.5m, 12000m, new DateTime(2026, 1, 1));
        modals.EntryDate = Day(2026, 1, 31);

        modals.EntryInterestText = "70";
        modals.EntryAmountText = "600";

        Assert.Equal("70", modals.EntryInterestText);
    }

    [Fact]
    public void RecordPayment_RejectsPayingMoreThanOwed()
    {
        var (modals, _) = OpenPayment(null, 1000m, new DateTime(2026, 1, 1));
        modals.EntryDate = Day(2026, 2, 1);
        modals.EntryAmountText = "1200";
        modals.EntryInterestText = "0";

        modals.SaveEntry();

        Assert.NotNull(modals.EntryAmountError);
        Assert.True(modals.IsEntryFormOpen);
        Assert.Single(Company.LoanEntries);
    }

    private Loan PaidOffLoan()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        AddEntry("LNE-00002", loan, LoanEntryKind.Payment, 1000m, new DateTime(2026, 3, 1));
        return loan;
    }

    [Fact]
    public void RecordPayment_BackdatedBeyondALaterPayoff_IsRefused()
    {
        var loan = PaidOffLoan();
        var modals = NewModals();
        modals.OpenRecordPayment(loan);
        modals.EntryDate = Day(2026, 2, 1);
        modals.EntryAmountText = "500";
        modals.EntryInterestText = "0";

        modals.SaveEntry();

        Assert.NotNull(modals.EntryAmountError);
        Assert.Equal(2, Company.LoanEntries.Count);
    }

    [Fact]
    public void EditPayment_RaisedPastWhatLaterEntriesAllow_IsRefused()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        var early = AddEntry("LNE-00002", loan, LoanEntryKind.Payment, 200m, new DateTime(2026, 2, 1));
        AddEntry("LNE-00003", loan, LoanEntryKind.Payment, 800m, new DateTime(2026, 3, 1));
        var modals = NewModals();
        modals.OpenEditEntry(early);
        modals.EntryAmountText = "300";
        modals.EntryInterestText = "0";

        modals.SaveEntry();

        Assert.NotNull(modals.EntryAmountError);
        Assert.Equal(200m, early.Amount);
    }

    [Fact]
    public void DeleteBorrowing_ThatLaterPaymentsDependOn_IsRefused()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        var second = AddEntry("LNE-00002", loan, LoanEntryKind.Borrowed, 500m, new DateTime(2026, 2, 1));
        AddEntry("LNE-00003", loan, LoanEntryKind.Payment, 1200m, new DateTime(2026, 3, 1));

        RunWithConfirmation(() => NewModals().DeleteEntry(second));

        Assert.Equal(3, Company.LoanEntries.Count);
    }

    [Fact]
    public void EditBorrowing_LoweredBelowWhatLaterPaymentsNeed_IsRefused()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        var second = AddEntry("LNE-00002", loan, LoanEntryKind.Borrowed, 500m, new DateTime(2026, 2, 1));
        AddEntry("LNE-00003", loan, LoanEntryKind.Payment, 1200m, new DateTime(2026, 3, 1));
        var modals = NewModals();
        modals.OpenEditEntry(second);
        modals.EntryAmountText = "100";

        modals.SaveEntry();

        Assert.Equal("Later payments would pay more than is owed.", modals.EntryAmountError);
        Assert.Equal(500m, second.Amount);
    }

    [Fact]
    public void EditFirstBorrowing_MovedPastAPayment_IsRefused()
    {
        var loan = PaidOffLoan();
        var modals = NewModals();
        modals.OpenEditEntry(Company.LoanEntries[0]);
        modals.EntryDate = Day(2026, 4, 1);

        modals.SaveEntry();

        Assert.NotNull(modals.EntryAmountError);
        Assert.Equal(new DateTime(2026, 1, 1), Company.LoanEntries[0].Date);
    }

    [Fact]
    public void RecordPayment_WithinTheBalance_StillSaves()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        AddEntry("LNE-00002", loan, LoanEntryKind.Payment, 400m, new DateTime(2026, 3, 1));
        var modals = NewModals();
        modals.OpenRecordPayment(loan);
        modals.EntryDate = Day(2026, 2, 1);
        modals.EntryAmountText = "600";
        modals.EntryInterestText = "0";

        modals.SaveEntry();

        Assert.Null(modals.EntryAmountError);
        Assert.Equal(3, Company.LoanEntries.Count);
    }

    [Fact]
    public void RecordPayment_RejectsInterestAboveTheAmount()
    {
        var (modals, _) = OpenPayment(null, 1000m, new DateTime(2026, 1, 1));
        modals.EntryDate = Day(2026, 2, 1);
        modals.EntryAmountText = "100";
        modals.EntryInterestText = "150";

        modals.SaveEntry();

        Assert.NotNull(modals.EntryInterestError);
        Assert.Single(Company.LoanEntries);
    }

    [Fact]
    public void RecordPayment_Saves_AndUndoRemovesIt()
    {
        var (modals, _) = OpenPayment(null, 1000m, new DateTime(2026, 1, 1));
        modals.EntryDate = Day(2026, 2, 1);
        modals.EntryAmountText = "300";
        modals.EntryInterestText = "20";

        modals.SaveEntry();

        Assert.Equal(2, Company.LoanEntries.Count);
        Assert.False(modals.IsEntryFormOpen);
        Undo();
        Assert.Single(Company.LoanEntries);
    }

    [Fact]
    public void RecordPayment_SwitchingToALoanWithNoRate_ClearsTheFilledInterest()
    {
        var rated = AddLoan("LOAN-00001", 6.5m, "A loan");
        AddEntry("LNE-00001", rated, LoanEntryKind.Borrowed, 12000m, new DateTime(2026, 1, 1));
        var plain = AddLoan("LOAN-00002", null, "B loan");
        AddEntry("LNE-00002", plain, LoanEntryKind.Borrowed, 5000m, new DateTime(2026, 1, 1));
        var modals = NewModals();
        modals.OpenRecordPayment(rated);
        modals.EntryDate = Day(2026, 1, 31);
        Assert.Equal("64.11", modals.EntryInterestText);

        modals.SelectedLoan = plain;

        Assert.Equal(string.Empty, modals.EntryInterestText);
    }

    [Fact]
    public void RecordPayment_OpensWithNoFiguresUntilAnAmountIsTyped()
    {
        var (modals, _) = OpenPayment(6.5m, 12000m, new DateTime(2026, 1, 1));

        Assert.Equal(string.Empty, modals.PrincipalText);
        Assert.Equal(string.Empty, modals.OwedAfterText);
    }

    [Fact]
    public void SaveNewLoan_WithNoDate_AsksForOne()
    {
        var modals = NewModals();
        modals.OpenNewLoan();
        modals.FormName = "Truck loan";
        modals.FormAmountText = "100";
        modals.FormDate = null;

        modals.SaveLoan();

        Assert.Equal("Choose a date.", modals.FormDateError);
        Assert.Null(modals.FormAmountError);
        Assert.Empty(Company.Loans);
    }

    [Fact]
    public void SaveEntry_WithNoDate_AsksForOne()
    {
        var (modals, _) = OpenPayment(null, 1000m, new DateTime(2026, 1, 1));
        modals.EntryAmountText = "100";
        modals.EntryDate = null;

        modals.SaveEntry();

        Assert.Equal("Choose a date.", modals.EntryDateError);
        Assert.Single(Company.LoanEntries);
    }

    [Fact]
    public void EditFinalPayment_Unchanged_Saves()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        var payment = AddEntry("LNE-00002", loan, LoanEntryKind.Payment, 1000m, new DateTime(2026, 2, 1));
        var modals = NewModals();

        modals.OpenEditEntry(payment);
        modals.SaveEntry();

        Assert.Null(modals.EntryAmountError);
        Assert.Null(modals.EntryInterestError);
        Assert.False(modals.IsEntryFormOpen);
    }

    [Fact]
    public void DeleteFirstEntry_DoesNothing()
    {
        var loan = AddLoan();
        var first = AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));

        RunWithConfirmation(() => NewModals().DeleteEntry(first));

        Assert.Single(Company.LoanEntries);
    }

    [Fact]
    public void DeleteLoan_RemovesItAndUndoRestores()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));

        RunWithConfirmation(() => NewModals().DeleteLoan(loan));

        Assert.Empty(Company.Loans);
        Assert.Empty(Company.LoanEntries);
        Undo();
        Assert.Single(Company.Loans);
        Assert.Single(Company.LoanEntries);
    }

    [Fact]
    public void History_ListsNewestFirstWithOwedAfter()
    {
        var loan = AddLoan();
        AddEntry("LNE-00001", loan, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        AddEntry("LNE-00002", loan, LoanEntryKind.Payment, 300m, new DateTime(2026, 2, 1), interest: 20m);
        var modals = NewModals();

        modals.OpenHistory(loan);

        Assert.True(modals.IsHistoryOpen);
        Assert.Equal(["LNE-00002", "LNE-00001"], modals.HistoryEntries.Select(e => e.Id));
        Assert.Contains("720", modals.HistoryEntries[0].OwedAfterText);
        Assert.Contains("1,000", modals.HistoryEntries[1].OwedAfterText);
        Assert.True(modals.HistoryEntries[0].CanDelete);
        Assert.False(modals.HistoryEntries[1].CanDelete);
    }

    private static void RunWithConfirmation(Func<Task> action)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = action();
            if (dialog.IsOpen)
                dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }

    /// <summary>Starts a close request; answers the discard question with Discard or Cancel, and says whether one was asked.</summary>
    private static bool RequestClose(Func<Task> close, bool discard)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = close();
            var asked = dialog.IsOpen;
            if (asked)
            {
                if (discard) dialog.PrimaryActionCommand.Execute(null);
                else dialog.CancelActionCommand.Execute(null);
            }
            return asked;
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }

    [Fact]
    public void RequestCloseLoanForm_UnchangedClosesWithoutAsking()
    {
        var modals = NewModals();
        modals.OpenNewLoan();

        Assert.False(RequestClose(modals.RequestCloseLoanFormAsync, discard: false));
        Assert.False(modals.IsLoanFormOpen);
    }

    [Fact]
    public void RequestCloseLoanForm_ChangedAsksAndDeclineKeepsItOpen()
    {
        var modals = NewModals();
        modals.OpenNewLoan();
        modals.FormName = "Truck loan";

        Assert.True(RequestClose(modals.RequestCloseLoanFormAsync, discard: false));
        Assert.True(modals.IsLoanFormOpen);
        Assert.True(RequestClose(modals.RequestCloseLoanFormAsync, discard: true));
        Assert.False(modals.IsLoanFormOpen);
    }

    [Fact]
    public void RequestCloseEntryForm_UnchangedClosesWithoutAsking()
    {
        AddEntry("LNE-00001", AddLoan(rate: 6m), LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        var modals = NewModals();
        modals.OpenRecordPayment();

        Assert.False(RequestClose(modals.RequestCloseEntryFormAsync, discard: false));
        Assert.False(modals.IsEntryFormOpen);
    }

    [Fact]
    public void RequestCloseEntryForm_ChangedAsksAndDeclineKeepsItOpen()
    {
        AddEntry("LNE-00001", AddLoan(), LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        var modals = NewModals();
        modals.OpenRecordPayment();
        modals.EntryAmountText = "100";

        Assert.True(RequestClose(modals.RequestCloseEntryFormAsync, discard: false));
        Assert.True(modals.IsEntryFormOpen);
        Assert.True(RequestClose(modals.RequestCloseEntryFormAsync, discard: true));
        Assert.False(modals.IsEntryFormOpen);
    }

    [Fact]
    public void OpenRecordPaymentOrNewLoan_WithNoLoansOpensTheLoanForm()
    {
        var modals = NewModals();

        modals.OpenRecordPaymentOrNewLoan();

        Assert.True(modals.IsLoanFormOpen);
        Assert.False(modals.IsEntryFormOpen);
    }

    [Fact]
    public void OpenRecordPaymentOrNewLoan_WithALoanOpensThePaymentForm()
    {
        AddEntry("LNE-00001", AddLoan(), LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1));
        var modals = NewModals();

        modals.OpenRecordPaymentOrNewLoan();

        Assert.True(modals.IsEntryFormOpen);
        Assert.False(modals.IsLoanFormOpen);
    }
}
