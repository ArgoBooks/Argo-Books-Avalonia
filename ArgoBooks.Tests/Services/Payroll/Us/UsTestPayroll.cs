using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>US payroll on the engine end to end: the repo's federal figures, made-up states the fakes charge a flat rate on, and made-up local areas.</summary>
internal static class UsTestPayroll
{
    /// <summary>The fake states' flat income tax rates; Texas has no income tax.</summary>
    public const decimal CaliforniaRate = 0.04m;
    public const decimal OhioRate = 0.03m;
    public const decimal PennsylvaniaRate = 0.03m;

    /// <summary>The fake local classes' flat rate on every area they are given.</summary>
    public const decimal PennsylvaniaLocalRate = 0.0375m;
    public const decimal OhioLocalRate = 0.025m;

    public static readonly DateTime AreasDate = new(2026, 8, 14);

    /// <summary>A rate service holding only these editions, whose cache folder never exists.</summary>
    public static UsPayrollRateService Rates(params UsPayrollRateTable[] editions) =>
        new(new UsCachePlatformService(Path.Combine(Path.GetTempPath(), "argo-us-none-" + Guid.NewGuid().ToString("N"))),
            UsRateTestData.Embedded(editions));

    /// <summary>July 2026 to December 2027: the 2026-07 and 2027-01 editions, and a 2027-07 copy of 2027-01's figures.</summary>
    public static UsPayrollRateService Rates() => Rates(Edition("2026-07"), Edition("2027-01"), Edition("2027-07"));

    public static UsPayrollEngine Engine() => new(
        new FakeStates(
            new FakeStateWithholding("CA", CaliforniaRate),
            new FakeStateWithholding("OH", OhioRate),
            new FakeStateWithholding("PA", PennsylvaniaRate)),
        new FakeLocals(new FakeLocalTax("PA", PennsylvaniaLocalRate), new FakeLocalTax("OH", OhioLocalRate)));

    public static UsPayrollService Service(UsPayrollRateService? rates = null) => new(Engine(), rates ?? Rates());

    public static EditionLocalAreas Areas() => new(Rates(Edition("2026-07")), AreasDate);

    /// <summary>A half-year edition over its year's federal figures, with the states given (California, Ohio, Pennsylvania and Texas by default) and the test areas.</summary>
    public static UsPayrollRateTable Edition(string fileId, params UsStateRates[] states)
    {
        int year = int.Parse(fileId[..4]);
        bool firstHalf = fileId.EndsWith("-01", StringComparison.Ordinal);
        UsPayrollRateTable source = UsTestEditions.Load(year switch
        {
            2026 => "2026-07",
            2027 => "2027-01",
            _ => throw new ArgumentOutOfRangeException(nameof(fileId), "The repo has federal figures for 2026 and 2027 only."),
        });

        var table = new UsPayrollRateTable
        {
            EditionId = "US-" + fileId,

            // The highest revision, so a real edition fetched from the server in the background never replaces the test's.
            Revision = int.MaxValue,
            EffectiveFrom = new DateTime(year, firstHalf ? 1 : 7, 1),
            EffectiveTo = firstHalf ? new DateTime(year, 6, 30) : new DateTime(year, 12, 31),
            Federal = source.Federal,
            Deductions = source.Deductions,
        };

        UsStateRates[] chosen = states.Length > 0
            ? states
            : [UsEngineTestData.State("CA"), UsEngineTestData.State("OH"), UsEngineTestData.State("PA"), UsEngineTestData.State("TX", hasIncomeTax: false)];
        foreach (UsStateRates state in chosen)
        {
            table.States[state.State] = [state];
        }

        AddAreas(table);
        return table;
    }

    private static void AddAreas(UsPayrollRateTable table)
    {
        void Area(string id, string state, string name, decimal resident, decimal nonresident, string collectorId, params string[] zips)
        {
            table.LocalAreas.Add(new UsLocalAreaRates
            {
                Id = id,
                State = state,
                Name = name,
                ResidentRate = resident,
                NonresidentRate = nonresident,
                CollectorId = collectorId,
            });
            foreach (string zip in zips)
            {
                if (!table.Zips.TryGetValue(zip, out List<string>? ids))
                {
                    ids = [];
                    table.Zips[zip] = ids;
                }

                ids.Add(id);
            }
        }

        table.Collectors.Add(new UsCollector { Id = "PA-PHILA", Name = "Philadelphia Department of Revenue" });
        table.Collectors.Add(new UsCollector { Id = "OH-COLUMBUS", Name = "Columbus Income Tax Division" });
        table.Collectors.Add(new UsCollector { Id = "OH-RITA", Name = "Regional Income Tax Agency" });
        table.Collectors.Add(new UsCollector { Id = "OH-SD", Name = "Ohio Department of Taxation" });

        Area("PA-510101", "PA", "Philadelphia", 0.0375m, 0.0344m, "PA-PHILA", "19103", "19104");
        Area("OH-18000", "OH", "Columbus", 0.025m, 0.025m, "OH-COLUMBUS", "43215", "43017");
        Area("OH-22694", "OH", "Dublin", 0.02m, 0.02m, "OH-RITA", "43017");
        Area("OH-SD-2502", "OH", "Dublin City SD", 0.0075m, 0m, "OH-SD", "43017");
        table.Census["place:4260000"] = ["PA-510101"];
        table.Census["place:3918000"] = ["OH-18000"];
        table.ZipMajority["19103"] = ["PA-510101"];
        table.ZipMajority["19104"] = ["PA-510101"];
        table.ZipMajority["43215"] = ["OH-18000"];
        table.ZipMajority["43017"] = ["OH-22694", "OH-SD-2502"];
    }
}

/// <summary>The test engine, except that it refuses any bonus, the way a state's rules can refuse amounts the app can't work out yet.</summary>
internal sealed class BonusRefusingCalculator : IUsPayrollCalculator
{
    public const string Reason = "Pennsylvania can't work out bonuses yet.";

    private readonly UsPayrollEngine _engine = UsTestPayroll.Engine();

    public UsPayResult Calculate(UsPayInput input) =>
        input.Amounts.Bonus > 0m ? throw new UsPayrollNotSupportedException(Reason) : _engine.Calculate(input);
}
