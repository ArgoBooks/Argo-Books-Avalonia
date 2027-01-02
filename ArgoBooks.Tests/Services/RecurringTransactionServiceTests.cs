using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// A schedule generates real transactions flagged for review, so the books stay complete while
/// each occurrence is still put in front of someone.
/// </summary>
public class RecurringTransactionServiceTests
{
    private static (CompanyData data, RecurringTransaction schedule) WithMonthlyRent(DateTime start)
    {
        var data = new CompanyData();
        var schedule = new RecurringTransaction
        {
            Id = "REC-TXN-00001",
            Type = CategoryType.Expense,
            Frequency = Frequency.Monthly,
            StartDate = start,
            NextDate = start,
            ExpenseTemplate = new Expense { Description = "Rent", Amount = 2000m, Total = 2000m }
        };
        data.RecurringTransactions.Add(schedule);
        return (data, schedule);
    }

    [Fact]
    public void NextRecurringTransactionId_UsesTheRecTxnPrefix()
    {
        var data = new CompanyData();
        var ids = new IdGenerator(data);

        Assert.Equal("REC-TXN-00001", ids.NextRecurringTransactionId());
        Assert.Equal("REC-TXN-00002", ids.NextRecurringTransactionId());
    }

    [Fact]
    public void GenerateDue_AfterALongGap_ProducesOneEntryPerMissedOccurrence()
    {
        var (data, _) = WithMonthlyRent(new DateTime(2026, 1, 1));

        var generated = RecurringTransactionService.GenerateDue(data, new DateTime(2026, 5, 15));

        Assert.Equal(5, generated.Count);
        Assert.Equal(5, data.Expenses.Count);
        Assert.All(data.Expenses, e => Assert.True(e.NeedsReview));
        Assert.Equal(new DateTime(2026, 6, 1), data.RecurringTransactions[0].NextDate);
    }

    [Fact]
    public void GenerateDue_RunTwice_ProducesNothingTheSecondTime()
    {
        var (data, _) = WithMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 5, 15));

        var second = RecurringTransactionService.GenerateDue(data, new DateTime(2026, 5, 15));

        Assert.Empty(second);
        Assert.Equal(5, data.Expenses.Count);
    }

    [Fact]
    public void GenerateDue_RewoundSchedule_DoesNotDuplicateExistingOccurrences()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 5, 15));

        schedule.NextDate = new DateTime(2026, 3, 1);
        var again = RecurringTransactionService.GenerateDue(data, new DateTime(2026, 5, 15));

        Assert.Empty(again);
        Assert.Equal(5, data.Expenses.Count);
    }

    [Fact]
    public void GenerateDue_SkippedDate_AdvancesWithoutGenerating()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        schedule.SkippedDates.Add(new DateTime(2026, 2, 1));

        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 3, 15));

        Assert.Equal(2, data.Expenses.Count);
        Assert.DoesNotContain(data.Expenses, e => e.OccurrenceDate == new DateTime(2026, 2, 1));
    }

    [Fact]
    public void GenerateDue_PastTheEndDate_MarksTheScheduleCompleted()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        schedule.EndDate = new DateTime(2026, 2, 28);

        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 6, 1));

        Assert.Equal(2, data.Expenses.Count);
        Assert.Equal(RecurringTransactionStatus.Completed, schedule.Status);
    }

    [Fact]
    public void GenerateDue_CorruptFarPastDate_StopsAtTheCap()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(1900, 1, 1));
        schedule.Frequency = Frequency.Weekly;

        var generated = RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 1));

        Assert.Equal(RecurringTransactionService.MaxOccurrencesPerSchedulePerRun, generated.Count);
    }

    [Fact]
    public void GenerateDue_RevenueSchedule_AddsToRevenues()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        schedule.Type = CategoryType.Revenue;
        schedule.ExpenseTemplate = null;
        schedule.RevenueTemplate = new Revenue { Description = "Retainer", Amount = 500m, Total = 500m };

        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 2, 15));

        Assert.Equal(2, data.Revenues.Count);
        Assert.Empty(data.Expenses);
    }

    [Fact]
    public void GenerateDue_PausedSchedule_GeneratesNothing()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        schedule.Status = RecurringTransactionStatus.Paused;

        Assert.Empty(RecurringTransactionService.GenerateDue(data, new DateTime(2026, 5, 1)));
    }

    [Fact]
    public void GenerateDue_DoesNotCarryReceiptOrBankMatchFromTheTemplate()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        schedule.ExpenseTemplate!.ReceiptId = "RCP-001";
        schedule.ExpenseTemplate.BankMatched = true;

        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15));

        var entry = Assert.Single(data.Expenses);
        Assert.Null(entry.ReceiptId);
        Assert.False(entry.BankMatched);
    }

    [Fact]
    public void SkipOccurrence_RecordsTheDateOnce()
    {
        var (_, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));

        RecurringTransactionService.SkipOccurrence(schedule, new DateTime(2026, 2, 1));
        RecurringTransactionService.SkipOccurrence(schedule, new DateTime(2026, 2, 1));

        Assert.Single(schedule.SkippedDates);
    }

    [Fact]
    public void UnskipOccurrence_RemovesTheDate()
    {
        var (_, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.SkipOccurrence(schedule, new DateTime(2026, 2, 1));

        RecurringTransactionService.UnskipOccurrence(schedule, new DateTime(2026, 2, 1));

        Assert.Empty(schedule.SkippedDates);
    }

    [Fact]
    public void FindCorrectableOccurrences_ExcludesBankMatchedEntries()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 3, 15));
        data.Expenses[0].BankMatched = true;

        var correctable = RecurringTransactionService.FindCorrectableOccurrences(data, schedule, oldAmount: 2000m);

        Assert.Equal(2, correctable.Count);
        Assert.DoesNotContain(data.Expenses[0], correctable);
    }

    [Fact]
    public void FindCorrectableOccurrences_IgnoresEntriesFromOtherSchedules()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15));
        data.Expenses.Add(new Expense { Id = "PUR-2026-09999", RecurringScheduleId = "REC-TXN-00002" });

        Assert.Single(RecurringTransactionService.FindCorrectableOccurrences(data, schedule, oldAmount: 2000m));
    }

    [Fact]
    public void CorrectOccurrences_UpdatesOnlyTheGivenEntries()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 3, 15));
        data.Expenses[0].BankMatched = true;

        var correctable = RecurringTransactionService.FindCorrectableOccurrences(data, schedule, oldAmount: 2000m);
        EditTemplateAmount(schedule, 2200m);
        RecurringTransactionService.CorrectOccurrences(data, schedule, correctable);

        Assert.Equal(2000m, data.Expenses[0].Total);
        Assert.Equal(2200m, data.Expenses[1].Total);
        Assert.Equal(2200m, data.Expenses[2].Total);
    }

    private static (CompanyData data, RecurringTransaction schedule) WithForeignMonthlyRent(DateTime start)
    {
        var (data, schedule) = WithMonthlyRent(start);
        schedule.ExpenseTemplate!.OriginalCurrency = "CAD";
        schedule.ExpenseTemplate.TotalUSD = 1500m;
        schedule.ExpenseTemplate.UnitPrice = 2000m;
        return (data, schedule);
    }

    [Fact]
    public void GenerateDue_ForeignCurrency_ConvertsEachOccurrenceAtItsOwnDate()
    {
        var (data, _) = WithForeignMonthlyRent(new DateTime(2026, 1, 1));

        // A rate that moves by month, so a stale template value would be visible.
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 3, 15),
            (_, date) => 0.70m + date.Month * 0.01m);

        Assert.Equal(3, data.Expenses.Count);
        Assert.Equal(2000m * 0.71m, data.Expenses[0].TotalUSD);
        Assert.Equal(2000m * 0.72m, data.Expenses[1].TotalUSD);
        Assert.Equal(2000m * 0.73m, data.Expenses[2].TotalUSD);
        Assert.All(data.Expenses, e => Assert.False(e.IsPendingConversion));
    }

    [Fact]
    public void GenerateDue_NoRateForTheOccurrence_QueuesItRatherThanGuessing()
    {
        var (data, _) = WithForeignMonthlyRent(new DateTime(2026, 1, 1));

        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15),
            (_, _) => null);

        var entry = Assert.Single(data.Expenses);
        Assert.True(entry.IsPendingConversion);

        var queued = Assert.Single(data.PendingConversions);
        Assert.Equal(entry.Id, queued.TransactionId);
        Assert.Equal("Expense", queued.TransactionType);
        Assert.Equal("CAD", queued.OriginalCurrency);
        Assert.Equal(new DateTime(2026, 1, 1), queued.TransactionDate);
        Assert.Equal(2000m, queued.Total);
    }

    [Fact]
    public void GenerateDue_UsdSchedule_NeedsNoConversion()
    {
        var (data, _) = WithMonthlyRent(new DateTime(2026, 1, 1));

        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15),
            (_, _) => null);

        var entry = Assert.Single(data.Expenses);
        Assert.False(entry.IsPendingConversion);
        Assert.Empty(data.PendingConversions);
    }

    #region Correcting past entries

    private static decimal RateFor(DateTime date) => 0.70m + date.Month * 0.01m;

    /// <summary>A rate that moves by month, so an entry converted at the wrong date shows it.</summary>
    private static decimal? MonthlyRate(string currency, DateTime date) => RateFor(date);

    private static decimal? NoRate(string currency, DateTime date) => null;

    /// <summary>What the schedule editor does on save: a new amount, and its own USD figure.</summary>
    private static void EditTemplateAmount(RecurringTransaction schedule, decimal amount, decimal staleUsd = 0m)
    {
        var template = schedule.Template!;
        template.Amount = amount;
        template.Total = amount;
        template.UnitPrice = amount;
        template.TotalUSD = staleUsd;
        template.UnitPriceUSD = staleUsd;
        if (template.LineItems.Count > 0)
            template.LineItems = [new LineItem { Description = template.Description, Quantity = 1, UnitPrice = amount }];
    }

    [Fact]
    public void FindCorrectableOccurrences_LeavesOutEntriesNoLongerAtTheOldAmount()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 3, 15));
        data.Expenses[1].Amount = 1800m;

        var correctable = RecurringTransactionService.FindCorrectableOccurrences(data, schedule, oldAmount: 2000m);

        Assert.Equal(2, correctable.Count);
        Assert.DoesNotContain(data.Expenses[1], correctable);
    }

    [Fact]
    public void CorrectOccurrences_KeepsTheEntrysOwnTaxShippingDiscountAndFee()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15));
        var entry = Assert.Single(data.Expenses);
        entry.TaxAmount = 100m;
        entry.ShippingCost = 20m;
        entry.Discount = 5m;
        entry.Fee = 3m;
        entry.Total = 2000m + 100m + 20m + 3m - 5m;

        EditTemplateAmount(schedule, 2200m);
        RecurringTransactionService.CorrectOccurrences(data, schedule, [entry]);

        Assert.Equal(2200m, entry.Amount);
        Assert.Equal((100m, 20m, 5m, 3m), (entry.TaxAmount, entry.ShippingCost, entry.Discount, entry.Fee));
        Assert.Equal(2200m + 100m + 20m + 3m - 5m, entry.Total);
    }

    [Fact]
    public void AnEntryWhosePricesHoldTheTax_IsFoundAtTheOldAmount_AndCorrectedWithoutAddingTheTaxAgain()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15));
        var entry = Assert.Single(data.Expenses);
        entry.PricesIncludeTax = true;
        entry.TaxAmount = 230.09m;
        entry.Total = 2000m;

        var correctable = RecurringTransactionService.FindCorrectableOccurrences(data, schedule, oldAmount: 2000m);
        EditTemplateAmount(schedule, 2200m);
        RecurringTransactionService.CorrectOccurrences(data, schedule, correctable);

        Assert.Same(entry, Assert.Single(correctable));
        Assert.Equal((2200m, 2200m), (entry.Amount, entry.Total));
    }

    [Fact]
    public void CorrectOccurrences_UpdatesTheLineItemTheEditFormReadsTheSubtotalFrom()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        schedule.ExpenseTemplate!.LineItems = [new LineItem { Description = "Rent", Quantity = 1, UnitPrice = 2000m }];
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15));
        var entry = Assert.Single(data.Expenses);

        EditTemplateAmount(schedule, 2200m);
        RecurringTransactionService.CorrectOccurrences(data, schedule, [entry]);

        var line = Assert.Single(entry.LineItems);
        Assert.Equal(2200m, line.UnitPrice);
        Assert.Equal(entry.Amount, entry.LineItems.Sum(li => li.Amount));
    }

    [Fact]
    public void CorrectOccurrences_ConvertsEachEntryAtItsOwnDate()
    {
        var (data, schedule) = WithForeignMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 3, 15), MonthlyRate);

        EditTemplateAmount(schedule, 2200m, staleUsd: 2200m * RateFor(new DateTime(2026, 1, 1)));
        RecurringTransactionService.CorrectOccurrences(data, schedule, data.Expenses.ToList(), MonthlyRate);

        Assert.All(data.Expenses, e => Assert.Equal(2200m * RateFor(e.Date), e.TotalUSD));
    }

    [Fact]
    public void CorrectOccurrences_NoRateForTheEntrysDate_QueuesItInsteadOfCopyingTheTemplateFigure()
    {
        var (data, schedule) = WithForeignMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15), MonthlyRate);
        var entry = Assert.Single(data.Expenses);

        // Edited offline: the editor could not convert, so the template holds the raw amount.
        EditTemplateAmount(schedule, 2200m, staleUsd: 2200m);
        RecurringTransactionService.CorrectOccurrences(data, schedule, [entry], NoRate);

        Assert.True(entry.IsPendingConversion);
        Assert.Equal(0m, entry.EffectiveTotalUSD);
        var queued = Assert.Single(data.PendingConversions);
        Assert.Equal((entry.Id, 2200m), (queued.TransactionId, queued.Total));
    }

    [Fact]
    public void CorrectOccurrences_PendingEntry_ReplacesItsQueuedAmount()
    {
        var (data, schedule) = WithForeignMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15), NoRate);
        var entry = Assert.Single(data.Expenses);

        EditTemplateAmount(schedule, 2200m, staleUsd: 2200m);
        RecurringTransactionService.CorrectOccurrences(data, schedule, [entry], NoRate);

        Assert.Equal(2200m, Assert.Single(data.PendingConversions).Total);
    }

    [Fact]
    public void CorrectOccurrences_Revert_RestoresTheUsdFiguresTheBooksRead()
    {
        var (data, schedule) = WithForeignMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15), MonthlyRate);
        var entry = Assert.Single(data.Expenses);
        var original = (entry.Amount, entry.Total, entry.TotalUSD, entry.UnitPriceUSD, entry.EffectiveTotalUSD);

        EditTemplateAmount(schedule, 2200m, staleUsd: 1650m);
        var correction = RecurringTransactionService.CorrectOccurrences(data, schedule, [entry], MonthlyRate);
        correction.Revert(data);

        Assert.Equal(original, (entry.Amount, entry.Total, entry.TotalUSD, entry.UnitPriceUSD, entry.EffectiveTotalUSD));
    }

    [Fact]
    public void CorrectOccurrences_UndoThenRedo_MovesTheQueuedAmountWithTheEntry()
    {
        var (data, schedule) = WithForeignMonthlyRent(new DateTime(2026, 1, 1));
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15), NoRate);
        var entry = Assert.Single(data.Expenses);
        EditTemplateAmount(schedule, 2200m, staleUsd: 2200m);
        var correction = RecurringTransactionService.CorrectOccurrences(data, schedule, [entry], NoRate);

        correction.Revert(data);
        Assert.Equal(2000m, Assert.Single(data.PendingConversions).Total);
        Assert.True(entry.IsPendingConversion);

        correction.Reapply(data);
        Assert.Equal(2200m, Assert.Single(data.PendingConversions).Total);
    }

    /// <summary>Tax on a USD entry falls back to TotalUSD over Total, so both must move together.</summary>
    [Fact]
    public void CorrectOccurrences_UsdEntryWithTax_ReportsTheTaxItCarries()
    {
        var (data, schedule) = WithMonthlyRent(new DateTime(2026, 1, 1));
        schedule.ExpenseTemplate!.TotalUSD = 2000m;
        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 1, 15));
        var entry = Assert.Single(data.Expenses);
        entry.TaxAmount = 100m;
        entry.Total = 2100m;

        EditTemplateAmount(schedule, 2200m, staleUsd: 2200m);
        RecurringTransactionService.CorrectOccurrences(data, schedule, [entry]);

        Assert.Equal(100m, entry.EffectiveTaxAmountUSD);
        Assert.Equal(entry.Total, entry.EffectiveTotalUSD);
    }

    #endregion

    #region In-use checks

    /// <summary>
    /// A schedule outliving its counterparty keeps generating entries against a record that is
    /// gone, so the delete guards have to see the reference even though it sits on the template
    /// rather than on the schedule itself.
    /// </summary>
    [Fact]
    public void IsCustomerInUse_SeesTheCustomerOnARevenueTemplate()
    {
        var data = new CompanyData();
        data.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00001",
            Type = CategoryType.Revenue,
            RevenueTemplate = new Revenue { CustomerId = "CUS-001" }
        });

        Assert.True(RecurringTransactionService.IsCustomerInUse(data, "CUS-001"));
        Assert.False(RecurringTransactionService.IsCustomerInUse(data, "CUS-002"));
        Assert.False(RecurringTransactionService.IsCustomerInUse(data, string.Empty));
    }

    [Fact]
    public void IsSupplierInUse_SeesTheSupplierOnAnExpenseTemplate()
    {
        var data = new CompanyData();
        data.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00002",
            Type = CategoryType.Expense,
            ExpenseTemplate = new Expense { SupplierId = "SUP-001" }
        });

        Assert.True(RecurringTransactionService.IsSupplierInUse(data, "SUP-001"));
        Assert.False(RecurringTransactionService.IsSupplierInUse(data, "SUP-002"));
    }

    /// <summary>A product can sit on either side, so both templates are searched.</summary>
    [Fact]
    public void IsProductInUse_SeesLineItemsOnEitherTemplate()
    {
        var expenseSide = new CompanyData();
        expenseSide.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00003",
            Type = CategoryType.Expense,
            ExpenseTemplate = new Expense { LineItems = [new LineItem { ProductId = "PRD-001" }] }
        });

        var revenueSide = new CompanyData();
        revenueSide.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00004",
            Type = CategoryType.Revenue,
            RevenueTemplate = new Revenue { LineItems = [new LineItem { ProductId = "PRD-001" }] }
        });

        Assert.True(RecurringTransactionService.IsProductInUse(expenseSide, "PRD-001"));
        Assert.True(RecurringTransactionService.IsProductInUse(revenueSide, "PRD-001"));
        Assert.False(RecurringTransactionService.IsProductInUse(expenseSide, "PRD-002"));
    }

    /// <summary>A schedule with no template at all must not be read as using everything.</summary>
    [Fact]
    public void InUseChecks_TolerateAnEmptySchedule()
    {
        var data = new CompanyData();
        data.RecurringTransactions.Add(new RecurringTransaction { Id = "REC-TXN-00005" });

        Assert.False(RecurringTransactionService.IsCustomerInUse(data, "CUS-001"));
        Assert.False(RecurringTransactionService.IsSupplierInUse(data, "SUP-001"));
        Assert.False(RecurringTransactionService.IsProductInUse(data, "PRD-001"));
    }

    #endregion

    [Fact]
    public void GenerateDue_ForAStockedProduct_MovesStockLikeAHandEnteredSale()
    {
        var data = new CompanyData();
        data.Locations.Add(new ArgoBooks.Core.Models.Entities.Location { Id = "LOC-1", Name = "Shop" });
        data.Products.Add(new ArgoBooks.Core.Models.Entities.Product { Id = "PRD-1", Name = "Flour", TrackInventory = true, CostPrice = 2m });
        var stock = new ArgoBooks.Core.Models.Inventory.InventoryItem
        {
            Id = "INV-1", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 10m, UnitCost = 2m
        };
        data.Inventory.Add(stock);
        data.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00001",
            Type = CategoryType.Revenue,
            Frequency = Frequency.Monthly,
            StartDate = new DateTime(2026, 1, 1),
            NextDate = new DateTime(2026, 1, 1),
            RevenueTemplate = new Revenue
            {
                Description = "Standing order", Amount = 15m, Total = 15m, OriginalCurrency = "USD",
                PaymentStatus = RevenuePaymentStatus.Paid,
                LineItems = [new LineItem { ProductId = "PRD-1", Quantity = 3, UnitPrice = 5m }]
            }
        });

        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 2, 15));

        Assert.Equal(2, data.Revenues.Count);
        Assert.Equal(4m, stock.InStock);
    }

    [Fact]
    public void GenerateDue_CatchUp_GivesEachOccurrenceItsOwnId_PastOneTypedByHand()
    {
        var (data, _) = WithMonthlyRent(new DateTime(2026, 1, 1));
        data.Expenses.Add(new Expense { Id = "PUR-2026-00002", Description = "Typed by hand" });

        RecurringTransactionService.GenerateDue(data, new DateTime(2026, 3, 15));

        Assert.Equal(["PUR-2026-00001", "PUR-2026-00003", "PUR-2026-00004"],
            data.Expenses.Where(e => e.RecurringScheduleId != null).Select(e => e.Id).ToList());
    }

    [Fact]
    public void GenerateDue_AZedlandSale_KeepsItsCode_AndWorksItsPartsOutAtTheNewDatesRate()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration { Id = "REG-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true });
        data.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00001",
            Type = CategoryType.Revenue,
            Frequency = Frequency.Monthly,
            StartDate = new DateTime(2027, 6, 1),
            NextDate = new DateTime(2027, 7, 1),
            RevenueTemplate = new Revenue
            {
                Description = "Support plan", Date = new DateTime(2027, 6, 1), Quantity = 1, UnitPrice = 100m, Amount = 100m, Subtotal = 100m,
                TaxAmount = 20m, TaxRate = 20m, Total = 120m, TaxCodeId = "ZZ:standard", OriginalCurrency = "EUR",
                TaxParts = [new() { AgencyId = "zz-tax", PartId = "zz-vat", Name = "VAT", Percent = 20m, Taxable = 100m, Amount = 20m, ClaimableShare = 1m }]
            }
        });

        var generated = RecurringTransactionService.GenerateDue(data, new DateTime(2027, 7, 1), rules: ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service());

        var sale = Assert.IsType<Revenue>(Assert.Single(generated));
        Assert.Equal("ZZ:standard", sale.TaxCodeId);
        var part = Assert.Single(sale.TaxParts);
        Assert.Equal(21m, part.Percent);
        Assert.Equal(21.00m, part.Amount);
        Assert.Equal(21.00m, sale.TaxAmount);
        Assert.Equal(121.00m, sale.Total);
        Assert.Equal(20m, data.RecurringTransactions[0].RevenueTemplate!.TaxParts[0].Percent);
    }

    [Fact]
    public void GenerateDue_AZedlandSaleWhoseTaxWasTyped_KeepsTheTypedTax_WithItsPartsScaledToIt()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration { Id = "REG-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true });
        data.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00001",
            Type = CategoryType.Revenue,
            Frequency = Frequency.Monthly,
            StartDate = new DateTime(2027, 6, 1),
            NextDate = new DateTime(2027, 7, 1),
            RevenueTemplate = new Revenue
            {
                Description = "Support plan", Date = new DateTime(2027, 6, 1), Quantity = 1, UnitPrice = 100m, Amount = 100m, Subtotal = 100m,
                TaxAmount = 19m, TaxRate = 19m, Total = 119m, TaxCodeId = "ZZ:standard", OriginalCurrency = "EUR",
                TaxParts = [new() { AgencyId = "zz-tax", PartId = "zz-vat", Name = "VAT", Percent = 20m, Taxable = 100m, Amount = 19m, ClaimableShare = 1m }]
            }
        });

        var generated = RecurringTransactionService.GenerateDue(data, new DateTime(2027, 7, 1), rules: ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service());

        var sale = Assert.IsType<Revenue>(Assert.Single(generated));
        Assert.Equal("ZZ:standard", sale.TaxCodeId);
        var part = Assert.Single(sale.TaxParts);
        Assert.Equal(21m, part.Percent);
        Assert.Equal(19.00m, part.Amount);
        Assert.Equal(19.00m, sale.TaxAmount);
        Assert.Equal(119.00m, sale.Total);
    }

    private static CompanyData Quebec()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "QC";
        data.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "ca-rq", IsHome = true });
        return data;
    }

    [Fact]
    public void GenerateDue_AnOlderTemplateWithNoCode_GeneratesAsBefore_WithNoTaxInvented()
    {
        var data = Quebec();
        data.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00001", Type = CategoryType.Revenue, Frequency = Frequency.Monthly,
            StartDate = new DateTime(2027, 6, 1), NextDate = new DateTime(2027, 6, 1),
            RevenueTemplate = new Revenue
            {
                Description = "Retainer", Quantity = 1, UnitPrice = 100m, Amount = 100m, Subtotal = 100m, Total = 100m,
                CustomerId = "CUS-1", OriginalCurrency = "CAD"
            }
        });

        var generated = RecurringTransactionService.GenerateDue(data, new DateTime(2027, 7, 1), rules: ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA"));

        Assert.Equal(2, generated.Count);
        Assert.All(generated, sale =>
        {
            Assert.Null(sale.TaxCodeId);
            Assert.Empty(sale.TaxParts);
            Assert.Equal(0m, sale.TaxAmount);
            Assert.Equal(100m, sale.Total);
        });
    }

    [Fact]
    public void CorrectOccurrences_ACodedEntry_WorksItsTaxOutAgainAtTheNewAmount()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration { Id = "REG-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true });
        var schedule = new RecurringTransaction
        {
            Id = "REC-TXN-00001", Type = CategoryType.Revenue, Frequency = Frequency.Monthly,
            StartDate = new DateTime(2027, 6, 1), NextDate = new DateTime(2027, 7, 1),
            RevenueTemplate = new Revenue
            {
                Description = "Support plan", Date = new DateTime(2027, 6, 1), Quantity = 1, UnitPrice = 100m, Amount = 100m, Subtotal = 100m,
                TaxAmount = 20m, TaxRate = 20m, Total = 120m, TaxCodeId = "ZZ:standard", OriginalCurrency = "EUR",
                LineItems = [new LineItem { Description = "Support plan", Quantity = 1, UnitPrice = 100m }],
                TaxParts = [new() { AgencyId = "zz-tax", PartId = "zz-vat", Name = "VAT", Percent = 20m, Taxable = 100m, Amount = 20m, ClaimableShare = 1m }]
            }
        };
        data.RecurringTransactions.Add(schedule);
        var rules = ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service();
        var sale = Assert.Single(RecurringTransactionService.GenerateDue(data, new DateTime(2027, 7, 1), rules: rules));
        Assert.Equal(21.00m, sale.TaxAmount);

        var template = schedule.RevenueTemplate!;
        template.Amount = template.Subtotal = template.UnitPrice = 200m;
        var correction = RecurringTransactionService.CorrectOccurrences(data, schedule, [sale], rules: rules);

        Assert.Equal(200m, sale.Amount);
        Assert.Equal(42.00m, sale.TaxAmount);
        Assert.Equal(42.00m, Assert.Single(sale.TaxParts).Amount);
        Assert.Equal(242.00m, sale.Total);

        correction.Revert(data);
        Assert.Equal(21.00m, sale.TaxAmount);
        Assert.Equal(21.00m, Assert.Single(sale.TaxParts).Amount);
    }

    // MA DOR sales and use tax guide: clothing is taxed at 6.25% only on what an item costs above $175.
    [Fact]
    public void MassachusettsClothing_TaxesOnlyThePriceAboveOneHundredSeventyFive_InEveryOccurrence()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = "Massachusetts";
        data.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration { Id = "REG-1", Country = "US", AgencyId = "us-ma", IsHome = true });
        var schedule = new RecurringTransaction
        {
            Id = "REC-TXN-00001", Type = CategoryType.Revenue, Frequency = Frequency.Monthly,
            StartDate = new DateTime(2027, 6, 1), NextDate = new DateTime(2027, 7, 1),
            RevenueTemplate = new Revenue
            {
                Description = "Uniform", Date = new DateTime(2027, 6, 1), Quantity = 1, UnitPrice = 300m, Amount = 300m, Subtotal = 300m,
                TaxAmount = 7.81m, TaxRate = 2.603m, Total = 307.81m, TaxCodeId = "US:ma-clothing", OriginalCurrency = "USD",
                LineItems = [new LineItem { Description = "Uniform", Quantity = 1, UnitPrice = 300m }],
                TaxParts = [new() { AgencyId = "us-ma", PartId = "us-ma-state", Name = "Massachusetts sales tax", Percent = 6.25m, Taxable = 125m, Amount = 7.81m, ClaimableShare = 0m }]
            }
        };
        data.RecurringTransactions.Add(schedule);
        var rules = ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("US");

        var sale = Assert.Single(RecurringTransactionService.GenerateDue(data, new DateTime(2027, 7, 1), rules: rules));
        Assert.Equal(7.81m, sale.TaxAmount);
        Assert.Equal(125m, Assert.Single(sale.TaxParts).Taxable);

        var template = schedule.RevenueTemplate!;
        template.Amount = template.Subtotal = template.UnitPrice = 400m;
        RecurringTransactionService.CorrectOccurrences(data, schedule, [sale], rules: rules);

        Assert.Equal(14.06m, sale.TaxAmount);
        Assert.Equal(414.06m, sale.Total);
    }
}
