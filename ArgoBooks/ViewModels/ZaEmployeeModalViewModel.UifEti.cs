using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The UIF and ETI tab: whether the employee pays UIF, what the Employment Tax Incentive needs to know, and the months it has counted.</summary>
public partial class ZaEmployeeModalViewModel
{
    /// <summary>The UIF declaration's reasons for not contributing, by their code; 06, nothing paid, is set by itself.</summary>
    public IReadOnlyList<ZaChoice<string>> UifReasons { get; } =
    [
        new("01", "Works under 24 hours a month".Translate()), new("03", "Works for national or provincial government".Translate()),
        new("04", "Going home at the end of a contract from abroad".Translate()), new("05", "Earns only commission".Translate()),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotPayingUif))]
    private bool _paysUif = true;

    public bool IsNotPayingUif => !PaysUif;

    [ObservableProperty]
    private int _uifReasonIndex;

    [ObservableProperty]
    private string _uifNote = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _etiEmployedFrom;

    [ObservableProperty]
    private string _etiMonthsBefore = string.Empty;

    [ObservableProperty]
    private bool _etiConnected;

    [ObservableProperty]
    private bool _etiDomestic;

    [ObservableProperty]
    private string _etiError = string.Empty;

    [ObservableProperty]
    private string _etiMonthsUsed = string.Empty;

    [ObservableProperty]
    private string _etiTurns30 = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEtiNone), nameof(HasEtiDetail))]
    private string _etiNone = string.Empty;

    public bool HasEtiNone => EtiNone.Length > 0;

    public bool HasEtiDetail => !HasEtiNone;

    /// <summary>The latest two months with pay, most recent first, each as a sentence.</summary>
    public ObservableCollection<string> EtiMonths { get; } = [];

    private void LoadUifEti(Employee? e, ZaEmployee za)
    {
        PaysUif = za.Uif.Contributes;
        UifReasonIndex = Math.Max(0, UifReasons.ToList().FindIndex(r => r.Value == za.Uif.NotContributingReason));
        DateTime? from = za.Eti.EmployedFrom ?? e?.StartDate;
        EtiEmployedFrom = from is { } date ? new DateTimeOffset(date) : null;
        EtiMonthsBefore = za.Eti.MonthsBeforeArgo == 0 ? string.Empty : za.Eti.MonthsBeforeArgo.ToString(CultureInfo.InvariantCulture);
        EtiConnected = za.Eti.Connected;
        EtiDomestic = za.Eti.DomesticWorker;
    }

    // The ETI employment date follows the date joined until someone sets a different one.
    partial void OnDateJoinedChanged(DateTimeOffset? oldValue, DateTimeOffset? newValue)
    {
        if (!_loading && (EtiEmployedFrom == null || EtiEmployedFrom?.Date == oldValue?.Date))
            EtiEmployedFrom = newValue;
    }

    private void BuildUifEti(ZaEmployee za)
    {
        za.Uif = new ZaUifSettings
        {
            Contributes = PaysUif,
            NotContributingReason = PaysUif ? null : Pick(UifReasons, UifReasonIndex, "01"),
        };
        DateTime? from = EtiEmployedFrom?.Date;
        za.Eti = new ZaEtiSettings
        {
            EmployedFrom = from != null && from != DateJoined?.Date ? from : null,
            MonthsBeforeArgo = int.TryParse(EtiMonthsBefore.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int months) ? months : 0,
            Connected = EtiConnected,
            DomesticWorker = EtiDomestic,
        };
    }

    private bool ValidateUifEti()
    {
        int most = Rates?.Eti.MaximumMonths ?? 24;
        string typed = EtiMonthsBefore.Trim();
        EtiError = typed.Length > 0 && !(int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out int months) && months <= most)
            ? "Enter a number of months from 0 to {0}.".TranslateFormat(most)
            : string.Empty;
        return EtiError.Length == 0;
    }

    private void RefreshUifEti(CompanyData data, Employee draft, ZaPayrollSetup setup, ZaPayrollRateTable rates)
    {
        string name = FirstName.Length > 0 ? FirstName : "the employee".Translate();
        try
        {
            decimal ceiling = rates.Uif.MonthlyCeiling.At(Today);
            UifNote = PaysUif
                ? "{0} from {1} and {2} from the company, up to {3} each".TranslateFormat(ZaPayText.Percent(rates.Uif.EmployeeRate), name,
                    ZaPayText.Percent(rates.Uif.EmployerRate), ZaPayText.Rand(Math.Round(ceiling * rates.Uif.EmployeeRate, 2, MidpointRounding.AwayFromZero)))
                : string.Empty;
        }
        catch (ZaPayrollNotSupportedException)
        {
            UifNote = string.Empty;
        }

        EtiMonths.Clear();
        EtiMonthsUsed = EtiTurns30 = string.Empty;
        ZaEtiRates eti = rates.Eti;
        ZaEmployee za = draft.Za!;
        DateTime? born = za.DateOfBirth ?? ZaIdNumbers.BirthDate(za.IdNumber, Today);
        int age = born is { } b ? AgeOn(b, Today) : -1;
        DateTime employedFrom = (za.Eti.EmployedFrom ?? draft.StartDate ?? Today).Date;
        bool industry = setup.Sic7Code is { } code && ZaSicCodes.NoEti.Contains(code.Trim());

        EtiNone = age > eti.MaximumAge ? "No ETI: {0} is over {1}.".TranslateFormat(name, eti.MaximumAge)
            : za.Identity == ZaIdentityKind.Passport ? "No ETI: ETI needs a South African ID or an asylum seeker permit.".Translate()
            : za.Eti.Connected ? "No ETI: ETI isn't claimed for someone related to the owner.".Translate()
            : za.Eti.DomesticWorker ? "No ETI: ETI isn't claimed for a domestic worker.".Translate()
            : employedFrom < eti.EmployedOnOrAfter.Date ? "No ETI: ETI is only for people employed from {0}.".TranslateFormat(ZaPayText.LongDate(eti.EmployedOnOrAfter))
            : industry ? "No ETI: the business's industry code can't claim it.".Translate()
            : !setup.ClaimEti ? "No ETI: ETI is turned off in payroll setup.".Translate()
            : string.Empty;
        if (EtiNone.Length > 0)
            return;

        Func<DateTime, ZaPayrollRateTable?> editionFor = _rates.GetForDate;
        List<DateTime> months = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.Lines.Any(l => l.EmployeeId == draft.Id && l.Za != null))
            .Select(r => new DateTime(r.PayDate.Year, r.PayDate.Month, 1))
            .Distinct()
            .OrderDescending()
            .ToList();

        int used = za.Eti.MonthsBeforeArgo;
        for (int i = 0; i < months.Count && i < 2; i++)
        {
            DateTime month = months[i];
            if (editionFor(month.AddMonths(1).AddDays(-1))?.Eti is not { } monthRates)
                continue;
            ZaEtiEmployeeMonth figures = ZaEti.MonthFor(data, draft, month, editionFor);
            ZaEtiResult result = ZaEti.ForMonth(figures, monthRates, true);
            if (i == 0)
                used = figures.QualifyingMonthsBefore + (result.Counts ? 1 : 0);
            EtiMonths.Add(MonthSentence(month, figures, result, monthRates));
        }

        EtiMonthsUsed = "{0} of {1} months used.".TranslateFormat(Math.Min(used, eti.MaximumMonths), eti.MaximumMonths);
        if (born is { } birth && birth.AddYears(eti.MaximumAge + 1) is var turns && turns > Today)
            EtiTurns30 = "{0} turns {1} on {2}.".TranslateFormat(name, eti.MaximumAge + 1, ZaPayText.Date(turns));
    }

    private string MonthSentence(DateTime month, ZaEtiEmployeeMonth figures, ZaEtiResult result, ZaEtiRates rates)
    {
        string label = ZaPayText.Month(month);
        if (result.Reason == null)
        {
            return (result.MonthNumber <= rates.MaximumMonths / 2 ? "{0}: {1} (month {2}, first year rate)." : "{0}: {1} (month {2}, second year rate).")
                .TranslateFormat(label, ZaPayText.Rand(result.Amount), result.MonthNumber);
        }

        if (result.Reason == ZaEtiReasons.PayTooHigh)
        {
            decimal limit = rates.TableAt(month.AddMonths(1).AddDays(-1)).Bands.Last().From;
            return (IsHer ? "{0}: none. Her pay was {1}, which is {2} or more, so the month doesn't count."
                    : IsHis ? "{0}: none. His pay was {1}, which is {2} or more, so the month doesn't count."
                    : "{0}: none. Their pay was {1}, which is {2} or more, so the month doesn't count.")
                .TranslateFormat(label, ZaPayText.Rand(figures.Remuneration), ZaPayText.WholeRand(limit));
        }

        return "{0}: none. {1}.".TranslateFormat(label, result.Reason.Translate());
    }

    private static int AgeOn(DateTime born, DateTime day)
    {
        int age = day.Year - born.Year;
        return day < born.AddYears(age) ? age - 1 : age;
    }

    private string UifEtiSnapshot() => string.Join(';', new object?[]
    {
        PaysUif, UifReasonIndex, EtiEmployedFrom, EtiMonthsBefore, EtiConnected, EtiDomestic,
    });
}
