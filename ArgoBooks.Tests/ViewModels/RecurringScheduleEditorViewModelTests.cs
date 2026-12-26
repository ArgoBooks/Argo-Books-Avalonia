using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Drives the recurring schedule editor's save against an in-memory company. Saving generates any
/// occurrence already due, so what it does to the schedule's dates, status and the conversion
/// queue decides which entries reach the books.
/// </summary>
public class RecurringScheduleEditorViewModelTests : ModalViewModelTestBase
{
    public RecurringScheduleEditorViewModelTests()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Landlord" });
    }

    // With no exchange rate service, an entry in JPY is saved pending (Calculations.md Rule 4).
    private void UseCurrencyWithNoRate()
    {
        Company.Settings.Localization.Currency = "JPY";
        UseNoExchangeRates();
    }

    /// <summary>
    /// The conversion service whose queue the view model's saves mirror into.
    /// </summary>
    private static PendingConversionService ConversionService() =>
        PendingConversionService.Instance ?? new PendingConversionService();

    private static bool ServiceHasQueued(string transactionId) =>
        ConversionService().Entries.Any(p => p.TransactionId == transactionId);

    private RecurringScheduleEditorViewModel NewRentSchedule(DateTime start)
    {
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowNew(CategoryType.Expense);
        vm.Amount = "2000";
        vm.StartDate = new DateTimeOffset(start);
        vm.SelectedCounterparty = vm.CounterpartyOptions.Single();
        return vm;
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("Acme Ltd", false)]
    public async Task ANewRecurringSale_PricesTheWayANewInvoiceForTheCustomerWould(string? company, bool inside)
    {
        Company.Settings.Company.Country = "ZZ";
        Company.Settings.Localization.Currency = "EUR";
        Company.Customers.Add(new Customer { Id = "CUS-001", Name = "Ana", CompanyName = company });
        var vm = new RecurringScheduleEditorViewModel(ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service());
        vm.ShowNew(CategoryType.Revenue);
        vm.Amount = "120";
        vm.StartDate = new DateTimeOffset(DateTime.Today.AddMonths(1));
        vm.SelectedCounterparty = vm.CounterpartyOptions.Single(o => o.Id == "CUS-001");

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(inside, Assert.Single(Company.RecurringTransactions).Template!.PricesIncludeTax);
    }

    [Fact]
    public async Task Save_EntryDueNowWithNoRate_IsQueuedWithTheConversionService()
    {
        UseCurrencyWithNoRate();
        ConversionService();
        var vm = NewRentSchedule(DateTime.Today);

        await vm.SaveCommand.ExecuteAsync(null);

        var entry = Assert.Single(Company.Expenses);
        Assert.True(entry.IsPendingConversion);
        Assert.True(ServiceHasQueued(entry.Id), "Only the company file queued it, so the next conversion pass drops it");
    }

    [Fact]
    public async Task Save_UndoForgetsTheQueuedEntry_AndRedoQueuesItAgain()
    {
        UseCurrencyWithNoRate();
        ConversionService();
        var vm = NewRentSchedule(DateTime.Today);
        await vm.SaveCommand.ExecuteAsync(null);
        var entry = Assert.Single(Company.Expenses);

        Undo();
        var afterUndo = (Company.PendingConversions.Any(p => p.TransactionId == entry.Id), ServiceHasQueued(entry.Id));
        Redo();
        var afterRedo = (Company.PendingConversions.Any(p => p.TransactionId == entry.Id), ServiceHasQueued(entry.Id));

        Assert.Equal((false, false), afterUndo);
        Assert.Equal((true, true), afterRedo);
    }

    /// <summary>
    /// Monthly rent that ran to its end date two months ago. Generation left the next date on the
    /// first occurrence past the end and marked it Completed.
    /// </summary>
    private RecurringTransaction CompletedRent()
    {
        var start = DateTime.Today.AddMonths(-5);
        var end = DateTime.Today.AddMonths(-2);
        var schedule = new RecurringTransaction
        {
            Id = "REC-TXN-00001",
            Type = CategoryType.Expense,
            Frequency = Frequency.Monthly,
            StartDate = start,
            EndDate = end,
            NextDate = RecurrenceSchedule.FirstOnOrAfter(start, Frequency.Monthly, start.Day, end.AddDays(1)),
            Status = RecurringTransactionStatus.Completed,
            ExpenseTemplate = new Expense
            {
                Description = "Rent", Amount = 2000m, Total = 2000m, OriginalCurrency = "USD",
                SupplierId = "SUP-001"
            }
        };
        Company.RecurringTransactions.Add(schedule);
        return schedule;
    }

    [Fact]
    public async Task Save_EndDateMovedPastTheNextDate_RestartsACompletedSchedule()
    {
        var schedule = CompletedRent();
        var nextBefore = schedule.NextDate;
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.EndDate = new DateTimeOffset(DateTime.Today.AddYears(1));

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(RecurringTransactionStatus.Active, schedule.Status);
        Assert.Contains(Company.Expenses, e => e.OccurrenceDate == nextBefore);
        Assert.True(schedule.NextDate > DateTime.Today);
    }

    [Fact]
    public async Task Save_RestartingACompletedSchedule_UndoesBackToCompleted()
    {
        var schedule = CompletedRent();
        var nextBefore = schedule.NextDate;
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.EndDate = null;
        await vm.SaveCommand.ExecuteAsync(null);
        var restarted = (schedule.Status, schedule.NextDate, Company.Expenses.Count);

        Undo();
        var afterUndo = (schedule.Status, schedule.NextDate, Company.Expenses.Count);
        Redo();

        Assert.Equal((RecurringTransactionStatus.Completed, nextBefore, 0), afterUndo);
        Assert.Equal(restarted, (schedule.Status, schedule.NextDate, Company.Expenses.Count));
    }

    private RecurringTransaction Rent(DateTime start)
    {
        var schedule = new RecurringTransaction
        {
            Id = "REC-TXN-00001",
            Type = CategoryType.Expense,
            Frequency = Frequency.Monthly,
            StartDate = start,
            NextDate = start,
            ExpenseTemplate = new Expense
            {
                Description = "Rent", Amount = 2000m, Total = 2000m, OriginalCurrency = "USD",
                SupplierId = "SUP-001"
            }
        };
        Company.RecurringTransactions.Add(schedule);
        return schedule;
    }

    /// <summary>Created ahead of its start, so nothing is generated and the start is still the next date.</summary>
    [Theory]
    [InlineData(50)]
    [InlineData(20)]
    public async Task Save_StartDateMovedBeforeAnythingIsGenerated_NextDateFollowsIt(int newStartInDays)
    {
        var schedule = Rent(DateTime.Today.AddDays(35));
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.StartDate = new DateTimeOffset(DateTime.Today.AddDays(newStartInDays));

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(DateTime.Today.AddDays(newStartInDays), schedule.NextDate);
    }

    /// <summary>
    /// Rent booked on the 1st for months, then moved to the 15th. This month is already booked, so
    /// the next one is the 15th of next month, not a second entry this month.
    /// </summary>
    [Fact]
    public async Task Save_StartDateMovedAfterEntriesExist_MovesToTheNewDayWithoutRepeatingAMonth()
    {
        var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-3);
        var schedule = Rent(start);
        RecurringTransactionService.GenerateDue(Company, DateTime.Today);
        var (nextBefore, entriesBefore) = (schedule.NextDate, Company.Expenses.Count);
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.StartDate = new DateTimeOffset(start.AddDays(14));

        await vm.SaveCommand.ExecuteAsync(null);
        var saved = (schedule.NextDate, Company.Expenses.Count);
        Undo();

        Assert.Equal((nextBefore.AddDays(14), entriesBefore), saved);
        Assert.Equal((start, nextBefore), (schedule.StartDate, schedule.NextDate));
    }

    /// <summary>
    /// Rent on the 20th, done through last month. Moving it to the 5th books this month on the 5th
    /// rather than leaving this month out and carrying on from next month.
    /// </summary>
    [Fact]
    public async Task Save_StartDayMovedEarlier_DoesNotSkipThisMonth()
    {
        var thisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var schedule = Rent(thisMonth.AddMonths(-3).AddDays(19));
        schedule.NextDate = thisMonth.AddDays(19);
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.StartDate = new DateTimeOffset(thisMonth.AddMonths(-3).AddDays(4));

        await vm.SaveCommand.ExecuteAsync(null);

        var fifth = thisMonth.AddDays(4);
        Assert.True(schedule.NextDate == fifth || Company.Expenses.Any(e => e.OccurrenceDate == fifth));
    }

    /// <summary>Rent set up in USD keeps its currency when edited after the company switches to yen.</summary>
    [Fact]
    public async Task Save_AfterTheCompanyCurrencyChanges_KeepsTheScheduleCurrency()
    {
        var schedule = Rent(DateTime.Today.AddDays(35));
        UseCurrencyWithNoRate();
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.EndDate = new DateTimeOffset(DateTime.Today.AddYears(1));

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(("USD", 2000m, 2000m), (schedule.Template!.OriginalCurrency, schedule.Template.Total, schedule.Template.TotalUSD));
    }

    /// <summary>Weekly rent switched to monthly carries on from the start day, not from the next weekly date.</summary>
    [Fact]
    public async Task Save_FrequencyChanged_NextDateFollowsTheNewCadence()
    {
        var start = DateTime.Today.AddDays(-14);
        var schedule = Rent(start);
        schedule.Frequency = Frequency.Weekly;
        schedule.NextDate = DateTime.Today.AddDays(7);
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.FrequencyIndex = (int)Frequency.Monthly;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Empty(Company.Expenses);
        Assert.True(schedule.NextDate > DateTime.Today);
        Assert.Equal(RecurrenceSchedule.FirstOnOrAfter(start, Frequency.Monthly, start.Day, schedule.NextDate), schedule.NextDate);
    }

    /// <summary>
    /// Months of rent were booked and then deleted to tidy up. Those months were still booked once,
    /// so nudging the start must not bring every one of them back as a back-dated entry.
    /// </summary>
    [Fact]
    public async Task Save_StartDateMovedAfterGeneratedEntriesWereDeleted_DoesNotRebookThePast()
    {
        var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-3);
        var schedule = Rent(start);
        RecurringTransactionService.GenerateDue(Company, DateTime.Today);
        var nextBefore = schedule.NextDate;
        Company.Expenses.Clear();
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.StartDate = new DateTimeOffset(start.AddDays(14));

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Empty(Company.Expenses);
        Assert.Equal(nextBefore.AddDays(14), schedule.NextDate);
    }

    /// <summary>
    /// Paused before its first date and resumed months later, so it never generated anything but
    /// the paused months are behind it. Nudging the start must not book them.
    /// </summary>
    [Fact]
    public async Task Save_StartDateMovedAfterResumingPastPausedMonths_DoesNotBookThem()
    {
        var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-3);
        var schedule = Rent(start);
        schedule.NextDate = RecurrenceSchedule.FirstOnOrAfter(start, Frequency.Monthly, start.Day, DateTime.Today);
        var vm = new RecurringScheduleEditorViewModel();
        vm.ShowEdit(schedule);
        vm.StartDate = new DateTimeOffset(start.AddDays(14));

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.DoesNotContain(Company.Expenses, e => e.OccurrenceDate < DateTime.Today);
    }

    /// <summary>
    /// The only generation was undone, so the schedule is new again and an earlier start should
    /// book from that start.
    /// </summary>
    [Fact]
    public async Task Save_StartDateMovedEarlierAfterUndoingItsOnlyGeneration_BooksFromTheNewStart()
    {
        var schedule = Rent(DateTime.Today.AddDays(35));
        var first = new RecurringScheduleEditorViewModel();
        first.ShowEdit(schedule);
        first.StartDate = new DateTimeOffset(DateTime.Today);
        await first.SaveCommand.ExecuteAsync(null);
        Undo();
        var newStart = DateTime.Today.AddMonths(-2);
        var second = new RecurringScheduleEditorViewModel();
        second.ShowEdit(schedule);
        second.StartDate = new DateTimeOffset(newStart);

        await second.SaveCommand.ExecuteAsync(null);

        Assert.Contains(Company.Expenses, e => e.OccurrenceDate == newStart);
    }

    private RecurringScheduleEditorViewModel QuebecSaleEditor()
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "QC";
        Company.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-rq", IsHome = true, Frequency = SalesTaxFrequency.Quarterly
        });
        Company.Customers.Add(new Customer
        {
            Id = "CUS-QC", Name = "Montreal Co", Address = new ArgoBooks.Core.Models.Common.Address { Country = "Canada", State = "QC" }
        });
        var vm = new RecurringScheduleEditorViewModel(ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA"));
        vm.ShowNew(CategoryType.Revenue);
        vm.Amount = "100";
        vm.StartDate = new DateTimeOffset(DateTime.Today.AddMonths(-1));
        vm.SelectedCounterparty = vm.CounterpartyOptions.Single(o => o.Id == "CUS-QC");
        return vm;
    }

    [Fact]
    public async Task Save_AMonthlyQuebecSale_GeneratesSalesWithGstAndQstParts()
    {
        var vm = QuebecSaleEditor();
        Assert.Equal("CA:gst-qst", vm.TaxPicker.SelectedOption?.Id);

        await vm.SaveCommand.ExecuteAsync(null);

        var template = Company.RecurringTransactions.Single().RevenueTemplate!;
        Assert.Equal("CA:gst-qst", template.TaxCodeId);
        Assert.Equal(2, Company.Revenues.Count);
        Assert.All(Company.Revenues, sale =>
        {
            Assert.Equal("CA:gst-qst", sale.TaxCodeId);
            Assert.Equal(new[] { 5.00m, 9.98m }, sale.TaxParts.Select(p => p.Amount));
            Assert.Equal(14.98m, sale.TaxAmount);
            Assert.Equal(114.98m, sale.Total);
        });
    }

    [Fact]
    public async Task Save_ACodePickedByHand_IsTheOneTheSalesCarry()
    {
        var vm = QuebecSaleEditor();
        vm.TaxPicker.SelectedOption = vm.TaxPicker.Options.First(o => o.Id == "CA:gst");

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.All(Company.Revenues, sale =>
        {
            Assert.Equal("CA:gst", sale.TaxCodeId);
            Assert.Equal(5.00m, sale.TaxAmount);
        });
    }

    [Fact]
    public async Task Save_EditingASchedule_KeepsTheTemplatesCode()
    {
        var vm = QuebecSaleEditor();
        vm.TaxPicker.SelectedOption = vm.TaxPicker.Options.First(o => o.Id == "CA:gst");
        await vm.SaveCommand.ExecuteAsync(null);
        var schedule = Company.RecurringTransactions.Single();

        vm.ShowEdit(schedule);
        Assert.Equal("CA:gst", vm.TaxPicker.SelectedOption?.Id);
        Assert.Equal("100", vm.Amount);
        vm.EndDate = new DateTimeOffset(DateTime.Today.AddYears(1));
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("CA:gst", schedule.RevenueTemplate!.TaxCodeId);
        Assert.Equal(5.00m, schedule.RevenueTemplate.TaxAmount);
    }

    [Fact]
    public async Task Save_AnOlderScheduleHealedFromItsTaxedPurchases_KeepsTheirTax()
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "ON";
        var schedule = CompletedRent();
        Company.Expenses.Add(new Expense
        {
            Id = "EXP-OLD", Date = schedule.StartDate, OccurrenceDate = schedule.StartDate, RecurringScheduleId = schedule.Id,
            SupplierId = "SUP-001", Amount = 2000m, TaxAmount = 260m, Total = 2260m, OriginalCurrency = "USD"
        });
        var rules = ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA");
        ArgoBooks.Core.Services.SalesTax.TaxCodeHeal.HealIfNeeded(Company, rules);
        var vm = new RecurringScheduleEditorViewModel(rules);
        vm.ShowEdit(schedule);
        vm.EndDate = new DateTimeOffset(DateTime.Today.AddYears(1));

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("CA:hst-on", schedule.ExpenseTemplate!.TaxCodeId);
        Assert.Equal(260m, schedule.ExpenseTemplate.TaxAmount);
        Assert.Contains(Company.Expenses, e => e.Id != "EXP-OLD");
        Assert.All(Company.Expenses, e => Assert.Equal(260m, e.TaxAmount));
    }
}
