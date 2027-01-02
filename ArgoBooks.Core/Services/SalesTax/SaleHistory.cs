using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>The company's sales and invoices by place and by customer in date order, caught up as an import adds to them, so finding the code last used somewhere does not rescan every sale.</summary>
internal sealed class SaleHistory(CompanyData data)
{
    // Sales sort before invoices of the same moment, and a sale noted again after it changed sorts after both.
    private const long InvoiceOrder = 1L << 32;
    private const long RememberedOrder = 1L << 40;

    private readonly record struct Entry(DateTime Date, long Order, object Record);

    private readonly Dictionary<string, List<Entry>> _byPlace = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Entry>> _byCustomer = new(StringComparer.Ordinal);
    private readonly HashSet<object> _indexed = new(ReferenceEqualityComparer.Instance);
    private int _revenues;
    private int _invoices;
    private long _remembered;

    /// <summary>How many times a sale or invoice has been filed or looked at, the work a lookup costs.</summary>
    public long Reads { get; private set; }

    /// <summary>The codes of the sales and issued invoices at the place on or before the date, by one customer or, with null, by any, newest first.</summary>
    public IEnumerable<string?> Latest(SupplyPlace place, DateTime date, string? customerId)
    {
        CatchUp();
        string key = Key(place.Country, place.Region);
        List<Entry>? entries = customerId == null
            ? _byPlace.GetValueOrDefault(key)
            : _byCustomer.GetValueOrDefault(key + "\n" + customerId);
        if (entries == null)
        {
            yield break;
        }

        for (int i = UpperBound(entries, date.Date.AddDays(1)) - 1; i >= 0; i--)
        {
            Reads++;
            switch (entries[i].Record)
            {
                case Revenue r when (customerId == null || r.CustomerId == customerId) && r.Date.Date <= date.Date
                                    && TaxCodeChooser.SamePlace(r.SupplyPlace, place):
                    yield return r.TaxCodeId;
                    break;
                case Invoice inv when (customerId == null || inv.CustomerId == customerId) && inv.IssueDate.Date <= date.Date
                                      && inv.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled)
                                      && TaxCodeChooser.SamePlace(inv.SupplyPlace, place):
                    yield return inv.LineItems.Select(l => l.TaxCodeId).FirstOrDefault(id => id != null);
                    break;
            }
        }
    }

    /// <summary>Files a sale already noted under the place, customer and date it has now.</summary>
    public void Remember(object record)
    {
        if (_indexed.Contains(record))
        {
            Add(record, RememberedOrder + _remembered++);
        }
    }

    private void CatchUp()
    {
        // A record taken out of the middle shifts the rest, so the last one noted is no longer where it was.
        if (data.Revenues.Count < _revenues || data.Invoices.Count < _invoices
            || (_revenues > 0 && !_indexed.Contains(data.Revenues[_revenues - 1]))
            || (_invoices > 0 && !_indexed.Contains(data.Invoices[_invoices - 1])))
        {
            _byPlace.Clear();
            _byCustomer.Clear();
            _indexed.Clear();
            _revenues = 0;
            _invoices = 0;
        }

        for (; _revenues < data.Revenues.Count; _revenues++)
        {
            _indexed.Add(data.Revenues[_revenues]);
            Add(data.Revenues[_revenues], _revenues);
        }

        for (; _invoices < data.Invoices.Count; _invoices++)
        {
            _indexed.Add(data.Invoices[_invoices]);
            Add(data.Invoices[_invoices], InvoiceOrder + _invoices);
        }
    }

    private void Add(object record, long order)
    {
        Reads++;
        (DateTime date, string? customerId, SupplyPlace? place) = record switch
        {
            Revenue r => (r.Date, r.CustomerId, r.SupplyPlace),
            Invoice i => (i.IssueDate, i.CustomerId, i.SupplyPlace),
            _ => (default(DateTime), null, null)
        };
        if (place == null)
        {
            return;
        }

        var entry = new Entry(date, order, record);
        string key = Key(place.Country, RegionCodes.Normalize(place.Country, place.Region));
        Insert(_byPlace, key, entry);
        if (customerId != null)
        {
            Insert(_byCustomer, key + "\n" + customerId, entry);
        }
    }

    private static void Insert(Dictionary<string, List<Entry>> lists, string key, Entry entry)
    {
        if (!lists.TryGetValue(key, out List<Entry>? list))
        {
            lists[key] = list = [];
        }

        int low = 0, high = list.Count;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (list[mid].Date < entry.Date || (list[mid].Date == entry.Date && list[mid].Order <= entry.Order))
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        list.Insert(low, entry);
    }

    /// <summary>The number of entries dated before <paramref name="end"/>.</summary>
    private static int UpperBound(List<Entry> list, DateTime end)
    {
        int low = 0, high = list.Count;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (list[mid].Date < end)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }

    private static string Key(string? country, string? region) =>
        (country ?? "").ToUpperInvariant() + "|" + (region == null ? "\0" : region.ToUpperInvariant());
}
