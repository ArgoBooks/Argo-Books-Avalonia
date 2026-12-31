using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Czech;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>A Czech sole trader's flat tax dates: each month's payment by the 20th, the 10 January notice, and the notice that becoming a VAT payer ends the flat tax.</summary>
public sealed class CzechFlatTaxDueDates : IDueDateProvider
{
    /// <summary>The flat tax window, which the app registers an opener for.</summary>
    public const string Opens = "cz-flat-tax";

    private const string Prefix = "cz-flat-tax:";

    public string Id => "cz-flat-tax";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) =>
        CzechPack.IsOn(data) && data.Settings.Company.Czech?.FlatTax?.Years.Count > 0 ? [DueDateKind.IncomeTax] : [];

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        if ((query.Kind is { } kind && kind != DueDateKind.IncomeTax) || !CzechPack.IsOn(query.Data))
            return [];

        var items = new List<DueDateItem>();
        foreach (var year in CzechFlatTax.Years(query.Data, query.Today, query.Until.Year))
        {
            if (CzechFlatTax.For(query.Data, year, query.Today) is not { } picture)
                continue;
            items.AddRange(Payments(picture));
            if (Notice(query, picture) is { } notice)
                items.Add(notice);
        }
        if (VatNotice(query) is { } vat)
            items.Add(vat);
        return items;
    }

    /// <summary>The flat tax year a row is about, for opening the window at it.</summary>
    public static int? YearOf(string id)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        var parts = id[Prefix.Length..].Split(':');
        if (parts.Length < 2 || !int.TryParse(parts[1].AsSpan(0, Math.Min(4, parts[1].Length)), NumberStyles.None, CultureInfo.InvariantCulture, out var year))
            return null;
        // The January notice belongs to the year before it, whose income and band it is about.
        return parts[0] == "notice" ? year - 1 : year;
    }

    private static IEnumerable<DueDateItem> Payments(CzechFlatTaxYear picture) =>
        picture.Months.Select(month => new DueDateItem
        {
            Id = $"{Prefix}payment:{picture.Year}-{month.Month:D2}",
            Date = month.Due,
            Kind = DueDateKind.IncomeTax,
            What = new DueText("Flat tax payment"),
            For = DueText.Month(new DateTime(picture.Year, month.Month, 1)),
            Amount = month.Payment?.Amount ?? month.Amount,
            Task = DueDateTask.Pay,
            IsReady = true,
            DoneOn = month.PaidOn?.Date,
            Opens = Opens,
        });

    private static DueDateItem? Notice(DueDateQuery query, CzechFlatTaxYear picture)
    {
        // Income past every band, or a VAT registration, ends the flat tax with the year, so no notice keeps it going.
        if (picture.IsOverEveryBand || CzechFlatTax.LastYear(query.Data, query.Today) == picture.Year)
            return null;

        var next = picture.Year + 1;
        var date = CzechFlatTax.NoticeBy(next);
        if (date > query.Until)
            return null;

        return new DueDateItem
        {
            Id = $"{Prefix}notice:{next}",
            Date = date,
            Kind = DueDateKind.IncomeTax,
            What = picture.IsOverLimit
                ? new DueText("Tell the tax office which band your income fits, or the flat tax ends")
                : new DueText("Last day to change your flat tax band or leave the flat tax"),
            For = DueText.Name((picture.IsOverLimit ? picture.Year : next).ToString(CultureInfo.InvariantCulture)),
            Task = DueDateTask.File,
            IsReady = true,
            DoneOn = Passed(date, query.Today),
            Opens = Opens,
        };
    }

    private static DueDateItem? VatNotice(DueDateQuery query)
    {
        var data = query.Data;
        if (CzechFlatTax.LastYear(data, query.Today) is not { } year || CzechFlatTax.ChoiceFor(data, year, query.Today) == null)
            return null;

        // Until the owner says when they became a VAT payer, the row stays due today so the reminders keep asking.
        var from = CzechFlatTax.VatPayerFrom(data);
        var date = from is { } day ? CzechFlatTax.VatNoticeBy(day) : query.Today.Date;
        if (date > query.Until)
            return null;

        return new DueDateItem
        {
            Id = $"{Prefix}vat-payer:{year}",
            Date = date,
            Kind = DueDateKind.IncomeTax,
            What = new DueText("Tell the tax office your flat tax ends: you are now a VAT payer"),
            For = DueText.Name(year.ToString(CultureInfo.InvariantCulture)),
            Task = DueDateTask.File,
            IsReady = true,
            DoneOn = from == null ? null : Passed(date, query.Today),
            Opens = Opens,
        };
    }

    // The tax office keeps no record Argo Books can read of a notice being sent, so once its last day is over the row has nothing left to do.
    private static DateTime? Passed(DateTime date, DateTime today) => date < today.Date ? date : null;
}
