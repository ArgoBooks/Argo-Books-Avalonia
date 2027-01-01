using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>Every date the business has to pay or file by, gathered from each part of the books that has them, for the Due dates window and the reminders.</summary>
public sealed class DueDatesService
{
    /// <summary>How many days ahead a date counts as due rather than open or ready.</summary>
    public const int DueSoonDays = 7;

    /// <summary>How many days ahead of a date the reminder comes.</summary>
    public const int ReminderDays = 3;

    private readonly List<IDueDateProvider> _providers;

    public DueDatesService(params IEnumerable<IDueDateProvider> providers)
    {
        _providers = providers.ToList();
    }

    /// <summary>The list the app shows. Each part of the books with due dates adds its provider here.</summary>
    public static DueDatesService Shared { get; } =
        new(new GstDueDates(), new AdvanceTaxDueDates(), new SupplierTdsDueDates(), new SalesTcsDueDates(), new IndiaBusinessProfessionalTaxDueDates(),
            new IndiaPayrollDueDates(), new ZaPayrollDueDates(), new SgPayrollDueDates(), new SgGstDueDates(), new PhBirDueDates(), new IePayrollDueDates(), new CzechFlatTaxDueDates());

    public IReadOnlyList<IDueDateProvider> Providers => _providers;

    /// <summary>The kinds of date the company has, in the order the Due dates window lists them.</summary>
    public IReadOnlyList<DueDateKind> KindsFor(CompanyData data) => _providers.SelectMany(p => p.KindsFor(data)).Distinct().Order().ToList();

    /// <summary>Adds a provider, in place of one already registered with the same id.</summary>
    public void Register(IDueDateProvider provider)
    {
        int existing = _providers.FindIndex(p => p.Id == provider.Id);
        if (existing >= 0)
            _providers[existing] = provider;
        else
            _providers.Add(provider);
    }

    /// <summary>
    /// The rows from today to <paramref name="until"/>, plus anything still to do from before today, in date order. Within a day the
    /// largest amount comes first. Items that share a row are shown as one.
    /// </summary>
    /// <param name="kind">Only this kind of date, or every kind when null.</param>
    public IReadOnlyList<DueDateRow> Between(CompanyData data, DateTime today, DateTime until, DueDateKind? kind = null)
    {
        today = today.Date;
        until = until.Date;
        var query = new DueDateQuery(data, today, until) { Kind = kind };

        var groups = new Dictionary<(string Key, DateTime Date), List<DueDateItem>>();
        var order = new List<(string Key, DateTime Date)>();
        foreach (var item in _providers.SelectMany(p => p.DueDates(query)))
        {
            var date = item.Date.Date;
            if (date > until || (date < today && item.DoneOn != null) || (kind != null && item.Kind != kind))
                continue;

            var key = (item.SharedRow?.Key ?? item.Id, date);
            if (!groups.TryGetValue(key, out var items))
            {
                groups[key] = items = [];
                order.Add(key);
            }
            items.Add(item);
        }

        return order
            .Select(key => new DueDateRow(groups[key], today))
            .OrderBy(r => r.Date)
            .ThenByDescending(r => r.Amount ?? decimal.MinValue)
            .ThenBy(r => r.What.English, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The rows to remind about today: everything still to do that is late or falls within the next <paramref name="daysAhead"/> days.</summary>
    public IReadOnlyList<DueDateRow> Reminders(CompanyData data, DateTime today, int daysAhead = ReminderDays) =>
        Between(data, today, today.Date.AddDays(daysAhead)).Where(r => r.Status != DueDateStatus.Done).ToList();

    /// <summary>Where a date stands on <paramref name="today"/>: done once paid or filed, otherwise by how near it is, and open or ready while more than a week away.</summary>
    public static DueDateStatus StatusOn(DateTime date, DateTime? doneOn, bool isReady, DateTime today)
    {
        date = date.Date;
        today = today.Date;
        if (doneOn != null)
            return DueDateStatus.Done;
        if (date < today)
            return DueDateStatus.Overdue;
        if (date == today)
            return DueDateStatus.DueToday;
        if (date <= today.AddDays(DueSoonDays))
            return DueDateStatus.Due;
        return isReady ? DueDateStatus.Ready : DueDateStatus.Open;
    }
}

/// <summary>One row of the due dates list: an item, or the items from several providers that share a row, and where it stands.</summary>
public sealed class DueDateRow
{
    public DueDateRow(IReadOnlyList<DueDateItem> items, DateTime today)
    {
        Items = items;
        var first = items[0];
        Id = items.Count > 1 && first.SharedRow is { } shared ? shared.Key : first.Id;
        Date = first.Date.Date;
        ExtendedFrom = items.Select(i => i.ExtendedFrom).FirstOrDefault(d => d != null);
        Kind = first.Kind;
        What = items.Count > 1 && first.SharedRow is { } sharedRow ? sharedRow.What : first.What;
        For = first.For;
        Amount = items.All(i => i.Amount != null) ? items.Sum(i => i.Amount!.Value) : null;
        Task = first.Task;
        DoneOn = items.All(i => i.DoneOn != null) ? items.Max(i => i.DoneOn) : null;
        Opens = first.Opens;
        Status = DueDatesService.StatusOn(Date, DoneOn, items.All(i => i.IsReady), today);
    }

    /// <summary>The items in the row, one unless several providers share it.</summary>
    public IReadOnlyList<DueDateItem> Items { get; }

    public string Id { get; }

    public DateTime Date { get; }

    public DateTime? ExtendedFrom { get; }

    public DueDateKind Kind { get; }

    public DueText What { get; }

    public DueText For { get; }

    /// <summary>The total to pay, or null unless every item in the row knows its amount.</summary>
    public decimal? Amount { get; }

    public DueDateTask Task { get; }

    /// <summary>The day the last item in the row was paid or filed, or null while any is still to do.</summary>
    public DateTime? DoneOn { get; }

    public string? Opens { get; }

    public DueDateStatus Status { get; }
}
