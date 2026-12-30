using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Features.Insights;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Insights;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class InsightsTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    public InsightsTests()
    {
        // Engine changes reach view models through the UI thread, which tests replace with running the work at once.
        UiThread.Post = action => action();
        MobileApp.Clock = new FixedClock(new DateTimeOffset(2026, 12, 23, 9, 41, 0, TimeSpan.Zero));
    }

    private static PhoneSnapshot Books(Action<PhoneSnapshot>? change = null)
    {
        var books = new PhoneSnapshot
        {
            LineageId = "lineage-1",
            Revision = 1,
            GeneratedAt = DateTime.UtcNow,
            Today = Today,
            Company = new SnapCompany { Uid = "co-1", Name = "Maple Bakery", Currency = new SnapCurrency { Code = "CAD" } }
        };
        books.Company.Features.Mileage = true;
        books.Capabilities.OpKinds.Add(PhoneOpKinds.TripAdd);
        change?.Invoke(books);
        return books;
    }

    private static SnapReportRow Row(SnapReportRowKind kind, string label, string? amount = null, int level = 0) =>
        new() { Kind = kind, Label = label, Amount = amount, Level = level };

    [Fact]
    public void ReportCardsFollowHeadingsAndTotals()
    {
        var table = new SnapReportTable
        {
            Rows =
            [
                Row(SnapReportRowKind.Header, "ASSETS"),
                Row(SnapReportRowKind.Header, "Current Assets", level: 1),
                Row(SnapReportRowKind.Row, "Accounts Receivable", "$11,361.37", 2),
                Row(SnapReportRowKind.Subtotal, "Total Current Assets", "$11,361.37", 1),
                Row(SnapReportRowKind.Total, "Total Assets", "$11,361.37"),
                Row(SnapReportRowKind.Header, "Liabilities"),
                Row(SnapReportRowKind.Row, "Accounts Payable", "($6,491.75)", 1),
                Row(SnapReportRowKind.Total, "Total Liabilities", "($6,491.75)"),
                Row(SnapReportRowKind.GrandTotal, "Net Worth", "$4,869.62")
            ]
        };

        var sections = ReportLayout.Group(table);

        Assert.Equal(3, sections.Count);
        Assert.Equal("Assets", sections[0].Title);
        Assert.Equal("Current assets", Assert.IsType<ReportHeading>(sections[0].Lines[0]).Label);
        var receivable = Assert.IsType<ReportAmount>(sections[0].Lines[1]);
        Assert.Equal("Accounts Receivable", receivable.Label);
        Assert.Equal("$11,361.37", receivable.Amount);
        Assert.Equal("($6,491.75)", Assert.IsType<ReportAmount>(sections[1].Lines[0]).Amount);
        Assert.True(sections[2].IsGrandOnly);
        Assert.Equal("$4,869.62", sections[2].Grand?.Amount);
    }

    [Fact]
    public void SubtotalsCloseCardsOnlyWhenThereAreNoTotals()
    {
        var table = new SnapReportTable
        {
            Rows =
            [
                Row(SnapReportRowKind.Header, "Revenue"),
                Row(SnapReportRowKind.Row, "Consulting", "$100.00", 1),
                Row(SnapReportRowKind.Subtotal, "Total Revenue", "$100.00"),
                Row(SnapReportRowKind.Header, "Expenses"),
                Row(SnapReportRowKind.Row, "Rent", "$40.00", 1),
                Row(SnapReportRowKind.Subtotal, "Total Expenses", "$40.00"),
                Row(SnapReportRowKind.Row, "Gain on sale", "$5.00"),
                Row(SnapReportRowKind.GrandTotal, "Net Income", "$65.00")
            ]
        };

        var sections = ReportLayout.Group(table);

        Assert.Equal(3, sections.Count);
        Assert.Equal("Expenses", sections[1].Title);
        Assert.Null(sections[2].Title);
        Assert.Equal("Gain on sale", Assert.IsType<ReportAmount>(sections[2].Lines[0]).Label);
        Assert.Equal("$65.00", sections[2].Grand?.Amount);
        Assert.Equal(["Total Revenue", "Total Expenses"], ReportLayout.KeyTotals(table).Select(r => r.Label));
    }

    [Theory]
    [InlineData("TOTAL ASSETS", "Total assets")]
    [InlineData("Total Current Assets", "Total current assets")]
    [InlineData("Net income", "Net income")]
    public void StructuralLabelsUseSentenceCase(string label, string expected) =>
        Assert.Equal(expected, InsightsFormat.SentenceCase(label));

    [Fact]
    public void AReportFallsBackToThisYearWhenThePeriodIsMissing()
    {
        var books = Books(b => b.Figures.Reports.Add(new SnapReportSet
        {
            PeriodKey = SnapPeriodKeys.ThisYear,
            From = new DateOnly(2026, 1, 1),
            To = Today,
            ProfitAndLoss = new SnapReportTable { Rows = [Row(SnapReportRowKind.GrandTotal, "Net Income", "$65.00")] }
        }));
        var model = new ReportTableViewModel(ReportKind.ProfitAndLoss, SnapPeriodKeys.LastMonth, new FakeBooksHub(new FakeBooks(books)));

        Assert.True(model.HasReport);
        Assert.Equal(SnapPeriodKeys.ThisYear, model.Period);
    }

    [Fact]
    public void MetersShowTheTopFiveAndTheRestAsOneLine()
    {
        var parts = Enumerable.Range(1, 8).Select(i => ($"Category {i}", (decimal)(10 - i), (string?)null)).ToList();
        var total = parts.Sum(p => p.Item2);

        var meters = BreakdownViewModel.Meters(parts, total, showAll: false, "Everything else", "spending");
        var all = BreakdownViewModel.Meters(parts, total, showAll: true, "Everything else", "spending");

        Assert.Equal(6, meters.Count);
        Assert.Equal("Everything else", meters[^1].Label);
        Assert.Equal(4 + 3 + 2, meters[^1].Amount);
        Assert.Equal(1.0, meters.Max(m => m.Fraction));
        Assert.Equal(8, all.Count);
        Assert.DoesNotContain(all, m => m.Label == "Everything else");
    }

    [Fact]
    public void SalesByCustomerShowsTheComputersFiguresNotTheRows()
    {
        var books = Books(b =>
        {
            b.Figures.Periods.Add(new SnapPeriod { Key = SnapPeriodKeys.ThisYear, From = new DateOnly(2026, 1, 1), To = Today });
            b.Lists.Transactions.Add(new SnapTransaction { Kind = SnapTransactionKind.Revenue, Date = Today, CounterpartyId = "c1", CounterpartyName = "Ann", Total = 1130m });
            b.Figures.SalesByCustomer.Add(new SnapCustomerTotals
            {
                PeriodKey = SnapPeriodKeys.ThisYear, CustomerCount = 2, Total = 600m, PendingCount = 1,
                Customers = [new SnapCustomerAmount { CustomerId = "c1", Name = "Ann", Amount = 500m }, new SnapCustomerAmount { Amount = 100m }]
            });
        });

        var sales = BreakdownViewModel.SalesByCustomer(books, SnapPeriodKeys.ThisYear)!;
        var screen = new BreakdownViewModel(BreakdownKind.Sales, SnapPeriodKeys.ThisYear, new FakeBooksHub(new FakeBooks(books)));

        Assert.Equal(["Ann", "No customer"], sales.Customers.Select(c => c.Name));
        Assert.Equal((2, 600m, 1), (sales.Count, sales.Total, sales.PendingCount));
        Assert.Equal(600m, screen.HeroAmount);
        Assert.Equal("Before tax, as your income statement counts it", screen.HeroCaption);
        Assert.Null(BreakdownViewModel.SalesByCustomer(books, SnapPeriodKeys.LastYear));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(1, 1)]
    [InlineData(30, 1)]
    [InlineData(31, 2)]
    [InlineData(60, 2)]
    [InlineData(90, 3)]
    [InlineData(91, 4)]
    public void InvoicesAgeByDaysLate(int daysLate, int bucket) =>
        Assert.Equal(bucket, ReceivablesViewModel.Bucket(Today.AddDays(-daysLate), Today));

    private static SnapSalesTaxRow TaxRow(string label, int monthsBack, SnapSalesTaxStatus status, decimal owed) => new()
    {
        RegistrationId = "gst",
        PeriodLabel = label,
        PeriodStart = Today.AddMonths(-monthsBack - 3),
        PeriodEnd = Today.AddMonths(-monthsBack),
        DueDate = Today.AddMonths(-monthsBack + 1),
        Status = status,
        Owed = owed
    };

    [Fact]
    public void ASalesTaxCardLeadsWithTheOldestOverduePeriod()
    {
        var rows = new List<SnapSalesTaxRow>
        {
            TaxRow("Q4", 0, SnapSalesTaxStatus.Open, 10m),
            TaxRow("Q3", 3, SnapSalesTaxStatus.Overdue, 20m),
            TaxRow("Q2", 6, SnapSalesTaxStatus.Overdue, 30m),
            TaxRow("Q1", 9, SnapSalesTaxStatus.Filed, 40m)
        };

        Assert.Equal("Q2", SalesTaxViewModel.CurrentPeriod(rows).PeriodLabel);
        Assert.Equal("Q4", SalesTaxViewModel.CurrentPeriod([rows[0], rows[3]]).PeriodLabel);
    }

    [Fact]
    public void ASalesTaxRefundIsNeverANegativeAmount()
    {
        var company = ArgoBooks.Mobile.UI.Formatting.CurrencyInfo.From(new SnapCurrency { Code = "CAD" });

        var refund = new SalesTaxPeriod(TaxRow("Q4", 0, SnapSalesTaxStatus.Open, -55.69m), company, Today);
        var due = new SalesTaxPeriod(TaxRow("Q3", 0, SnapSalesTaxStatus.Due, 12m), company, Today);
        var overdue = new SalesTaxPeriod(TaxRow("Q2", 0, SnapSalesTaxStatus.Overdue, 12m), company, Today);

        Assert.Equal("Refund due", refund.OweLabel);
        Assert.Equal(55.69m, refund.OweAmount);
        Assert.Equal("Due soon", due.PillText);
        Assert.Equal("Overdue", overdue.PillText);
        Assert.Equal("You owe", overdue.OweLabel);
    }

    private static FakeBooks MileageBooks(bool canTakeTrips = true)
    {
        var books = new FakeBooks(Books(b =>
        {
            if (!canTakeTrips)
                b.Capabilities.OpKinds.Clear();
            b.Lists.Cars.Add(new SnapCar { Id = "car-1", Name = "Ford F-150", Kind = "Business" });
            b.Lists.Cars.Add(new SnapCar { Id = "car-2", Name = "Honda Civic", Kind = "Personal" });
            b.Lists.Trips.Add(new SnapTrip { Id = "t1", Date = Today.AddDays(-2), WhereTo = "Markham", Purpose = "Client meeting", Distance = 61.8m, CarId = "car-1", PhoneUid = "op-booked" });
            b.Lists.Trips.Add(new SnapTrip { Id = "t2", Date = Today.AddYears(-1), WhereTo = "Oakville", Purpose = "Pick up supplies", Distance = 20m, CarId = "car-2" });
        }));
        return books;
    }

    private static PendingItem TripItem(FakeBooks books, string id, decimal distance, PendingState state = PendingState.Ready)
    {
        var op = books.CreateOp(PhoneOpKinds.TripAdd, new TripAddData { Date = Today, WhereTo = "Client site", Purpose = "Site visit", Distance = distance });
        op.OpId = id;
        return new PendingItem { Id = id, CompanyUid = books.CompanyUid, Kind = PhoneOpKinds.TripAdd, State = state, Op = op, CreatedAt = DateTime.UtcNow };
    }

    [Fact]
    public void TripsFromThisPhoneShowOnceAndFirstOnTheirDay()
    {
        var books = MileageBooks();
        var entries = MileageViewModel.Entries(books.Snapshot!, [TripItem(books, "op-new", 42.5m), TripItem(books, "op-booked", 61.8m)]);

        Assert.Equal(3, entries.Count);
        Assert.Equal("op-new", entries[0].Id);
        Assert.Equal("Ford F-150", entries[0].CarName);
        Assert.Equal("t1", entries[1].Id);
    }

    [Fact]
    public void RefusedAndDraftTripsAreListedButNotDriven()
    {
        var books = MileageBooks();
        books.SetPending([TripItem(books, "op-new", 42.5m), TripItem(books, "op-refused", 120m, PendingState.Rejected), TripItem(books, "op-draft", 30m, PendingState.Draft)]);

        var model = new MileageViewModel(new FakeBooksHub(books));

        var summary = Assert.IsType<MileageSummary>(model.Items[0]);
        Assert.Equal(InsightsFormat.Distance(104.3m, "km"), summary.DistanceText);
        var month = Assert.IsType<TripMonth>(model.Items[1]);
        Assert.Equal(4, month.Rows.Count);
        Assert.StartsWith(InsightsFormat.Distance(104.3m, "km"), month.Summary);
    }

    [Fact]
    public void TheMainCarIsTheBusinessCarOfTheLatestTrip()
    {
        var books = MileageBooks();

        Assert.Equal("car-1", MileageViewModel.MainCar(books.Snapshot!)?.Id);
        Assert.Equal("Honda Civic", MileageViewModel.CarName(books.Snapshot!, "car-2"));
    }

    [Fact]
    public void LogATripHidesWhenTheComputerCannotTakeTrips()
    {
        Assert.True(new MileageViewModel(new FakeBooksHub(MileageBooks())).CanLog);
        Assert.False(new MileageViewModel(new FakeBooksHub(MileageBooks(canTakeTrips: false))).CanLog);
    }

    [Theory]
    [InlineData("", "Site visit", 4, "Enter where you went.", null, null)]
    [InlineData("Bank", " ", 4, null, "Enter what the trip was for.", null)]
    [InlineData("Bank", "Deposit", 0.04, null, null, "Enter a distance above zero.")]
    [InlineData("Bank", "Deposit", 0.05, null, null, null)]
    public void ATripSaysWhatIsMissing(string whereTo, string purpose, double distance, string? whereMessage, string? purposeMessage, string? distanceMessage) =>
        Assert.Equal((whereMessage, purposeMessage, distanceMessage), NewTripViewModel.Validate(whereTo, purpose, (decimal)distance));

    [Fact]
    public async Task SavingATripWithAFieldMissingSaysWhyBesideTheButton()
    {
        var books = MileageBooks();
        var model = new NewTripViewModel(null, new FakeBooksHub(books)) { WhereTo = "Bank", Distance = 4m };
        Assert.Null(model.SaveBlockedText);

        await model.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Enter what the trip was for.", model.SaveBlockedText);
        Assert.Empty(books.Pending);
        model.Purpose = "Deposit";
        Assert.Null(model.SaveBlockedText);
        Assert.EndsWith(" *", NewTripViewModel.DistanceLabel);
    }

    [Fact]
    public async Task SavingATripQueuesATripAdd()
    {
        var books = MileageBooks();
        var model = new NewTripViewModel(null, new FakeBooksHub(books))
        {
            WhereTo = "  Client site ",
            Purpose = "Site visit",
            Distance = 42.46m
        };

        await model.SaveCommand.ExecuteAsync(null);

        Assert.True(model.Saved);
        var item = Assert.Single(books.Pending);
        Assert.Equal(PhoneOpKinds.TripAdd, item.Kind);
        var data = PendingTrips.Read(item);
        Assert.NotNull(data);
        Assert.Equal("Client site", data!.WhereTo);
        Assert.Equal(42.5m, data.Distance);
        Assert.Null(data.CarId);
        Assert.Equal(Today, data.Date);
    }

    [Fact]
    public void ACompanyWithNoPayrollGetsTheEmptyState()
    {
        var empty = new PayrollViewModel(new FakeBooksHub(new FakeBooks(Books())));

        Assert.True(empty.ShowEmpty);
        Assert.False(empty.HasPayroll);
    }

    [Fact]
    public void PayrollAddsUpOnlyThisYearsApprovedRuns()
    {
        var books = Books(b =>
        {
            b.Lists.Employees.Add(new SnapEmployee { Id = "e1", Name = "Ann", Role = "Hourly", Status = "Active" });
            b.Lists.PayRuns.Add(new SnapPayRun { Id = "r1", PayDate = Today.AddDays(-4), Status = "Approved", TotalGross = 100m, TotalWithheld = 20m, TotalNetPay = 80m });
            b.Lists.PayRuns.Add(new SnapPayRun { Id = "r2", PayDate = Today.AddDays(10), Status = "Draft", TotalGross = 100m, TotalWithheld = 20m, TotalNetPay = 80m });
            b.Lists.PayRuns.Add(new SnapPayRun { Id = "r3", PayDate = Today.AddYears(-1), Status = "Approved", TotalGross = 100m, TotalWithheld = 20m, TotalNetPay = 80m });
        });

        var model = new PayrollViewModel(new FakeBooksHub(new FakeBooks(books)));

        Assert.False(model.ShowEmpty);
        Assert.Equal(100m, model.YearGross);
        Assert.Equal(20m, model.YearDeductions);
        Assert.Equal(80m, model.YearNet);
        Assert.Equal(["2027", "2026", "2025"], model.Years.Select(y => y.Title));
    }

    [Fact]
    public void AVoidedRunAndItsReversalLeaveThePayrollTotalsAlone()
    {
        var books = Books(b =>
        {
            b.Company.Features.Payroll = true;
            b.Lists.PayRuns.Add(new SnapPayRun { Id = "r1", PayDate = Today.AddDays(-10), Status = "Approved", TotalGross = 100m, TotalWithheld = 20m, TotalNetPay = 80m });
            b.Lists.PayRuns.Add(new SnapPayRun { Id = "r2", PayDate = Today.AddDays(-3), Status = "Void", TotalGross = 50m, TotalWithheld = 10m, TotalNetPay = 40m });
            b.Lists.PayRuns.Add(new SnapPayRun { Id = "r3", PayDate = Today.AddDays(-3), Status = "Reversal", TotalGross = -50m, TotalWithheld = -10m, TotalNetPay = -40m });
        });
        var hub = new FakeBooksHub(new FakeBooks(books));

        var payroll = new PayrollViewModel(hub);
        var reports = new ReportsViewModel(hub);
        var reversal = new PayRunDetailViewModel("r3", hub);

        Assert.Equal((100m, 20m, 80m), (payroll.YearGross, payroll.YearDeductions, payroll.YearNet));
        Assert.Equal(80m, reports.PayrollAmount);
        Assert.Equal("Reversal", reversal.StatusText);
        Assert.Equal("Reverses a cancelled pay run", reversal.Subtitle);
    }
}
