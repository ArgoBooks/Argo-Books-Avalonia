using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Rates;

/// <summary>Irish editions built in code for the loader and updater tests, so they run without the edition built into the app.</summary>
internal static class IeRateTestData
{
    /// <summary>The 2027 test edition moved to the year in the id, with the PRSI frequencies asked for, or all four.</summary>
    public static IePayrollRateTable Table(string id = "IE-2027", int revision = 1, params IeRateFrequency[] frequencies)
    {
        int year = int.Parse(id["IE-".Length..], CultureInfo.InvariantCulture);
        IePayrollRateTable table = IeTestRates.Edition2027();
        table.EditionId = id;
        table.Revision = revision;
        table.EffectiveFrom = new DateTime(year, 1, 1);
        table.EffectiveTo = new DateTime(year, 12, 31);
        if (frequencies.Length > 0)
        {
            table.Prsi.Frequencies.RemoveAll(f => !frequencies.Contains(f.Frequency));
        }

        return table;
    }

    /// <summary>Stands in for the Irish validator: the dates in order and every PRSI frequency with Class A bands.</summary>
    public static List<string> Validate(IePayrollRateTable table)
    {
        var problems = new List<string>();
        if (table.EffectiveTo < table.EffectiveFrom)
        {
            problems.Add("effectiveTo is before effectiveFrom.");
        }

        problems.AddRange(table.Prsi.Frequencies.Where(f => f.ClassA.Count == 0).Select(f => $"PRSI {f.Frequency} has no Class A bands."));
        return problems;
    }

    /// <summary>Stands in for the validator's rule that a revision keeps every PRSI frequency.</summary>
    public static List<string> Dropped(IePayrollRateTable held, IePayrollRateTable table) =>
        held.Prsi.Frequencies.Where(h => table.Prsi.For(h.Frequency) == null).Select(h => "prsi:" + h.Frequency).ToList();

    public static IePayrollRateService Service(string cachePath, Func<IePayrollRateTable, List<string>>? validate, params IePayrollRateTable[] embedded) =>
        new(new UsCachePlatformService(cachePath), Embedded(embedded), validate ?? Validate, Dropped);

    public static byte[] Bytes(IePayrollRateTable table) => IeRateFile.Write(table);

    public static Func<IEnumerable<(string Name, Func<Stream?> Open)>> Embedded(params IePayrollRateTable[] tables) =>
        () => tables.Select(t => (IePayrollRateService.EmbeddedPrefix + t.EditionId["IE-".Length..] + ".json.gz", (Func<Stream?>)(() => new MemoryStream(Bytes(t)))));
}
