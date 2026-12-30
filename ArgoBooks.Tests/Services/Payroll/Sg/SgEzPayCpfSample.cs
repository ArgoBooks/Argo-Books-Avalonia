using ArgoBooks.Core.Services.Payroll.Sg;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The sample submission in CPF Board's EZPay FTP specification effective 15 December 2026: four employees, December 2026, advice code 04.</summary>
internal static class SgEzPayCpfSample
{
    public static SgEzPaySubmission Submission() => new(
        "234567891A", "PTE", "01", "04", new DateTime(2026, 12, 1), new DateTime(2026, 12, 29, 18, 33, 15),
        [
            new SgEzPaySummary("01", 5_180m, 0),
            new SgEzPaySummary("02", 19.50m, 1),
            new SgEzPaySummary("03", 7m, 1),
            new SgEzPaySummary("04", 1m, 1),
            new SgEzPaySummary("05", 9m, 1),
            new SgEzPaySummary("10", 0m, 0),
            new SgEzPaySummary("11", 12m, 0),
        ],
        [
            new SgEzPayDetail("01", "S1122334A", 1_110m, 3_000m, 0m, 'L', "MICKEY TAN AH TAN"),
            new SgEzPayDetail("04", "S1122334A", 1m, 0m, 0m, null, "MICKEY TAN AH TAN"),
            new SgEzPayDetail("01", "S2122334B", 1_110m, 3_000m, 0m, 'N', "JACKIE JACK"),
            new SgEzPayDetail("05", "S2122334B", 9m, 0m, 0m, null, "JACKIE JACK"),
            new SgEzPayDetail("01", "S3122334C", 1_480m, 4_000m, 0m, 'E', "RAVIDAVI SINGH S/O RAVIDAVI SINGH"),
            new SgEzPayDetail("03", "S3122334C", 7m, 0m, 0m, null, "RAVIDAVI SINGH S/O RAVIDAVI SINGH"),
            new SgEzPayDetail("01", "S4122334D", 1_480m, 4_000m, 0m, 'O', "MUHAMMED ALI BIN MUHAMMED ALI"),
            new SgEzPayDetail("02", "S4122334D", 19.50m, 0m, 0m, null, "MUHAMMED ALI BIN MUHAMMED ALI"),
        ]);

    /// <summary>The file's records exactly as CPF prints them, before each is padded to 150 characters; CPF's trailer amount leaves out the SDL line.</summary>
    public static readonly string[] Printed =
    [
        "F 234567891APTE01 0420261229183315FTP.DTL",
        "F0234567891APTE01 04202612010000005180000000000",
        "F0234567891APTE01 04202612020000000019500000001",
        "F0234567891APTE01 04202612030000000007000000001",
        "F0234567891APTE01 04202612040000000001000000001",
        "F0234567891APTE01 04202612050000000009000000001",
        "F0234567891APTE01 04202612100000000000000000000",
        "F0234567891APTE01 04202612110000000012000000000",
        "F1234567891APTE01 0420261201S1122334A00000011100000003000000000000000LMICKEY TAN AH TAN",
        "F1234567891APTE01 0420261204S1122334A00000000010000000000000000000000 MICKEY TAN AH TAN",
        "F1234567891APTE01 0420261201S2122334B00000011100000003000000000000000NJACKIE JACK",
        "F1234567891APTE01 0420261205S2122334B00000000090000000000000000000000 JACKIE JACK",
        "F1234567891APTE01 0420261201S3122334C00000014800000004000000000000000ERAVIDAVI SINGH S/O RAVIDAVI SINGH",
        "F1234567891APTE01 0420261203S3122334C00000000070000000000000000000000 RAVIDAVI SINGH S/O RAVIDAVI SINGH",
        "F1234567891APTE01 0420261201S4122334D00000014800000004000000000000000OMUHAMMED ALI BIN MUHAMMED ALI",
        "F1234567891APTE01 0420261202S4122334D00000000195000000000000000000000 MUHAMMED ALI BIN MUHAMMED ALI",
        "F9234567891APTE01 040000017000000000521650",
    ];

    /// <summary>The trailer with SDL counted in the amount, as the specification's text says: 5,216.50 plus 12.00.</summary>
    public const string TrailerWithSdl = "F9234567891APTE01 040000017000000000522850";
}
