using System.Globalization;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

/// <summary>How the South African and Singapore payroll windows write days and months, in the words and order of the user's language.</summary>
internal static class PayrollDateText
{
    /// <summary>A day and a month, such as "7 Jan": {0} is the day and {1} the month.</summary>
    public const string DayAndMonth = "{0} {1} (day and month)";

    /// <summary>A weekday before a date, such as "Thu 7 Jan": {0} is the weekday and {1} the date.</summary>
    public const string WeekdayAndDate = "{0} {1} (weekday and date)";

    // The names are written out so the translation tool finds them, and the short May has a note so it doesn't share the full month's key.
    private static readonly string[] ShortMonths = ["Jan", "Feb", "Mar", "Apr", "May (short month)", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private static readonly string[] ShortDays = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static string MonthName(DateTime date) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(date.Month).Translate();

    public static string ShortMonth(DateTime date) => Words(ShortMonths[date.Month - 1]);

    /// <summary>A month as "December 2026".</summary>
    public static string MonthYear(DateTime date) => "{0} {1}".TranslateFormat(MonthName(date), date.Year);

    /// <summary>A month as "Dec 2026".</summary>
    public static string ShortMonthYear(DateTime date) => "{0} {1}".TranslateFormat(ShortMonth(date), date.Year);

    /// <summary>A date as "7 Jan".</summary>
    public static string DayMonth(DateTime date) => string.Format(Words(DayAndMonth), date.Day, ShortMonth(date));

    /// <summary>A date as "7 January".</summary>
    public static string DayFullMonth(DateTime date) => string.Format(Words(DayAndMonth), date.Day, MonthName(date));

    /// <summary>A date as "7 Jan 2027".</summary>
    public static string ShortDate(DateTime date) => "{0} {1} {2}".TranslateFormat(date.Day, ShortMonth(date), date.Year);

    /// <summary>A date as "7 January 2027".</summary>
    public static string LongDate(DateTime date) => "{0} {1} {2}".TranslateFormat(date.Day, MonthName(date), date.Year);

    /// <summary>The date's short weekday before the date as written, such as "Thu 7 Jan".</summary>
    public static string WithShortDay(DateTime date, string written) =>
        string.Format(Words(WeekdayAndDate), Words(ShortDays[(int)date.DayOfWeek]), written);

    /// <summary>The date's weekday before the date as written, such as "Thursday 24 December".</summary>
    public static string WithDay(DateTime date, string written) => string.Format(Words(WeekdayAndDate), date.DayOfWeek.ToString().Translate(), written);

    // The note in brackets tells translators which meaning is wanted, so where the text comes back untranslated, as in English, it shows without the note.
    private static string Words(string english)
    {
        string translated = english.Translate();
        int note = english.IndexOf(" (", StringComparison.Ordinal);
        return translated == english && note > 0 ? english[..note] : translated;
    }
}
