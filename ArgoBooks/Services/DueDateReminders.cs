using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Services;

/// <summary>A reminder about a due date, as the notification panel shows it.</summary>
public sealed record DueDateNotice(string Title, string Message);

/// <summary>Reminds about the Due dates window's returns and payments through the app's notifications, from 3 days before each date and after it while still to do.</summary>
public static class DueDateReminders
{
    /// <summary>More reminders than this come as one notification, so a company with many late returns isn't buried in them.</summary>
    public const int MostShownSeparately = 3;

    /// <summary>The reminders for <paramref name="today"/>, or none when the company turned them off in the Due dates window.</summary>
    public static IReadOnlyList<DueDateNotice> For(CompanyData data, DateTime today, DueDatesService? service = null)
    {
        if (!data.Settings.Notifications.DueDateReminders)
            return [];

        var rows = (service ?? DueDatesService.Shared).Reminders(data, today);
        if (rows.Count > MostShownSeparately)
            return [new DueDateNotice("Due dates".Translate(), "{0} returns and payments are due within {1} days or overdue.".TranslateFormat(rows.Count, DueDatesService.ReminderDays))];

        var currency = data.Settings.Localization.Currency;
        return rows.Select(row => new DueDateNotice(DueDatesModalViewModel.Show(row.What), MessageOf(row, currency))).ToList();
    }

    /// <summary>Sends today's reminders; clicking one opens the Due dates window.</summary>
    public static void Send(CompanyData data, DateTime today)
    {
        try
        {
            foreach (var notice in For(data, today))
                App.AddNotification(notice.Title, notice.Message, NotificationType.Warning, () => App.DueDatesModalViewModel?.Open());
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Due date reminders failed");
        }
    }

    private static string MessageOf(DueDateRow row, string currency)
    {
        var when = row.Status switch
        {
            DueDateStatus.Overdue => "Overdue since {0}".TranslateFormat(DueDatesModalViewModel.DayText(row.Date)),
            DueDateStatus.DueToday => "Due today".Translate(),
            _ => "Due {0}".TranslateFormat(DueDatesModalViewModel.DayText(row.Date)),
        };
        var parts = new List<string> { when, DueDatesModalViewModel.Show(row.For) };
        if (row.Amount is { } amount)
            parts.Add(CurrencyInfo.FormatAmount(amount, currency));
        return string.Join(" · ", parts);
    }
}
