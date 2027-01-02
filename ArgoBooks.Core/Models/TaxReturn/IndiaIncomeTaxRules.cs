using System.Globalization;

namespace ArgoBooks.Core.Models.TaxReturn;

/// <summary>
/// The rules and form lines of an Indian sole proprietor's income tax, delivered as data so a Budget change or a renumbered form is a file upload rather than an app release.
/// </summary>
public sealed class IndiaIncomeTaxRules
{
    /// <summary>Raised by one with every change, so the app only replaces its copy with a newer one.</summary>
    [JsonPropertyName("revision")]
    public int Revision { get; set; }

    [JsonPropertyName("reviewedOn")]
    public string? ReviewedOn { get; set; }

    [JsonPropertyName("years")]
    public List<IndiaTaxYearRules> Years { get; set; } = [];

    [JsonPropertyName("forms")]
    public List<IndiaTaxFormLines> Forms { get; set; } = [];

    [JsonPropertyName("sources")]
    public List<string> Sources { get; set; } = [];

    /// <summary>The rules of the tax year holding the date, or null when the file has none for it.</summary>
    public IndiaTaxYearRules? YearOf(DateTime date) => Years.FirstOrDefault(y => y.From <= date.Date && date.Date <= y.To);

    /// <summary>The lines of a form as printed in the given form year, or null when the file has none.</summary>
    public IndiaTaxFormLines? FormLines(string form, string formYear) =>
        Forms.FirstOrDefault(f => f.Form == form && f.FormYear == formYear);
}

/// <summary>One tax year, 1 April to 31 March: its presumptive scheme, audit limits, return due dates, tax rates and advance tax.</summary>
public sealed class IndiaTaxYearRules
{
    /// <summary>The year as Indian forms write it, such as 2026-27.</summary>
    [JsonPropertyName("taxYear")]
    public string TaxYear { get; set; } = string.Empty;

    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    /// <summary>The year of the forms whose line numbers the summary shows, which lags the tax year until the new forms are out.</summary>
    [JsonPropertyName("formYear")]
    public string FormYear { get; set; } = string.Empty;

    /// <summary>The year of the Income-tax Act the tax year falls under: 1961, or 2025 from tax year 2026-27, whose sections have new numbers.</summary>
    [JsonPropertyName("act")]
    public int Act { get; set; }

    [JsonPropertyName("presumptive")]
    public IndiaPresumptiveRules Presumptive { get; set; } = new();

    [JsonPropertyName("audit")]
    public IndiaAuditRules Audit { get; set; } = new();

    /// <summary>The return's due date without an audit and with one, as MM-dd in the year after the tax year; null where the date has passed out of use.</summary>
    [JsonPropertyName("returnDue")]
    public IndiaReturnDue? ReturnDue { get; set; }

    [JsonPropertyName("newRegime")]
    public IndiaRegimeRates NewRegime { get; set; } = new();

    [JsonPropertyName("oldRegime")]
    public IndiaRegimeRates OldRegime { get; set; } = new();

    [JsonPropertyName("cessPercent")]
    public decimal CessPercent { get; set; }

    /// <summary>Income and tax are rounded to the nearest multiple of this many rupees.</summary>
    [JsonPropertyName("roundTo")]
    public decimal RoundTo { get; set; } = 10m;

    [JsonPropertyName("advanceTax")]
    public IndiaAdvanceTaxRules AdvanceTax { get; set; } = new();

    /// <summary>The challan and the e-filing portal's choices for paying advance tax for this year.</summary>
    [JsonPropertyName("challan")]
    public string Challan { get; set; } = string.Empty;

    /// <summary>The figures not yet checked on an official page, by name, so the screen can say to confirm them.</summary>
    [JsonPropertyName("unconfirmed")]
    public List<string> Unconfirmed { get; set; } = [];

    /// <summary>The day the year ends in the year after, from an MM-dd date such as 08-31.</summary>
    public DateTime After(string monthDay) =>
        DateTime.ParseExact($"{To.Year}-{monthDay}", "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The day in the tax year an MM-dd date such as 06-15 falls on.</summary>
    public DateTime Within(string monthDay)
    {
        var month = int.Parse(monthDay[..2], CultureInfo.InvariantCulture);
        var year = month >= From.Month ? From.Year : To.Year;
        return DateTime.ParseExact($"{year}-{monthDay}", "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}

/// <summary>The presumptive schemes: a share of a business's turnover, or of a profession's receipts, declared as profit without full accounts.</summary>
public sealed class IndiaPresumptiveRules
{
    [JsonPropertyName("businessLimit")]
    public decimal BusinessLimit { get; set; }

    /// <summary>The higher limit for a business whose cash receipts are at most <see cref="CashSharePercent"/> of its turnover.</summary>
    [JsonPropertyName("businessLimitLowCash")]
    public decimal BusinessLimitLowCash { get; set; }

    [JsonPropertyName("cashSharePercent")]
    public decimal CashSharePercent { get; set; }

    /// <summary>The share declared on turnover received by bank, UPI, card or account payee cheque.</summary>
    [JsonPropertyName("digitalPercent")]
    public decimal DigitalPercent { get; set; }

    /// <summary>The share declared on the rest of the turnover.</summary>
    [JsonPropertyName("otherPercent")]
    public decimal OtherPercent { get; set; }

    [JsonPropertyName("professionLimit")]
    public decimal ProfessionLimit { get; set; }

    [JsonPropertyName("professionLimitLowCash")]
    public decimal ProfessionLimitLowCash { get; set; }

    [JsonPropertyName("professionPercent")]
    public decimal ProfessionPercent { get; set; }

    /// <summary>The total income above which a presumptive return goes on ITR-3 rather than ITR-4.</summary>
    [JsonPropertyName("itr4IncomeLimit")]
    public decimal Itr4IncomeLimit { get; set; }
}

/// <summary>When the accounts need a tax audit by a chartered accountant.</summary>
public sealed class IndiaAuditRules
{
    [JsonPropertyName("businessLimit")]
    public decimal BusinessLimit { get; set; }

    /// <summary>The higher limit when cash receipts and cash payments are each at most <see cref="CashSharePercent"/> of the total.</summary>
    [JsonPropertyName("businessLimitLowCash")]
    public decimal BusinessLimitLowCash { get; set; }

    [JsonPropertyName("cashSharePercent")]
    public decimal CashSharePercent { get; set; }

    [JsonPropertyName("professionLimit")]
    public decimal ProfessionLimit { get; set; }
}

public sealed class IndiaReturnDue
{
    [JsonPropertyName("withoutAudit")]
    public string WithoutAudit { get; set; } = string.Empty;

    [JsonPropertyName("withAudit")]
    public string WithAudit { get; set; } = string.Empty;
}

/// <summary>One regime's slabs, rebate and surcharge.</summary>
public sealed class IndiaRegimeRates
{
    /// <summary>Rates on each band of income, in order; the last band has no upper end.</summary>
    [JsonPropertyName("slabs")]
    public List<IndiaTaxSlab> Slabs { get; set; } = [];

    /// <summary>Total income up to which the tax is taken off by the rebate.</summary>
    [JsonPropertyName("rebateIncomeLimit")]
    public decimal RebateIncomeLimit { get; set; }

    [JsonPropertyName("rebateMax")]
    public decimal RebateMax { get; set; }

    /// <summary>Whether income just over the rebate's limit pays no more tax than the income over the limit.</summary>
    [JsonPropertyName("rebateMarginalRelief")]
    public bool RebateMarginalRelief { get; set; }

    [JsonPropertyName("surcharge")]
    public List<IndiaSurcharge> Surcharge { get; set; } = [];
}

public sealed class IndiaTaxSlab
{
    /// <summary>The top of the band, or null for the last band.</summary>
    [JsonPropertyName("upTo")]
    public decimal? UpTo { get; set; }

    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }
}

public sealed class IndiaSurcharge
{
    /// <summary>The total income above which this rate applies to the whole tax.</summary>
    [JsonPropertyName("over")]
    public decimal Over { get; set; }

    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }
}

/// <summary>When advance tax is due and how much of the year's tax by each date.</summary>
public sealed class IndiaAdvanceTaxRules
{
    /// <summary>Tax for the year, after the tax others took, from which advance tax is due.</summary>
    [JsonPropertyName("threshold")]
    public decimal Threshold { get; set; }

    [JsonPropertyName("instalments")]
    public List<IndiaInstalment> Instalments { get; set; } = [];

    /// <summary>The one date a presumptive business or profession pays the whole year's advance tax by, as MM-dd.</summary>
    [JsonPropertyName("presumptiveDue")]
    public string PresumptiveDue { get; set; } = string.Empty;
}

public sealed class IndiaInstalment
{
    /// <summary>MM-dd within the tax year.</summary>
    [JsonPropertyName("due")]
    public string Due { get; set; } = string.Empty;

    /// <summary>The share of the year's tax paid by then, counting earlier instalments.</summary>
    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }
}

/// <summary>One form's lines with the numbers a given year's printed form gives them.</summary>
public sealed class IndiaTaxFormLines
{
    /// <summary>ITR-3 or ITR-4.</summary>
    [JsonPropertyName("form")]
    public string Form { get; set; } = string.Empty;

    [JsonPropertyName("formYear")]
    public string FormYear { get; set; } = string.Empty;

    [JsonPropertyName("lines")]
    public List<IndiaTaxLineEntry> Lines { get; set; } = [];

    public IndiaTaxLineEntry? Line(string code) => Lines.FirstOrDefault(l => l.Code == code);
}

/// <summary>A form line: its code, which stays the same from year to year so a category's chosen line carries over, and the number the year's form prints.</summary>
public sealed class IndiaTaxLineEntry
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>A name from the TaxLineKind list: Income, Total, Purchases, CostOfGoods, Expense, Fixed, Other or Balance.</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    /// <summary>Whether an expense category can be put on the line.</summary>
    [JsonPropertyName("pickable")]
    public bool Pickable { get; set; }

    /// <summary>The part of the form it sits in: trading, profitAndLoss, presumptive or particulars.</summary>
    [JsonPropertyName("part")]
    public string Part { get; set; } = string.Empty;
}
