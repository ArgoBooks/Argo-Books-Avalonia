using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Tests.Services.Payroll.India.Rates;

internal static class IndiaRateTestData
{
    public static IndiaPayrollRateTable Table(string id = "IN-2098-99", int revision = 1, params string[] states)
    {
        int start = int.Parse(id[3..7]);
        var table = new IndiaPayrollRateTable
        {
            EditionId = id,
            Revision = revision,
            FormatVersion = IndiaPayrollRateTable.CurrentFormatVersion,
            EffectiveFrom = new DateTime(start, 4, 1),
            EffectiveTo = new DateTime(start + 1, 3, 31),
            IncomeTax = IndiaTaxTestData.IncomeTax(),
        };
        foreach (string state in states)
        {
            table.States[state] = [new IndiaStateRates { State = state }];
        }

        return table;
    }

    public static byte[] Bytes(IndiaPayrollRateTable table) => IndiaRateFile.Write(table);

    public static Func<IEnumerable<(string Name, Func<Stream?> Open)>> Embedded(params IndiaPayrollRateTable[] tables) =>
        () => tables.Select(t => (IndiaPayrollRateService.ResourcePrefix + t.EditionId + ".json.gz", (Func<Stream?>)(() => new MemoryStream(Bytes(t)))));
}
