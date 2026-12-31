using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The 2027 edition built in code: its file form, its lookups and its figures against Revenue's and the DSP's.</summary>
public class IeTestRatesTests
{
    [Fact]
    public void TheEditionRoundTripsThroughTheStrictOptions()
    {
        string json = JsonSerializer.Serialize(IeTestRates.Edition2027(), IeRateJson.Options);

        IePayrollRateTable read = JsonSerializer.Deserialize<IePayrollRateTable>(json, IeRateJson.StrictOptions)!;

        Assert.Equal(json, JsonSerializer.Serialize(read, IeRateJson.Options));
        Assert.Contains("\"classAEmployeePercent\":4.35", json, StringComparison.Ordinal);
        Assert.Contains("\"frequency\":\"FourWeekly\"", json, StringComparison.Ordinal);
        Assert.Contains("\"periodRounding\":\"Up\"", json, StringComparison.Ordinal);
        Assert.Contains("\"payDateDeadline\":\"18:30:00\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheStrictOptionsRefuseAMisspeltField()
    {
        JsonObject root = JsonNode.Parse(JsonSerializer.Serialize(IeTestRates.Edition2027(), IeRateJson.Options))!.AsObject();
        root["prsi"]!["ratePeriods"]![0]!["classAEmployeePercentt"] = 4.35m;

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<IePayrollRateTable>(root.ToJsonString(), IeRateJson.StrictOptions));
    }

    [Fact]
    public void EachCallBuildsAFreshCopy()
    {
        IePayrollRateTable first = IeTestRates.Edition2027();
        first.Prsi.RatePeriods[0].ClassAEmployeePercent = 99m;
        first.Holidays.Clear();

        IePayrollRateTable second = IeTestRates.Edition2027();

        Assert.Equal(4.35m, second.Prsi.RatePeriods[0].ClassAEmployeePercent);
        Assert.Equal(10, second.Holidays.Count);
    }

    [Fact]
    public void TheEditionCoversTheCalendarYear()
    {
        IePayrollRateTable table = IeTestRates.Edition2027();

        Assert.Equal(("IE-2027", 1), (table.EditionId, table.FormatVersion));
        Assert.True(table.Covers(new DateTime(2027, 1, 1)));
        Assert.True(table.Covers(new DateTime(2027, 12, 31, 18, 30, 0)));
        Assert.False(table.Covers(new DateTime(2026, 12, 31)));
        Assert.False(table.Covers(new DateTime(2028, 1, 1)));
    }

    [Fact]
    public void PrsiRisesForPayDatesFromOneOctober()
    {
        IePrsiRates prsi = IeTestRates.Edition2027().Prsi;

        IePrsiRatePeriod before = prsi.RatePeriodOn(new DateTime(2027, 9, 30))!;
        IePrsiRatePeriod after = prsi.RatePeriodOn(new DateTime(2027, 10, 1, 9, 0, 0))!;

        Assert.Equal(("2027-01", 4.35m, 9.15m, 11.40m, 4.35m, 0.85m),
            (before.Id, before.ClassAEmployeePercent, before.ClassAEmployerLowPercent, before.ClassAEmployerHighPercent, before.ClassSEmployeePercent, before.ClassJEmployerPercent));
        Assert.Equal(("2027-10", 4.50m, 9.30m, 11.55m, 4.50m, 0.85m),
            (after.Id, after.ClassAEmployeePercent, after.ClassAEmployerLowPercent, after.ClassAEmployerHighPercent, after.ClassSEmployeePercent, after.ClassJEmployerPercent));
        Assert.Same(before, prsi.RatePeriodOn(new DateTime(2027, 1, 1)));
        Assert.Same(after, prsi.RatePeriodOn(new DateTime(2027, 12, 31)));
        Assert.Null(prsi.RatePeriodOn(new DateTime(2026, 12, 31)));
        Assert.Null(prsi.RatePeriodOn(new DateTime(2028, 1, 1)));
    }

    [Fact]
    public void ThePrsiRatePeriodsCoverTheYearWithNoGap()
    {
        IePayrollRateTable table = IeTestRates.Edition2027();
        List<IePrsiRatePeriod> periods = table.Prsi.RatePeriods;

        Assert.Equal(table.EffectiveFrom, periods[0].From);
        Assert.Equal(table.EffectiveTo, periods[^1].To);
        Assert.All(periods.Zip(periods.Skip(1)), pair => Assert.Equal(pair.First.To.AddDays(1), pair.Second.From));
        Assert.Equal(table.EffectiveFrom, table.Prsi.YearStart);
    }

    public static TheoryData<IeRateFrequency, int?, decimal, decimal, decimal, decimal, decimal, decimal> Frequencies() => new()
    {
        { IeRateFrequency.Weekly, 1, 38m, 352.01m, 424.01m, 600.01m, 12m, 500m },
        { IeRateFrequency.Fortnightly, 2, 76m, 704.01m, 848.01m, 1_200.01m, 24m, 1_000m },
        { IeRateFrequency.FourWeekly, 4, 152m, 1_408.01m, 1_696.01m, 2_400.01m, 48m, 2_000m },
        { IeRateFrequency.Monthly, null, 165m, 1_525.01m, 1_837.01m, 2_600.01m, 52m, 2_167m },
    };

    [Theory]
    [MemberData(nameof(Frequencies))]
    public void EachFrequencyHasTheDesignsBandsCreditAndStep(IeRateFrequency frequency, int? weeks, decimal a0, decimal ax, decimal al, decimal a1, decimal credit, decimal lower)
    {
        IePrsiFrequencyRates rates = IeTestRates.Edition2027().Prsi.For(frequency)!;

        Assert.Equal(weeks, rates.InsurableWeeks);
        Assert.Equal(["A0", "AX", "AL", "A1"], rates.ClassA.Select(b => b.Subclass));
        Assert.Equal([a0, ax, al, a1], rates.ClassA.Select(b => b.From));
        Assert.Equal([false, true, true, true], rates.ClassA.Select(b => b.EmployeePays));
        Assert.Equal([false, true, false, false], rates.ClassA.Select(b => b.CreditApplies));
        Assert.Equal((credit, ax, a1 - 0.01m), (rates.Credit.Maximum, rates.Credit.TaperFrom, rates.EmployerStep));
        Assert.Equal(["J0", "J1"], rates.ClassJ.Select(b => b.Subclass));
        Assert.Equal(["S0", "S1"], rates.ClassS.Select(b => b.Subclass));
        Assert.Equal((lower, lower), (rates.ClassJ[0].UpTo!.Value, rates.ClassS[0].UpTo!.Value));
        Assert.DoesNotContain(rates.ClassJ, b => b.EmployeePays);
        Assert.All(rates.ClassS, b => Assert.True(b.EmployeePays));
    }

    [Fact]
    public void ThePrsiCreditRunsOutAtTheTopOfAx()
    {
        IePrsiRates prsi = IeTestRates.Edition2027().Prsi;

        Assert.Equal(4, prsi.Frequencies.Count);
        Assert.All(prsi.Frequencies, rates =>
        {
            decimal top = rates.ClassA.Single(b => b.Subclass == "AX").UpTo!.Value;
            decimal taper = Math.Round((top - rates.Credit.TaperFrom) / prsi.CreditTaperDivisor, 2, MidpointRounding.AwayFromZero);

            Assert.Equal(rates.Credit.Maximum, taper);
        });
    }

    [Fact]
    public void EveryBandRises()
    {
        IePayrollRateTable table = IeTestRates.Edition2027();

        foreach (IePrsiFrequencyRates rates in table.Prsi.Frequencies)
        {
            AssertRising(rates.ClassA.Select(b => (b.From, b.UpTo)).ToList(), $"{rates.Frequency} Class A");
            AssertRising(rates.ClassJ.Select(b => (b.From, b.UpTo)).ToList(), $"{rates.Frequency} Class J");
            AssertRising(rates.ClassS.Select(b => (b.From, b.UpTo)).ToList(), $"{rates.Frequency} Class S");
        }

        AssertRising(table.Usc.Bands.Select(b => (0m, b.UpTo)).ToList(), "USC", fromsChecked: false);
        AssertRising(table.Usc.ReducedBands.Select(b => (0m, b.UpTo)).ToList(), "reduced USC", fromsChecked: false);
        AssertRising(table.Benefits.Car.KmBands.Select(b => ((decimal)b.From, (decimal?)b.UpTo)).ToList(), "car kilometres");
        Assert.Equal(table.Pensions.AgeLimits.Select(l => l.FromAge).Order(), table.Pensions.AgeLimits.Select(l => l.FromAge));
        Assert.Equal(table.Pensions.AgeLimits.Select(l => l.Percent).Order(), table.Pensions.AgeLimits.Select(l => l.Percent));
        Assert.Equal([0, 59, 99, 139, 179], table.Benefits.Car.Categories.Where(c => c.Co2UpTo != null).Select(c => c.Co2UpTo!.Value));
        Assert.Equal(table.Wages.MinimumWage.Select(b => b.FromAge).OrderDescending(), table.Wages.MinimumWage.Select(b => b.FromAge));
    }

    [Fact]
    public void TheFrequenciesMapFromTheAppsPayFrequencies()
    {
        IePrsiRates prsi = IeTestRates.Edition2027().Prsi;

        Assert.Equal(IeRateFrequency.Weekly, IeRateFrequencies.Of(PayFrequency.Weekly));
        Assert.Equal(IeRateFrequency.Fortnightly, IeRateFrequencies.Of(PayFrequency.Biweekly));
        Assert.Equal(IeRateFrequency.Monthly, IeRateFrequencies.Of(PayFrequency.Monthly));
        Assert.Null(IeRateFrequencies.Of(PayFrequency.SemiMonthly));
        Assert.Equal(1_200m, prsi.For(PayFrequency.Biweekly)!.EmployerStep);
        Assert.Null(prsi.For(PayFrequency.SemiMonthly));
    }

    [Fact]
    public void IncomeTaxAndUscAreTheFinanceActs()
    {
        IePayrollRateTable table = IeTestRates.Edition2027();
        IeIncomeTaxRates tax = table.IncomeTax;
        IeUscRates usc = table.Usc;

        Assert.Equal((20m, 40m, 46_500m, IePeriodRounding.Up), (tax.StandardRatePercent, tax.HigherRatePercent, tax.SinglePersonCutOff, tax.PeriodRounding));
        Assert.Equal([4, 2, 1, 1], Enum.GetValues<IeRateFrequency>().Select(tax.EmergencyPeriodsWithCutOff));
        Assert.Equal([12_012m, 30_300m, 70_044m, null], usc.Bands.Select(b => b.UpTo));
        Assert.Equal([0.5m, 2m, 3m, 8m], usc.Bands.Select(b => b.RatePercent));
        Assert.Equal([12_012m, null], usc.ReducedBands.Select(b => b.UpTo));
        Assert.Equal([0.5m, 2m], usc.ReducedBands.Select(b => b.RatePercent));
        Assert.Equal((13_000m, 60_000m, 8m), (usc.ExemptionLimit, usc.ReducedRateLimit, usc.EmergencyPercent));
    }

    [Fact]
    public void TheCarTableGivesRevenuesPercentsAndTheSampleCompanysCar()
    {
        IeCarRates car = IeTestRates.Edition2027().Benefits.Car;

        Assert.Equal(["A1", "A", "B", "B", "C", "D", "E"], new[] { 0, 1, 60, 99, 105, 179, 195 }.Select(g => car.CategoryForCo2(g)!.Category));
        Assert.Equal([0, 0, 1, 2, 3], new[] { 0, 26_000, 26_001, 48_000, 48_001 }.Select(car.KmBandIndexFor));
        Assert.Equal([22.5m, 18m, 13.5m, 9m], car.Category("a")!.Percents);
        Assert.False(car.Category("E")!.ReductionApplies);
        Assert.All(car.Categories, c => Assert.Equal(car.KmBands.Count, c.Percents.Count));

        decimal aoife = (42_000m - car.CategoryReduction - car.ElectricReduction) * car.Category("A1")!.Percents[car.KmBandIndexFor(20_000)] / 100m;
        decimal revenueExample7 = (29_000m - car.CategoryReduction) * car.Category("C")!.Percents[car.KmBandIndexFor(19_000)] / 100m - 1_000m;

        Assert.Equal(4_050m, aoife);
        Assert.Equal(6_200m, revenueExample7);
    }

    [Fact]
    public void AgeLookupsGiveThePensionLimitAndMinimumWage()
    {
        IePayrollRateTable table = IeTestRates.Edition2027();

        Assert.Equal([15m, 20m, 25m, 35m, 40m, 40m], new[] { 22, 30, 49, 59, 60, 75 }.Select(table.Pensions.LimitPercentFor));
        Assert.Equal([10.46m, 11.95m, 13.45m, 14.94m, 14.94m], new[] { 16, 18, 19, 20, 45 }.Select(a => table.Wages.MinimumFor(a)!.Hourly));
        Assert.All(table.Wages.MinimumWage, b => Assert.Equal(Math.Round(14.94m * b.Percent / 100m, 2, MidpointRounding.AwayFromZero), b.Hourly));
    }

    [Fact]
    public void TheHolidaysAreTheTenOf2027()
    {
        IePayrollRateTable table = IeTestRates.Edition2027();

        Assert.Equal(10, table.Holidays.Count);
        Assert.Equal(table.Holidays.Select(h => h.Date).Order(), table.Holidays.Select(h => h.Date));
        Assert.True(table.IsPublicHoliday(new DateTime(2027, 3, 29)));
        Assert.True(table.IsPublicHoliday(new DateTime(2027, 2, 1, 12, 0, 0)));
        Assert.False(table.IsPublicHoliday(new DateTime(2027, 3, 26)));
    }

    [Fact]
    public void EverySectionNamesItsSources()
    {
        IePayrollRateTable table = IeTestRates.Edition2027();
        List<List<IeSource>> lists =
        [
            table.Sources, table.IncomeTax.Sources, table.Usc.Sources, table.Prsi.Sources, table.MyFutureFund.Sources, table.Benefits.Sources,
            table.Pensions.Sources, table.Wages.Sources, table.HolidaySources, table.Deadlines.Sources,
        ];

        Assert.All(lists, list => Assert.NotEmpty(list));
        Assert.All(lists.SelectMany(l => l), s =>
        {
            Assert.StartsWith("https://", s.Url, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(s.Covers));
            Assert.Equal(table.CheckedOn, s.Checked);
        });
    }

    private static void AssertRising(List<(decimal From, decimal? UpTo)> bands, string name, bool fromsChecked = true)
    {
        Assert.True(bands.Count > 1, $"{name} has too few bands.");
        Assert.True(bands[^1].UpTo == null, $"{name}'s last band isn't open.");
        for (int i = 0; i < bands.Count - 1; i++)
        {
            Assert.True(bands[i].UpTo != null, $"{name} band {i} is open before the last.");
            Assert.True(bands[i].UpTo > bands[i].From, $"{name} band {i} ends before it starts.");
            if (i > 0)
            {
                Assert.True(bands[i].UpTo > bands[i - 1].UpTo, $"{name} band {i} doesn't rise.");
            }

            if (fromsChecked)
            {
                Assert.True(bands[i + 1].From > bands[i].UpTo, $"{name} band {i + 1} overlaps band {i}.");
            }
        }
    }
}
