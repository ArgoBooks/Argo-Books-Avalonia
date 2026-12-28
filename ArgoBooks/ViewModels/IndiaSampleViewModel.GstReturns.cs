using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One date in the Due dates window: a return to file or a payment to make.</summary>
public sealed class IndiaDueDateRow
{
    public required DateTime Date { get; init; }

    public string DateText => Date.ToString("ddd d MMM", CultureInfo.InvariantCulture);

    public required string What { get; init; }

    public required string For { get; init; }

    public string AmountText { get; init; } = "";

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }
}

public partial class IndiaSampleViewModel
{
    #region GstReturns: S14 to S24

    partial void FillGstReturns()
    {
        FillDueDates();
    }

    #endregion

    #region S23 Due dates

    [ObservableProperty]
    private bool _isDueDatesOpen;

    public ObservableCollection<IndiaDueDateRow> DueDates { get; } = [];

    public IReadOnlyList<string> DueDateSpans { get; } = ["Next 30 days".Translate(), "Next 60 days".Translate(), "Next 90 days".Translate(), "Rest of 2026-27".Translate()];

    [ObservableProperty]
    private string _dueDateSpan = "Next 60 days".Translate();

    public IReadOnlyList<string> DueDateKinds { get; } = ["All".Translate(), "GST".Translate(), "Payroll".Translate(), "TDS".Translate(), "Income tax".Translate()];

    [ObservableProperty]
    private string _dueDateKind = "All".Translate();

    [ObservableProperty]
    private bool _remindBeforeDueDates = true;

    [RelayCommand]
    private void CloseDueDates() => IsDueDatesOpen = false;

    private void FillDueDates()
    {
        var december = "December".Translate();
        var october = "Oct–Dec".Translate();
        var july = "July–December".Translate();
        var january = "January".Translate();
        var year = "2026-27";

        Due(new DateTime(2027, 1, 15), "PF (EPFO): upload ECR and pay".Translate(), "December pay".Translate(), 26_608m, "Due today".Translate(), IndiaTone.Warning);
        Due(new DateTime(2027, 1, 15), "ESI (ESIC): upload contributions and pay".Translate(), "December pay".Translate(), 2_260m, "Due today".Translate(), IndiaTone.Warning);
        Due(new DateTime(2027, 1, 15), "Labour Welfare Fund, Maharashtra".Translate(), july, 500m, "Paid {0}".TranslateFormat("12 Jan"), IndiaTone.Good);
        Due(new DateTime(2027, 1, 18), "Final pay for {0}".TranslateFormat("Amit Shinde"), "Left {0}".TranslateFormat("15 Jan"), 20_403m, "Due".Translate(), IndiaTone.Warning);
        Due(new DateTime(2027, 1, 20), "GSTR-3B and GST payment".Translate(), december, GstR3bCash, "Due".Translate(), IndiaTone.Warning);
        Due(new DateTime(2027, 1, 31), "Form 138 (was 24Q): TDS on salaries".Translate(), october, null, "Ready".Translate(), IndiaTone.Info);
        Due(new DateTime(2027, 1, 31), "Form 140 (was 26Q): TDS on supplier payments".Translate(), october, null, "Ready".Translate(), IndiaTone.Info);
        Due(new DateTime(2027, 1, 31), "Labour Welfare Fund return (Form A-1)".Translate(), july, null, "Open".Translate(), IndiaTone.Neutral);
        Due(new DateTime(2027, 2, 7), "TDS deposit: salaries and supplier payments".Translate(), january, null, "Open".Translate(), IndiaTone.Neutral);
        Due(new DateTime(2027, 2, 11), "GSTR-1".Translate(), january, null, "Open".Translate(), IndiaTone.Neutral);
        Due(new DateTime(2027, 2, 20), "GSTR-3B and GST payment".Translate(), january, null, "Open".Translate(), IndiaTone.Neutral);
        Due(AdvanceTaxDue, "Advance tax: the whole year".Translate(), year, IncomeTaxFullYear, "Open".Translate(), IndiaTone.Neutral);
        Due(new DateTime(2027, 3, 15), "Professional Tax return (Form III)".Translate(), year, 9_500m, "Open".Translate(), IndiaTone.Neutral);
    }

    private void Due(DateTime date, string what, string forText, decimal? amount, string status, IndiaTone tone) =>
        DueDates.Add(new IndiaDueDateRow
        {
            Date = date,
            What = what,
            For = forText,
            AmountText = amount is { } a ? Amount(a) : "",
            Status = status,
            Tone = tone,
        });

    #endregion
}
