using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Contractors;
using Mileage = ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the SampleCompanyService class.
/// Focuses on the static TimeShiftSampleData method which is testable without file I/O.
/// </summary>
public class SampleCompanyServiceTests
{
    #region TimeShiftSampleData Tests

    [Fact]
    public void TimeShiftSampleData_EmptyData_ReturnsFalse()
    {
        var data = new CompanyData();

        var result = SampleCompanyService.TimeShiftSampleData(data);

        Assert.False(result);
    }

    [Fact]
    public void TimeShiftSampleData_WithOldData_ShiftsDatesForward()
    {
        var data = new CompanyData();
        var oldDate = new DateTime(2024, 1, 15);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-001",
            Date = oldDate,
            Total = 1000m,
            CreatedAt = oldDate,
            UpdatedAt = oldDate
        });

        var result = SampleCompanyService.TimeShiftSampleData(data);

        Assert.True(result);
        // The max date should now be close to yesterday
        var targetDate = DateTime.Today.AddDays(-1);
        Assert.Equal(targetDate.Date, data.Revenues[0].Date.Date);
    }

    [Fact]
    public void TimeShiftSampleData_AlreadyCurrent_ReturnsFalse()
    {
        var data = new CompanyData();
        var yesterday = DateTime.Today.AddDays(-1);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-001",
            Date = yesterday,
            Total = 1000m,
            CreatedAt = yesterday,
            UpdatedAt = yesterday
        });

        var result = SampleCompanyService.TimeShiftSampleData(data);

        Assert.False(result);
    }

    [Fact]
    public void TimeShiftSampleData_ShiftsMultipleRevenues_MaintainsRelativeOffsets()
    {
        var data = new CompanyData();
        var baseDate = new DateTime(2024, 1, 15);

        data.Revenues.Add(new Revenue
        {
            Id = "REV-001",
            Date = baseDate,
            Total = 1000m,
            CreatedAt = baseDate,
            UpdatedAt = baseDate
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-002",
            Date = baseDate.AddDays(-10),
            Total = 2000m,
            CreatedAt = baseDate.AddDays(-10),
            UpdatedAt = baseDate.AddDays(-10)
        });

        SampleCompanyService.TimeShiftSampleData(data);

        // Both dates should be shifted by the same offset
        var dayDifference = (data.Revenues[0].Date - data.Revenues[1].Date).Days;
        Assert.Equal(10, dayDifference);
    }

    [Fact]
    public void TimeShiftSampleData_PreservesMinValueDates()
    {
        var data = new CompanyData();
        var oldDate = new DateTime(2024, 1, 15);

        data.Revenues.Add(new Revenue
        {
            Id = "REV-001",
            Date = oldDate,
            Total = 1000m,
            CreatedAt = DateTime.MinValue,
            UpdatedAt = oldDate
        });

        SampleCompanyService.TimeShiftSampleData(data);

        // MinValue dates should not be shifted
        Assert.Equal(DateTime.MinValue, data.Revenues[0].CreatedAt);
    }

    #endregion

    #region Invoice Date Shifting Tests

    [Fact]
    public void TimeShiftSampleData_InvoiceDates_AreShifted()
    {
        var data = new CompanyData();
        var oldDate = new DateTime(2024, 1, 15);

        // Add a revenue to establish the max date
        data.Revenues.Add(new Revenue
        {
            Id = "REV-001",
            Date = oldDate,
            Total = 1000m,
            CreatedAt = oldDate,
            UpdatedAt = oldDate
        });

        data.Invoices.Add(new Invoice
        {
            Id = "INV-001",
            InvoiceNumber = "#INV-001",
            CustomerId = "CUST-001",
            IssueDate = oldDate.AddDays(-5),
            DueDate = oldDate.AddDays(25),
            Total = 1000m,
            CreatedAt = oldDate.AddDays(-5),
            UpdatedAt = oldDate.AddDays(-5)
        });

        SampleCompanyService.TimeShiftSampleData(data);

        var targetDate = DateTime.Today.AddDays(-1);
        // Invoice issue date should be shifted (5 days before the max revenue date)
        Assert.Equal(targetDate.Date.AddDays(-5), data.Invoices[0].IssueDate.Date);
        // Due date should be shifted (25 days after the old date)
        Assert.Equal(targetDate.Date.AddDays(25), data.Invoices[0].DueDate.Date);
    }

    [Fact]
    public void TimeShiftSampleData_InvoiceCreatedAt_IsShifted()
    {
        var data = new CompanyData();
        var oldDate = new DateTime(2024, 6, 1);

        data.Revenues.Add(new Revenue
        {
            Id = "REV-001",
            Date = oldDate,
            Total = 500m,
            CreatedAt = oldDate,
            UpdatedAt = oldDate
        });

        data.Invoices.Add(new Invoice
        {
            Id = "INV-002",
            InvoiceNumber = "#INV-002",
            CustomerId = "CUST-001",
            IssueDate = oldDate,
            DueDate = oldDate.AddDays(30),
            Total = 500m,
            CreatedAt = oldDate,
            UpdatedAt = oldDate
        });

        var shiftResult = SampleCompanyService.TimeShiftSampleData(data);

        Assert.True(shiftResult);
        Assert.NotEqual(oldDate, data.Invoices[0].CreatedAt);
        Assert.NotEqual(oldDate, data.Invoices[0].UpdatedAt);
    }

    #endregion

    #region Revenue Date Shifting Tests

    [Fact]
    public void TimeShiftSampleData_RevenueDates_AreShifted()
    {
        var data = new CompanyData();
        var oldDate = new DateTime(2024, 3, 20);

        data.Revenues.Add(new Revenue
        {
            Id = "REV-001",
            Date = oldDate,
            Total = 5000m,
            CreatedAt = oldDate,
            UpdatedAt = oldDate
        });

        SampleCompanyService.TimeShiftSampleData(data);

        var targetDate = DateTime.Today.AddDays(-1);
        Assert.Equal(targetDate.Date, data.Revenues[0].Date.Date);
        Assert.NotEqual(oldDate, data.Revenues[0].CreatedAt);
        Assert.NotEqual(oldDate, data.Revenues[0].UpdatedAt);
    }

    [Fact]
    public void TimeShiftSampleData_MultipleRevenues_AllDatesShifted()
    {
        var data = new CompanyData();
        var maxDate = new DateTime(2024, 6, 30);

        for (int i = 0; i < 5; i++)
        {
            data.Revenues.Add(new Revenue
            {
                Id = $"REV-{i:D3}",
                Date = maxDate.AddDays(-i * 7),
                Total = 1000m * (i + 1),
                CreatedAt = maxDate.AddDays(-i * 7),
                UpdatedAt = maxDate.AddDays(-i * 7)
            });
        }

        var result = SampleCompanyService.TimeShiftSampleData(data);

        Assert.True(result);
        var targetDate = DateTime.Today.AddDays(-1);

        // The most recent revenue should be at the target date
        Assert.Equal(targetDate.Date, data.Revenues[0].Date.Date);

        // All revenues should have been shifted
        foreach (var revenue in data.Revenues)
        {
            Assert.NotEqual(maxDate, revenue.Date);
        }
    }

    [Fact]
    public void TimeShiftSampleData_RevenueAndExpense_BothShifted()
    {
        var data = new CompanyData();
        var oldDate = new DateTime(2024, 4, 15);

        data.Revenues.Add(new Revenue
        {
            Id = "REV-001",
            Date = oldDate,
            Total = 5000m,
            CreatedAt = oldDate,
            UpdatedAt = oldDate
        });

        data.Expenses.Add(new Expense
        {
            Id = "EXP-001",
            Date = oldDate.AddDays(-3),
            Total = 2000m,
            CreatedAt = oldDate.AddDays(-3),
            UpdatedAt = oldDate.AddDays(-3)
        });

        SampleCompanyService.TimeShiftSampleData(data);

        var targetDate = DateTime.Today.AddDays(-1);
        Assert.Equal(targetDate.Date, data.Revenues[0].Date.Date);
        Assert.Equal(targetDate.Date.AddDays(-3), data.Expenses[0].Date.Date);
    }

    #endregion

    #region GetSampleCompanyPath Tests

    [Fact]
    public void GetSampleCompanyPath_ReturnsValidPath()
    {
        var path = SampleCompanyService.GetSampleCompanyPath();

        Assert.NotNull(path);
        Assert.EndsWith(".argo", path);
        Assert.Contains("Sample Company", path);
    }

    [Fact]
    public void GetSampleCompanyPath_ContainsArgoBooksDirectory()
    {
        var path = SampleCompanyService.GetSampleCompanyPath();

        Assert.Contains("ArgoBooks", path);
    }

    #endregion

    #region Sample payroll

    /// <summary>
    /// A reference date the shipped rate editions cover for every run the generator builds, which
    /// reach back a fortnight from it. Payroll is skipped outright when nothing covers a pay date,
    /// which is correct behaviour and would quietly make every assertion below vacuous.
    ///
    /// Fixed rather than relative to today, so these test the generator and not the calendar, and
    /// far enough back that the time-shift has something to move: it does nothing when the data
    /// is already current.
    /// </summary>
    private static readonly DateTime Covered = new(2026, 6, 15);

    /// <summary>
    /// The state the generator actually runs against: the three employees the workbook's
    /// Employees sheet carries, with what that sheet holds and nothing else. One salaried, two
    /// hourly, all biweekly, no province, no SIN and no address, which is what the generator has
    /// to fill in.
    /// </summary>
    private static CompanyData WithSamplePayroll()
    {
        var data = new CompanyData();

        // The real sample company fills these in before payroll is added. Year end validation
        // reads them, so a bare CompanyData would fail on the company rather than the payroll.
        data.Settings.Company.Name = "TechFlow Solutions";
        data.Settings.Localization.Currency = "CAD";
        data.Employees.AddRange(ImportedEmployees());

        SampleCompanyService.AddSamplePayroll(data, Covered);
        return data;
    }

    private static Employee[] ImportedEmployees() =>
    [
        new() { Id = "EMP-001", Name = "Marcus Johnson", PayType = PayType.Salary, PayRate = 30000m, PayFrequency = PayFrequency.Biweekly },
        new() { Id = "EMP-002", Name = "Michelle Sanders", PayType = PayType.Hourly, PayRate = 24m, PayFrequency = PayFrequency.Biweekly },
        new() { Id = "EMP-003", Name = "Ryan Cooper", PayType = PayType.Hourly, PayRate = 22m, PayFrequency = PayFrequency.Biweekly },
    ];

    [Fact]
    public void SamplePayroll_AddsApprovedRunsAndInventsNobody()
    {
        CompanyData data = WithSamplePayroll();

        // Exactly the imported three: the generator tops them up, it does not add its own.
        Assert.Equal(
            ImportedEmployees().Select(e => e.Name),
            data.Employees.Select(e => e.Name));
        Assert.NotEmpty(data.PayRuns);
        Assert.All(data.PayRuns, r => Assert.Equal(PayRunStatus.Approved, r.Status));
    }

    /// <summary>
    /// Nobody to pay means nothing to add. Running anyway would leave pay runs with no lines on
    /// them, which reads as a broken payroll rather than an empty one.
    /// </summary>
    [Fact]
    public void SamplePayroll_DoesNothingWithoutEmployees()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "TechFlow Solutions";

        SampleCompanyService.AddSamplePayroll(data, Covered);

        Assert.Empty(data.PayRuns);
        Assert.Empty(data.Employees);
        Assert.True(string.IsNullOrEmpty(data.Settings.Company.PayrollAccountNumber));
    }

    /// <summary>
    /// What the sheet supplies survives, and only what payroll needs is filled in on top.
    /// </summary>
    [Fact]
    public void SamplePayroll_CompletesEmployeesThatCameFromTheSpreadsheet()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "TechFlow Solutions";
        data.Settings.Localization.Currency = "CAD";
        data.Employees.Add(new Employee
        {
            Id = "EMP-001",
            Name = "Marcus Johnson",
            PayType = PayType.Salary,
            PayRate = 95000m,
            PayFrequency = PayFrequency.Biweekly,
        });

        SampleCompanyService.AddSamplePayroll(data, Covered);

        Employee employee = data.Employees.Single();

        // The spreadsheet's own values survive.
        Assert.Equal("Marcus Johnson", employee.Name);
        Assert.Equal(95000m, employee.PayRate);

        // What payroll needs and the sheet does not carry is filled in.
        Assert.NotEmpty(employee.Province);
        Assert.Equal(9, employee.Sin.Length);
        Assert.NotEmpty(employee.Address.City);

        Assert.NotEmpty(data.PayRuns);
        Assert.All(data.PayRuns.SelectMany(r => r.Lines), l => Assert.True(l.GrossPay > 0));
    }

    /// <summary>
    /// The point of building these through PayrollService rather than writing figures out by
    /// hand: every deduction is real CRA arithmetic, so nobody has to redo the sample when the
    /// rates change.
    /// </summary>
    [Fact]
    public void SamplePayroll_HasRealDeductionsOnEveryLine()
    {
        CompanyData data = WithSamplePayroll();

        Assert.All(data.PayRuns.SelectMany(r => r.Lines), line =>
        {
            Assert.True(line.GrossPay > 0, "every line should have been paid something");
            Assert.True(line.NetPay > 0 && line.NetPay < line.GrossPay, "net should be gross less deductions");
            Assert.True(line.FederalTax > 0);
        });
    }

    /// <summary>An hourly employee earns nothing until hours are put on the run.</summary>
    [Fact]
    public void SamplePayroll_PaysTheHourlyEmployees()
    {
        CompanyData data = WithSamplePayroll();

        Employee[] hourly = [.. data.Employees.Where(e => e.PayType == PayType.Hourly)];
        Assert.NotEmpty(hourly);

        foreach (Employee employee in hourly)
        {
            Assert.All(
                data.PayRuns.SelectMany(r => r.Lines).Where(l => l.EmployeeId == employee.Id),
                line => Assert.Equal(40m * employee.PayRate, line.BasePay));
        }
    }

    /// <summary>
    /// Runs are built oldest first so each one's deductions see the year-to-date the ones before
    /// it produced. Built the other way round everybody restarts at zero and the annual ceilings
    /// never bite.
    /// </summary>
    [Fact]
    public void SamplePayroll_AccumulatesYearToDate()
    {
        CompanyData data = WithSamplePayroll();

        Employee salaried = data.Employees.First(e => e.PayType == PayType.Salary);
        PayrollYearToDate ytd = new PayrollService().YearToDateFor(data, salaried.Id);

        decimal paid = data.PayRuns
            .SelectMany(r => r.Lines)
            .Where(l => l.EmployeeId == salaried.Id)
            .Sum(l => l.GrossPay);

        Assert.Equal(paid, ytd.PensionableEarnings);
        Assert.True(ytd.CppEmployee > 0);
    }

    /// <summary>Wages have to reach the books, or the sample contradicts what the app claims.</summary>
    [Fact]
    public void SamplePayroll_RecordsTheWagesAsExpenses()
    {
        CompanyData data = WithSamplePayroll();

        Assert.All(data.PayRuns.SelectMany(r => r.Lines), line => Assert.NotNull(line.ExpenseId));
        Assert.Equal(data.PayRuns.Sum(r => r.Lines.Count), data.Expenses.Count);
    }

    /// <summary>
    /// The sample must not trip the year end validation it exists to demonstrate. Every rule
    /// added for the T4 filing applies to these employees too.
    /// </summary>
    [Fact]
    public void SamplePayroll_PassesYearEndValidation()
    {
        CompanyData data = WithSamplePayroll();

        T4Return t4 = new T4Service().Build(data, Covered.Year);

        Assert.Empty(T4Service.Validate(data, t4));
        Assert.Empty(T4Service.Warnings(t4));
    }

    /// <summary>
    /// The wage expenses shift with everything else, so the runs have to move by the same offset
    /// or a pay run and the expense it created land on different days.
    /// </summary>
    [Fact]
    public void TimeShift_MovesPayrollWithTheRestOfTheData()
    {
        CompanyData data = WithSamplePayroll();

        DateTime firstPayDate = data.PayRuns.Min(r => r.PayDate);
        DateTime firstWage = data.Expenses.Min(e => e.Date);

        SampleCompanyService.TimeShiftSampleData(data);

        Assert.Equal(
            (data.Expenses.Min(e => e.Date) - firstWage).Days,
            (data.PayRuns.Min(r => r.PayDate) - firstPayDate).Days);

        Assert.NotEqual(firstPayDate, data.PayRuns.Min(r => r.PayDate));
    }

    /// <summary>
    /// The guard is on pay runs, not employees: the workbook always supplies employees, so they
    /// say nothing about whether payroll has been set up, and they are topped up rather than
    /// treated as a reason to stop. What has to hold instead is that a company which already has
    /// payroll is left completely alone.
    /// </summary>
    [Fact]
    public void SamplePayroll_DoesNothingWhenPayrollAlreadyExists()
    {
        var data = new CompanyData();
        data.Employees.Add(new Employee { Id = "EMP-900", Name = "Real Person", Province = "AB" });
        data.PayRuns.Add(new PayRun { Id = "PR-0001", PayDate = Covered, Status = PayRunStatus.Approved });

        SampleCompanyService.AddSamplePayroll(data, Covered);

        Employee employee = data.Employees.Single();

        Assert.Equal("Real Person", employee.Name);
        Assert.Equal("AB", employee.Province);
        Assert.Empty(employee.Sin);
        Assert.Single(data.PayRuns);
        Assert.Empty(data.Expenses);
    }

    #endregion

    #region Sample assets

    [Fact]
    public void TimeShiftSampleData_MovesAssets_AndTakesTheFirstYearShareForTheNewDate()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue { Id = "REV-001", Date = new DateTime(2024, 1, 15), Total = 1000m });
        var bought = new DateTime(2023, 9, 15);
        var rates = CcaRateService.BuiltIn()!;
        var computers = new FixedAsset
        {
            Id = "AST-001", Name = "Staff laptops", Type = AssetType.ComputerEquipment, PurchaseDate = bought,
            Cost = 3200m, Currency = "CAD", Method = DepreciationMethod.DecliningBalance, RatePercent = 55m,
            CcaClass = "50", FirstYearFactor = rates.FirstYearFactorOn("50", bought)
        };
        data.Assets.Add(computers);

        SampleCompanyService.TimeShiftSampleData(data);

        Assert.Equal(bought + (data.Revenues[0].Date.Date - new DateTime(2024, 1, 15)), computers.PurchaseDate);
        Assert.Equal(rates.FirstYearFactorOn("50", computers.PurchaseDate), computers.FirstYearFactor);
    }

    #endregion

    #region Invoices

    /// <summary>A $16,778.75 invoice linked to a $1,130 sale, with the given payments on it.</summary>
    private static CompanyData InvoiceLinkedToASmallerSale(InvoiceStatus status, params decimal[] payments)
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue
        {
            Id = "SAL-001", InvoiceId = "INV-001", Date = new DateTime(2025, 10, 2), OriginalCurrency = "CAD",
            Total = 1130m, TotalUSD = 820m, TaxAmount = 130m, TaxRate = 13m, PaymentStatus = RevenuePaymentStatus.Paid,
            LineItems = [new Core.Models.Common.LineItem { Description = "Consulting", Quantity = 10, UnitPrice = 100m }]
        });
        var invoice = new Invoice
        {
            Id = "INV-001", IssueDate = new DateTime(2025, 10, 10), Status = status, OriginalCurrency = "CAD", Total = 16778.75m, TotalUSD = 11700m,
            AmountPaid = payments.Sum()
        };
        data.Invoices.Add(invoice);
        for (var i = 0; i < payments.Length; i++)
        {
            data.Payments.Add(new Payment
            {
                Id = $"PAY-{i}", InvoiceId = "INV-001", OriginalCurrency = "CAD",
                Amount = payments[i], AmountUSD = payments[i] * 0.7m
            });
        }
        return data;
    }

    [Fact]
    public void MatchInvoicesToTheirSales_PaidInvoiceBillsTheSale_AndIsPaidExactlyThat()
    {
        var data = InvoiceLinkedToASmallerSale(InvoiceStatus.Paid, 10000m, 6778.75m);

        SampleCompanyService.MatchInvoicesToTheirSales(data);

        var invoice = data.Invoices[0];
        Assert.Equal(1130m, invoice.Total);
        Assert.Equal(130m, invoice.TaxAmount);
        Assert.Equal(1000m, invoice.Subtotal);
        Assert.Equal(1130m, data.Payments.Sum(p => p.Amount));
        Assert.Equal(0m, invoice.Balance);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.Equal(RevenuePaymentStatus.Paid, data.Revenues[0].PaymentStatus);
        Assert.Equal(new DateTime(2025, 10, 10), data.Revenues[0].Date);
        Assert.Equal(Math.Round(11700m / 16778.75m, 10), Math.Round(invoice.TotalUSD / invoice.Total, 10));
    }

    [Fact]
    public void MatchInvoicesToTheirSales_PartPaidInvoiceKeepsItsShare_AndItsSaleIsNotCollected()
    {
        var data = InvoiceLinkedToASmallerSale(InvoiceStatus.Partial, 8389.38m);

        SampleCompanyService.MatchInvoicesToTheirSales(data);

        var invoice = data.Invoices[0];
        Assert.Equal(565m, data.Payments[0].Amount);
        Assert.Equal(565m, invoice.Balance);
        Assert.Equal(InvoiceStatus.Partial, invoice.Status);
        Assert.Equal(RevenuePaymentStatus.Unpaid, data.Revenues[0].PaymentStatus);
    }

    [Fact]
    public void ItemizeUnbilledInvoices_BillsADraftForWhatItsCustomerWasBilledLast()
    {
        var data = new CompanyData();
        data.Invoices.Add(new Invoice
        {
            Id = "INV-001", CustomerId = "CUS-1", IssueDate = new DateTime(2025, 6, 1),
            LineItems = [new Core.Models.Common.LineItem { ProductId = "PRD-7", Description = "Data Migration Service", Quantity = 2, UnitPrice = 500m }]
        });
        var draft = new Invoice { Id = "INV-002", CustomerId = "CUS-1", IssueDate = new DateTime(2025, 12, 28), Status = InvoiceStatus.Draft, Subtotal = 7800m };
        data.Invoices.Add(draft);

        SampleCompanyService.ItemizeUnbilledInvoices(data);

        var line = Assert.Single(draft.LineItems);
        Assert.Equal("PRD-7", line.ProductId);
        Assert.Equal("Data Migration Service", line.Description);
        Assert.Equal(7800m, line.Subtotal);
    }

    [Fact]
    public void MatchInvoicesToTheirSales_SentInvoice_LeavesItsSaleUncollected()
    {
        var data = InvoiceLinkedToASmallerSale(InvoiceStatus.Sent);

        SampleCompanyService.MatchInvoicesToTheirSales(data);

        Assert.Equal(1130m, data.Invoices[0].Balance);
        Assert.Equal(RevenuePaymentStatus.Unpaid, data.Revenues[0].PaymentStatus);
    }

    #endregion

    #region Sample owner money and loans

    private static CompanyData WithOneYearOfSales()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "CAD";
        data.Revenues.Add(new Revenue { Id = "REV-001", Date = new DateTime(2026, 1, 10), Total = 500m });
        data.Expenses.Add(new Expense { Id = "PUR-001", Date = new DateTime(2026, 11, 20), Total = 100m });
        return data;
    }

    private static CompanyData WithSampleMileage()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "TechFlow Solutions";
        data.Settings.Company.Country = "Canada";
        data.Settings.Localization.Currency = "CAD";
        data.Employees.AddRange(ImportedEmployees());
        SampleCompanyService.AddSampleEmployeeCar(data, Covered);
        SampleCompanyService.AddSamplePayroll(data, Covered);
        SampleCompanyService.AddSampleTrips(data, Covered);
        SampleCompanyService.FitSampleOdometers(data);
        return data;
    }

    [Fact]
    public void Sample_HasTwoBusinessCarsAndAnEmployeesCar()
    {
        var data = WithSampleMileage();

        Assert.Equal(["Ford F-150", "Toyota RAV4"], data.Cars.Where(c => c.Kind == ArgoBooks.Core.Models.Mileage.CarKind.Business).Select(c => c.Name));
        Assert.All(data.Cars.Where(c => c.Kind == ArgoBooks.Core.Models.Mileage.CarKind.Business),
            car => Assert.Contains(data.Trips, t => t.CarId == car.Id));
        var civic = Assert.Single(data.Cars, c => c.Name == "Honda Civic");
        Assert.Equal(ArgoBooks.Core.Models.Mileage.CarKind.Personal, civic.Kind);
        var owner = Assert.Single(data.Employees, e => e.Id == civic.OwnerEmployeeId);
        Assert.False(owner.IsArchived);
        Assert.Equal(owner.Name, civic.OwnerName);
    }

    [Fact]
    public void Sample_HasMileagePaidOnAPayRun_PaidBack_AndOwed()
    {
        var data = WithSampleMileage();
        var civic = data.Cars.Single(c => c.Name == "Honda Civic");
        var trips = data.Trips.Where(t => t.CarId == civic.Id).ToList();

        Assert.InRange(trips.Count, 9, 11);
        var onPayRun = trips.Where(t => data.PayRuns.Any(r => r.Lines.Any(l => l.MileageTrips.Any(p => p.TripId == t.Id)))).ToList();
        var paidBack = trips.Where(t => !string.IsNullOrEmpty(t.PaidByExpenseId)).ToList();
        var owed = trips.Where(t => Mileage.MileagePayback.IsOwed(data, t)).ToList();

        Assert.NotEmpty(onPayRun);
        Assert.NotEmpty(paidBack);
        Assert.InRange(owed.Count, 2, 3);
        Assert.Equal(trips.Count, onPayRun.Count + paidBack.Count + owed.Count);
        Assert.All(onPayRun.Concat(paidBack), t => Assert.True(Mileage.MileagePayback.IsPaid(data, t)));
        Assert.Contains(data.Expenses, e => e.Id == paidBack[0].PaidByExpenseId);
        Assert.True(owed.Min(t => t.Date) > paidBack.Max(t => t.Date));
        Assert.All(trips, t => Assert.True(t.Date <= Covered));
    }

    [Fact]
    public void Sample_CombinedBusinessUseIsNear70Percent()
    {
        var data = WithSampleMileage();

        var years = data.Trips.Where(t => data.Cars.Single(c => c.Id == t.CarId).Kind == ArgoBooks.Core.Models.Mileage.CarKind.Business)
            .Select(t => t.Date.Year).Distinct().ToList();
        Assert.NotEmpty(years);
        Assert.All(years, y => Assert.InRange(Mileage.MileageLog.For(data, y).BusinessPercent!.Value, 60m, 80m));
    }

    [Fact]
    public void TimeShift_RefitsTheOdometerReadings()
    {
        var data = WithOneYearOfSales();
        SampleCompanyService.AddSampleTrips(data, new DateTime(2025, 6, 30));
        SampleCompanyService.FitSampleOdometers(data);

        SampleCompanyService.TimeShiftSampleData(data);

        var years = data.Trips.Select(t => t.Date.Year).Distinct().Order().ToList();
        foreach (var car in data.Cars.Where(c => c.Kind == ArgoBooks.Core.Models.Mileage.CarKind.Business))
        {
            var rows = data.MileageYears.Where(y => y.CarId == car.Id).ToList();
            Assert.Equal(data.Trips.Where(t => t.CarId == car.Id).Select(t => t.Date.Year).Distinct().Order(), rows.Select(y => y.Year));
            for (var i = 1; i < rows.Count; i++)
                Assert.Equal(rows[i - 1].OdometerEnd, rows[i].OdometerStart);
        }
        Assert.All(years, y => Assert.False(Mileage.MileageLog.For(data, y).TripsExceedReadings));
        Assert.All(years, y => Assert.InRange(Mileage.MileageLog.For(data, y).BusinessPercent!.Value, 69.5m, 70.5m));

        var before = data.MileageYears.Select(y => (y.Year, y.OdometerStart, y.OdometerEnd)).ToList();
        SampleCompanyService.FitSampleOdometers(data);
        Assert.Equal(before, data.MileageYears.Select(y => (y.Year, y.OdometerStart, y.OdometerEnd)));
    }

    [Fact]
    public void SampleOwnerMoney_AddsAnOpeningInvestmentAndADrawEachFinishedQuarter()
    {
        var data = WithOneYearOfSales();

        SampleCompanyService.AddSampleOwnerMoney(data, new DateTime(2026, 11, 20));

        var opening = data.OwnerMoney.First();
        Assert.Equal(OwnerMoneyDirection.In, opening.Direction);
        Assert.Equal(new DateTime(2026, 1, 10), opening.Date);
        Assert.Equal(
            [new DateTime(2026, 3, 31), new DateTime(2026, 6, 30), new DateTime(2026, 9, 30)],
            data.OwnerMoney.Where(o => o.Direction == OwnerMoneyDirection.Out).Select(o => o.Date));
        Assert.All(data.OwnerMoney, o => Assert.Equal("CAD", o.Currency));
        Assert.Equal(data.OwnerMoney.Count, data.OwnerMoney.Select(o => o.Id).Distinct().Count());
    }

    [Fact]
    public void SampleLoans_AddATermLoanAndALineOfCredit_WithTheirInterestAsExpenses()
    {
        var data = WithOneYearOfSales();

        SampleCompanyService.AddSampleLoans(data, new DateTime(2026, 11, 20));

        Assert.Equal(2, data.Loans.Count);
        Assert.All(data.Loans, loan =>
        {
            var entries = data.LoanEntries.Where(e => e.LoanId == loan.Id).OrderBy(e => e.Date).ToList();
            Assert.Equal(LoanEntryKind.Borrowed, entries[0].Kind);
            Assert.Contains(entries, e => e.Kind == LoanEntryKind.Payment);
            Assert.All(entries, e => Assert.True(e.Date <= new DateTime(2026, 11, 20)));
            Assert.True(entries.Sum(e => e.OwedChange) >= 0m);
            Assert.All(entries.Where(e => e.Kind == LoanEntryKind.Payment), e =>
            {
                Assert.True(e.Interest > 0m && e.Interest < e.Amount);
                Assert.Equal(e.Interest, data.Expenses.Single(x => x.Id == e.InterestExpenseId).Total);
            });
        });
    }

    [Fact]
    public void AddSampleContractors_GivesTheWindowSlipsToShow()
    {
        var data = WithOneYearOfSales();
        var company = data.Settings.Company;
        company.Name = "Sample Company";
        company.Address = "1 Main St";
        company.City = "Toronto";
        company.ProvinceState = "ON";
        company.PostalCode = "M5V 1A1";
        company.Country = "Canada";
        company.PayrollAccountNumber = "123456789RP0001";
        company.PayrollContactName = "Alex Morgan";
        company.PayrollContactPhone = "5551000000";
        company.PayrollContactEmail = "payroll@samplecompany.com";
        var reference = new DateTime(2026, 11, 20);

        SampleCompanyService.AddSampleContractors(data, reference);
        var expenseCount = data.Expenses.Count;
        SampleCompanyService.AddSampleContractors(data, reference);

        Assert.Equal(expenseCount, data.Expenses.Count);
        Assert.Equal(2, data.Suppliers.Count(s => s.IsContractor));
        var totals = ContractorTotals.ForYear(data, reference.Year);
        Assert.Equal(["Jordan Lee Design", "Northline IT Services"], totals.Select(t => t.Supplier.Name));
        Assert.Equal(1950m, totals[0].Amount);
        Assert.Empty(T4AService.Validate(T4AService.Build(data, reference.Year)));
    }

    [Fact]
    public void TimeShiftSampleData_MovesOwnerMoneyAndLoanEntries()
    {
        var data = WithOneYearOfSales();
        SampleCompanyService.AddSampleOwnerMoney(data, new DateTime(2026, 11, 20));
        SampleCompanyService.AddSampleLoans(data, new DateTime(2026, 11, 20));
        var ownerDate = data.OwnerMoney[0].Date;
        var loanDate = data.LoanEntries[0].Date;
        var offset = DateTime.Today.AddDays(-1) - new DateTime(2026, 11, 20);

        Assert.True(SampleCompanyService.TimeShiftSampleData(data));

        Assert.Equal(ownerDate + offset, data.OwnerMoney[0].Date);
        Assert.Equal(loanDate + offset, data.LoanEntries[0].Date);
        Assert.All(data.LoanEntries.Where(e => e.InterestExpenseId != null), e =>
            Assert.Equal(e.Date, data.Expenses.Single(x => x.Id == e.InterestExpenseId).Date));
    }

    #endregion
}
