using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Net pay and the order deductions are taken in when the pay can't cover them (design 4.8, 4.10, 7.3), with the sample company's nets (3.2, 3.3, 3.4).</summary>
public class IeNetPayTests
{
    private static readonly IePayrollRateTable Rates = IeTestRates.Edition2027();

    private static IeNetPayResult Net(IePayFigures pay, decimal tax, decimal usc, decimal prsi, decimal lpt = 0m, decimal pensions = 0m, decimal mff = 0m, string id = "EMP") =>
        IeNetPay.Calculate(IeNetPayInput.From(id, pay) with { IncomeTax = tax, Usc = usc, EmployeePrsi = prsi, Lpt = lpt, Pensions = pensions, MyFutureFund = mff });

    private static IeMffContribution Mff(decimal gross) =>
        IeMyFutureFund.Calculate(new IeMffInput(new IeAepnEntry { AepnNumber = "1", EnrolmentDate = new DateTime(2026, 1, 1), EmployeeRate = 1.5m, EmployerRate = 1.5m }, IePayStaff.PayDate, gross, Rates.MyFutureFund));

    private static IeNetPayResult SiobhanWeek5() =>
        Net(IePay.Work(IePayStaff.Weekly(IePayStaff.Siobhan())), 48.26m, 10.21m, 28.28m, mff: Mff(650m).EmployeeDue);

    private static IeNetPayResult DarraghWeek5() =>
        Net(IePay.Work(IePayStaff.Weekly(IePayStaff.Darragh(), new IePayLine { Hours = 24m })), 0m, 3.98m, 7.51m);

    private static IeNetPayResult TomasWeek5()
    {
        IePayFigures pay = IePay.Work(IePayStaff.Weekly(IePayStaff.Tomas(), new IePayLine { IsFinal = true }));
        return Net(pay, 97.46m, 16.69m, 24.36m, mff: Mff(pay.GrossPay).EmployeeDue);
    }

    private static IeNetPayResult AoifeJanuary()
    {
        Employee aoife = IePayStaff.Aoife();
        aoife.Ie!.CompanyCar = new IeCompanyCar
        {
            Fuel = IeCarFuel.BatteryElectric,
            Co2GramsPerKm = 0,
            OriginalMarketValue = 42_000m,
            AvailableFrom = new DateTime(2027, 1, 1),
        };
        IeBenefitsResult benefits = IeBenefits.Calculate(new IeBenefitInput(aoife, IeTaxTestRpns.Monthly(1), Rates));
        IePayFigures pay = IePay.Work(IePayStaff.Monthly(aoife)).WithBenefits(benefits.Lines);
        return Net(pay, 1_005.83m, 119.87m, 232.18m);
    }

    private static IeNetPayResult CianJanuary()
    {
        Employee cian = IePayStaff.Cian();
        cian.Ie!.Pensions = [new IePension { Id = "P1", Type = IePensionType.Prsa, EmployeeAmount = 5m, EmployerAmount = 3m }];
        IeRpn rpn = IeTaxTestRpns.Rpn();
        rpn.LptToDeduct = 540m;

        IePayFigures pay = IePay.Work(IePayStaff.Monthly(cian));
        IePensionResult pensions = IePensions.Calculate(new IePensionInput(cian, IePayStaff.PayDate, pay.CashPay, pay.PayForUsc, Rates));
        IeLptResult lpt = IeLpt.Calculate(new IeLptInput(IeTaxTestRpns.Monthly(1), rpn));
        return Net(pay.WithPensionRelief(pensions.Relief), 358.33m, 72.24m, 163.13m, lpt.Lpt, pensions.Employee);
    }

    private static IeNetPayResult NiamhJanuary() =>
        Net(IePay.Work(IePayStaff.Monthly(IePayStaff.Niamh())), 428.57m, 171.43m, 93.21m);

    [Fact]
    public void Week5_Nets_553_50_360_51_744_05_Total1658_06()
    {
        decimal[] nets = [SiobhanWeek5().NetPay, DarraghWeek5().NetPay, TomasWeek5().NetPay];

        Assert.Equal([553.50m, 360.51m, 744.05m], nets);
        Assert.Equal(1_658.06m, nets.Sum());
    }

    [Fact]
    public void January_Nets_3642_12_2923_80_1449_65_Total8015_57()
    {
        decimal[] nets = [AoifeJanuary().NetPay, CianJanuary().NetPay, NiamhJanuary().NetPay];

        Assert.Equal([3_642.12m, 2_923.80m, 1_449.65m], nets);
        Assert.Equal(8_015.57m, nets.Sum());
    }

    [Fact]
    public void Aoife_TheCarIsTaxedButNeverPaidOut()
    {
        IeNetPayResult aoife = AoifeJanuary();

        Assert.Equal((5_000m - 1_005.83m - 119.87m - 232.18m, 0m, 0m), (aoife.NetPay, aoife.OwedByEmployee, aoife.Recovered));
        Assert.Empty(aoife.Notes);
    }

    [Fact]
    public void Weeks1To4_NetTotals_1403_25And1403_26_AndTheYearsNetPaid15286_65()
    {
        // Each week: Siobhán's 48.26 tax, 10.21 USC and 28.28 PRSI; Darragh's 3.98 USC and 7.51 PRSI; Tomás's 30.26 tax, 7.74 or 7.73 USC and 24.36 PRSI.
        decimal Week(decimal tomasUsc)
        {
            IePayFigures tomas = IePay.Work(IePayStaff.Weekly(IePayStaff.Tomas()));
            return SiobhanWeek5().NetPay + DarraghWeek5().NetPay + Net(tomas, 30.26m, tomasUsc, 24.36m, mff: Mff(tomas.GrossPay).EmployeeDue).NetPay;
        }

        Assert.Equal(8.40m, Mff(560m).Employee);
        Assert.Equal((1_403.25m, 1_403.26m), (Week(7.74m), Week(7.73m)));
        decimal netPaid = 2 * Week(7.74m) + 2 * Week(7.73m) + 1_658.06m + 8_015.57m;
        Assert.Equal(15_286.65m, netPaid);
    }

    [Fact]
    public void TooLittleCashForTheBenefitsTax_IsCarriedAsOwed()
    {
        IeNetPayResult result = IeNetPay.Calculate(new IeNetPayInput("EMP") { CashPay = 200m, NotionalPay = 1_000m, IncomeTax = 240m, Usc = 36m, EmployeePrsi = 52.20m });

        Assert.Equal((0m, 128.20m, 0m), (result.NetPay, result.OwedByEmployee, result.Recovered));
        IeNote note = Assert.Single(result.Notes);
        Assert.Equal((IeNoteKind.BenefitShortfall, false, 128.20m), (note.Kind, note.Blocks, note.Amount));
        Assert.False(result.IsNegative);
    }

    [Fact]
    public void WithoutBenefits_AShortfallStaysNegative_AndBlocks()
    {
        IeNetPayResult result = IeNetPay.Calculate(new IeNetPayInput("EMP") { CashPay = 30m, Lpt = 45m });

        Assert.Equal((-15m, 0m), (result.NetPay, result.OwedByEmployee));
        IeNote note = Assert.Single(result.Notes);
        Assert.Equal((IeNoteKind.NegativeNetPay, true, 15m), (note.Kind, note.Blocks, note.Amount));
    }

    [Fact]
    public void MyFutureFund_TakesWhatIsLeftAfterPensions_TheRestIsAShortfall()
    {
        IeNetPayResult result = IeNetPay.Calculate(new IeNetPayInput("EMP") { CashPay = 100m, IncomeTax = 20m, Usc = 2m, EmployeePrsi = 3m, Pensions = 70m, MyFutureFund = 9.75m });

        Assert.Equal((0m, 5m, 4.75m), (result.NetPay, result.MyFutureFundTaken, result.MyFutureFundShortfall));
        IeNote note = Assert.Single(result.Notes);
        Assert.Equal((IeNoteKind.MyFutureFundShortfall, false, 4.75m), (note.Kind, note.Blocks, note.Amount));
    }

    [Fact]
    public void PensionsAndOtherDeductions_ThePayCantCover_Block()
    {
        IeNetPayResult pensions = IeNetPay.Calculate(new IeNetPayInput("EMP") { CashPay = 100m, IncomeTax = 20m, Pensions = 90m, MyFutureFund = 1.50m });
        IeNetPayResult other = IeNetPay.Calculate(new IeNetPayInput("EMP") { CashPay = 100m, IncomeTax = 20m, MyFutureFund = 1.50m, OtherDeductions = 90m });

        Assert.Equal((-10m, 0m, 1.50m), (pensions.NetPay, pensions.MyFutureFundTaken, pensions.MyFutureFundShortfall));
        Assert.Contains(pensions.Notes, n => n.Kind == IeNoteKind.NegativeNetPay && n.Blocks);
        Assert.Equal((-11.50m, 1.50m, 0m), (other.NetPay, other.MyFutureFundTaken, other.MyFutureFundShortfall));
        Assert.Equal(IeNoteKind.NegativeNetPay, Assert.Single(other.Notes).Kind);
    }

    [Fact]
    public void Refunds_AndTaxFreeItems_AddToNetPay_SalarySacrificeComesOff()
    {
        IeNetPayResult result = IeNetPay.Calculate(new IeNetPayInput("EMP") { CashPay = 1_000m, TaxFree = 16m, SalarySacrifice = 100m, IncomeTax = -50m, Usc = -5m, EmployeePrsi = 39.15m });

        Assert.Equal(1_000m + 16m - 100m + 50m + 5m - 39.15m, result.NetPay);
    }

    [Fact]
    public void WhatIsOwed_IsTakenBackFromWhatIsLeft()
    {
        IeNetPayResult plenty = IeNetPay.Calculate(new IeNetPayInput("EMP") { CashPay = 600m, OwedFromEarlier = 128.20m });
        IeNetPayResult little = IeNetPay.Calculate(new IeNetPayInput("EMP") { CashPay = 600m, IncomeTax = 550m, OwedFromEarlier = 128.20m });

        Assert.Equal((471.80m, 128.20m), (plenty.NetPay, plenty.Recovered));
        Assert.Equal((0m, 50m), (little.NetPay, little.Recovered));
    }

    [Fact]
    public void ApplyTo_WritesNetPayAndTheOwedAmounts()
    {
        var line = new IePayLine();
        new IeNetPayResult(10m, 20m, 30m, 0m, 0m, []).ApplyTo(line);

        Assert.Equal((10m, 20m, 30m), (line.NetPay, line.OwedByEmployee, line.Recovered));
    }

    [Fact]
    public void OwedBalance_IsWhatWasCarriedLessWhatWasTakenBack()
    {
        IePayLine[] lines = [new() { OwedByEmployee = 128.20m }, new() { Recovered = 50m }, new() { OwedByEmployee = 10m, Recovered = 20m }];

        Assert.Equal(68.20m, IeNetPay.OwedBalance(lines));
    }
}
