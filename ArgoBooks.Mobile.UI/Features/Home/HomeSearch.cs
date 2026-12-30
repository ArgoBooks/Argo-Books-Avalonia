using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Home;

public enum SearchKind { Customers, Suppliers, Invoices, Transactions, Products, Quotes, Trips }

/// <summary>One thing search found, ready to show as a row.</summary>
public sealed record SearchHit(SearchKind Kind, string Title, string? Subtitle, decimal? Amount, MoneyDirection Direction, string? ValueText,
    string? Meta, string? PillText, PillKind PillKind, PendingItem? Pending, bool HasReceipt, string Route, int Score, DateOnly? Date)
{
    /// <summary>People and companies show initials; things show an icon.</summary>
    public bool ShowsIcon => Kind is SearchKind.Products or SearchKind.Trips;
}

/// <summary>Every hit of one kind, best first.</summary>
public sealed record SearchGroup(SearchKind Kind, IReadOnlyList<SearchHit> Hits)
{
    public string Title => HomeSearch.KindTitle(Kind);
}

/// <summary>One search box across customers, suppliers, products, invoices (by number too), transactions (by amount too), quotes and trips, on the phone's copy of the books.</summary>
public static partial class HomeSearch
{
    public const int TopCount = 3;

    private static readonly SearchKind[] Order =
        [SearchKind.Customers, SearchKind.Suppliers, SearchKind.Invoices, SearchKind.Transactions, SearchKind.Products, SearchKind.Quotes, SearchKind.Trips];

    public static string KindTitle(SearchKind kind) => kind switch
    {
        SearchKind.Customers => "Customers".Translate(),
        SearchKind.Suppliers => "Suppliers".Translate(),
        SearchKind.Invoices => "Invoices".Translate(),
        SearchKind.Transactions => "Transactions".Translate(),
        SearchKind.Products => "Products and services".Translate(),
        SearchKind.Quotes => "Quotes".Translate(),
        _ => "Trips".Translate()
    };

    /// <summary>"See all 12 transactions".</summary>
    public static string SeeAllText(SearchKind kind, int count)
    {
        var number = count.ToString(CultureInfo.InvariantCulture);
        return kind switch
        {
            SearchKind.Customers => "See all {0} customers".TranslateFormat(number),
            SearchKind.Suppliers => "See all {0} suppliers".TranslateFormat(number),
            SearchKind.Invoices => "See all {0} invoices".TranslateFormat(number),
            SearchKind.Transactions => "See all {0} transactions".TranslateFormat(number),
            SearchKind.Products => "See all {0} products and services".TranslateFormat(number),
            SearchKind.Quotes => "See all {0} quotes".TranslateFormat(number),
            _ => "See all {0} trips".TranslateFormat(number)
        };
    }

    /// <summary>Finds a query in the books and in this phone's waiting items; groups with the best match come first.</summary>
    public static IReadOnlyList<SearchGroup> Find(PhoneSnapshot? books, IReadOnlyList<PendingItem> pending, string? query, DateOnly today)
    {
        var matcher = Matcher.For(query);
        if (matcher is null)
            return [];
        var hits = new List<SearchHit>();
        if (books is not null)
        {
            var unit = books.Company.MileageUnit == SnapCompany.Miles ? "mi" : "km";
            foreach (var c in books.Lists.Customers)
            {
                var score = matcher.Score(c.Name, c.CompanyName, c.Email, c.Phone);
                if (score > 0)
                    hits.Add(new SearchHit(SearchKind.Customers, c.Name, FirstText(c.CompanyName, c.Email, c.Phone),
                        c.Balance > 0 ? c.Balance : null, MoneyDirection.None, null, c.Balance > 0 ? "Owes you".Translate() : null, null, PillKind.Neutral, null, false,
                        Routes.Customer(c.Id), score, c.LastActivity));
            }
            foreach (var s in books.Lists.Suppliers)
            {
                var score = matcher.Score(s.Name, s.ContactPerson, s.Email, s.Phone);
                if (score > 0)
                    hits.Add(new SearchHit(SearchKind.Suppliers, s.Name, FirstText(s.ContactPerson, s.Email, s.Phone),
                        s.Owed > 0 ? s.Owed : null, MoneyDirection.None, null, s.Owed > 0 ? "You owe".Translate() : null, null, PillKind.Neutral, null, false,
                        Routes.Supplier(s.Id), score, s.LastActivity));
            }
            foreach (var p in books.Lists.Products)
            {
                var score = Math.Max(matcher.Score(p.Name, p.Sku, p.CategoryName, p.Description), matcher.AmountScore(p.UnitPrice));
                if (score > 0)
                    hits.Add(new SearchHit(SearchKind.Products, p.Name, Join(p.Sku, p.CategoryName), p.UnitPrice, MoneyDirection.None, null, null, null,
                        PillKind.Neutral, null, false, Routes.Product(p.Id), score, null));
            }
            foreach (var i in books.Lists.Invoices)
            {
                var score = Math.Max(matcher.Score(i.Number, i.CustomerName), Math.Max(matcher.AmountScore(i.Total), matcher.AmountScore(i.Balance)));
                if (score <= 0)
                    continue;
                var (pill, kind) = i.IsOverdue ? (Words(i.StatusLabel), PillKind.Critical)
                    : i.IsDraft ? (Words(i.StatusLabel), PillKind.Neutral)
                    : i.IsOpen ? (Words(i.StatusLabel), PillKind.Info)
                    : (Words(i.StatusLabel), PillKind.Success);
                hits.Add(new SearchHit(SearchKind.Invoices, FirstText(i.CustomerName, "Invoice".Translate()), Join(i.Number, DateText.Day(i.IssueDate, today)),
                    i.Total, MoneyDirection.None, null, null, pill, kind, null, false, Routes.Invoice(i.Id), score, i.IssueDate));
            }
            foreach (var t in books.Lists.Transactions)
            {
                var score = Math.Max(matcher.Score(t.CounterpartyName, t.Description, t.CategoryName, t.Id),
                    Math.Max(matcher.AmountScore(t.Total), matcher.AmountScore(t.OriginalTotal)));
                if (score <= 0)
                    continue;
                var revenue = t.Kind == SnapTransactionKind.Revenue;
                var category = Transactions.TransactionRows.CategoryText(t.CategoryName);
                var detail = string.IsNullOrWhiteSpace(t.CounterpartyName) ? category : FirstText(category, t.Description);
                hits.Add(new SearchHit(SearchKind.Transactions, FirstText(t.CounterpartyName, t.Description, revenue ? "Revenue".Translate() : "Expense".Translate()),
                    Join(detail, DateText.Day(t.Date, today)), t.Total, revenue ? MoneyDirection.In : MoneyDirection.Out, null, null, null, PillKind.Neutral,
                    null, t.HasReceipt, Routes.Transaction(t.Id), score, t.Date));
            }
            foreach (var q in books.Lists.Quotes)
            {
                var score = Math.Max(matcher.Score(q.Number, q.CustomerName), matcher.AmountScore(q.Total));
                if (score > 0)
                    hits.Add(new SearchHit(SearchKind.Quotes, FirstText(q.CustomerName, "Quote".Translate()), Join("Quote {0}".TranslateFormat(q.Number), DateText.Day(q.IssueDate, today)),
                        q.Total, MoneyDirection.None, null, null, Words(q.StatusLabel), q.IsExpired ? PillKind.Neutral : PillKind.Info, null, false,
                        Routes.Quote(q.Id), score, q.IssueDate));
            }
            foreach (var trip in books.Lists.Trips)
            {
                var score = matcher.Score(trip.WhereTo, trip.Purpose, trip.CarName, trip.DriverName);
                if (score > 0)
                    hits.Add(new SearchHit(SearchKind.Trips, FirstText(trip.WhereTo, trip.Purpose, "Trip".Translate()), Join(trip.Purpose, DateText.Day(trip.Date, today)),
                        null, MoneyDirection.None, Distance(trip.Distance, unit), null, null, PillKind.Neutral, null, false, Routes.Trip(trip.Id), score, trip.Date));
            }
        }

        foreach (var item in pending.Where(p => p.State is not (PendingState.Draft or PendingState.Booked)))
        {
            if (GroupOf(item.Kind) is not { } kind)
                continue;
            var score = Math.Max(matcher.Score(item.Title, PendingDescriber.KindName(item.Kind)), item.Amount is { } a ? matcher.AmountScore(a) : 0);
            if (score <= 0)
                continue;
            var direction = item.Kind is PhoneOpKinds.RevenueAdd or PhoneOpKinds.PaymentRecord ? MoneyDirection.In
                : item.Kind == PhoneOpKinds.ExpenseAdd ? MoneyDirection.Out : MoneyDirection.None;
            var day = item.Date ?? DateOnly.FromDateTime(DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc).ToLocalTime());
            hits.Add(new SearchHit(kind, FirstText(item.Title, PendingDescriber.KindName(item.Kind)), Join(PendingDescriber.KindName(item.Kind), DateText.Day(day, today)),
                item.Amount, direction, null, null, null, PillKind.Neutral, item, item.Attachments.Count > 0, Routes.Pending(item.Id),
                // Items made on this phone lead their group, since they are what the user did most recently.
                score + 1, day));
        }

        return hits
            .GroupBy(h => h.Kind)
            .Select(g => new SearchGroup(g.Key, g
                .OrderByDescending(h => h.Score)
                .ThenByDescending(h => h.Date ?? DateOnly.MinValue)
                .ThenBy(h => h.Title, StringComparer.OrdinalIgnoreCase)
                .ToList()))
            .OrderByDescending(g => g.Hits[0].Score)
            .ThenBy(g => Array.IndexOf(Order, g.Kind))
            .ToList();
    }

    private static SearchKind? GroupOf(string kind) => kind switch
    {
        PhoneOpKinds.ExpenseAdd or PhoneOpKinds.RevenueAdd => SearchKind.Transactions,
        PhoneOpKinds.InvoiceCreate or PhoneOpKinds.PaymentRecord => SearchKind.Invoices,
        PhoneOpKinds.TripAdd => SearchKind.Trips,
        _ => null
    };

    private static string Distance(decimal distance, string unit) =>
        distance.ToString(distance == Math.Round(distance) ? "N0" : "N1", CultureInfo.InvariantCulture) + " " + unit;

    private static string? Join(params string?[] parts)
    {
        var shown = parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return shown.Count == 0 ? null : string.Join(" \u00B7 ", shown);
    }

    private static string FirstText(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;

    private static string? Words(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return null;
        var text = Contacts.ContactsText.StatusText(label.Trim());
        return text.Length <= 1 ? text : text[0] + text[1..].ToLower(PhoneLanguage.Culture);
    }

    [GeneratedRegex(@"^[+\-\u2212]?\d+(\.\d{1,2})?$")]
    private static partial Regex AmountPattern();

    /// <summary>Scores how well a record matches: 3 for a field that starts with the word, 2 for a word inside a field, 1 for any part of a field.</summary>
    internal sealed class Matcher
    {
        private readonly string[] _tokens;
        private readonly decimal? _amount;
        private readonly bool _exact;

        private Matcher(string[] tokens, decimal? amount, bool exact)
        {
            _tokens = tokens;
            _amount = amount;
            _exact = exact;
        }

        public static Matcher? For(string? query)
        {
            var text = (query ?? string.Empty).Trim().ToLowerInvariant();
            if (text.Length == 0)
                return null;
            var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var number = new string(text.Where(ch => !(ch is ',' or ' ' or '$' or '\u20AC' or '\u00A3' or '\u00A5')).ToArray());
            decimal? amount = null;
            var exact = false;
            if (AmountPattern().IsMatch(number)
                && decimal.TryParse(number.TrimStart('+', '-', '\u2212'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
            {
                amount = parsed;
                exact = number.Contains('.');
            }
            return new Matcher(tokens, amount, exact);
        }

        /// <summary>The sum of each word's best field score, or 0 when any word is missing from every field.</summary>
        public int Score(params string?[] fields)
        {
            var total = 0;
            foreach (var token in _tokens)
            {
                var best = 0;
                foreach (var field in fields)
                {
                    if (string.IsNullOrEmpty(field))
                        continue;
                    best = Math.Max(best, TokenScore(field.ToLowerInvariant(), token));
                    if (best == 3)
                        break;
                }
                if (best == 0)
                    return 0;
                total += best;
            }
            return total;
        }

        /// <summary>3 when the query is this amount: to the cent when typed with cents, otherwise by its whole part.</summary>
        public int AmountScore(decimal value)
        {
            if (_amount is not { } wanted)
                return 0;
            var size = Math.Abs(value);
            var hit = _exact ? Math.Round(size, 2) == wanted : Math.Truncate(size) == wanted;
            return hit ? 3 : 0;
        }

        private static int TokenScore(string field, string token)
        {
            var at = field.IndexOf(token, StringComparison.Ordinal);
            if (at < 0)
                return 0;
            if (at == 0)
                return 3;
            while (at > 0)
            {
                if (!char.IsLetterOrDigit(field[at - 1]))
                    return 2;
                at = field.IndexOf(token, at + 1, StringComparison.Ordinal);
            }
            return 1;
        }
    }
}
