using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The self-help group fund tables and the SDL rates as CPF Board publishes them (sg-cpf.md sections 8 and 9), built in code so the tests don't lean on the built editions.</summary>
internal static class SgFundTestRates
{
    public static SgFundRates Funds() => new()
    {
        MinimumWages = 50m,
        Tables =
        [
            Table(SgFund.Cdac, "CDAC", "04", (2_000m, 0.50m), (3_500m, 1.00m), (5_000m, 1.50m), (7_500m, 2.00m), (null, 3.00m)),
            Table(SgFund.Ecf, "ECF", "05", (1_000m, 2.00m), (1_500m, 4.00m), (2_500m, 6.00m), (4_000m, 9.00m), (7_000m, 12.00m), (10_000m, 16.00m), (null, 20.00m)),
            new SgFundTable
            {
                Fund = SgFund.Mbmf,
                Name = "MBMF",
                PaymentCode = "02",
                Bands =
                [
                    Mbmf(1_000m, 3.00m, 1.75m, 1.25m),
                    Mbmf(2_000m, 4.50m, 3.00m, 1.50m),
                    Mbmf(3_000m, 6.50m, 5.00m, 1.50m),
                    Mbmf(4_000m, 15.00m, 11.00m, 4.00m),
                    Mbmf(6_000m, 19.50m, 13.50m, 6.00m),
                    Mbmf(8_000m, 22.00m, 14.50m, 7.50m),
                    Mbmf(10_000m, 24.00m, 16.00m, 8.00m),
                    Mbmf(null, 26.00m, 17.50m, 8.50m),
                ],
            },
            Table(SgFund.Sinda, "SINDA", "03", (1_000m, 1.00m), (1_500m, 3.00m), (2_500m, 5.00m), (4_500m, 7.00m), (7_500m, 9.00m), (10_000m, 12.00m), (15_000m, 18.00m), (null, 30.00m)),
        ],
    };

    public static SgSdlRates Sdl() => new()
    {
        RatePercent = 0.25m,
        WageCap = 4_500m,
        Minimum = 2m,
        Maximum = 11.25m,
        PayNowUen = "T16GB0003CSDF",
    };

    /// <summary>The sample company's staff of design 3.1 with their total wages for October 2026 (3.2) and December 2026 (3.3), keyed by name.</summary>
    public static IReadOnlyDictionary<string, (SgEmployee Sg, decimal October, decimal December)> Staff { get; } = new Dictionary<string, (SgEmployee, decimal, decimal)>
    {
        ["Farah Rahman"] = (Person("S7812345A", SgCitizenship.Citizen, SgRace.Malay, muslim: true), 9_000m, 18_000m),
        ["Tan Wei Ming"] = (Person("S8023456B", SgCitizenship.Citizen, SgRace.Chinese), 5_200m, 10_400m),
        ["Nurul Huda binte Ismail"] = (Person("S8834567C", SgCitizenship.Citizen, SgRace.Malay, muslim: true), 3_350m, 6_550m),
        ["Arjun s/o Ramasamy"] = (Person("S6612345F", SgCitizenship.Citizen, SgRace.Indian), 2_400m, 4_988.90m),
        ["Chen Mei Ling"] = (Person("T0512345Z", SgCitizenship.PermanentResident, SgRace.Chinese), 4_000m, 4_000m),
        ["Daniel Pereira"] = (Person("T0412345F", SgCitizenship.Citizen, SgRace.Eurasian), 1_200m, 1_200m),
        ["Rizal bin Hamzah"] = (Person("G5123456T", SgCitizenship.Foreigner, SgRace.Malay, muslim: true, pass: SgPass.WorkPermit), 1_800m, 2_221.66m),
    };

    public static SgEmployee Person(string id, SgCitizenship citizenship, SgRace race, bool muslim = false, SgPass pass = SgPass.None) => new()
    {
        IdNumber = id,
        IdType = id[0] is 'S' or 'T' ? SgIdType.Nric : SgIdType.Fin,
        Citizenship = citizenship,
        Race = race,
        Muslim = muslim,
        Pass = pass,
    };

    private static SgFundTable Table(SgFund fund, string name, string paymentCode, params (decimal? UpTo, decimal Amount)[] bands) => new()
    {
        Fund = fund,
        Name = name,
        PaymentCode = paymentCode,
        Bands = bands.Select(b => new SgFundBand { UpTo = b.UpTo, Amount = b.Amount }).ToList(),
    };

    private static SgFundBand Mbmf(decimal? upTo, decimal amount, decimal mosqueAndEducation, decimal mendaki) => new()
    {
        UpTo = upTo,
        Amount = amount,
        MosqueAndEducation = mosqueAndEducation,
        Mendaki = mendaki,
    };
}
