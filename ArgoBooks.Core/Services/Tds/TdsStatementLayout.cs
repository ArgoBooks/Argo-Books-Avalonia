using System.Globalization;
using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Tds;

/// <summary>What Protean's file format for one form fixes: its file type, its form number, and the remark letters its deductee records take.</summary>
/// <param name="Form">The form.</param>
/// <param name="FileType">The file header's file type: SL1 for salaries, NS1 for other payments, TC1 for tax collected.</param>
/// <param name="Remarks">Every letter Annexure 6 of the form's format allows.</param>
/// <param name="NilChallanRemarks">The letters a deductee on a nil challan may carry, from the format's general notes.</param>
public sealed record TdsStatementLayout(TdsForm Form, string FileType, string Remarks, string NilChallanRemarks)
{
    /// <summary>The first tax year the layouts apply to; earlier years use Protean's older 24Q, 26Q and 27EQ formats.</summary>
    public const int FirstTaxYear = 2026;

    /// <summary>The version of Protean's File Validation Utility that checks these files.</summary>
    public const string FvuVersion = "1.2";

    public const int FileHeaderFields = 18;
    public const int BatchHeaderFields = 72;
    public const int ChallanFields = 30;
    public const int DeducteeFields = 45;

    /// <summary>The layout of Forms 138 Q1 to Q3, 140 and 143, version 1.2 of 22 July 2026.</summary>
    private static readonly TdsStatementLayout[] Layouts =
    [
        new(TdsForm.Form138, "SL1", "AC", "AB"),
        new(TdsForm.Form140, "NS1", "ABCDENOPQSTYZ", "ABDENOPQSTYZ"),
        new(TdsForm.Form143, "TC1", "ABCFKYZ", "ABFKYZ"),
    ];

    public string FormNumber => ((int)Form).ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether the deductee record reports the rate the tax was taken at.</summary>
    public bool HasRate => Form != TdsForm.Form138;

    /// <summary>The layout of the form's statement for the quarter, or null while Protean hasn't published one.</summary>
    public static TdsStatementLayout? Find(TdsForm form, TdsQuarter quarter)
    {
        // Protean hasn't published Form 138's January to March layout, which adds each employee's salary details for the year.
        if (form == TdsForm.Form138 && quarter == TdsQuarter.Q4)
        {
            return null;
        }

        return Layouts.FirstOrDefault(l => l.Form == form);
    }
}

/// <summary>The quarters of the Indian tax year, which starts on 1 April.</summary>
public static class TdsQuarters
{
    public static DateOnly Start(int taxYear, TdsQuarter quarter) =>
        new DateOnly(taxYear, 4, 1).AddMonths(3 * ((int)quarter - 1));

    public static DateOnly End(int taxYear, TdsQuarter quarter) => Start(taxYear, quarter).AddMonths(3).AddDays(-1);

    /// <summary>The tax year, as the calendar year it starts in, and the quarter a date falls in.</summary>
    public static (int TaxYear, TdsQuarter Quarter) Of(DateOnly date)
    {
        var taxYear = date.Month >= 4 ? date.Year : date.Year - 1;
        var monthsIn = (date.Year - taxYear) * 12 + date.Month - 4;
        return (taxYear, (TdsQuarter)(monthsIn / 3 + 1));
    }
}

/// <summary>The state codes of Annexure 1 of Protean's file formats, which number the states alphabetically and differ from the GST codes.</summary>
public static class TdsStateCodes
{
    private static readonly Dictionary<string, string> ByIsoCode = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AN"] = "01", ["AP"] = "02", ["AR"] = "03", ["AS"] = "04", ["BR"] = "05", ["CH"] = "06", ["DH"] = "07",
        ["DL"] = "09", ["GA"] = "10", ["GJ"] = "11", ["HR"] = "12", ["HP"] = "13", ["JK"] = "14", ["KA"] = "15",
        ["KL"] = "16", ["LD"] = "17", ["MP"] = "18", ["MH"] = "19", ["MN"] = "20", ["ML"] = "21", ["MZ"] = "22",
        ["NL"] = "23", ["OD"] = "24", ["PY"] = "25", ["PB"] = "26", ["RJ"] = "27", ["SK"] = "28", ["TN"] = "29",
        ["TR"] = "30", ["UP"] = "31", ["WB"] = "32", ["CG"] = "33", ["UK"] = "34", ["JH"] = "35", ["TS"] = "36",
        ["LA"] = "37",
    };

    /// <summary>The code of the state a region names, as an ISO code such as "MH" or a name such as "Maharashtra", or null.</summary>
    public static string? ForRegion(string? region)
    {
        var iso = RegionCodes.Known("IN", region);
        return iso == null ? null : ByIsoCode.GetValueOrDefault(iso);
    }

    public static bool IsValid(string? code) => code != null && ByIsoCode.ContainsValue(code);
}
