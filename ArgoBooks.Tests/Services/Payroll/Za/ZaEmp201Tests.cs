using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The figures Fynbos Bakery types into its December 2026 EMP201, and marking it submitted.</summary>
public class ZaEmp201Tests
{
    private const string Prn = "7230767891L26120043";

    private static readonly DateTime SubmittedOn = new(2027, 1, 5);

    private readonly CompanyData _bakery = ZaOwedTestRuns.DecemberCompany();

    private ZaEmp201Figures December() => ZaEmp201.For(_bakery, ZaOwedTestRuns.December, ZaOwedTestRuns.EditionFor);

    [Fact]
    public void DecembersFiguresAreDesignThreePointThree()
    {
        ZaEmp201Figures figures = December();

        Assert.Equal(ZaOwedTestRuns.December, figures.Month);
        Assert.Equal("202612", figures.Period);
        Assert.Equal(27_429.71m, figures.Paye);
        Assert.Equal(1_592.51m, figures.Sdl);
        Assert.Equal(1_455.76m, figures.Uif);
        Assert.Equal(30_477.98m, figures.PayrollLiability);
        Assert.Equal(0.00m, figures.Eti.BroughtForward);
        Assert.Equal(2_085.00m, figures.Eti.Calculated);
        Assert.Equal(2_085.00m, figures.Eti.Utilised);
        Assert.Equal(0.00m, figures.Eti.CarriedForward);
        Assert.Equal(25_344.71m, figures.PayePayable);
        Assert.Equal(28_392.98m, figures.TotalPayable);
        Assert.Null(figures.Submitted);
        Assert.False(figures.ChangedSinceSubmitted);
    }

    [Fact]
    public void WhatTheRunsOweSarsIsWhatTheEmp201SaysToPay()
    {
        ZaAgencyOwed sars = ZaRemittances.Owed(_bakery, new DateTime(2027, 1, 4), ZaOwedTestRuns.EditionFor).Single(o => o.AgencyId == ZaStatutoryCodes.SarsAgency);

        Assert.Equal(December().TotalPayable, sars.Amount);
    }

    [Fact]
    public void MarkingSubmittedKeepsThePrnAndTheMonthsEti()
    {
        PayrollFiledReturn filed = ZaEmp201.MarkSubmitted(_bakery, December(), Prn, SubmittedOn);

        Assert.Equal((ZaReturnKinds.Emp201, "2026-12", SubmittedOn, Prn), (filed.Kind, filed.Key, filed.FiledOn, filed.Reference));
        Assert.Same(filed, Assert.Single(_bakery.ZaPayrollFilings!.Returns));
        ZaEtiMonth eti = Assert.Single(_bakery.ZaPayrollFilings.EtiMonths);
        Assert.Equal(
            new ZaEtiMonth
            {
                Month = ZaOwedTestRuns.December, BroughtForward = 0m, Calculated = 2_085.00m, Utilised = 2_085.00m, CarriedForward = 0m,
                Paye = 27_429.71m, Sdl = 1_592.51m, Uif = 1_455.76m,
            },
            eti);

        ZaEmp201Figures figures = December();
        Assert.Same(filed, figures.Submitted);
        Assert.False(figures.ChangedSinceSubmitted);
        Assert.Equal(28_392.98m, figures.TotalPayable);
    }

    [Fact]
    public void VoidingARunAfterSubmittingChangesTheMonth()
    {
        ZaEmp201.MarkSubmitted(_bakery, December(), Prn, SubmittedOn);

        ZaOwedTestRuns.Void(_bakery, _bakery.PayRuns.Single(r => r.PayDate == ZaOwedTestRuns.NewYearWeek));

        ZaEmp201Figures figures = December();
        Assert.True(figures.ChangedSinceSubmitted);
        Assert.NotNull(figures.Submitted);
        Assert.Equal(3_000.00m, figures.Eti.Calculated);
        Assert.Equal(3_000.00m, figures.Eti.Utilised);
        Assert.Equal(2_085.00m, ZaEmp201.SubmittedEti(_bakery, ZaOwedTestRuns.December)!.Calculated);
    }

    [Fact]
    public void ARunApprovedAfterSubmittingThatChangesOnlyPayeChangesTheMonth()
    {
        ZaEmp201.MarkSubmitted(_bakery, December(), Prn, SubmittedOn);
        Employee naledi = ZaOwedTestRuns.Find(_bakery, "Naledi");

        ZaOwedTestRuns.Approve(_bakery, new PayRun
        {
            Id = "PR-20261228-M",
            PayDate = new DateTime(2026, 12, 28),
            PeriodStart = ZaOwedTestRuns.December,
            PeriodEnd = new DateTime(2026, 12, 31),
            RateEditionId = "ZA-2027",
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = naledi.Id,
                    EmployeeName = naledi.Name,
                    Za = new ZaPayLine
                    {
                        Frequency = PayFrequency.Monthly,
                        PeriodsInYear = 12,
                        TaxYear = 2027,
                        Statutory = [ZaOwedTestRuns.Sars(ZaStatutoryCodes.Paye, 100.00m, 0m, 0m)],
                    },
                },
            ],
        });

        ZaEmp201Figures figures = December();
        Assert.Equal(27_529.71m, figures.Paye);
        Assert.Equal(2_085.00m, figures.Eti.Calculated);
        Assert.Equal(2_085.00m, figures.Eti.Utilised);
        Assert.True(figures.ChangedSinceSubmitted);
    }

    [Fact]
    public void SubmittingAgainReplacesTheEarlierMark()
    {
        ZaEmp201.MarkSubmitted(_bakery, December(), Prn, SubmittedOn);
        ZaOwedTestRuns.Void(_bakery, _bakery.PayRuns.Single(r => r.PayDate == ZaOwedTestRuns.NewYearWeek));

        ZaEmp201.MarkSubmitted(_bakery, December(), Prn, new DateTime(2027, 1, 6));

        Assert.Equal(new DateTime(2027, 1, 6), Assert.Single(_bakery.ZaPayrollFilings!.Returns).FiledOn);
        Assert.Equal(3_000.00m, Assert.Single(_bakery.ZaPayrollFilings.EtiMonths).Calculated);
        Assert.False(December().ChangedSinceSubmitted);
    }

    [Fact]
    public void UnmarkTakesBothAway()
    {
        ZaEmp201.MarkSubmitted(_bakery, December(), Prn, SubmittedOn);

        ZaEmp201.Unmark(_bakery, ZaOwedTestRuns.December);

        Assert.Null(_bakery.ZaPayrollFilings);
        Assert.Null(December().Submitted);
    }

    [Fact]
    public void APrnIsNineteenCharacters()
    {
        Assert.Throws<ArgumentException>(() => ZaEmp201.MarkSubmitted(_bakery, December(), "7230767891L2612004", SubmittedOn));
    }

    [Fact]
    public void TheNextMonthBringsForwardWhatASubmittedMonthCarried()
    {
        ZaEmp201Figures december = December();
        ZaEmp201.MarkSubmitted(_bakery, december with { Eti = december.Eti with { Utilised = 1_000.00m, CarriedForward = 1_085.00m } }, Prn, SubmittedOn);

        Assert.Equal(1_085.00m, ZaEmp201.For(_bakery, new DateTime(2027, 1, 1), ZaOwedTestRuns.EditionFor).Eti.BroughtForward);
    }
}
