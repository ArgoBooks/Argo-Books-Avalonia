using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The Before Argo tab: the tax year's pay from before payroll moved to Argo Books, and the annual leave balance it starts from.</summary>
public partial class ZaEmployeeModalViewModel
{
    private const string PeriodsKey = "periods";
    private const string PayeKey = "paye";
    private const string UifKey = "uif";
    private const string SdlKey = "sdl";
    private const string MedicalKey = "medical";

    private ZaBeforeArgo? _savedBeforeArgo;

    [ObservableProperty]
    private bool _showsBeforeArgoForm;

    [ObservableProperty]
    private string _beforeArgoNote = string.Empty;

    public ObservableCollection<ZaBeforeArgoRow> BeforeArgoRows { get; } = [];

    [ObservableProperty]
    private string _beforeArgoError = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _leaveFrom;

    [ObservableProperty]
    private string _leaveDays = string.Empty;

    [ObservableProperty]
    private string _leaveError = string.Empty;

    private void LoadBeforeArgo(ZaEmployee za)
    {
        int taxYear = ZaTaxYear.For(Today);
        ZaBeforeArgo? saved = za.BeforeArgo?.TaxYear == taxYear ? za.BeforeArgo : null;
        _savedBeforeArgo = saved;
        decimal Code(string code) => saved?.ByCode.GetValueOrDefault(code) ?? 0m;

        BeforeArgoRows.Clear();
        BeforeArgoRows.Add(new ZaBeforeArgoRow(PeriodsKey, "Pays already made this tax year".Translate(), saved?.PeriodsPaid ?? 0, isCount: true, Changed));
        foreach ((string code, string label) in new[]
                 {
                     (ZaIrp5Codes.Salary, "Salary and wages (3601)".Translate()), ("3607", "Overtime (3607)".Translate()), ("3605", "Bonuses (3605)".Translate()),
                     ("3606", "Commission (3606)".Translate()), ("3701", "Travel allowance (3701)".Translate()), ("3713", "Other allowances (3713)".Translate()),
                     ("3801", "Taxable benefits (3801 to 3828)".Translate()),
                 })
            BeforeArgoRows.Add(new ZaBeforeArgoRow(code, label, Code(code), isCount: false, Changed));
        BeforeArgoRows.Add(new ZaBeforeArgoRow(PayeKey, "PAYE taken".Translate(), saved?.Paye ?? 0m, isCount: false, Changed));
        BeforeArgoRows.Add(new ZaBeforeArgoRow(UifKey, "UIF taken from them".Translate(), saved?.UifEmployee ?? 0m, isCount: false, Changed));
        BeforeArgoRows.Add(new ZaBeforeArgoRow(SdlKey, "SDL".Translate(), saved?.Sdl ?? 0m, isCount: false, Changed));
        BeforeArgoRows.Add(new ZaBeforeArgoRow(MedicalKey, "Medical credits used".Translate(), saved?.MedicalCredit ?? 0m, isCount: false, Changed));

        LeaveFrom = za.LeaveStartDate is { } from ? new DateTimeOffset(from) : null;
        LeaveDays = za.LeaveDaysAtStart == 0m ? string.Empty : ZaPayText.Days(za.LeaveDaysAtStart);
    }

    private decimal BeforeArgo(string key) => BeforeArgoRows.FirstOrDefault(r => r.Key == key)?.Value ?? 0m;

    private void BuildBeforeArgo(ZaEmployee za)
    {
        za.LeaveStartDate = LeaveFrom?.Date;
        za.LeaveDaysAtStart = ZaPayText.TryAmount(LeaveDays, out decimal days) && days >= 0m ? days : 0m;
        if (!ShowsBeforeArgoForm)
            return;

        int taxYear = ZaTaxYear.For(Today);
        ZaBeforeArgo? held = za.BeforeArgo?.TaxYear == taxYear ? za.BeforeArgo : null;

        // Benefit codes other than 3801, which the form doesn't show one by one, are kept as they were.
        var byCode = new Dictionary<string, decimal>(held?.ByCode ?? []);
        foreach (ZaBeforeArgoRow row in BeforeArgoRows.Where(r => char.IsDigit(r.Key[0])))
        {
            if (row.Value != 0m)
                byCode[row.Key] = row.Value;
            else
                byCode.Remove(row.Key);
        }

        var before = new ZaBeforeArgo
        {
            TaxYear = taxYear,
            PeriodsPaid = (int)BeforeArgo(PeriodsKey),
            ByCode = byCode,
            Paye = BeforeArgo(PayeKey),
            UifEmployee = BeforeArgo(UifKey),
            Sdl = BeforeArgo(SdlKey),
            MedicalCredit = BeforeArgo(MedicalKey),
            AdditionalMedicalCredit = held?.AdditionalMedicalCredit ?? 0m,
        };
        bool empty = before.PeriodsPaid == 0 && byCode.Count == 0 && before.Paye == 0m && before.UifEmployee == 0m && before.Sdl == 0m
                     && before.MedicalCredit == 0m && before.AdditionalMedicalCredit == 0m;
        if (!empty)
            za.BeforeArgo = before;
        else if (held != null)
            za.BeforeArgo = null;
    }

    /// <summary>Asks for the tax year's earlier pay only when payroll started in Argo Books after the year began and the employee was already working then.</summary>
    private void RefreshBeforeArgo(CompanyData data, Employee draft)
    {
        int taxYear = ZaTaxYear.For(Today);
        DateTime yearStart = ZaTaxYear.Start(taxYear);
        DateTime yearEnd = ZaTaxYear.End(taxYear);
        DateTime? firstRun = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.Lines.Any(l => l.Za != null) && r.PayDate.Date >= yearStart && r.PayDate.Date <= yearEnd)
            .Select(r => (DateTime?)r.PeriodStart.Date)
            .Min();
        DateTime start = firstRun ?? new DateTime(Today.Year, Today.Month, 1);
        if (start < yearStart)
            start = yearStart;

        bool joinedSince = draft.StartDate is { } joined && joined.Date >= start;
        ShowsBeforeArgoForm = _savedBeforeArgo != null || (start > yearStart && !joinedSince);
        BeforeArgoNote = ShowsBeforeArgoForm
            ? "Payroll in Argo Books starts on {0}. Enter what was paid in the {1} tax year before then.".TranslateFormat(ZaPayText.LongDate(start), ZaTaxYear.Label(taxYear))
            : "Argo Books has run every pay since {0}, so there's nothing to add.".TranslateFormat(
                ZaPayText.LongDate(joinedSince && draft.StartDate!.Value.Date > yearStart ? draft.StartDate.Value.Date : yearStart));
    }

    private bool ValidateBeforeArgo()
    {
        BeforeArgoError = ShowsBeforeArgoForm && BeforeArgoRows.Any(r => !r.IsValid) ? "Enter amounts as numbers, like 25,000.".Translate() : string.Empty;
        LeaveError = !ZaPayText.TryAmount(LeaveDays, out decimal days) || days < 0m ? "Enter a number of days.".Translate() : string.Empty;
        return BeforeArgoError.Length + LeaveError.Length == 0;
    }

    private string BeforeArgoSnapshot() => string.Join(';', BeforeArgoRows.Select(r => r.Amount).Append(LeaveFrom?.ToString() ?? string.Empty).Append(LeaveDays));
}
