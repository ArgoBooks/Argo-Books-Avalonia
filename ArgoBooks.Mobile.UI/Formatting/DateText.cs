using System.Globalization;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Formatting;

/// <summary>Dates as the phone writes them: "Today", "Yesterday", "Mon 21 Dec", "21 Dec 2025", "Due in 5 days".</summary>
public static class DateText
{
    private static CultureInfo Culture => PhoneLanguage.Culture;

    public static DateOnly Today => DateOnly.FromDateTime(MobileApp.Clock.Now.LocalDateTime);

    private static bool DayFirst => DisplaySettings.Current.DayFirst;

    /// <summary>For list headers and rows: "Today", "Yesterday", "Mon 21 Dec", or with the year when it is not this year.</summary>
    public static string Day(DateOnly date, DateOnly? today = null)
    {
        var now = today ?? Today;
        if (date == now)
            return "Today".Translate();
        if (date == now.AddDays(-1))
            return "Yesterday".Translate();
        if (date == now.AddDays(1))
            return "Tomorrow".Translate();
        var pattern = DayFirst ? "ddd d MMM" : "ddd, MMM d";
        return date.Year == now.Year
            ? date.ToString(pattern, Culture)
            : date.ToString(pattern + (DayFirst ? " yyyy" : ", yyyy"), Culture);
    }

    /// <summary>"21 Dec", or "21 Dec 2025" when it is not this year.</summary>
    public static string Short(DateOnly date, DateOnly? today = null)
    {
        var now = today ?? Today;
        var pattern = DayFirst ? "d MMM" : "MMM d";
        return date.Year == now.Year
            ? date.ToString(pattern, Culture)
            : date.ToString(pattern + (DayFirst ? " yyyy" : ", yyyy"), Culture);
    }

    /// <summary>For a half-width date field: "Today", "Tomorrow", "22 Jan", with the year only when the date is more than ten months away.</summary>
    public static string Field(DateOnly date, DateOnly? today = null)
    {
        var now = today ?? Today;
        if (date == now)
            return "Today".Translate();
        if (date == now.AddDays(-1))
            return "Yesterday".Translate();
        if (date == now.AddDays(1))
            return "Tomorrow".Translate();
        return Math.Abs(date.DayNumber - now.DayNumber) <= 300
            ? date.ToString(DayFirst ? "d MMM" : "MMM d", Culture)
            : date.ToString(DayFirst ? "d MMM yyyy" : "MMM d, yyyy", Culture);
    }

    /// <summary>"Monday 21 December 2026" for detail screens.</summary>
    public static string Long(DateOnly date) =>
        date.ToString(DayFirst ? "dddd d MMMM yyyy" : "dddd, MMMM d, yyyy", Culture);

    /// <summary>"December 2026" for month headers and chart callouts.</summary>
    public static string Month(DateOnly date) => date.ToString("MMMM yyyy", Culture);

    public static string MonthShort(DateOnly date) => date.ToString("MMM", Culture);

    /// <summary>"Due today", "Due tomorrow", "Due in 5 days", "1 day overdue", "12 days overdue".</summary>
    public static string Due(DateOnly due, DateOnly? today = null)
    {
        var days = due.DayNumber - (today ?? Today).DayNumber;
        return days switch
        {
            0 => "Due today".Translate(),
            1 => "Due tomorrow".Translate(),
            > 1 and <= 30 => "Due in {0} days".TranslateFormat(days),
            > 30 => "Due {0}".TranslateFormat(Short(due, today)),
            -1 => "1 day overdue".Translate(),
            _ => "{0} days overdue".TranslateFormat(-days)
        };
    }

    /// <summary>"9:41" on a 24-hour phone, "9:41 AM" on a 12-hour one.</summary>
    public static string Time(DateTimeOffset time)
    {
        var local = time.ToLocalTime();
        var twentyFour = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H');
        return twentyFour ? local.ToString("H:mm", CultureInfo.InvariantCulture) : local.ToString("h:mm tt", Culture);
    }
}

/// <summary>"just now", "4 min ago", "2 hr ago", "yesterday", "3 days ago", then the date.</summary>
public static class RelativeTime
{
    public static string Format(DateTimeOffset then, DateTimeOffset? now = null)
    {
        var current = now ?? MobileApp.Clock.Now;
        var age = current - then;
        if (age < TimeSpan.FromMinutes(1))
            return "just now".Translate();
        if (age < TimeSpan.FromHours(1))
            return "{0} min ago".TranslateFormat((int)age.TotalMinutes);
        if (age < TimeSpan.FromHours(24) && then.LocalDateTime.Date == current.LocalDateTime.Date)
            return "{0} hr ago".TranslateFormat((int)age.TotalHours);
        var days = DateOnly.FromDateTime(current.LocalDateTime).DayNumber - DateOnly.FromDateTime(then.LocalDateTime).DayNumber;
        if (days <= 1)
            return "yesterday".Translate();
        if (days < 7)
            return "{0} days ago".TranslateFormat(days);
        return DateText.Short(DateOnly.FromDateTime(then.LocalDateTime), DateOnly.FromDateTime(current.LocalDateTime));
    }

    /// <summary>The sync chip's words: "Just now", "4 min ago", "9:41", "Yesterday", "3 days ago".</summary>
    public static string Since(DateTimeOffset then, DateTimeOffset? now = null)
    {
        var current = now ?? MobileApp.Clock.Now;
        if (current - then >= TimeSpan.FromHours(1) && then.LocalDateTime.Date == current.LocalDateTime.Date)
            return DateText.Time(then);
        var text = Format(then, current);
        return char.ToUpper(text[0], PhoneLanguage.Culture) + text[1..];
    }

    /// <summary>"Updated just now", "Updated 4 min ago", "Updated 9:41", "Updated yesterday", "Updated 3 days ago".</summary>
    public static string Updated(DateTimeOffset then, DateTimeOffset? now = null)
    {
        var current = now ?? MobileApp.Clock.Now;
        var age = current - then;
        if (age >= TimeSpan.FromHours(1) && then.LocalDateTime.Date == current.LocalDateTime.Date)
            return "Updated {0}".TranslateFormat(DateText.Time(then));
        return "Updated {0}".TranslateFormat(Format(then, current));
    }
}

/// <summary>A change between two periods, with the words the KPI tiles show.</summary>
public readonly record struct PercentChange(decimal? Percent)
{
    /// <summary>Null when there is nothing to compare with.</summary>
    public static PercentChange Of(decimal current, decimal previous) =>
        previous == 0 ? new PercentChange(null) : new PercentChange((current - previous) / Math.Abs(previous) * 100m);

    public bool HasValue => Percent is not null;

    public bool IsSteady => Percent is { } p && Math.Abs(p) < 1m;

    /// <summary>"12%", "About the same", or empty when there is nothing to compare with.</summary>
    public string Text => Percent switch
    {
        null => string.Empty,
        { } p when Math.Abs(p) < 1m => "About the same".Translate(),
        { } p when Math.Abs(p) >= 1000m => "10\u00D7 or more".Translate(),
        { } p => Math.Abs(Math.Round(p, 0, MidpointRounding.AwayFromZero)).ToString("0", CultureInfo.InvariantCulture) + "%"
    };
}

public static class Names
{
    /// <summary>Two letters for an avatar: "Acme Supplies" gives "AS", "Staples" gives "S".</summary>
    public static string Initials(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "?";
        var words = name.Split([' ', '-', '&', '.', ',', '(', ')', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetterOrDigit(w[0]))
            .ToList();
        if (words.Count == 0)
            return name.Trim()[..1].ToUpperInvariant();
        return words.Count == 1
            ? words[0][..1].ToUpperInvariant()
            : (words[0][..1] + words[1][..1]).ToUpperInvariant();
    }

    /// <summary>One of six tints, the same for a name on every screen and every launch.</summary>
    public static int TintIndex(string? name)
    {
        const uint offset = 2166136261, prime = 16777619;
        var hash = offset;
        foreach (var ch in (name ?? string.Empty).Trim().ToLowerInvariant())
        {
            hash ^= ch;
            hash *= prime;
        }
        return (int)(hash % 6);
    }
}
