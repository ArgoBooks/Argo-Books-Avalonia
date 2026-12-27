using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.TaxReturn;

/// <summary>How the home is claimed: a share of its costs on a line of its own that can't create a loss, a flat rate per square foot, or a share of its costs inside another line.</summary>
public enum HomeClaim { ShareCappedAtProfit, SquareFeet, ShareInsideLine }

/// <summary>How assets are claimed: capital cost allowance from the books, the books' depreciation, or capital allowances in place of depreciation.</summary>
public enum AssetClaim { Cca, BooksDepreciation, CapitalAllowances }

/// <summary>Where a form's rate per mile or kilometre comes from: none, the IRS rate, or the rates the country's tax authority publishes.</summary>
public enum MileageRateSource { None, Irs, Published }

/// <summary>The codes of the UK pages' totals, which the short and full pages number differently.</summary>
public sealed record SelfEmploymentTotals(
    string Turnover, string Expenses, string Profit, string Loss, string? Allowances, string TaxProfit, string TaxLoss);

/// <summary>Everything that sets one form apart: its currency and tax year, the lines of each part, and how meals, vehicles, the home and assets are claimed.</summary>
public sealed record TaxFormProfile
{
    public required TaxForm Form { get; init; }

    /// <summary>The two-letter code of the country whose form it is.</summary>
    public required string Country { get; init; }

    public required string Currency { get; init; }

    /// <summary>The form's short name, as the PDF heads it.</summary>
    public required string Name { get; init; }

    public required string Title { get; init; }

    /// <summary>The start of a PDF's file name.</summary>
    public required string FileName { get; init; }

    /// <summary>The form a category's chosen line is stored under, which the UK's short and full pages share.</summary>
    public required TaxForm ChoiceForm { get; init; }

    /// <summary>The day the tax year starts, or null where the summary follows the company's own financial year.</summary>
    public YearStart? TaxYear { get; init; }

    public required IReadOnlyList<string> Income { get; init; }

    public IReadOnlyList<string> CostOfGoods { get; init; } = [];

    public string CostOfGoodsTitle { get; init; } = "Cost of goods sold";

    /// <summary>Opening stock, purchases, closing stock and the cost of goods total, for a form that shows them apart.</summary>
    public (string Opening, string Purchases, string Closing, string Total)? Stock { get; init; }

    /// <summary>The one line the cost of stock sold goes on, for a form without a stock section.</summary>
    public string? CostOfGoodsLine { get; init; }

    /// <summary>Sections after the expenses, each with its lines.</summary>
    public IReadOnlyList<(string Title, IReadOnlyList<string> Lines)> LaterSections { get; init; } = [];

    /// <summary>Lines shown even at zero that aren't totals.</summary>
    public IReadOnlyList<string> AlwaysShown { get; init; } = [];

    public required string WagesLine { get; init; }

    public required string EmployerContributionsLine { get; init; }

    public required string BadDebtsLine { get; init; }

    /// <summary>The vehicle line a rate per mile or kilometre goes on.</summary>
    public string? VehicleLine { get; init; }

    /// <summary>The line inside the vehicle line that holds parking at its full amount, and what the vehicle line's detail then adds.</summary>
    public (string Line, string Detail)? Parking { get; init; }

    /// <summary>Vehicle and home lines inside another line, whose share is named in the detail of the line they sit in.</summary>
    public IReadOnlyList<string> SharedInsideLines { get; init; } = [];

    /// <summary>Lines inside the vehicle line whose amounts have monthly limits, and the note they bring.</summary>
    public (IReadOnlyList<string> Lines, string Note)? VehicleLimits { get; init; }

    public MileageRateSource MileageRate { get; init; }

    /// <summary>The rate's name as a sentence uses it, such as "standard mileage rate".</summary>
    public string MileageRateName { get; init; } = string.Empty;

    /// <summary>The rate's name as a label or a source of a line uses it.</summary>
    public string MileageRateLabel { get; init; } = string.Empty;

    /// <summary>What follows the rate in hundredths, such as "¢" in "70¢".</summary>
    public string MileageRateUnit { get; init; } = string.Empty;

    /// <summary>The lines a rate per mile or kilometre stands in for.</summary>
    public IReadOnlyList<string> ReplacedByMileageRate { get; init; } = [];

    /// <summary>What the vehicle line's detail adds when it also holds costs the rate doesn't replace.</summary>
    public string? MileageRateExtras { get; init; }

    public IReadOnlyList<string> MileageRateNotes { get; init; } = [];

    /// <summary>The problem shown when the year's rate isn't known, with {0} for the year.</summary>
    public string MileageRateMissing { get; init; } = string.Empty;

    public required HomeClaim Home { get; init; }

    /// <summary>The note shown when the home is claimed as a share of its costs and a flat rate is the other way to claim it.</summary>
    public string? HomeFlatRateNote { get; init; }

    public required AssetClaim Assets { get; init; }

    /// <summary>The line the year's depreciation or capital allowance goes on.</summary>
    public required string AssetLine { get; init; }

    /// <summary>A note shown whenever the asset line has an amount.</summary>
    public string? AssetNote { get; init; }

    /// <summary>Where a sold or scrapped asset is reported, finishing a sentence such as "report the sale ...".</summary>
    public required string DisposalReport { get; init; }

    /// <summary>The totals of the UK's pages, for the forms laid out that way.</summary>
    public SelfEmploymentTotals? SelfEmployment { get; init; }

    /// <summary>A note shown every year, such as the box to tick for the accounting basis.</summary>
    public string? BasisNote { get; init; }

    /// <summary>The note shown when the company's financial year isn't the tax year, with {0} and {1} for the tax year's first and last days.</summary>
    public string? OtherYearNote { get; init; }

    /// <summary>The tax year as returns name it: the year it ends in, or "2025-26" for a year that spans two.</summary>
    public string YearName(int year) => TaxYear is { IsJanuary: false }
        ? $"{(year - 1).ToString(CultureInfo.InvariantCulture)}-{(year % 100).ToString("00", CultureInfo.InvariantCulture)}"
        : year.ToString(CultureInfo.InvariantCulture);

    /// <summary>The calendar year of the mileage log the business use comes from: the one the tax year mostly falls in when it spans two.</summary>
    public int MileageYear(int year) => TaxYear is { IsJanuary: false } ? year - 1 : year;

    public static TaxFormProfile For(TaxForm form) => form switch
    {
        TaxForm.T2125 => T2125,
        TaxForm.SA103S => SA103S,
        TaxForm.SA103F => SA103F,
        TaxForm.BpiSchedule => Bpi,
        _ => ScheduleC
    };

    private static readonly TaxFormProfile T2125 = new()
    {
        Form = TaxForm.T2125,
        Country = "CA",
        Currency = "CAD",
        Name = "T2125",
        Title = "Statement of Business or Professional Activities",
        FileName = "T2125",
        ChoiceForm = TaxForm.T2125,
        Income = ["8000", "8230", "8299"],
        CostOfGoods = ["8300", "8320", "8340", "8360", "8450", "8500", "8518", "8519"],
        Stock = ("8300", "8320", "8500", "8518"),
        AlwaysShown = ["9945"],
        WagesLine = "9060",
        EmployerContributionsLine = "9060",
        BadDebtsLine = "8590",
        VehicleLine = "9281",
        Parking = ("9281P", ", plus business parking at its full amount"),
        VehicleLimits = (["9281I", "9281L"], "Interest and leasing on a passenger vehicle have monthly limits (Charts B and C of the T2125). Check them before you file."),
        Home = HomeClaim.ShareCappedAtProfit,
        Assets = AssetClaim.Cca,
        AssetLine = "9936",
        DisposalReport = "in the CCA schedule"
    };

    private static readonly TaxFormProfile ScheduleC = new()
    {
        Form = TaxForm.ScheduleC,
        Country = "US",
        Currency = "USD",
        Name = "Schedule C",
        Title = "Profit or Loss From Business",
        FileName = "ScheduleC",
        ChoiceForm = TaxForm.ScheduleC,
        Income = ["C1", "C2", "C3", "C4", "C5", "C6", "C7"],
        CostOfGoods = ["C35", "C36", "C37", "C38", "C39", "C41", "C42"],
        Stock = ("C35", "C36", "C41", "C42"),
        AlwaysShown = ["C6", "C30"],
        WagesLine = "C26",
        EmployerContributionsLine = "C23",
        BadDebtsLine = "C27b",
        VehicleLine = "C9",
        Parking = ("C9P", ", plus parking and tolls at their full amount"),
        SharedInsideLines = ["C20aL"],
        MileageRate = MileageRateSource.Irs,
        MileageRateName = "standard mileage rate",
        MileageRateLabel = "Standard mileage rate",
        MileageRateUnit = "¢",
        ReplacedByMileageRate = ["C9", "C20aL"],
        MileageRateExtras = ", plus parking and tolls",
        MileageRateNotes =
        [
            "The standard mileage rate replaces your actual car costs, lease payments and the car's depreciation.",
            "You can use the standard mileage rate for a vehicle only if you used it in the first year you drove that vehicle for business."
        ],
        MileageRateMissing = "The IRS mileage rate for {0} isn't in Argo Books yet. Turn off the standard mileage rate or update Argo Books.",
        Home = HomeClaim.SquareFeet,
        Assets = AssetClaim.BooksDepreciation,
        AssetLine = "C13",
        AssetNote = "Line 13 is the depreciation in your books. Form 4562 works out the amount the IRS allows.",
        DisposalReport = "on Form 4797"
    };

    private static readonly TaxFormProfile SA103S = UkPages(TaxForm.SA103S) with
    {
        Name = "SA103S",
        Title = "Self-employment (short)",
        FileName = "SA103S",
        Income = ["S9"],
        LaterSections = [("Capital allowances", ["S23"]), ("Taxable profit", ["S28", "S32"])],
        AssetLine = "S23",
        SelfEmployment = new("S9", "S20", "S21", "S22", null, "S28", "S32"),
        BasisNote = "Put 'X' in box 8 to say you used traditional accounting rather than cash basis: these figures count sales when you make them and costs when you're billed.",
        OtherYearNote = "These figures cover the tax year from {0} to {1} rather than your financial year, so enter {1} as the date your books are made up to (box 7)."
    };

    private static readonly TaxFormProfile SA103F = UkPages(TaxForm.SA103F) with
    {
        Name = "SA103F",
        Title = "Self-employment (full)",
        FileName = "SA103F",
        Income = ["F15"],
        LaterSections = [("Capital allowances", ["F49", "F57"]), ("Taxable profit", ["F64", "F65"])],
        AssetLine = "F49",
        SelfEmployment = new("F15", "F31", "F47", "F48", "F57", "F64", "F65"),
        BasisNote = "Put 'X' in box 10 to say you used traditional accounting rather than cash basis: these figures count sales when you make them and costs when you're billed.",
        OtherYearNote = "These figures cover the tax year from {0} to {1} rather than your financial year, so enter {0} and {1} as the start and end of your accounting period (boxes 8 and 9)."
    };

    /// <summary>What the UK's short and full pages have in common.</summary>
    private static TaxFormProfile UkPages(TaxForm form) => new()
    {
        Form = form,
        Country = "GB",
        Currency = "GBP",
        Name = string.Empty,
        Title = string.Empty,
        FileName = string.Empty,
        ChoiceForm = TaxForm.SA103F,
        TaxYear = new YearStart(4, 6),
        Income = [],
        CostOfGoodsLine = "U17",
        WagesLine = "U19",
        EmployerContributionsLine = "U19",
        BadDebtsLine = "U27",
        VehicleLine = "U20",
        SharedInsideLines = ["U20V", "U21H", "U25V"],
        MileageRate = MileageRateSource.Published,
        MileageRateName = "simplified expenses mileage rate",
        MileageRateLabel = "Simplified expenses mileage rate",
        MileageRateUnit = "p",
        ReplacedByMileageRate = ["U20V", "U25V"],
        MileageRateExtras = ", plus other travel costs",
        MileageRateNotes =
        [
            "The simplified expenses mileage rate replaces your actual car and van costs, hire or lease payments, loan interest and capital allowances on the vehicle.",
            "You can't use the mileage rate for a vehicle you've already claimed capital allowances on, and once you use it for a vehicle you keep using it for as long as you have that vehicle.",
            "The rate used is the one for cars and goods vehicles. Motorcycles have a lower rate of 24p a mile."
        ],
        MileageRateMissing = "HMRC's mileage rate for {0} isn't in Argo Books yet. Turn off the simplified expenses mileage rate or update Argo Books.",
        Home = HomeClaim.ShareInsideLine,
        HomeFlatRateNote = "Instead of a share of your home costs, HMRC's simplified expenses let you claim a flat £10, £18 or £26 a month, depending on how many hours you work at home.",
        Assets = AssetClaim.CapitalAllowances,
        AssetLine = string.Empty,
        DisposalReport = "in your capital allowances, since it may give a balancing charge or allowance"
    };

    private static readonly TaxFormProfile Bpi = new()
    {
        Form = TaxForm.BpiSchedule,
        Country = "AU",
        Currency = "AUD",
        Name = "BPI schedule",
        Title = "Business and professional items schedule for individuals, item P8",
        FileName = "BPI",
        ChoiceForm = TaxForm.BpiSchedule,
        TaxYear = new YearStart(7, 1),
        Income = ["AIJ", "AIT"],
        CostOfGoods = ["ASK", "AL", "ASM", "ACS"],
        CostOfGoodsTitle = "Cost of sales",
        Stock = ("ASK", "AL", "ASM", "ACS"),
        WagesLine = "AP",
        EmployerContributionsLine = "AG",
        BadDebtsLine = "AI",
        VehicleLine = "AN",
        SharedInsideLines = ["AJV", "AQV", "APH"],
        MileageRate = MileageRateSource.Published,
        MileageRateName = "cents per kilometre method",
        MileageRateLabel = "Cents per kilometre",
        MileageRateUnit = "c",
        ReplacedByMileageRate = ["AN", "AJV", "AQV"],
        MileageRateNotes =
        [
            "The cents per kilometre method replaces your actual car costs, lease payments, loan interest and the car's depreciation.",
            "The cents per kilometre method is for cars only, and counts at most 5,000 business km for each car. Write S in the type box at label N."
        ],
        MileageRateMissing = "The ATO's cents per kilometre rate for {0} isn't in Argo Books yet. Turn off the cents per kilometre method or update Argo Books.",
        Home = HomeClaim.ShareInsideLine,
        HomeFlatRateNote = "Instead of a share of your running costs, the ATO's fixed rate method lets you claim a set amount for each hour you work from home.",
        Assets = AssetClaim.BooksDepreciation,
        AssetLine = "AM",
        AssetNote = "Label M is the depreciation in your books. A small business may instead claim the instant asset write-off or use simplified depreciation (item P10).",
        DisposalReport = "as a balancing adjustment",
        BasisNote = "Amounts exclude GST, as the schedule asks when you're registered for GST.",
        OtherYearNote = "These figures cover the income year from {0} to {1} rather than your financial year."
    };
}
