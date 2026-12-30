using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The self-help group funds: who pays which, the amounts by total wages, the employee's own choices, and which body each is paid to.</summary>
public class SgFundsTests
{
    private static readonly SgFundRates Rates = SgFundTestRates.Funds();

    private static decimal D(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    /// <summary>A citizen with an NRIC who pays only the given fund.</summary>
    private static SgEmployee PayerOf(SgFund fund) => fund switch
    {
        SgFund.Cdac => SgFundTestRates.Person("S8023456B", SgCitizenship.Citizen, SgRace.Chinese),
        SgFund.Ecf => SgFundTestRates.Person("T0412345F", SgCitizenship.Citizen, SgRace.Eurasian),
        SgFund.Mbmf => SgFundTestRates.Person("S7812345A", SgCitizenship.Citizen, SgRace.Malay, muslim: true),
        SgFund.Sinda => SgFundTestRates.Person("S6612345F", SgCitizenship.Citizen, SgRace.Indian),
        _ => throw new ArgumentOutOfRangeException(nameof(fund)),
    };

    private static SgFundAmount Only(SgFund fund, decimal wages, SgEmployee? sg = null) =>
        Assert.Single(SgFunds.For(Rates, sg ?? PayerOf(fund), wages));

    [Theory]
    [InlineData(SgFund.Cdac, "2000", "0.50", "0")]
    [InlineData(SgFund.Cdac, "2000.01", "1.00", "0")]
    [InlineData(SgFund.Ecf, "1000", "2.00", "0")]
    [InlineData(SgFund.Ecf, "10000.01", "20.00", "0")]
    [InlineData(SgFund.Mbmf, "1000", "3.00", "1.25")]
    [InlineData(SgFund.Mbmf, "10000.01", "26.00", "8.50")]
    [InlineData(SgFund.Sinda, "15000.01", "30.00", "0")]
    public void DesignFundRows(SgFund fund, string wages, string amount, string mendaki)
    {
        SgFundAmount result = Only(fund, D(wages));

        Assert.Equal(fund, result.Fund);
        Assert.Equal(D(amount), result.Amount);
        Assert.Equal(D(mendaki), result.Mendaki);
    }

    [Theory]
    [InlineData("1000", "1.75")]
    [InlineData("10000.01", "17.50")]
    public void MbmfsMosqueBuildingAndReligiousEducationPartIsTheRestOfTheAmount(string wages, string mosqueAndEducation)
    {
        SgFundAmount result = Only(SgFund.Mbmf, D(wages));

        Assert.Equal(D(mosqueAndEducation), result.Amount - result.Mendaki);
    }

    [Theory]
    [InlineData(SgFund.Cdac, "50.01", "0.50", "0")]
    [InlineData(SgFund.Cdac, "3500", "1.00", "0")]
    [InlineData(SgFund.Cdac, "3500.01", "1.50", "0")]
    [InlineData(SgFund.Cdac, "5000", "1.50", "0")]
    [InlineData(SgFund.Cdac, "5000.01", "2.00", "0")]
    [InlineData(SgFund.Cdac, "7500", "2.00", "0")]
    [InlineData(SgFund.Cdac, "7500.01", "3.00", "0")]
    [InlineData(SgFund.Cdac, "100000", "3.00", "0")]
    [InlineData(SgFund.Ecf, "50.01", "2.00", "0")]
    [InlineData(SgFund.Ecf, "1000.01", "4.00", "0")]
    [InlineData(SgFund.Ecf, "1500", "4.00", "0")]
    [InlineData(SgFund.Ecf, "1500.01", "6.00", "0")]
    [InlineData(SgFund.Ecf, "2500", "6.00", "0")]
    [InlineData(SgFund.Ecf, "2500.01", "9.00", "0")]
    [InlineData(SgFund.Ecf, "4000", "9.00", "0")]
    [InlineData(SgFund.Ecf, "4000.01", "12.00", "0")]
    [InlineData(SgFund.Ecf, "7000", "12.00", "0")]
    [InlineData(SgFund.Ecf, "7000.01", "16.00", "0")]
    [InlineData(SgFund.Ecf, "10000", "16.00", "0")]
    [InlineData(SgFund.Mbmf, "50.01", "3.00", "1.25")]
    [InlineData(SgFund.Mbmf, "1000.01", "4.50", "1.50")]
    [InlineData(SgFund.Mbmf, "2000", "4.50", "1.50")]
    [InlineData(SgFund.Mbmf, "2000.01", "6.50", "1.50")]
    [InlineData(SgFund.Mbmf, "3000", "6.50", "1.50")]
    [InlineData(SgFund.Mbmf, "3000.01", "15.00", "4.00")]
    [InlineData(SgFund.Mbmf, "4000", "15.00", "4.00")]
    [InlineData(SgFund.Mbmf, "4000.01", "19.50", "6.00")]
    [InlineData(SgFund.Mbmf, "6000", "19.50", "6.00")]
    [InlineData(SgFund.Mbmf, "6000.01", "22.00", "7.50")]
    [InlineData(SgFund.Mbmf, "8000", "22.00", "7.50")]
    [InlineData(SgFund.Mbmf, "8000.01", "24.00", "8.00")]
    [InlineData(SgFund.Mbmf, "10000", "24.00", "8.00")]
    [InlineData(SgFund.Sinda, "50.01", "1.00", "0")]
    [InlineData(SgFund.Sinda, "1000", "1.00", "0")]
    [InlineData(SgFund.Sinda, "1000.01", "3.00", "0")]
    [InlineData(SgFund.Sinda, "1500", "3.00", "0")]
    [InlineData(SgFund.Sinda, "1500.01", "5.00", "0")]
    [InlineData(SgFund.Sinda, "2500", "5.00", "0")]
    [InlineData(SgFund.Sinda, "2500.01", "7.00", "0")]
    [InlineData(SgFund.Sinda, "4500", "7.00", "0")]
    [InlineData(SgFund.Sinda, "4500.01", "9.00", "0")]
    [InlineData(SgFund.Sinda, "7500", "9.00", "0")]
    [InlineData(SgFund.Sinda, "7500.01", "12.00", "0")]
    [InlineData(SgFund.Sinda, "10000", "12.00", "0")]
    [InlineData(SgFund.Sinda, "10000.01", "18.00", "0")]
    [InlineData(SgFund.Sinda, "15000", "18.00", "0")]
    public void EveryBandEdgeIsInTheBandItCloses(SgFund fund, string wages, string amount, string mendaki)
    {
        SgFundAmount result = Only(fund, D(wages));

        Assert.Equal(D(amount), result.Amount);
        Assert.Equal(D(mendaki), result.Mendaki);
    }

    [Theory]
    [InlineData(SgFund.Cdac, "50")]
    [InlineData(SgFund.Ecf, "50")]
    [InlineData(SgFund.Mbmf, "50")]
    [InlineData(SgFund.Sinda, "50")]
    [InlineData(SgFund.Mbmf, "0")]
    [InlineData(SgFund.Sinda, "12.34")]
    public void WagesOf50OrLessPayNoFund(SgFund fund, string wages)
    {
        Assert.Empty(SgFunds.For(Rates, PayerOf(fund), D(wages)));
    }

    [Fact]
    public void WagesOf50OrLessPayNoFixedAmountOrCommunityChestEither()
    {
        SgEmployee sg = PayerOf(SgFund.Cdac);
        sg.Funds.Add(new SgFundChoice { Fund = SgFund.Cdac, Mode = SgFundMode.Fixed, FixedAmount = 5m });
        sg.Funds.Add(new SgFundChoice { Fund = SgFund.CommunityChest, Mode = SgFundMode.Fixed, FixedAmount = 10m });

        Assert.Empty(SgFunds.For(Rates, sg, 50m));
    }

    [Theory]
    [InlineData(SgFund.Cdac)]
    [InlineData(SgFund.Ecf)]
    [InlineData(SgFund.Mbmf)]
    [InlineData(SgFund.Sinda)]
    public void AnOptedOutFundTakesNothingButStillApplies(SgFund fund)
    {
        SgEmployee sg = PayerOf(fund);
        sg.Funds.Add(new SgFundChoice { Fund = fund, Mode = SgFundMode.OptedOut });

        Assert.Empty(SgFunds.For(Rates, sg, 3_000m));
        Assert.Equal([fund], SgFunds.Applies(sg));
    }

    [Fact]
    public void OptingOutOfTheRaceFundKeepsMbmf()
    {
        SgEmployee sg = SgFundTestRates.Person("S6612345F", SgCitizenship.Citizen, SgRace.Indian, muslim: true);
        sg.Funds.Add(new SgFundChoice { Fund = SgFund.Sinda, Mode = SgFundMode.OptedOut });

        SgFundAmount mbmf = Assert.Single(SgFunds.For(Rates, sg, 4_988.90m));
        Assert.Equal(SgFund.Mbmf, mbmf.Fund);
        Assert.Equal(19.50m, mbmf.Amount);
    }

    [Theory]
    [InlineData("1", "4.00")]
    [InlineData("0", "4.00")]
    [InlineData("4", "4.00")]
    [InlineData("15", "15.00")]
    public void AFixedEcfAmountIsNeverBelowTheTable(string fixedAmount, string amount)
    {
        SgEmployee sg = PayerOf(SgFund.Ecf);
        sg.Funds.Add(new SgFundChoice { Fund = SgFund.Ecf, Mode = SgFundMode.Fixed, FixedAmount = D(fixedAmount) });

        Assert.Equal(D(amount), Only(SgFund.Ecf, 1_200m, sg).Amount);
    }

    [Theory]
    [InlineData(SgFund.Cdac, "5")]
    [InlineData(SgFund.Sinda, "2")]
    [InlineData(SgFund.Sinda, "50")]
    public void AFixedCdacOrSindaAmountReplacesTheTable(SgFund fund, string fixedAmount)
    {
        SgEmployee sg = PayerOf(fund);
        sg.Funds.Add(new SgFundChoice { Fund = fund, Mode = SgFundMode.Fixed, FixedAmount = D(fixedAmount) });

        Assert.Equal(D(fixedAmount), Only(fund, 3_000m, sg).Amount);
    }

    [Fact]
    public void AFixedMbmfAmountIsItsThreeParts()
    {
        SgEmployee sg = PayerOf(SgFund.Mbmf);
        sg.Funds.Add(new SgFundChoice
        {
            Fund = SgFund.Mbmf,
            Mode = SgFundMode.Fixed,
            FixedAmount = 20m,
            MbmfParts = new SgMbmfParts { MosqueBuilding = 8m, ReligiousEducation = 5m, Mendaki = 7m },
        });

        SgFundAmount result = Only(SgFund.Mbmf, 3_350m, sg);

        Assert.Equal(20m, result.Amount);
        Assert.Equal(7m, result.Mendaki);
    }

    [Fact]
    public void AFixedMbmfWithoutMendakiHasNoMendakiPart()
    {
        SgEmployee sg = PayerOf(SgFund.Mbmf);
        sg.Funds.Add(new SgFundChoice
        {
            Fund = SgFund.Mbmf,
            Mode = SgFundMode.Fixed,
            MbmfParts = new SgMbmfParts { MosqueBuilding = 6m, ReligiousEducation = 5m, Mendaki = 0m },
        });

        SgFundAmount result = Only(SgFund.Mbmf, 3_350m, sg);

        Assert.Equal(11m, result.Amount);
        Assert.Equal(0m, result.Mendaki);
    }

    [Fact]
    public void AFixedAmountOfNothingTakesNothing()
    {
        SgEmployee sg = PayerOf(SgFund.Sinda);
        sg.Funds.Add(new SgFundChoice { Fund = SgFund.Sinda, Mode = SgFundMode.Fixed, FixedAmount = 0m });

        Assert.Empty(SgFunds.For(Rates, sg, 3_000m));
    }

    [Fact]
    public void AMuslimIndianPaysMbmfAndSinda()
    {
        SgEmployee sg = SgFundTestRates.Person("S6612345F", SgCitizenship.Citizen, SgRace.Indian, muslim: true);

        IReadOnlyList<SgFundAmount> result = SgFunds.For(Rates, sg, 4_988.90m);

        Assert.Equal(2, result.Count);
        Assert.Equal(new SgFundAmount(SgFund.Mbmf, 19.50m, 6.00m, SgAgencies.Cpf), result[0]);
        Assert.Equal(new SgFundAmount(SgFund.Sinda, 9.00m, 0m, SgAgencies.Cpf), result[1]);
    }

    [Fact]
    public void AMuslimChinesePaysCdacAndMbmf()
    {
        SgEmployee sg = SgFundTestRates.Person("S8023456B", SgCitizenship.Citizen, SgRace.Chinese, muslim: true);

        Assert.Equal([SgFund.Cdac, SgFund.Mbmf], SgFunds.For(Rates, sg, 5_200m).Select(f => f.Fund));
    }

    [Theory]
    [InlineData(SgCitizenship.Citizen, SgPass.None, SgRace.Chinese, false, new[] { SgFund.Cdac })]
    [InlineData(SgCitizenship.PermanentResident, SgPass.None, SgRace.Chinese, false, new[] { SgFund.Cdac })]
    [InlineData(SgCitizenship.Foreigner, SgPass.EmploymentPass, SgRace.Chinese, false, new SgFund[0])]
    [InlineData(SgCitizenship.Citizen, SgPass.None, SgRace.Eurasian, false, new[] { SgFund.Ecf })]
    [InlineData(SgCitizenship.PermanentResident, SgPass.None, SgRace.Eurasian, false, new[] { SgFund.Ecf })]
    [InlineData(SgCitizenship.Foreigner, SgPass.EmploymentPass, SgRace.Eurasian, false, new SgFund[0])]
    [InlineData(SgCitizenship.Citizen, SgPass.None, SgRace.Indian, false, new[] { SgFund.Sinda })]
    [InlineData(SgCitizenship.PermanentResident, SgPass.None, SgRace.Indian, false, new[] { SgFund.Sinda })]
    [InlineData(SgCitizenship.Foreigner, SgPass.EmploymentPass, SgRace.Indian, false, new[] { SgFund.Sinda })]
    [InlineData(SgCitizenship.Foreigner, SgPass.SPass, SgRace.Indian, false, new SgFund[0])]
    [InlineData(SgCitizenship.Foreigner, SgPass.WorkPermit, SgRace.Indian, false, new SgFund[0])]
    [InlineData(SgCitizenship.Citizen, SgPass.None, SgRace.Malay, true, new[] { SgFund.Mbmf })]
    [InlineData(SgCitizenship.Citizen, SgPass.None, SgRace.Malay, false, new SgFund[0])]
    [InlineData(SgCitizenship.Foreigner, SgPass.WorkPermit, SgRace.Malay, true, new[] { SgFund.Mbmf })]
    [InlineData(SgCitizenship.Foreigner, SgPass.EmploymentPass, SgRace.Indian, true, new[] { SgFund.Mbmf, SgFund.Sinda })]
    [InlineData(SgCitizenship.Citizen, SgPass.None, SgRace.Other, false, new SgFund[0])]
    [InlineData(SgCitizenship.Citizen, SgPass.None, SgRace.Other, true, new[] { SgFund.Mbmf })]
    public void WhoPaysWhichFund(SgCitizenship citizenship, SgPass pass, SgRace race, bool muslim, SgFund[] funds)
    {
        string id = citizenship == SgCitizenship.Foreigner ? "G1234567X" : "S1234567D";

        Assert.Equal(funds, SgFunds.Applies(SgFundTestRates.Person(id, citizenship, race, muslim, pass)));
    }

    [Fact]
    public void CommunityChestIsAddedWhenTheEmployeeSignsUp()
    {
        SgEmployee sg = PayerOf(SgFund.Cdac);
        sg.Funds.Add(new SgFundChoice { Fund = SgFund.CommunityChest, Mode = SgFundMode.Fixed, FixedAmount = 5m });

        Assert.Equal([SgFund.Cdac, SgFund.CommunityChest], SgFunds.Applies(sg));
        Assert.Equal(new SgFundAmount(SgFund.CommunityChest, 5m, 0m, SgAgencies.Cpf), SgFunds.For(Rates, sg, 5_200m)[1]);
    }

    [Fact]
    public void CommunityChestIsNotTakenWithoutSigningUp()
    {
        SgEmployee sg = PayerOf(SgFund.Cdac);
        sg.Funds.Add(new SgFundChoice { Fund = SgFund.CommunityChest, Mode = SgFundMode.OptedOut, FixedAmount = 5m });

        Assert.Equal([SgFund.Cdac], SgFunds.Applies(sg));
        Assert.Equal([SgFund.Cdac], SgFunds.For(Rates, sg, 5_200m).Select(f => f.Fund));
    }

    [Fact]
    public void FarahsMbmfGoesToCpfBoard()
    {
        var farah = SgFundTestRates.Staff["Farah Rahman"];

        Assert.Equal(SgAgencies.Cpf, Assert.Single(SgFunds.For(Rates, farah.Sg, farah.October)).AgencyId);
    }

    [Fact]
    public void RizalsMbmfGoesToMuisBecauseHeHasAFin()
    {
        var rizal = SgFundTestRates.Staff["Rizal bin Hamzah"];

        Assert.Equal(SgAgencies.Muis, Assert.Single(SgFunds.For(Rates, rizal.Sg, rizal.October)).AgencyId);
    }

    [Fact]
    public void AnIndianEmploymentPassHoldersSindaGoesToSinda()
    {
        SgEmployee sg = SgFundTestRates.Person("F1234567N", SgCitizenship.Foreigner, SgRace.Indian, pass: SgPass.EmploymentPass);

        Assert.Equal(new SgFundAmount(SgFund.Sinda, 12.00m, 0m, SgAgencies.Sinda), Assert.Single(SgFunds.For(Rates, sg, 8_000m)));
    }

    [Fact]
    public void AMuslimIndianEmploymentPassHolderPaysMuisAndSindaDirectly()
    {
        SgEmployee sg = SgFundTestRates.Person("G1234567X", SgCitizenship.Foreigner, SgRace.Indian, muslim: true, pass: SgPass.EmploymentPass);

        Assert.Equal([SgAgencies.Muis, SgAgencies.Sinda], SgFunds.For(Rates, sg, 8_000m).Select(f => f.AgencyId));
    }

    [Theory]
    [InlineData("Farah Rahman", SgFund.Mbmf, "24.00", "8.00", "26.00", "8.50", SgAgencies.Cpf)]
    [InlineData("Tan Wei Ming", SgFund.Cdac, "2.00", "0", "3.00", "0", SgAgencies.Cpf)]
    [InlineData("Nurul Huda binte Ismail", SgFund.Mbmf, "15.00", "4.00", "22.00", "7.50", SgAgencies.Cpf)]
    [InlineData("Arjun s/o Ramasamy", SgFund.Sinda, "5.00", "0", "9.00", "0", SgAgencies.Cpf)]
    [InlineData("Chen Mei Ling", SgFund.Cdac, "1.50", "0", "1.50", "0", SgAgencies.Cpf)]
    [InlineData("Daniel Pereira", SgFund.Ecf, "4.00", "0", "4.00", "0", SgAgencies.Cpf)]
    [InlineData("Rizal bin Hamzah", SgFund.Mbmf, "4.50", "1.50", "6.50", "1.50", SgAgencies.Muis)]
    public void SampleStaffFundsInOctoberAndDecember(string employee, SgFund fund, string october, string octoberMendaki,
        string december, string decemberMendaki, string agency)
    {
        var staff = SgFundTestRates.Staff[employee];

        Assert.Equal(new SgFundAmount(fund, D(october), D(octoberMendaki), agency), Assert.Single(SgFunds.For(Rates, staff.Sg, staff.October)));
        Assert.Equal(new SgFundAmount(fund, D(december), D(decemberMendaki), agency), Assert.Single(SgFunds.For(Rates, staff.Sg, staff.December)));
    }

    [Fact]
    public void SampleOctoberFundsTotal56OfWhich51Point50GoesToCpfBoard()
    {
        List<SgFundAmount> funds = SgFundTestRates.Staff.Values.SelectMany(s => SgFunds.For(Rates, s.Sg, s.October)).ToList();

        Assert.Equal(56.00m, funds.Sum(f => f.Amount));
        Assert.Equal(51.50m, funds.Where(f => f.AgencyId == SgAgencies.Cpf).Sum(f => f.Amount));
        Assert.Equal(4.50m, funds.Where(f => f.AgencyId == SgAgencies.Muis).Sum(f => f.Amount));
    }

    [Fact]
    public void SampleDecemberFundsTotal72WithMbmf48Sinda9Cdac4Point50Ecf4ToCpfBoardAnd6Point50ToMuis()
    {
        List<SgFundAmount> funds = SgFundTestRates.Staff.Values.SelectMany(s => SgFunds.For(Rates, s.Sg, s.December)).ToList();
        decimal ToCpf(SgFund fund) => funds.Where(f => f.Fund == fund && f.AgencyId == SgAgencies.Cpf).Sum(f => f.Amount);

        Assert.Equal(72.00m, funds.Sum(f => f.Amount));
        Assert.Equal(48.00m, ToCpf(SgFund.Mbmf));
        Assert.Equal(9.00m, ToCpf(SgFund.Sinda));
        Assert.Equal(4.50m, ToCpf(SgFund.Cdac));
        Assert.Equal(4.00m, ToCpf(SgFund.Ecf));
        Assert.Equal(6.50m, funds.Where(f => f.AgencyId == SgAgencies.Muis).Sum(f => f.Amount));
    }

    [Theory]
    [InlineData("Farah Rahman", 12, "96.50", "193.50")]
    [InlineData("Tan Wei Ming", 12, "25", "0")]
    [InlineData("Nurul Huda binte Ismail", 12, "51.50", "135.50")]
    [InlineData("Arjun s/o Ramasamy", 12, "64", "0")]
    [InlineData("Chen Mei Ling", 6, "9", "0")]
    [InlineData("Daniel Pereira", 12, "48", "0")]
    [InlineData("Rizal bin Hamzah", 12, "18", "38")]
    public void SampleYearGivesTheIr8aDonationsAndMosqueBuildingFund(string employee, int months, string donations, string mosqueBuildingFund)
    {
        var staff = SgFundTestRates.Staff[employee];
        List<SgFundAmount> year = Enumerable.Repeat(staff.October, months - 1).Append(staff.December)
            .SelectMany(wages => SgFunds.For(Rates, staff.Sg, wages)).ToList();

        decimal mbmf = year.Where(f => f.Fund == SgFund.Mbmf).Sum(f => f.Amount);
        decimal mendaki = year.Sum(f => f.Mendaki);
        decimal raceFunds = year.Where(f => f.Fund != SgFund.Mbmf).Sum(f => f.Amount);

        Assert.Equal(D(donations), mendaki + raceFunds);
        Assert.Equal(D(mosqueBuildingFund), mbmf - mendaki);
    }
}
