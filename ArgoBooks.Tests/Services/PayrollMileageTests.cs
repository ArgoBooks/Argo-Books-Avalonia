using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Mileage paid back on the paycheque: tax-free, outside gross pay, and paid exactly once.</summary>
[Collection("ExchangeRateSingleton")]
public class PayrollMileageTests : IDisposable
{
    private static readonly DateTime PeriodStart = new(2026, 8, 1);
    private static readonly DateTime PayDate = new(2026, 8, 14);

    private readonly List<string> _files = [];

    public void Dispose()
    {
        foreach (var file in _files)
        {
            try { File.Delete(file); }
            catch { /* A temp file left behind is not worth failing a test run over. */ }
        }
        GC.SuppressFinalize(this);
    }

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Test Company";
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "AB";
        data.Settings.Localization.Currency = "CAD";
        return data;
    }

    private static Employee Staff(CompanyData data, string id, string name, string province = "AB")
    {
        var employee = new Employee
        {
            Id = id,
            Name = name,
            Sin = "046454286",
            Province = province,
            PayType = PayType.Salary,
            PayRate = 52000m,
            PayFrequency = PayFrequency.Biweekly,
        };
        data.Employees.Add(employee);
        return employee;
    }

    private static Car OwnCar(CompanyData data, Employee owner)
    {
        var car = new Car
        {
            Id = new IdGenerator(data).NextCarId(),
            Name = "Own car",
            Kind = CarKind.Personal,
            OwnerEmployeeId = owner.Id,
            OwnerName = owner.Name,
        };
        data.Cars.Add(car);
        return car;
    }

    private static Trip Drive(CompanyData data, Car car, DateTime date, decimal km)
    {
        var trip = new Trip
        {
            Id = $"TR-{data.Trips.Count + 1:D5}",
            CarId = car.Id,
            Date = date,
            Distance = km,
            CreatedAt = new DateTime(2026, 1, 1).AddSeconds(data.Trips.Count),
        };
        data.Trips.Add(trip);
        return trip;
    }

    /// <summary>
    /// Sam is owed 73.00 for a July trip and 36.50 for one inside the period, at 0.73 a km, and
    /// has a third trip after the period ends. Dana drives no car of her own.
    /// </summary>
    private static (CompanyData Data, Employee Sam, Trip July, Trip August, Trip Later) Company_WithSamsTrips()
    {
        var data = Company();
        var sam = Staff(data, "EMP-001", "Sam Lee");
        Staff(data, "EMP-002", "Dana Smith");
        var car = OwnCar(data, sam);
        var july = Drive(data, car, new DateTime(2026, 7, 20), 100m);
        var august = Drive(data, car, new DateTime(2026, 8, 10), 50m);
        var later = Drive(data, car, new DateTime(2026, 8, 20), 30m);
        return (data, sam, july, august, later);
    }

    private static PayRun Draft(CompanyData data, PayrollService payroll, DateTime? start = null, DateTime? end = null) =>
        payroll.CreateDraft(data, end ?? PayDate, start ?? PeriodStart, end ?? PayDate)!;

    // The pay run window adds the run to the company before approving it.
    private static (PayRun Run, List<Expense> Wages) Approved(CompanyData data, PayrollService payroll)
    {
        var run = Draft(data, payroll);
        data.PayRuns.Add(run);
        return (run, payroll.ApproveAndRecord(data, run));
    }

    private static PayRunLine LineFor(PayRun run, string employeeId) => run.Lines.Single(l => l.EmployeeId == employeeId);

    [Fact]
    public void CreateDraft_AddsOwedMileageUpToThePeriodEnd()
    {
        var (data, sam, july, august, later) = Company_WithSamsTrips();
        var payroll = new PayrollService();

        var run = Draft(data, payroll);

        var line = LineFor(run, sam.Id);
        Assert.Equal(109.50m, line.Mileage);
        Assert.Equal([(july.Id, 73.00m), (august.Id, 36.50m)], line.MileageTrips.Select(p => (p.TripId, p.Amount)));
        Assert.Equal(0m, LineFor(run, "EMP-002").Mileage);
        Assert.Empty(LineFor(run, "EMP-002").MileageTrips);
        Assert.Equal(109.50m, run.TotalMileage);

        data.PayRuns.Add(run);
        payroll.ApproveAndRecord(data, run);
        var next = Draft(data, payroll, new DateTime(2026, 8, 15), new DateTime(2026, 8, 28));

        var nextLine = LineFor(next, sam.Id);
        Assert.Equal(21.90m, nextLine.Mileage);
        Assert.Equal([later.Id], nextLine.MileageTrips.Select(p => p.TripId));
    }

    [Fact]
    public void Recalculate_LeavesMileageOutOfGrossAndDeductions()
    {
        // Quebec, so QPIP is withheld and has something to compare.
        var data = Company();
        var sam = Staff(data, "EMP-001", "Sam Lee", "QC");
        Staff(data, "EMP-002", "Dana Smith", "QC");
        Drive(data, OwnCar(data, sam), new DateTime(2026, 8, 10), 500m);
        var payroll = new PayrollService();

        var run = Draft(data, payroll);
        payroll.Recalculate(data, run);

        var withMileage = LineFor(run, sam.Id);
        var without = LineFor(run, "EMP-002");
        Assert.Equal(365.00m, withMileage.Mileage);
        Assert.Equal(0m, without.Mileage);
        Assert.True(without.QpipEmployee > 0m);
        Assert.Equal(
            (without.GrossPay, without.CppEmployee, without.Cpp2Employee, without.EiEmployee, without.QpipEmployee,
                without.FederalTax, without.ProvincialTax, without.NetPay),
            (withMileage.GrossPay, withMileage.CppEmployee, withMileage.Cpp2Employee, withMileage.EiEmployee, withMileage.QpipEmployee,
                withMileage.FederalTax, withMileage.ProvincialTax, withMileage.NetPay));
        Assert.Equal(withMileage.NetPay + 365.00m, withMileage.TotalPaid);
    }

    [Fact]
    public void Approve_WagesExpenseIsNetPayPlusMileage_AndTripsArePaid()
    {
        var (data, sam, july, august, later) = Company_WithSamsTrips();

        var (run, wages) = Approved(data, new PayrollService());

        var line = LineFor(run, sam.Id);
        var samWages = wages.Single(e => e.Id == line.ExpenseId);
        Assert.Equal(line.NetPay + 109.50m, samWages.Total);
        Assert.Equal($"Net pay for 2026-08-01 to 2026-08-14 ({run.Id}), including $109.50 mileage.", samWages.Notes);

        var danaWages = wages.Single(e => e.Id == LineFor(run, "EMP-002").ExpenseId);
        Assert.Equal(LineFor(run, "EMP-002").NetPay, danaWages.Total);
        Assert.Equal($"Net pay for 2026-08-01 to 2026-08-14 ({run.Id}).", danaWages.Notes);

        Assert.True(MileagePayback.IsPaid(data, july));
        Assert.True(MileagePayback.IsPaid(data, august));
        Assert.False(MileagePayback.IsPaid(data, later));
        Assert.Equal(run.Id, july.PaidByPayRunId);
        Assert.Equal((PayDate, 73.00m), MileagePayback.PaidDetail(data, july));
        Assert.Equal((PayDate, 36.50m), MileagePayback.PaidDetail(data, august));
        Assert.Contains(data.Products, p => p.Id == data.Settings.MileageProductId && p.Name == MileagePayback.ProductName);
    }

    [Fact]
    public void Approve_WithNoMileage_MakesNoMileageProduct()
    {
        var data = Company();
        Staff(data, "EMP-001", "Dana Smith");

        Approved(data, new PayrollService());

        Assert.Empty(data.Products);
        Assert.Null(data.Settings.MileageProductId);
    }

    [Fact]
    public void Approve_ThenUndo_FreesTheTrips()
    {
        var (data, sam, july, august, _) = Company_WithSamsTrips();
        var (run, wages) = Approved(data, new PayrollService());

        data.PayRuns.RemoveRecord(run);
        PayrollService.RemoveWageExpenses(data, wages);

        Assert.False(MileagePayback.IsPaid(data, july));
        Assert.False(MileagePayback.IsPaid(data, august));
        Assert.Equal(109.50m, MileagePayback.OwedTo(data, sam.Id, PayDate)!.Amount);
    }

    [Fact]
    public void Approve_ThenUndo_ThenANewRunWithTheSameId_LeavesTheTripsOwed()
    {
        var (data, sam, july, august, _) = Company_WithSamsTrips();
        var payroll = new PayrollService();
        var (first, wages) = Approved(data, payroll);
        data.PayRuns.RemoveRecord(first);
        PayrollService.RemoveWageExpenses(data, wages);

        var second = Draft(data, payroll);
        MileagePayback.ClearMileage(LineFor(second, sam.Id));
        data.PayRuns.Add(second);
        payroll.ApproveAndRecord(data, second);

        Assert.Equal(first.Id, second.Id);
        Assert.False(MileagePayback.IsPaid(data, july));
        Assert.False(MileagePayback.IsPaid(data, august));
    }

    [Fact]
    public void Void_FreesTheTrips_AndTheReversalNegatesMileage()
    {
        var (data, sam, july, august, _) = Company_WithSamsTrips();
        var payroll = new PayrollService();
        var (run, _) = Approved(data, payroll);

        var reversal = payroll.Void(data, run)!;

        var reversed = LineFor(reversal, sam.Id);
        Assert.Equal(-109.50m, reversed.Mileage);
        Assert.Empty(reversed.MileageTrips);
        Assert.Equal(0m, run.TotalMileage + reversal.TotalMileage);
        Assert.False(MileagePayback.IsPaid(data, july));
        Assert.False(MileagePayback.IsPaid(data, august));
        Assert.Equal(109.50m, MileagePayback.OwedTo(data, sam.Id, PayDate)!.Amount);
    }

    [Fact]
    public void Void_ThenPayBack_PaysEachTripOnce()
    {
        var (data, sam, july, august, later) = Company_WithSamsTrips();
        var payroll = new PayrollService();
        var (run, _) = Approved(data, payroll);
        payroll.Void(data, run);

        var payment = MileagePayback.RecordPayment(data, MileagePayback.OwedTo(data, sam.Id, PayDate)!, PayDate);

        Assert.Equal(109.50m, payment.Expense.Total);
        Assert.Equal([july.Id, august.Id], payment.Trips.Select(p => p.Trip.Id));
        Assert.All([july, august], t => Assert.Equal((payment.Expense.Id, (string?)null), (t.PaidByExpenseId, t.PaidByPayRunId)));

        var stillOwed = Assert.Single(MileagePayback.Owed(data, new DateTime(2026, 12, 31)));
        Assert.Equal([later.Id], stillOwed.Trips.Select(p => p.Trip.Id));
        var next = Draft(data, payroll, new DateTime(2026, 8, 15), new DateTime(2026, 8, 28));
        Assert.Equal([later.Id], LineFor(next, sam.Id).MileageTrips.Select(p => p.TripId));
    }

    // The same steps the pay runs page and the pay run window take for a void, an approval and their undos.
    [Fact]
    public void UndoVoid_AfterAnotherRunPaidAndWasUndone_TripsArePaidOnce()
    {
        var (data, sam, july, august, later) = Company_WithSamsTrips();
        var payroll = new PayrollService();
        var (first, firstWages) = Approved(data, payroll);
        var expenseIds = first.Lines.Select(l => (Line: l, l.ExpenseId)).ToList();
        var reversal = payroll.Void(data, first)!;

        var second = Draft(data, payroll);
        data.PayRuns.Add(second);
        var secondWages = payroll.ApproveAndRecord(data, second);
        Assert.Equal([july.Id, august.Id], LineFor(second, sam.Id).MileageTrips.Select(p => p.TripId));

        data.PayRuns.RemoveRecord(second);
        PayrollService.RemoveWageExpenses(data, secondWages);

        data.PayRuns.RemoveRecord(reversal);
        PayrollService.RestoreWageExpenses(data, firstWages);
        first.Status = PayRunStatus.Approved;
        foreach (var (line, expenseId) in expenseIds)
            line.ExpenseId = expenseId;

        Assert.True(MileagePayback.IsPaid(data, july));
        Assert.True(MileagePayback.IsPaid(data, august));
        Assert.Equal(first.Lines.Sum(l => l.TotalPaid), data.Expenses.Sum(e => e.Total));
        Assert.Equal([later.Id], MileagePayback.OwedTo(data, sam.Id, new DateTime(2026, 12, 31))!.Trips.Select(p => p.Trip.Id));
        Assert.Equal(0m, LineFor(Draft(data, payroll), sam.Id).Mileage);
    }

    [Fact]
    public void T4_AndRemittance_LeaveMileageOut()
    {
        var (data, sam, _, _, _) = Company_WithSamsTrips();
        var (run, _) = Approved(data, new PayrollService());

        var withMileage = LineFor(run, sam.Id);
        var without = LineFor(run, "EMP-002");
        Assert.Equal(109.50m, withMileage.Mileage);
        Assert.Equal(without.TotalRemittance, withMileage.TotalRemittance);
        Assert.Equal(without.TotalRemittance * 2, run.TotalRemittance);

        var t4 = new T4Service().Build(data, 2026);

        Assert.Equal(withMileage.GrossPay, t4.Slips.Single(s => s.EmployeeId == sam.Id).EmploymentIncome);
        Assert.Equal(run.TotalGross, t4.TotalEmploymentIncome);
    }

    [Fact]
    public void PayStub_ShowsMileage_AndNetPayIncludesIt()
    {
        var (data, sam, _, _, _) = Company_WithSamsTrips();
        var payroll = new PayrollService();
        var (run, _) = Approved(data, payroll);
        var line = LineFor(run, sam.Id);
        var reversal = payroll.Void(data, run)!;

        var stub = PayStubPdfRenderer.Render(run, line, new PayrollYearToDate(), data);
        var reversalStub = PayStubPdfRenderer.Render(reversal, LineFor(reversal, sam.Id), new PayrollYearToDate(), data);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(stub, 0, 4));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(reversalStub, 0, 4));
        Assert.Equal(line.NetPay + 109.50m, line.TotalPaid);
        Assert.Equal(-line.TotalPaid, LineFor(reversal, sam.Id).TotalPaid);
    }

    [Fact]
    public async Task PayRunsSheet_HasMileageAfterNetPay()
    {
        var (data, sam, _, _, _) = Company_WithSamsTrips();
        var (run, _) = Approved(data, new PayrollService());
        var path = Path.Combine(Path.GetTempPath(), $"argo-payroll-mileage-{Guid.NewGuid():N}.xlsx");
        _files.Add(path);

        await new SpreadsheetExportService().ExportToExcelAsync(path, data, ["Pay Runs"], null, null);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet("Pay Runs");
        var headers = sheet.Row(1).CellsUsed().Select(c => c.GetString()).ToList();
        var column = headers.IndexOf("Mileage (tax-free)") + 1;
        Assert.Equal(headers.IndexOf("Net Pay") + 2, column);
        var samRow = sheet.RowsUsed().Skip(1).Single(r => r.Cell(headers.IndexOf("Employee ID") + 1).GetString() == sam.Id);
        Assert.Equal(109.50m, (decimal)samRow.Cell(column).GetDouble());
        Assert.Equal(run.Id, samRow.Cell(1).GetString());
    }
}
