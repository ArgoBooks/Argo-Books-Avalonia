using System.Globalization;
using System.Text;

namespace ArgoBooks.EsScreens;

/// <summary>The shop's December 2026 statement as its bank would let it be downloaded: a Norma 43 file of fixed 80-character records.</summary>
internal static class Norma43Sample
{
    private const string Entity = "2100";
    private const string Office = "0418";
    private const string Account = "0200051332";

    private static readonly (int Day, bool Out, decimal Amount, string Common, string Own, string Reference, string Concept)[] Movements =
    [
        (1, true, 1836.00m, "03", "017", "RC2026120001", "RECIBO ALQUILER LOCAL DICIEMBRE"),
        (2, false, 1108.80m, "12", "069", "TPV0000481736", "ABONO TPV COMERCIO 48173602"),
        (2, false, 352.00m, "02", "099", "F2026-0022", "TRANSF LA TOSTADA DE LAVAPIES SL"),
        (3, false, 1353.00m, "02", "099", "F2026-0021", "TRANSF CAFE BOTANICO SL F2026-0021"),
        (5, false, 1509.20m, "12", "069", "TPV0000481736", "ABONO TPV COMERCIO 48173602"),
        (9, false, 1699.50m, "12", "069", "TPV0000481736", "ABONO TPV COMERCIO 48173602"),
        (15, true, 375.10m, "03", "017", "ECC122688413", "RECIBO ELECTRICA CENTRO SA"),
        (16, false, 2003.10m, "12", "069", "TPV0000481736", "ABONO TPV COMERCIO 48173602"),
        (19, false, 2316.60m, "12", "069", "TPV0000481736", "ABONO TPV COMERCIO 48173602"),
        (22, true, 954.00m, "04", "012", "NC2026-31", "TRANSF NEREA CAMPOS VILLALBA"),
        (23, false, 2061.40m, "12", "069", "TPV0000481736", "ABONO TPV COMERCIO 48173602"),
        (28, true, 265.00m, "04", "012", "AMC2026012", "TRANSF ALVARO MEDINA CUESTA GESTORIA"),
        (30, false, 1032.90m, "12", "069", "TPV0000481736", "ABONO TPV COMERCIO 48173602"),
        (31, true, 18.15m, "17", "053", "COM1226", "COMISION MANTENIMIENTO CUENTA"),
    ];

    public const decimal Opening = 14820.37m;

    /// <summary>Writes the file and returns its path.</summary>
    public static string Write(string folder)
    {
        Directory.CreateDirectory(folder);
        var records = new List<string>
        {
            Pad($"11{Entity}{Office}{Account}261201261231{Sign(Opening)}{Money(Opening)}9783{"TOSTADORES DEL RASTRO SL",-26}")
        };
        foreach (var m in Movements)
        {
            var date = new DateTime(2026, 12, m.Day).ToString("yyMMdd", CultureInfo.InvariantCulture);
            var reference = m.Reference.Length > 12 ? m.Reference[..12] : m.Reference;
            records.Add(Pad($"22    {Office}{date}{date}{m.Common}{m.Own}{(m.Out ? '1' : '2')}{Money(m.Amount)}{"0000000000"}{reference,-12}{"",-16}"));
            var concept = m.Concept.Length > 38 ? m.Concept[..38] : m.Concept;
            var rest = m.Concept.Length > 38 ? m.Concept[38..] : "";
            records.Add(Pad($"2301{concept,-38}{rest,-38}"));
        }
        var debits = Movements.Where(m => m.Out).ToList();
        var credits = Movements.Where(m => !m.Out).ToList();
        var closing = Opening + credits.Sum(m => m.Amount) - debits.Sum(m => m.Amount);
        records.Add(Pad($"33{Entity}{Office}{Account}{debits.Count:00000}{Money(debits.Sum(m => m.Amount))}{credits.Count:00000}{Money(credits.Sum(m => m.Amount))}{Sign(closing)}{Money(closing)}978"));
        records.Add(Pad($"88{new string('9', 18)}{records.Count:000000}"));

        var path = Path.Combine(folder, "Movimientos 2100 0418 diciembre 2026.n43");
        File.WriteAllText(path, string.Join("\r\n", records) + "\r\n", CodePagesEncodingProvider.Instance.GetEncoding(850)!);
        return path;
    }

    private static string Pad(string record) => record.Length > 80 ? throw new InvalidOperationException($"A Norma 43 record runs past 80 characters: {record}") : record.PadRight(80);

    private static char Sign(decimal balance) => balance < 0 ? '1' : '2';

    private static string Money(decimal amount) => ((long)Math.Round(Math.Abs(amount) * 100m)).ToString("D14", CultureInfo.InvariantCulture);
}
