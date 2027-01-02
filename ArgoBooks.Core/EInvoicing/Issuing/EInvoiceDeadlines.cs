using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>
/// The legal limits a document's next step has, from each country's own rules. Working days skip
/// weekends; public holidays are not counted, so a limit can fall a little early but never late.
/// </summary>
public static class EInvoiceDeadlines
{
    /// <summary>How long before a limit the warning shows.</summary>
    public static readonly TimeSpan WarnBefore = TimeSpan.FromDays(1);

    /// <summary>
    /// The limit for sending a document issued on <paramref name="issuedOn"/>: Romania's 5 working days
    /// (OUG 89/2025), Poland's Offline24 end of the next working day and Croatia's 5 working days to catch
    /// up after an outage (Fiscalisation Act article 49) for a document issued offline, Pakistan's 24 hours for an invoice issued
    /// in offline mode (Sales Tax Rules, rule 150XC), counted from the issue day because Argo can't know when FBR's system came back,
    /// Hungary's 48 hours after which a report that has not gone must be keyed in by hand (decree 23/2014 NGM, 13/B (5)), and the
    /// UAE's 14 days from the date of supply (VAT Decree-Law, Article 67). Null when none applies.
    /// </summary>
    public static DateTime? ToSend(EInvoiceCountry country, DateTime issuedOn, bool offline) => country switch
    {
        EInvoiceCountry.Romania => EndOf(AddWorkingDays(issuedOn.Date, 5)),
        EInvoiceCountry.Poland when offline => EndOf(AddWorkingDays(issuedOn.Date, 1)),
        EInvoiceCountry.Croatia when offline => EndOf(AddWorkingDays(issuedOn.Date, 5)),
        EInvoiceCountry.Pakistan when offline => EndOf(issuedOn.Date.AddDays(1)),
        EInvoiceCountry.Hungary => EndOf(issuedOn.Date.AddDays(2)),
        EInvoiceCountry.UnitedArabEmirates => EndOf(issuedOn.Date.AddDays(14)),
        _ => null
    };

    /// <summary>
    /// The limit for sending a rejected document again: Hungary's 3 working days before the data has
    /// to be keyed in by hand (decree 23/2014 NGM, 13/A), Italy's 5 days to resend with the same number
    /// and date (Circolare 13/E of 2018, 1.6), and Romania's 5 working days from issue, which keep running.
    /// </summary>
    public static DateTime? ToResend(EInvoiceCountry country, DateTime rejectedAt, DateTime issuedOn) => country switch
    {
        EInvoiceCountry.Hungary => EndOf(AddWorkingDays(rejectedAt.Date, 3)),
        EInvoiceCountry.Italy => EndOf(rejectedAt.Date.AddDays(5)),
        EInvoiceCountry.Romania => EndOf(AddWorkingDays(issuedOn.Date, 5)),
        _ => null
    };

    /// <summary>The limit for an Italian self-invoice on a purchase from abroad: the 15th of the month after it was received or made (DLgs 10/2026, article 77, paragraph 4 b).</summary>
    public static DateTime SelfInvoice(DateTime purchasedOn) => EndOf(new DateTime(purchasedOn.Year, purchasedOn.Month, 15).AddMonths(1));

    /// <summary>Whether the warning for a record's limit is due at <paramref name="now"/> and not yet given.</summary>
    public static bool WarningDue(EInvoiceRecord record, DateTime now) =>
        record.Deadline is { } limit && now >= limit - WarnBefore && record.DeadlineWarnedFor != limit
        && record.Status is EInvoiceStatus.WaitingToSend or EInvoiceStatus.Rejected or EInvoiceStatus.Exported;

    /// <summary>The day <paramref name="days"/> working days after <paramref name="from"/>.</summary>
    public static DateTime AddWorkingDays(DateTime from, int days)
    {
        var day = from.Date;
        while (days > 0)
        {
            day = day.AddDays(1);
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                days--;
        }
        return day;
    }

    private static DateTime EndOf(DateTime day) => day.Date.AddDays(1).AddTicks(-1);
}
