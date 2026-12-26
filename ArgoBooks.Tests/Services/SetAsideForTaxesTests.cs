using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.TaxSetAside;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels.Dashboard;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The dashboard's Set aside for taxes card: the tax on a sole proprietor's profit so far this year, worked by hand from the shipped editions.</summary>
public class SetAsideForTaxesTests
{
    private static readonly DateTime Today = new(2026, 12, 25);

    private static SetAsideBreakdown Canada(decimal profit, string province) =>
        CanadaSetAside.Calculate(profit, province, SetAsideForTaxes.CanadaEditions(new PayrollRateService(), 2026), 2026)!;

    private static SetAsideBreakdown Us(decimal profit, string state) =>
        UsSetAside.Calculate(profit, state, null, UsTestEditions.Load("2026-07"), Today)!;

    private static decimal Line(SetAsideBreakdown breakdown, string label) => breakdown.Lines.Single(l => l.Label == label).Amount;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Checked line by line against the 2026 T1 Schedule 8 (CPP on self-employment), Schedule 1 and ON428.</summary>
    [Fact]
    public void Ontario_60000()
    {
        var b = Canada(60_000m, "ON");

        decimal pensionable = 60_000m - 3_500m;
        decimal cppHalf = pensionable * 0.0595m;
        decimal cppBaseCredit = pensionable * 0.0495m;
        decimal taxable = 60_000m - cppHalf - (cppHalf - cppBaseCredit);
        decimal federal = 0.14m * taxable - 0.14m * (16_452m + cppBaseCredit);
        decimal ontarioBasic = (0.0915m * taxable - 2_210m) - 0.0505m * (12_989m + cppBaseCredit);
        decimal healthPremium = Math.Min(600m, 450m + (taxable - 48_000m) * 0.25m);

        Assert.Equal(6_723.50m, Line(b, SetAsideLabels.CppContributions));
        Assert.Equal(56_073.25m, taxable);
        Assert.Equal(Round(federal), Line(b, SetAsideLabels.FederalTax));
        Assert.Equal(5_155.43m, Line(b, SetAsideLabels.FederalTax));
        Assert.Equal(Round(ontarioBasic + healthPremium), Line(b, SetAsideLabels.ProvincialTax));
        Assert.Equal(2_723.52m, Line(b, SetAsideLabels.ProvincialTax));
        Assert.Equal(14_602.45m, b.Total);
    }

    /// <summary>QPP 7,119 and QPIP 458 on 60,000 match Revenu Quebec's 2026 tax tables and contributions for self-employed persons.</summary>
    [Fact]
    public void Quebec_60000()
    {
        var b = Canada(60_000m, "QC");

        decimal pensionable = 60_000m - 3_500m;
        decimal qppHalf = pensionable * 0.063m;
        decimal qppBaseCredit = pensionable * 0.053m;
        decimal qpip = 60_000m * 0.00764m;
        decimal qpipDeduction = 60_000m * (0.00764m - 0.0043m);
        decimal federalTaxable = 60_000m - qppHalf - (qppHalf - qppBaseCredit) - qpipDeduction;
        decimal federal = (0.14m * federalTaxable - 0.14m * (16_452m + qppBaseCredit + 60_000m * 0.0043m)) * (1m - 0.165m);
        decimal quebecTaxable = federalTaxable - 1_450m;
        decimal quebec = 0.14m * quebecTaxable - 0.14m * 18_952m;
        decimal healthServicesFund = Math.Min(150m, (60_000m - 18_500m) * 0.01m);

        Assert.Equal(7_119.00m, Line(b, SetAsideLabels.QppContributions));
        Assert.Equal(458.40m, Round(qpip));
        Assert.Equal(458.40m, Line(b, SetAsideLabels.QpipPremiums));
        Assert.Equal(Round(federal), Line(b, SetAsideLabels.FederalTax));
        Assert.Equal(4_204.96m, Line(b, SetAsideLabels.FederalTax));
        Assert.Equal(Round(quebec), Line(b, SetAsideLabels.QuebecTax));
        Assert.Equal(4_938.23m, Line(b, SetAsideLabels.QuebecTax));
        Assert.Equal(healthServicesFund, Line(b, SetAsideLabels.HealthServicesFund));
        Assert.Equal(16_870.59m, b.Total);
    }

    [Fact]
    public void Quebec_ChargesNoQpipBelow2000()
    {
        Assert.Equal(0m, Line(Canada(1_500m, "QC"), SetAsideLabels.QpipPremiums));
        Assert.Equal(15.28m, Line(Canada(2_000m, "QC"), SetAsideLabels.QpipPremiums));
    }

    [Fact]
    public void ALoss_SetsNothingAside()
    {
        var b = Canada(-5_000m, "BC");

        Assert.Equal(0m, b.Total);
        Assert.All(b.Lines, l => Assert.Equal(0m, l.Amount));
    }

    /// <summary>Checked against the 2026 Schedule SE, Form 8995 and the 1040 tax rate schedule for a single filer.</summary>
    [Fact]
    public void Texas_60000()
    {
        var b = Us(60_000m, "TX");

        decimal earnings = 60_000m * 0.9235m;
        decimal seTax = earnings * 0.153m;
        decimal agi = 60_000m - seTax / 2;
        decimal beforeQbi = agi - 16_100m;
        decimal qbi = Math.Min(0.2m * agi, 0.2m * beforeQbi);
        decimal taxable = beforeQbi - qbi;
        decimal federal = 1_240m + 0.12m * (taxable - 12_400m);

        Assert.Equal(8_477.73m, Line(b, SetAsideLabels.SelfEmploymentTax));
        Assert.Equal(Round(seTax), Line(b, SetAsideLabels.SelfEmploymentTax));
        Assert.Equal(Round(federal), Line(b, SetAsideLabels.FederalIncomeTax));
        Assert.Equal(3_559.47m, Line(b, SetAsideLabels.FederalIncomeTax));
        Assert.Equal(0m, Line(b, SetAsideLabels.StateIncomeTax));
        Assert.Equal(12_037.20m, b.Total);
    }

    /// <summary>California's part is checked against FTB's 2026 Schedule X with the $5,900 standard deduction and $158 personal exemption credit.</summary>
    [Fact]
    public void California_60000()
    {
        var b = Us(60_000m, "CA");

        decimal agi = 60_000m - 60_000m * 0.9235m * 0.153m / 2;
        decimal taxable = agi - 5_900m;
        decimal state = 11_456m * 0.01m + (27_157m - 11_456m) * 0.02m + (42_861m - 27_157m) * 0.04m + (taxable - 42_861m) * 0.06m - 158m;

        Assert.Equal(3_559.47m, Line(b, SetAsideLabels.FederalIncomeTax));
        Assert.Equal(Round(state), Line(b, SetAsideLabels.StateIncomeTax));
        Assert.Equal(1_318.75m, Line(b, SetAsideLabels.StateIncomeTax));
        Assert.Equal(13_355.95m, b.Total);
    }

    /// <summary>Social Security stops at the $184,500 wage base, the 0.9% Additional Medicare Tax starts above $200,000, and the QBI deduction phases in as for a service business paying no wages.</summary>
    [Fact]
    public void Us_AboveTheWageBase()
    {
        var b = Us(250_000m, "TX");

        decimal earnings = 250_000m * 0.9235m;
        decimal socialSecurity = 184_500m * 0.124m;
        decimal medicare = earnings * 0.029m;
        decimal additional = (earnings - 200_000m) * 0.009m;
        decimal agi = 250_000m - (socialSecurity + medicare) / 2;
        decimal beforeQbi = agi - 16_100m;
        decimal phaseIn = (beforeQbi - 201_750m) / 75_000m;
        decimal qbi = 0.2m * agi * (1m - phaseIn) * (1m - phaseIn);
        decimal taxable = beforeQbi - qbi;
        decimal federal = 17_966m + 0.24m * (taxable - 105_700m);

        Assert.Equal(Round(socialSecurity + medicare + additional), Line(b, SetAsideLabels.SelfEmploymentTax));
        Assert.Equal(29_851.25m, Line(b, SetAsideLabels.SelfEmploymentTax));
        Assert.Equal(Round(federal), Line(b, SetAsideLabels.FederalIncomeTax));
        Assert.Equal(38_517.46m, Line(b, SetAsideLabels.FederalIncomeTax));
    }

    [Fact]
    public void TheProfit_RunsFromJanuary_WhateverTheFinancialYear()
    {
        var data = Company(CompanyInfo.SoleProprietorship, "United States", "Texas");
        data.Settings.Company.FinancialYearStartMonth = 7;
        data.Revenues.Add(new Revenue { Id = "REV-1", Date = new DateTime(2026, 3, 1), OriginalCurrency = "USD", Amount = 40_000m, Total = 40_000m, TotalUSD = 40_000m });
        data.Revenues.Add(new Revenue { Id = "REV-2", Date = new DateTime(2026, 8, 1), OriginalCurrency = "USD", Amount = 60_000m, Total = 60_000m, TotalUSD = 60_000m });

        var result = SetAsideForTaxes.For(data, Today, new PayrollRateService(), UsTestPayroll.Rates());

        Assert.Equal(SetAsideStatus.Ready, result.Status);
        Assert.Equal(100_000m, result.Breakdown!.Profit);
        Assert.Equal(Us(100_000m, "TX").Total, result.Breakdown.Total);
    }

    [Theory]
    [InlineData(CompanyInfo.Corporation, "Canada", "ON")]
    [InlineData(CompanyInfo.SoleProprietorship, "United Kingdom", "England")]
    public void TheCard_IsNotOffered(string businessType, string country, string region)
    {
        var data = Company(businessType, country, region);

        Assert.Equal(SetAsideAvailability.NotOffered, SetAsideForTaxes.Availability(data.Settings.Company).Availability);
        Assert.Equal(SetAsideStatus.NotOffered, SetAsideForTaxes.For(data, Today, new PayrollRateService(), UsTestPayroll.Rates()).Status);
    }

    [Fact]
    public void WithoutAProvince_TheCardAsksForIt()
    {
        var data = Company(CompanyInfo.SoleProprietorship, "Canada", "");

        Assert.Equal(SetAsideAvailability.NeedsRegion, SetAsideForTaxes.Availability(data.Settings.Company).Availability);
        var (value, secondary, info) = StatCardWidgetViewModel.SetAsideCard(data, Today, new PayrollRateService(), UsTestPayroll.Rates());
        Assert.Equal(string.Empty, value);
        Assert.Equal("Set your province in company settings to see this.", secondary);
        Assert.Null(info);
    }

    private static CompanyData Company(string businessType, string country, string region)
    {
        var data = new CompanyData();
        data.Settings.Company.BusinessType = businessType;
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = region;
        return data;
    }
}
