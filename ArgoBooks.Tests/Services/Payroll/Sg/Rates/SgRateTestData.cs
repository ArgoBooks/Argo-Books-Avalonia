using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Sg.Rates;

/// <summary>Small Singapore editions built in code, so the loader and updater are tested without the editions built into the app.</summary>
internal static class SgRateTestData
{
    /// <summary>A calendar-year edition with CPF Table 1 for that year and the funds asked for.</summary>
    public static SgPayrollRateTable Table(string id = "SG-2026", int revision = 1, params SgFund[] funds)
    {
        int year = int.Parse(id["SG-".Length..], CultureInfo.InvariantCulture);
        return new SgPayrollRateTable
        {
            EditionId = id,
            Revision = revision,
            FormatVersion = SgPayrollRateTable.CurrentFormatVersion,
            EffectiveFrom = new DateTime(year, 1, 1),
            EffectiveTo = new DateTime(year, 12, 31),
            Cpf = new SgCpfRates
            {
                OwCeiling = 8_000m,
                AnnualCeiling = 102_000m,
                NoCpfUpTo = 50m,
                EmployeeShareFrom = 500m,
                FullRateFrom = 750m,
                Tables = [Table1(year)],
                LateInterestMonthlyPercent = 1.5m,
                LateInterestMinimum = 5m,
                DueDayOfNextMonth = 14,
            },
            Funds = new SgFundRates { MinimumWages = 50m, Tables = funds.Select(Fund).ToList() },
        };
    }

    /// <summary>Table 1 as CPF publishes it; only the bands above 55 to 65 change in 2027.</summary>
    public static SgCpfTable Table1(int year) => new()
    {
        Id = "1",
        Name = "Citizens and permanent residents from the third year",
        Bands =
        [
            Band("55 and below", 0, 17m, 20m),
            year >= 2027 ? Band("Above 55 to 60", 55, 16.5m, 19m) : Band("Above 55 to 60", 55, 16m, 18m),
            year >= 2027 ? Band("Above 60 to 65", 60, 13m, 13m) : Band("Above 60 to 65", 60, 12.5m, 12.5m),
            Band("Above 65 to 70", 65, 9m, 7.5m),
            Band("Above 70", 70, 7.5m, 5m),
        ],
    };

    /// <summary>A band whose phase-in factor is three times the employee rate, as in every table CPF publishes.</summary>
    public static SgCpfBand Band(string label, int ageAbove, decimal employer, decimal employee) => new()
    {
        Label = label,
        AgeAbove = ageAbove,
        Employer = employer,
        Employee = employee,
        PhaseIn = 3m * employee / 100m,
    };

    /// <summary>A fund's table with two bands, MBMF with its two parts.</summary>
    public static SgFundTable Fund(SgFund fund) => fund switch
    {
        SgFund.Mbmf => new SgFundTable
        {
            Fund = fund,
            Name = "MBMF",
            PaymentCode = "02",
            Bands =
            [
                new SgFundBand { UpTo = 1_000m, Amount = 5m, MosqueAndEducation = 3.50m, Mendaki = 1.50m },
                new SgFundBand { Amount = 7.50m, MosqueAndEducation = 5.25m, Mendaki = 2.25m },
            ],
        },
        _ => new SgFundTable
        {
            Fund = fund,
            Name = fund.ToString().ToUpperInvariant(),
            PaymentCode = fund switch { SgFund.Sinda => "03", SgFund.Cdac => "04", SgFund.Ecf => "05", _ => "10" },
            Bands = [new SgFundBand { UpTo = 2_000m, Amount = 0.50m }, new SgFundBand { Amount = 1m }],
        },
    };

    /// <summary>Stands in for the Singapore validator: the dates in order and every CPF table with bands.</summary>
    public static List<string> Validate(SgPayrollRateTable table)
    {
        var problems = new List<string>();
        if (table.EffectiveTo < table.EffectiveFrom)
        {
            problems.Add("effectiveTo is before effectiveFrom.");
        }

        problems.AddRange(table.Cpf.Tables.Where(t => t.Bands.Count == 0).Select(t => $"CPF table {t.Id} has no bands."));
        return problems;
    }

    /// <summary>Stands in for the validator's rule that a revision keeps every CPF table and fund.</summary>
    public static List<string> Dropped(SgPayrollRateTable held, SgPayrollRateTable table) =>
        held.Cpf.Tables.Where(h => table.Cpf.Tables.All(t => t.Id != h.Id)).Select(h => "cpf:" + h.Id)
            .Concat(held.Funds.Tables.Where(h => table.Funds.Tables.All(t => t.Fund != h.Fund)).Select(h => "fund:" + h.Fund))
            .ToList();

    public static SgPayrollRateService Service(string cachePath, Func<SgPayrollRateTable, List<string>>? validate, params SgPayrollRateTable[] embedded) =>
        new(new UsCachePlatformService(cachePath), Embedded(embedded), validate ?? Validate, Dropped);

    public static byte[] Bytes(SgPayrollRateTable table) => SgRateFile.Write(table);

    public static Func<IEnumerable<(string Name, Func<Stream?> Open)>> Embedded(params SgPayrollRateTable[] tables) =>
        () => tables.Select(t => (SgPayrollRateService.EmbeddedPrefix + t.EditionId["SG-".Length..] + ".json.gz", (Func<Stream?>)(() => new MemoryStream(Bytes(t)))));
}
