using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>One row to type into CPF EZPay Web for a citizen or permanent resident; a second fund of the same person gets a row of its own with no wages or CPF.</summary>
/// <param name="Fund">MBMF, SINDA, CDAC or ECF; null without a fund.</param>
public record SgTypedFiguresRow(string AccountNumber, string Name, decimal Ow, decimal Aw, string? Fund, decimal FundAmount, decimal Cpf);

/// <summary>The figures for typing the month's next submission into CPF EZPay Web, which works out SDL for citizens and permanent residents itself.</summary>
public record SgTypedFigures(IReadOnlyList<SgTypedFiguresRow> Rows, decimal ForeignSdl, decimal CommunityChest);

/// <summary>The same submission as the month's next EZPay file, laid out as EZPay Web asks for it.</summary>
public static class SgEzPayTypedFigures
{
    public static SgTypedFigures For(CompanyData data, DateTime wageMonth)
    {
        SgEzPaySubmission submission = SgEzPayFile.For(data, wageMonth, default);
        var rows = new List<SgTypedFiguresRow>();
        foreach (SgEzPayDetail detail in submission.Details)
        {
            if (detail.Code == "01")
                rows.Add(new SgTypedFiguresRow(detail.AccountNumber, detail.Name, detail.Ow, detail.Aw, null, 0m, detail.Amount));
            else if (rows.Count > 0 && rows[^1].Fund == null)
                rows[^1] = rows[^1] with { Fund = FundName(detail.Code), FundAmount = detail.Amount };
            else
                rows.Add(new SgTypedFiguresRow(detail.AccountNumber, detail.Name, 0m, 0m, FundName(detail.Code), detail.Amount, 0m));
        }

        decimal communityChest = submission.Summaries.Where(s => s.Code == "10").Sum(s => s.Amount);
        return new SgTypedFigures(rows, SgEzPayFile.ForeignSdl(data, wageMonth), communityChest);
    }

    private static string FundName(string paymentCode) => paymentCode switch
    {
        "02" => "MBMF",
        "03" => "SINDA",
        "04" => "CDAC",
        "05" => "ECF",
        _ => paymentCode,
    };
}
