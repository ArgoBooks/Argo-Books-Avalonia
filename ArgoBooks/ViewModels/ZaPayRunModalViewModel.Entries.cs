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

public partial class ZaPayRunModalViewModel
{
    private bool _applying;

    #region Step 2: hours and pay

    public ObservableCollection<ZaPayRunRow> Rows { get; } = [];

    /// <summary>The kinds of one-off pay the "Add pay" menu offers.</summary>
    public IReadOnlyList<ZaPayKindChoice> AddPayChoices { get; }

    /// <summary>The employee the "Add pay" menu adds a row under.</summary>
    [ObservableProperty]
    private ZaPayRunRow? _addPayFor;

    [ObservableProperty]
    private string _monthNote = string.Empty;

    [ObservableProperty]
    private string _totalGross = string.Empty;

    /// <summary>The overtime, Sunday and public holiday rates, and the hourly rate of each salaried employee with such hours.</summary>
    [ObservableProperty]
    private string _overtimeNote = string.Empty;

    /// <summary>The heading of the first typed column: days without pay for salaried staff, ordinary hours for hourly staff.</summary>
    [ObservableProperty]
    private string _firstColumnHeading = string.Empty;

    /// <summary>Why the typed figures can't be worked out, or empty when they can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string _entriesError = string.Empty;

    #endregion

    private void FillRows(CompanyData data)
    {
        Rows.Clear();
        EntriesError = string.Empty;
        if (_draft == null)
            return;

        _applying = true;
        foreach (PayRunLine line in _draft.Lines)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            ZaPayEntries entries = line.Za?.Entries ?? new ZaPayEntries();
            var row = new ZaPayRunRow(line.EmployeeId, line.EmployeeName, employee?.PayType == PayType.Hourly, ApplyEntries)
            {
                DaysWithoutPay = Number(entries.DaysWithoutPay),
                OrdinaryHours = Number(entries.OrdinaryHours),
                OvertimeHours = Number(entries.OvertimeHours),
                SundayHours = Number(entries.SundayHours),
                HolidayHours = Number(entries.HolidayHours),
                LeaveDays = Number(entries.LeaveDays),
            };
            foreach (ZaOneOff oneOff in entries.OneOffs)
            {
                ZaPayRunOneOffRow added = NewOneOff(row, oneOff.Kind);
                added.Amount = TypedAmount(oneOff.Amount);
                added.CoversPeriods = Math.Max(1, oneOff.CoversPeriods).ToString(CultureInfo.InvariantCulture);
                row.OneOffs.Add(added);
            }

            Rows.Add(row);
        }

        _applying = false;
        AddPayFor = Rows.FirstOrDefault();
        FirstColumnHeading = Rows.All(r => r.IsHourly) ? "Ordinary hours".Translate()
            : Rows.Any(r => r.IsHourly) ? "Days without pay or hours".Translate()
            : "Days without pay".Translate();
        MonthNote = PeriodNote(data);
        ShowWorkedOut(data);
    }

    private string PeriodNote(CompanyData data)
    {
        if (_draft == null)
            return string.Empty;

        IReadOnlyCollection<DateTime> holidays = EditionFor(_draft.PayDate)?.HolidayDates ?? [];
        int working = 0;
        for (DateTime day = _draft.PeriodStart.Date; day <= _draft.PeriodEnd.Date; day = day.AddDays(1))
        {
            if (ZaPayDays.IsWorkingDay(day, holidays))
                working++;
        }

        if (SelectedFrequency?.Frequency != PayFrequency.Monthly)
            return "This period has {0} working days.".TranslateFormat(working);

        string month = PayrollDateText.MonthYear(_draft.PeriodEnd);
        List<decimal> days = [.. data.Employees
            .Where(e => e.PayType != PayType.Hourly && Rows.Any(r => r.EmployeeId == e.Id))
            .Select(e => e.Za?.DaysPerWeek is > 0m and var d ? d : ZaBcea.UsualDaysPerWeek)
            .Distinct()];
        return days.Count == 1
            ? "{0} has {1} working days. A day without pay comes off at monthly pay ÷ {2}.".TranslateFormat(month, working, Number(Math.Round(days[0] * 52m / 12m, 2, MidpointRounding.AwayFromZero)))
            : "{0} has {1} working days. A day without pay comes off at monthly pay ÷ (working days a week × 52 ÷ 12).".TranslateFormat(month, working);
    }

    private void AddPay(ZaOneOffKind kind)
    {
        if (AddPayFor is not { } row)
            return;

        row.OneOffs.Add(NewOneOff(row, kind));
    }

    private ZaPayRunOneOffRow NewOneOff(ZaPayRunRow row, ZaOneOffKind kind) =>
        new(kind, OneOffName(kind), ApplyEntries, oneOff =>
        {
            row.OneOffs.Remove(oneOff);
            ApplyEntries();
        });

    private static string OneOffName(ZaOneOffKind kind) => kind switch
    {
        ZaOneOffKind.Bonus => "Bonus".Translate(),
        ZaOneOffKind.Commission => "Commission".Translate(),
        ZaOneOffKind.BackPay => "Back pay".Translate(),
        ZaOneOffKind.Advance => "Advance".Translate(),
        ZaOneOffKind.OtherPay => "Other pay".Translate(),
        _ => "Other pay, not taxable".Translate(),
    };

    // Puts what was typed on the draft's lines and works the run out again, so each gross follows the typing.
    private void ApplyEntries()
    {
        if (_applying || _draft == null || Data is not { } data)
            return;

        string error = string.Empty;
        foreach (ZaPayRunRow row in Rows)
        {
            if (_draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId)?.Za is not { } za)
                continue;

            if (!TryCount(row.DaysWithoutPay, out decimal days) || !TryCount(row.OrdinaryHours, out decimal hours)
                || !TryCount(row.OvertimeHours, out decimal overtime) || !TryCount(row.SundayHours, out decimal sunday)
                || !TryCount(row.HolidayHours, out decimal holiday) || !TryCount(row.LeaveDays, out decimal leave))
            {
                error = error.Length > 0 ? error : "{0}: enter numbers only.".TranslateFormat(row.Name);
                continue;
            }

            var oneOffs = new List<ZaOneOff>();
            foreach (ZaPayRunOneOffRow oneOff in row.OneOffs)
            {
                if (!TryCount(oneOff.Amount, out decimal amount)
                    || !int.TryParse(string.IsNullOrWhiteSpace(oneOff.CoversPeriods) ? "1" : oneOff.CoversPeriods.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int covers)
                    || covers < 1)
                {
                    error = error.Length > 0 ? error : "{0}: enter numbers only.".TranslateFormat(row.Name);
                    continue;
                }

                if (amount > 0m)
                    oneOffs.Add(new ZaOneOff { Kind = oneOff.Kind, Amount = amount, CoversPeriods = oneOff.ShowsCovers && covers > 1 ? covers : 0 });
            }

            za.Entries.DaysWithoutPay = row.IsHourly ? 0m : days;
            za.Entries.OrdinaryHours = row.IsHourly ? hours : 0m;
            za.Entries.OvertimeHours = overtime;
            za.Entries.SundayHours = sunday;
            za.Entries.HolidayHours = holiday;
            za.Entries.LeaveDays = leave;
            za.Entries.OneOffs = oneOffs;
        }

        if (error.Length == 0)
        {
            try
            {
                _payroll.Recalculate(data, _draft);
            }
            catch (ZaPayrollNotSupportedException ex)
            {
                error = Refused(ex);
            }
        }

        EntriesError = error;
        ShowWorkedOut(data);
    }

    private void ShowWorkedOut(CompanyData data)
    {
        if (_draft == null)
            return;

        foreach (ZaPayRunRow row in Rows)
        {
            if (_draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId) is not { Za: { } za } line)
                continue;
            row.Pay = Amount(za.Items.Where(i => i.InGross && IsRegularPay(i.Kind)).Sum(i => i.Amount));
            row.Gross = Amount(line.GrossPay);
        }

        TotalGross = Amount(_draft.TotalGross);
        OvertimeNote = OvertimeText(data);
    }

    private static bool IsRegularPay(ZaPayItemKind kind) => kind is ZaPayItemKind.Salary or ZaPayItemKind.Wages
        or ZaPayItemKind.TravelAllowance or ZaPayItemKind.CellPhoneAllowance or ZaPayItemKind.OtherAllowance or ZaPayItemKind.NotTaxableAllowance;

    private string OvertimeText(CompanyData data)
    {
        if (_draft == null)
            return string.Empty;

        ZaBceaRates bcea = EditionFor(_draft.PayDate)?.Bcea ?? new ZaBceaRates { Overtime = 1.5m, Sunday = 2m, SundayOrdinary = 1.5m, PublicHoliday = 2m };
        var sentences = new List<string>
        {
            bcea is { Overtime: 1.5m, Sunday: 2m, SundayOrdinary: 1.5m, PublicHoliday: 2m }
                ? "Overtime is 1.5 times the normal rate, Sundays double (1.5 times for staff who normally work Sundays), public holidays double.".Translate()
                : "Overtime is {0} times the normal rate, Sundays {1} times ({2} times for staff who normally work Sundays), public holidays {3} times.".TranslateFormat(
                    Number(bcea.Overtime), Number(bcea.Sunday), Number(bcea.SundayOrdinary), Number(bcea.PublicHoliday)),
        };

        // Salaried staff with extra hours are shown the hourly rate their salary works out to, since the premiums are paid on it.
        foreach (PayRunLine line in _draft.Lines)
        {
            if (line.Za is not { } za || za.Entries.OvertimeHours + za.Entries.SundayHours + za.Entries.HolidayHours <= 0m
                || data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId) is not { } employee || employee.PayType == PayType.Hourly)
                continue;

            decimal salary = za.Items.Where(i => i.Kind == ZaPayItemKind.Salary).Sum(i => i.Amount);
            decimal weekly = employee.StandardHoursPerWeek is > 0m and var h ? h : ZaBcea.DeemedHoursPerWeek;
            decimal periodHours = za.Frequency switch
            {
                PayFrequency.Monthly => Math.Round(weekly * 13m / 3m, 2, MidpointRounding.AwayFromZero),
                PayFrequency.Biweekly => weekly * 2m,
                PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
                _ => weekly,
            };
            decimal hourly = za.Frequency == PayFrequency.Monthly ? ZaBcea.HourlyRate(salary, weekly) : salary / periodHours;
            sentences.Add("{0}: R{1} ÷ {2} hours = R{3} an hour.".TranslateFormat(line.EmployeeName, Amount(salary), Number(periodHours),
                Amount(Math.Round(hourly, 2, MidpointRounding.AwayFromZero))));
        }

        return string.Join(" ", sentences);
    }

    private static bool TryCount(string? text, out decimal count)
    {
        count = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        return decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out count) && count >= 0m;
    }

    private static string TypedAmount(decimal amount) => amount.ToString("0.##", CultureInfo.CurrentCulture);
}
