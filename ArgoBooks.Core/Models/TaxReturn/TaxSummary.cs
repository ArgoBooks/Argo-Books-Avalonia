using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services.TaxReturn;

namespace ArgoBooks.Core.Models.TaxReturn;

/// <summary>Where part of a line's amount came from: a category, pay runs, employer contributions, written-off invoices or an asset.</summary>
public sealed record TaxSummarySource(string Name, decimal Amount);

/// <summary>One form line with its amount, or a null amount while part of it waits for an exchange rate or a stock cost.</summary>
public sealed record TaxSummaryLine(TaxLine Line, decimal? Amount, string? Detail, IReadOnlyList<TaxSummarySource> Sources);

public sealed record TaxSummarySection(string Title, IReadOnlyList<TaxSummaryLine> Lines);

/// <summary>An expense category with spending in the year and the line it goes on, null when it has none.</summary>
public sealed record TaxCategoryRow(string CategoryId, string Name, decimal Amount, string? Line, bool Guessed);

/// <summary>A tax year's income and expenses on the lines of its form, in the form's currency.</summary>
public sealed record TaxSummary(
    TaxForm Form, int Year, string Currency, bool NeedsRates,
    IReadOnlyList<TaxSummarySection> Sections, IReadOnlyList<TaxCategoryRow> Categories,
    IReadOnlyList<string> Notes, IReadOnlyList<string> Problems, TaxSummaryYear Inputs,
    bool ShowsVehicle, bool ShowsHome, decimal NetIncome)
{
    public bool CanDownload => !NeedsRates && Problems.Count == 0 && Sections.All(s => s.Lines.All(l => l.Amount.HasValue));

    /// <summary>The year's trips and odometer readings.</summary>
    public MileageSummary? Mileage { get; init; }

    /// <summary>The business use worked out from the mileage log, or null when the log can't give one.</summary>
    public decimal? LogPercent => Mileage?.LogPercent;

    /// <summary>The business use the vehicle lines and vehicle assets take.</summary>
    public decimal VehiclePercent => LogPercent ?? Inputs.VehiclePercent;

    public TaxFormProfile Profile => TaxFormProfile.For(Form);

    public bool UsesStandardRate => Profile.MileageRate != MileageRateSource.None && Inputs.UseStandardMileageRate;

    /// <summary>The tax year as the return names it, such as "2025" or "2025-26".</summary>
    public string YearName => Profile.YearName(Year);

    /// <summary>Sales less refunds, plus sales tax kept under a flat rate scheme, which decides between the UK's short and full pages.</summary>
    public decimal Turnover { get; init; }
}
