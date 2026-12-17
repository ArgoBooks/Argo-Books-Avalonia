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
/// Bank statement lines matched to owner money: a deposit to money in, a withdrawal to money out.
/// </summary>
public class OwnerMoneyBankMatchingTests : ModalViewModelTestBase
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private static OwnerMoneyEntry Entry(string id, OwnerMoneyDirection direction, decimal amount, DateTime date) => new()
    {
        Id = id, Date = date, Direction = direction, Amount = amount, Currency = "USD", Description = "From personal account"
    };

    private static BankStatementLine Line(decimal amount, DateTime date, string description = "E-TRANSFER J SMITH") => new()
    {
        Id = "L1", Date = date, Amount = amount, Description = description
    };

    private void AddSession(BankStatementLine line) =>
        Company.BankImportSessions.Add(new BankImportSession { Id = "S", Lines = [line] });

    [Fact]
    public void Deposit_SuggestsAMatchingMoneyIn()
    {
        Company.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 500m, new DateTime(2026, 3, 1)));
        var line = Line(500m, new DateTime(2026, 3, 2));

        var result = new BankMatchingService().MatchDeterministic([line], Company, new BankMatchingOptions());

        Assert.Equal(BankLineMatchStatus.Suggested, line.MatchStatus);
        var top = result.CandidatesByLineId[line.Id][0];
        Assert.Equal(BookRecordType.OwnerMoney, top.RecordType);
        Assert.Equal("OWN-00001", top.RecordId);
        Assert.Equal(500m, top.RecordAmount);
        Assert.Equal("Owner Money", top.RecordTypeName);
    }

    [Fact]
    public void Withdrawal_DoesNotSuggestAMoneyIn()
    {
        Company.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 500m, new DateTime(2026, 3, 1)));
        Company.OwnerMoney.Add(Entry("OWN-00002", OwnerMoneyDirection.Out, 500m, new DateTime(2026, 3, 1)));
        var line = Line(-500m, new DateTime(2026, 3, 2));
        var service = new BankMatchingService();
        var options = new BankMatchingOptions();

        var suggested = Assert.Single(service.FindCandidates(line, Company, options));
        Assert.Equal("OWN-00002", suggested.RecordId);
        Assert.Equal(-500m, suggested.RecordAmount);

        var picks = service.GetManualMatchOptions(line, Company, options);
        Assert.DoesNotContain(picks, c => c.RecordId == "OWN-00001");
        Assert.Contains(picks, c => c.RecordId == "OWN-00002");
    }

    [Fact]
    public void ConfirmMatch_MarksTheEntryMatched()
    {
        var entry = Entry("OWN-00001", OwnerMoneyDirection.In, 500m, new DateTime(2026, 3, 1));
        Company.OwnerMoney.Add(entry);
        var line = Line(500m, new DateTime(2026, 3, 2));
        var service = new BankMatchingService();
        var options = new BankMatchingOptions();

        Assert.True(service.ConfirmMatch(line, Assert.Single(service.FindCandidates(line, Company, options)), Company));

        Assert.True(entry.BankMatched);
        Assert.Equal("L1", entry.BankMatchedLineId);
        Assert.NotNull(entry.BankMatchedDate);
        Assert.Equal(BookRecordType.OwnerMoney, line.MatchedRecordType);

        // The next matching run keeps the match, since the entry still names the line.
        var result = service.MatchDeterministic([line], Company, options);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Empty(result.UnmatchedBookRecords);

        service.UnlinkMatch(line, Company);
        Assert.False(entry.BankMatched);
        Assert.Null(entry.BankMatchedLineId);
    }

    [Theory]
    [InlineData(750, OwnerMoneyDirection.In)]
    [InlineData(-750, OwnerMoneyDirection.Out)]
    public void RecordAsOwnerMoney_CreatesAndMatches_UndoRemoves(int amount, OwnerMoneyDirection direction)
    {
        var line = Line(amount, new DateTime(2026, 3, 2), "Transfer from savings");
        AddSession(line);
        var vm = new BankMatchingPageViewModel();

        vm.RecordAsOwnerMoneyCommand.Execute(vm.Lines.Single());

        var entry = Assert.Single(Company.OwnerMoney);
        Assert.Equal("OWN-00001", entry.Id);
        Assert.Equal(new DateTime(2026, 3, 2), entry.Date);
        Assert.Equal(direction, entry.Direction);
        Assert.Equal(750m, entry.Amount);
        Assert.Equal(Company.Settings.Localization.Currency, entry.Currency);
        Assert.Equal("Transfer from savings", entry.Description);
        Assert.Equal("Bank matching", entry.ImportSource);
        Assert.True(entry.BankMatched);
        Assert.Equal("L1", entry.BankMatchedLineId);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal(BookRecordType.OwnerMoney, line.MatchedRecordType);
        Assert.Equal("OWN-00001", line.MatchedRecordId);
        Assert.Equal("Add owner money 'OWN-00001'", App.UndoRedoManager.UndoDescription);
        Assert.Equal(1, App.UndoRedoManager.UndoCount);

        Undo();
        Assert.Empty(Company.OwnerMoney);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
        Assert.Null(line.MatchedRecordId);

        Redo();
        Assert.Same(entry, Assert.Single(Company.OwnerMoney));
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal("OWN-00001", line.MatchedRecordId);
        Assert.Equal("L1", entry.BankMatchedLineId);
    }

    [Fact]
    public void DeletingAMatchedEntry_ReleasesTheLine_UndoRematches()
    {
        var entry = Entry("OWN-00001", OwnerMoneyDirection.In, 500m, new DateTime(2026, 3, 1));
        Company.OwnerMoney.Add(entry);
        var line = Line(500m, new DateTime(2026, 3, 2));
        AddSession(line);
        var service = new BankMatchingService();
        var options = new BankMatchingOptions();
        service.ConfirmMatch(line, Assert.Single(service.FindCandidates(line, Company, options)), Company);

        DeleteConfirmed(entry);

        Assert.Empty(Company.OwnerMoney);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
        Assert.Null(line.MatchedRecordId);

        Undo();
        Assert.Single(Company.OwnerMoney);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal(BookRecordType.OwnerMoney, line.MatchedRecordType);
        Assert.Equal("OWN-00001", line.MatchedRecordId);
        service.MatchDeterministic([line], Company, options);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal("L1", entry.BankMatchedLineId);

        Redo();
        Assert.Empty(Company.OwnerMoney);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
    }

    private static void DeleteConfirmed(OwnerMoneyEntry entry)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = new OwnerMoneyModalsViewModel().DeleteEntry(entry);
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
