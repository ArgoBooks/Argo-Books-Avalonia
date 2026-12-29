using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>Whether a company deducts TDS from what it pays suppliers, and the rate each kind of payment takes.</summary>
public static class IndiaTds
{
    /// <summary>An individual's or HUF's business turnover last year above which it deducts TDS from suppliers.</summary>
    public const decimal BusinessTurnoverLine = 1_00_00_000m;

    /// <summary>The same line for a profession's receipts.</summary>
    public const decimal ProfessionTurnoverLine = 50_00_000m;

    /// <summary>The rate when the supplier hasn't given a PAN.</summary>
    public const decimal NoPanRate = 20m;

    /// <summary>The rates come from the design's research notes and haven't been read on the Income-tax Act 2025's own schedule yet.</summary>
    public const bool IsCheckedAtSource = false;

    /// <summary>Whether the company deducts TDS from supplier payments: a firm or company always, an individual or HUF only above last year's turnover line.</summary>
    public static bool MustDeduct(CompanyInfo company)
    {
        if (company.BusinessType is not (null or CompanyInfo.SoleProprietorship or CompanyInfo.HinduUndividedFamily))
            return true;
        var line = company.India?.IsProfession == true ? ProfessionTurnoverLine : BusinessTurnoverLine;
        return (company.India?.TurnoverLastYear ?? 0) > line;
    }

    /// <summary>The rate in percent for a payment to a supplier with a PAN. Contract work is 1% for a person or HUF and 2% for anyone else.</summary>
    public static decimal RateFor(TdsPayment payment, string? pan) => payment switch
    {
        TdsPayment.ContractWork => IsPersonOrHuf(pan) ? 1m : 2m,
        TdsPayment.ProfessionalFees => 10m,
        TdsPayment.TechnicalServices => 2m,
        TdsPayment.Commission => 2m,
        TdsPayment.RentOfProperty => 10m,
        TdsPayment.RentOfMachinery => 2m,
        _ => 0.1m
    };

    /// <summary>Whether the PAN belongs to a person or a Hindu undivided family, from its fourth character.</summary>
    public static bool IsPersonOrHuf(string? pan) => IndianIds.PanHolder(pan) is "Individual" or "HUF";
}
