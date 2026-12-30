using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>Where a GSTR-2B document or a purchase in the books stands on the purchase matching tab.</summary>
public enum Gstr2bMatchKind
{
    Matched,
    PartlyMatched,
    MissingInBooks,
    MissingInGstr2b
}

/// <summary>A purchase in the books as GSTR-2B would list it: the supplier's GSTIN, their invoice number, and the tax by head.</summary>
public sealed record Gstr2bPurchase(Expense Expense, string SupplierGstin, string SupplierName, string? Number, DateTime Date,
    decimal Taxable, decimal Igst, decimal Cgst, decimal Sgst, decimal Cess)
{
    public decimal Tax => Igst + Cgst + Sgst + Cess;
}

/// <summary>One line of the purchase matching tab: a GSTR-2B document with the purchase it matches, if any, or a purchase GSTR-2B doesn't have.</summary>
public sealed record Gstr2bItem(Gstr2bMatchKind Kind, Gstr2bDocument? Document, Gstr2bPurchase? Purchase)
{
    /// <summary>The key choices on it are kept under: the document's, or the purchase's for one only in the books.</summary>
    public string Key => Document != null ? Gstr2bMatching.KeyOf(Document) : Gstr2bMatching.KeyOf(Purchase!.Expense);

    /// <summary>False while it still needs a decision before GSTR-3B.</summary>
    public bool Settled { get; init; }

    /// <summary>The choice that settles it: Keep mine, Reject in IMS or Wait.</summary>
    public Gstr2bChoiceKind? Choice { get; init; }

    /// <summary>True when the purchase was paired on its amount and date, as its number differs from the document's in more than its punctuation.</summary>
    public bool NumberDiffers { get; init; }

    /// <summary>True when the business linked the purchase to the document itself.</summary>
    public bool Linked { get; init; }

    /// <summary>True for a purchase waited for in an earlier GSTR-2B.</summary>
    public bool Carried { get; init; }

    /// <summary>The later GSTR-2B that amends the document, which settles it in this one.</summary>
    public Gstr2bStatement? AmendedIn { get; init; }

    /// <summary>The credit claimed on it: the lower of the two figures where they differ, nothing where no credit can be taken.</summary>
    public GstHeads Claim { get; init; }

    public decimal ClaimCess { get; init; }

    public decimal ClaimTotal => Claim.Total + ClaimCess;
}

/// <summary>A GSTR-2B matched against the books: each document and purchase, what is still to check, and the credit that can be claimed.</summary>
public sealed class Gstr2bMatchResult(Gstr2bStatement statement, IReadOnlyList<Gstr2bItem> items, IReadOnlyDictionary<Gstr2bDocument, Gstr2bDocument>? earlierVersions = null)
{
    private readonly IReadOnlyDictionary<Gstr2bDocument, Gstr2bDocument> _earlierVersions = earlierVersions ?? new Dictionary<Gstr2bDocument, Gstr2bDocument>();

    public Gstr2bStatement Statement { get; } = statement;

    public IReadOnlyList<Gstr2bItem> Items { get; } = items;

    public IReadOnlyList<Gstr2bItem> Of(Gstr2bMatchKind kind) => Items.Where(i => i.Kind == kind).ToList();

    public int DocumentCount => Statement.Documents.Count;

    public int SupplierCount => Statement.Documents.Select(d => d.SupplierGstin.Length > 0 ? d.SupplierGstin : d.SupplierName).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    /// <summary>The tax on every document, credit notes taken off and an amendment counted by its change.</summary>
    public decimal DocumentTax => Statement.Documents.Sum(d => Change(d, _ => true));

    /// <summary>The credit GSTR-2B offers: the tax on every document it gives credit on, credit notes taken off and an amendment counted by its change.</summary>
    public decimal Offered => Statement.Documents.Where(d => d.CreditAvailable).Sum(d => Change(d, v => v.CreditAvailable));

    public decimal MatchedTax => Of(Gstr2bMatchKind.Matched).Sum(i => Change(i.Document!, _ => true));

    /// <summary>A document's tax less the earlier version's where that counted, as GSTR-2B's amendment tables give only the difference.</summary>
    private decimal Change(Gstr2bDocument document, Func<Gstr2bDocument, bool> counted) =>
        document.Sign * document.Tax - (_earlierVersions.TryGetValue(document, out var version) && counted(version) ? version.Sign * version.Tax : 0m);

    public int ToCheck => Items.Count(i => !i.Settled);

    public int ToCheckInGstr2b => Items.Count(i => !i.Settled && i.Document != null);

    public int ToCheckInBooks => Items.Count(i => !i.Settled && i.Document == null);

    /// <summary>The documents to reject on the portal in IMS before GSTR-3B is filed.</summary>
    public IReadOnlyList<Gstr2bItem> ToReject => Items.Where(i => i.Choice == Gstr2bChoiceKind.RejectInIms).ToList();

    public GstHeads Claim => Items.Aggregate(default(GstHeads), (sum, i) => sum + i.Claim);

    public decimal ClaimCess => Items.Sum(i => i.ClaimCess);

    public decimal ClaimTotal => Claim.Total + ClaimCess;
}

/// <summary>Matches an imported GSTR-2B against the purchases in the books and keeps the GSTR-2B imports and the choices made on them.</summary>
public static class Gstr2bMatching
{
    /// <summary>How far a document's taxable value and each tax may be from the books' and still match.</summary>
    public const decimal Tolerance = 1m;

    private sealed record Pairing(Gstr2bPurchase Purchase, bool NumberDiffers, bool Linked);

    #region Keeping the imports

    public static IReadOnlyList<Gstr2bStatement> Of(CompanyData data, TaxRegistration reg) =>
        data.Gstr2bStatements?.Where(s => s.RegistrationId == reg.Id).OrderBy(s => s.PeriodStart).ToList() ?? [];

    public static Gstr2bStatement? Find(CompanyData data, TaxRegistration reg, DateTime periodStart, DateTime periodEnd) =>
        data.Gstr2bStatements?.LastOrDefault(s => s.RegistrationId == reg.Id && s.PeriodStart.Date == periodStart.Date && s.PeriodEnd.Date == periodEnd.Date);

    /// <summary>The registration's GST period that holds a GSTR-2B's month: the month itself, or its quarter for a quarterly filer.</summary>
    public static SalesTaxPeriods.Period PeriodFor(TaxRegistration reg, DateTime month)
    {
        var frequency = reg.Frequency == SalesTaxFrequency.Quarterly ? SalesTaxFrequency.Quarterly : SalesTaxFrequency.Monthly;
        return SalesTaxPeriods.Containing(month, frequency, reg.YearStartMonth is >= 1 and <= 12 ? reg.YearStartMonth : 4);
    }

    /// <summary>The registration a GSTR-2B belongs to, by its GSTIN, or null when the company has none with it.</summary>
    public static TaxRegistration? RegistrationFor(CompanyData data, Gstr2bStatement statement) =>
        GstReturnList.RegistrationsOf(data).FirstOrDefault(r => string.Equals(IndianIds.Clean(r.Number), IndianIds.Clean(statement.Gstin), StringComparison.Ordinal));

    /// <summary>The next id for an imported GSTR-2B, G2B-001 on.</summary>
    public static string NextId(CompanyData data)
    {
        int highest = (data.Gstr2bStatements ?? [])
            .Select(s => s.Id.StartsWith("G2B-", StringComparison.Ordinal) && int.TryParse(s.Id.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();
        return $"G2B-{highest + 1:D3}";
    }

    /// <summary>The statements the company would hold with this GSTR-2B imported: it takes the place of one for the same period and keeps the choices on documents that haven't changed.</summary>
    public static List<Gstr2bStatement> WithImported(CompanyData data, TaxRegistration reg, Gstr2bStatement statement, DateTime today)
    {
        Gstr2bReader.TryPeriod(statement.ReturnPeriod, out var month);
        var period = PeriodFor(reg, month);
        var existing = Find(data, reg, period.Start, period.End);
        var fingerprints = statement.Documents.Select(d => (KeyOf(d), Fingerprint(d))).ToHashSet();
        var imported = new Gstr2bStatement
        {
            Id = existing?.Id ?? NextId(data),
            RegistrationId = reg.Id,
            Gstin = statement.Gstin,
            ReturnPeriod = statement.ReturnPeriod,
            PeriodStart = period.Start,
            PeriodEnd = period.End,
            GeneratedOn = statement.GeneratedOn,
            ImportedOn = today.Date,
            FileName = statement.FileName,
            Documents = [.. statement.Documents],
            Rejected = [.. statement.Rejected],
            Choices = existing?.Choices.Where(c => c.Figures == null || fingerprints.Contains((c.Key, c.Figures))).ToList() ?? [],
        };

        var list = (data.Gstr2bStatements ?? []).Where(s => s != existing).ToList();
        list.Add(imported);
        return list;
    }

    /// <summary>A choice on a line of the matching tab, with the document's figures so it is dropped if GSTR-2B gives them differently later.</summary>
    public static Gstr2bChoice ChoiceOn(Gstr2bItem item, Gstr2bChoiceKind kind, DateTime today, string? expenseId = null) => new()
    {
        Key = item.Key,
        Kind = kind,
        ExpenseId = expenseId,
        Figures = item.Document is { } document ? Fingerprint(document) : null,
        MadeOn = today.Date,
    };

    /// <summary>The choices a statement would hold with <paramref name="choice"/> made: it takes the place of the choices it contradicts.</summary>
    public static List<Gstr2bChoice> WithChoice(Gstr2bStatement statement, Gstr2bChoice choice)
    {
        var kept = statement.Choices.Where(c => !Contradicts(c, choice)).ToList();
        kept.Add(choice);
        return kept;
    }

    public static List<Gstr2bChoice> WithoutChoice(Gstr2bStatement statement, string key, Gstr2bChoiceKind kind) =>
        statement.Choices.Where(c => !(c.Key == key && c.Kind == kind)).ToList();

    private static bool Contradicts(Gstr2bChoice old, Gstr2bChoice made) => made.Kind switch
    {
        Gstr2bChoiceKind.Link => (old.Key == made.Key && old.Kind is Gstr2bChoiceKind.Link or Gstr2bChoiceKind.Unmatch or Gstr2bChoiceKind.RejectInIms or Gstr2bChoiceKind.KeepMine)
            || (old.Kind == Gstr2bChoiceKind.Link && old.ExpenseId == made.ExpenseId)
            || (old.Kind == Gstr2bChoiceKind.Wait && old.Key == "exp:" + made.ExpenseId),
        Gstr2bChoiceKind.Unmatch => old.Key == made.Key && old.Kind is Gstr2bChoiceKind.Link or Gstr2bChoiceKind.KeepMine,
        _ => old.Key == made.Key && old.Kind == made.Kind
    };

    #endregion

    #region Numbers and keys

    /// <summary>A document number as matching compares it: capitals, with spaces, "/" and "-" left out and zeros at the start of each part dropped.</summary>
    public static string StrictNumber(string? number)
    {
        var parts = (number ?? "").ToUpperInvariant().Split(['/', '-', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(parts.Select(TrimZeros));
    }

    /// <summary>A document number with every mark left out, for a number that differs from another only in how it is written.</summary>
    public static string LooseNumber(string? number)
    {
        var text = new StringBuilder();
        var run = new StringBuilder();
        foreach (var c in (number ?? "").ToUpperInvariant())
        {
            if (char.IsDigit(c))
            {
                run.Append(c);
                continue;
            }

            text.Append(TrimZeros(run.ToString()));
            run.Clear();
            if (char.IsLetter(c))
                text.Append(c);
        }

        return text.Append(TrimZeros(run.ToString())).ToString();
    }

    private static string TrimZeros(string part)
    {
        var trimmed = part.TrimStart('0');
        return trimmed.Length == 0 && part.Length > 0 ? "0" : trimmed;
    }

    /// <summary>Names a document the same way each time GSTR-2B is imported: its kind, its supplier and its number.</summary>
    public static string KeyOf(Gstr2bDocument document) =>
        $"{document.Kind}:{IndianIds.Clean(document.SupplierGstin)}:{StrictNumber(document.Number)}";

    public static string KeyOf(Expense expense) => "exp:" + expense.Id;

    /// <summary>A document's figures in one string, so a choice made on it can tell when GSTR-2B gives it differently.</summary>
    public static string Fingerprint(Gstr2bDocument d) => string.Join("|",
        d.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        d.Taxable.ToString(CultureInfo.InvariantCulture), d.Igst.ToString(CultureInfo.InvariantCulture),
        d.Cgst.ToString(CultureInfo.InvariantCulture), d.Sgst.ToString(CultureInfo.InvariantCulture),
        d.Cess.ToString(CultureInfo.InvariantCulture), d.CreditAvailable ? "Y" : "N");

    #endregion

    #region The books

    /// <summary>The purchases from GST-registered suppliers in the books, as GSTR-2B would list them.</summary>
    public static IReadOnlyList<Gstr2bPurchase> Purchases(CompanyData data, TaxRegistration reg)
    {
        var suppliers = data.Suppliers.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        var currency = data.Settings.Localization.Currency;
        var purchases = new List<Gstr2bPurchase>();
        foreach (var expense in data.Expenses)
        {
            if (expense.SupplierId is not { } supplierId || !suppliers.TryGetValue(supplierId, out var supplier)
                || supplier.India is not { GstStatus: GstStatus.Registered or GstStatus.Sez } india
                || IndianIds.Clean(india.Gstin) is not { Length: 15 } gstin)
                continue;

            // GSTR-2B gives rupees, so a purchase recorded in another currency can't be compared with it.
            if (!string.IsNullOrEmpty(expense.OriginalCurrency) && !string.Equals(expense.OriginalCurrency, currency, StringComparison.OrdinalIgnoreCase))
                continue;

            var parts = expense.TaxParts.Where(p => p.AgencyId == reg.AgencyId).ToList();
            var number = string.IsNullOrWhiteSpace(expense.Gst?.SupplierInvoiceNumber) ? null : expense.Gst.SupplierInvoiceNumber.Trim();
            if (parts.Count == 0 && number == null)
                continue;

            decimal igst = 0m, cgst = 0m, sgst = 0m, cess = 0m;
            foreach (var part in parts)
            {
                switch (GstReturnBooks.HeadOf(part.PartId, part.Name))
                {
                    case "igst": igst += part.Amount; break;
                    case "cgst": cgst += part.Amount; break;
                    case "sgst": sgst += part.Amount; break;
                    default: cess += part.Amount; break;
                }
            }

            // A purchase with two rates has a CGST and an SGST part on the same value for each rate, so each rate's value counts once.
            var taxable = parts.Count > 0
                ? parts.Where(p => GstReturnBooks.HeadOf(p.PartId, p.Name) != null).GroupBy(p => p.Percent).Sum(g => g.Max(p => p.Taxable))
                : expense.Total - expense.TaxAmount;
            purchases.Add(new Gstr2bPurchase(expense, gstin, supplier.Name, number, expense.Date.Date,
                Round(taxable), Round(igst), Round(cgst), Round(sgst), Round(cess)));
        }

        return purchases;
    }

    /// <summary>True when a document's taxable value and each tax are within a rupee of the purchase's.</summary>
    public static bool Agrees(Gstr2bDocument d, Gstr2bPurchase p) =>
        Math.Abs(d.Taxable - p.Taxable) <= Tolerance && Math.Abs(d.Igst - p.Igst) <= Tolerance && Math.Abs(d.Cgst - p.Cgst) <= Tolerance
        && Math.Abs(d.Sgst - p.Sgst) <= Tolerance && Math.Abs(d.Cess - p.Cess) <= Tolerance;

    #endregion

    #region Matching

    /// <summary>Matches a GSTR-2B against the books with the choices made on it.</summary>
    public static Gstr2bMatchResult Match(CompanyData data, TaxRegistration reg, Gstr2bStatement statement)
    {
        var purchases = Purchases(data, reg);
        var statements = Of(data, reg);
        if (!statements.Contains(statement))
            statements = [.. statements, statement];

        // Months pair in date order, so a purchase an earlier GSTR-2B paired is left for the amendments of its document.
        var pairings = new Dictionary<Gstr2bStatement, Dictionary<Gstr2bDocument, Pairing>>();
        var pairedBefore = new HashSet<string>();
        foreach (var each in statements.OrderBy(s => s.PeriodStart))
        {
            pairings[each] = Pair(each, statements, purchases, pairedBefore);
            pairedBefore.UnionWith(pairings[each].Values.Select(p => p.Purchase.Expense.Id));
        }

        var pairs = pairings[statement];
        var pairedAnywhere = pairings.Values.SelectMany(p => p.Values).Select(p => p.Purchase.Expense.Id).ToHashSet();
        var items = new List<Gstr2bItem>();

        var amendedIn = new Dictionary<Gstr2bDocument, Gstr2bStatement>(ReferenceEqualityComparer.Instance);
        foreach (var later in statements.Where(s => s.PeriodStart > statement.PeriodEnd).OrderByDescending(s => s.PeriodStart))
        {
            foreach (var amendment in later.Documents)
            {
                if (EarlierVersion(later, amendment, statements) is { } found && found.Statement == statement)
                    amendedIn[found.Document] = later;
            }
        }

        foreach (var document in statement.Documents.OrderBy(d => d.Date).ThenBy(d => d.SupplierName, StringComparer.OrdinalIgnoreCase))
        {
            var key = KeyOf(document);
            bool Chose(Gstr2bChoiceKind kind) => statement.Choices.Any(c => c.Key == key && c.Kind == kind);
            var rejected = Chose(Gstr2bChoiceKind.RejectInIms);
            var amended = amendedIn.GetValueOrDefault(document);

            if (pairs.TryGetValue(document, out var pairing))
            {
                var exact = Agrees(document, pairing.Purchase) && !pairing.NumberDiffers;
                var kind = exact || !document.CreditAvailable ? Gstr2bMatchKind.Matched : Gstr2bMatchKind.PartlyMatched;
                var keepMine = kind == Gstr2bMatchKind.PartlyMatched && Chose(Gstr2bChoiceKind.KeepMine);
                var (claim, cess) = !document.CreditAvailable || rejected ? (default(GstHeads), 0m)
                    : LessEarlierVersion(document.IsCreditNote ? Taken(document) : Lower(document, pairing.Purchase), statement, document, pairings);
                items.Add(new Gstr2bItem(kind, document, pairing.Purchase)
                {
                    Settled = kind == Gstr2bMatchKind.Matched || keepMine || amended != null,
                    Choice = keepMine ? Gstr2bChoiceKind.KeepMine : null,
                    NumberDiffers = pairing.NumberDiffers,
                    Linked = pairing.Linked,
                    AmendedIn = amended,
                    Claim = claim,
                    ClaimCess = cess,
                });
            }
            else
            {
                var kind = document.CreditAvailable ? Gstr2bMatchKind.MissingInBooks : Gstr2bMatchKind.Matched;
                // A credit note in GSTR-2B takes its credit away whether or not the books have it yet.
                var (claim, cess) = document.IsCreditNote && document.CreditAvailable && !rejected
                    ? LessEarlierVersion(Taken(document), statement, document, pairings)
                    : (default(GstHeads), 0m);
                items.Add(new Gstr2bItem(kind, document, null)
                {
                    Settled = kind == Gstr2bMatchKind.Matched || rejected || amended != null,
                    Choice = rejected ? Gstr2bChoiceKind.RejectInIms : null,
                    AmendedIn = amended,
                    Claim = claim,
                    ClaimCess = cess,
                });
            }
        }

        var previous = statements.Where(s => s.PeriodEnd < statement.PeriodStart).MaxBy(s => s.PeriodStart);
        var carried = previous?.Choices.Where(c => c.Kind == Gstr2bChoiceKind.Wait).Select(c => c.Key).ToHashSet() ?? [];
        foreach (var purchase in purchases.OrderBy(p => p.Date).ThenBy(p => p.SupplierName, StringComparer.OrdinalIgnoreCase))
        {
            var key = KeyOf(purchase.Expense);
            var inPeriod = purchase.Date >= statement.PeriodStart.Date && purchase.Date <= statement.PeriodEnd.Date;
            var isCarried = !inPeriod && carried.Contains(key);
            if ((!inPeriod && !isCarried) || pairedAnywhere.Contains(purchase.Expense.Id))
                continue;

            var waiting = statement.Choices.Any(c => c.Key == key && c.Kind == Gstr2bChoiceKind.Wait);
            items.Add(new Gstr2bItem(Gstr2bMatchKind.MissingInGstr2b, null, purchase)
            {
                Settled = waiting,
                Choice = waiting ? Gstr2bChoiceKind.Wait : null,
                Carried = isCarried,
            });
        }

        var earlierVersions = new Dictionary<Gstr2bDocument, Gstr2bDocument>(ReferenceEqualityComparer.Instance);
        foreach (var document in statement.Documents)
        {
            if (EarlierVersion(statement, document, statements) is { } found)
                earlierVersions[document] = found.Document;
        }

        return new Gstr2bMatchResult(statement, items, earlierVersions);
    }

    /// <summary>Pairs each document of a GSTR-2B with a purchase: the one the business linked, then one with the same supplier and number, then one with the same supplier, date and amounts whose number differs only in how it is written.</summary>
    private static Dictionary<Gstr2bDocument, Pairing> Pair(Gstr2bStatement statement, IReadOnlyList<Gstr2bStatement> statements, IReadOnlyList<Gstr2bPurchase> purchases,
        IReadOnlySet<string> pairedBefore)
    {
        var byId = purchases.GroupBy(p => p.Expense.Id).ToDictionary(g => g.Key, g => g.First());
        var linkedElsewhere = statements.Where(s => s != statement)
            .SelectMany(s => s.Choices.Where(c => c.Kind == Gstr2bChoiceKind.Link && c.ExpenseId != null).Select(c => c.ExpenseId!))
            .ToHashSet();
        var unmatched = statement.Choices.Where(c => c.Kind == Gstr2bChoiceKind.Unmatch).Select(c => (c.Key, c.ExpenseId)).ToHashSet();
        var used = new HashSet<string>();
        var pairs = new Dictionary<Gstr2bDocument, Pairing>(ReferenceEqualityComparer.Instance);

        foreach (var document in statement.Documents)
        {
            var key = KeyOf(document);
            if (statement.Choices.LastOrDefault(c => c.Key == key && c.Kind == Gstr2bChoiceKind.Link) is { ExpenseId: { } id }
                && byId.TryGetValue(id, out var linked) && used.Add(id))
                pairs[document] = new Pairing(linked, false, true);
        }

        bool Free(Gstr2bDocument document, Gstr2bPurchase purchase) =>
            !used.Contains(purchase.Expense.Id) && !linkedElsewhere.Contains(purchase.Expense.Id) && !unmatched.Contains((KeyOf(document), purchase.Expense.Id))
            && (IsAmendment(document) || !pairedBefore.Contains(purchase.Expense.Id));

        var byNumber = purchases.Where(p => p.Number != null).ToLookup(p => (p.SupplierGstin, StrictNumber(p.Number)));
        foreach (var document in statement.Documents.Where(d => !pairs.ContainsKey(d) && d.SupplierGstin.Length > 0))
        {
            var gstin = IndianIds.Clean(document.SupplierGstin);
            // An amendment that renumbers a document still belongs to the purchase recorded under the number it had.
            string[] numbers = IsAmendment(document) && document.OriginalNumber is { } original ? [document.Number, original] : [document.Number];
            var best = numbers.SelectMany(n => byNumber[(gstin, StrictNumber(n))]).Distinct()
                .Where(p => Free(document, p))
                .OrderBy(p => Math.Abs(p.Taxable - document.Taxable) + Math.Abs(p.Tax - document.Tax))
                .ThenBy(p => Math.Abs((p.Date - document.Date).Days))
                .FirstOrDefault();
            if (best != null && used.Add(best.Expense.Id))
                pairs[document] = new Pairing(best, false, false);
        }

        foreach (var document in statement.Documents.Where(d => !pairs.ContainsKey(d) && d.SupplierGstin.Length > 0))
        {
            var loose = LooseNumber(document.Number);
            var best = purchases.FirstOrDefault(p => p.Number != null && p.SupplierGstin == IndianIds.Clean(document.SupplierGstin)
                && p.Date == document.Date.Date && LooseNumber(p.Number) == loose && Agrees(document, p) && Free(document, p));
            if (best != null && used.Add(best.Expense.Id))
                pairs[document] = new Pairing(best, true, false);
        }

        return pairs;
    }

    /// <summary>The credit on a matched document: the lower of the two figures, by head as that side gives them.</summary>
    private static (GstHeads Heads, decimal Cess) Lower(Gstr2bDocument d, Gstr2bPurchase p) =>
        p.Tax < d.Tax
            ? (new GstHeads(p.Igst, p.Cgst, p.Sgst), p.Cess)
            : (new GstHeads(d.Igst, d.Cgst, d.Sgst), d.Cess);

    private static (GstHeads Heads, decimal Cess) Taken(Gstr2bDocument d) =>
        (new GstHeads(-d.Igst, -d.Cgst, -d.Sgst), -d.Cess);

    /// <summary>True for a document from GSTR-2B's amendment tables, which changes a document an earlier GSTR-2B gave.</summary>
    private static bool IsAmendment(Gstr2bDocument d) => d.Section is "b2ba" or "cdnra" or "isda" or "ecoma";

    /// <summary>For an amendment, the version of its document the latest earlier GSTR-2B gave, with that GSTR-2B; null for any other document.</summary>
    private static (Gstr2bStatement Statement, Gstr2bDocument Document)? EarlierVersion(Gstr2bStatement statement, Gstr2bDocument document, IEnumerable<Gstr2bStatement> statements)
    {
        if (!IsAmendment(document))
            return null;

        var gstin = IndianIds.Clean(document.SupplierGstin);
        var numbers = new[] { document.Number, document.OriginalNumber ?? document.Number }.Select(StrictNumber).ToHashSet();
        foreach (var earlier in statements.Where(s => s.PeriodEnd < statement.PeriodStart).OrderByDescending(s => s.PeriodStart))
        {
            if (earlier.Documents.LastOrDefault(d => d.Kind == document.Kind && IndianIds.Clean(d.SupplierGstin) == gstin && numbers.Contains(StrictNumber(d.Number))) is { } version)
                return (earlier, version);
        }

        return null;
    }

    /// <summary>An amendment's credit less what the version an earlier GSTR-2B gave claimed there, as GSTR-2B counts only the difference; any other document's credit as it is.</summary>
    private static (GstHeads Heads, decimal Cess) LessEarlierVersion((GstHeads Heads, decimal Cess) claim, Gstr2bStatement statement, Gstr2bDocument document,
        IReadOnlyDictionary<Gstr2bStatement, Dictionary<Gstr2bDocument, Pairing>> pairings)
    {
        if (EarlierVersion(statement, document, pairings.Keys) is not { } found)
            return claim;

        var (earlier, version) = found;
        var rejected = earlier.Choices.Any(c => c.Key == KeyOf(version) && c.Kind == Gstr2bChoiceKind.RejectInIms);
        var (heads, cess) = !version.CreditAvailable || rejected ? (default(GstHeads), 0m)
            : version.IsCreditNote ? Taken(version)
            : pairings[earlier].TryGetValue(version, out var pairing) ? Lower(version, pairing.Purchase)
            : (default(GstHeads), 0m);
        return (claim.Heads - heads, claim.Cess - cess);
    }

    /// <summary>The GSTR-2B row's figures on the GST Returns page: the credit it offers, the documents still to check and the credit that can be claimed.</summary>
    public static GstReturnFigures Figures(GstReturnQuery query)
    {
        if (Find(query.Data, query.Registration, query.Return.PeriodStart, query.Return.PeriodEnd) is not { } statement)
            return new GstReturnFigures();

        var match = Match(query.Data, query.Registration, statement);
        var claim = match.Claim;
        return new GstReturnFigures
        {
            Lines =
            [
                new GstReturnLine("offered", "Credit GSTR-2B offers", Round(match.Offered)),
                new GstReturnLine("claim.igst", "IGST credit", Round(claim.Igst)),
                new GstReturnLine("claim.cgst", "CGST credit", Round(claim.Cgst)),
                new GstReturnLine("claim.sgst", "SGST credit", Round(claim.Sgst)),
                new GstReturnLine("claim.cess", "Cess credit", Round(match.ClaimCess)),
            ],
            Amount = Round(match.Offered),
            AmountKind = GstAmountKind.Offered,
            Credit = Round(match.ClaimTotal),
            Matched = match.ToCheck == 0,
            ToCheck = match.ToCheck,
            IsNil = statement.Documents.Count == 0,
        };
    }

    #endregion

    #region Changing the books

    /// <summary>True when a purchase can take GSTR-2B's figures: each tax GSTR-2B gives has a part on the purchase to go in, and it has a value to change.</summary>
    public static bool CanUseFigures(Gstr2bDocument d, Gstr2bPurchase p, TaxRegistration reg)
    {
        if (d.IsCreditNote || p.Taxable <= 0)
            return false;
        var heads = p.Expense.TaxParts.Where(t => t.AgencyId == reg.AgencyId).Select(t => GstReturnBooks.HeadOf(t.PartId, t.Name) ?? "cess").ToHashSet();
        return (d.Igst == 0 || heads.Contains("igst")) && (d.Cgst == 0 || heads.Contains("cgst"))
            && (d.Sgst == 0 || heads.Contains("sgst")) && (d.Cess == 0 || heads.Contains("cess"));
    }

    /// <summary>Changes a purchase to the taxable value and tax GSTR-2B gives for it; the difference in value goes on its largest line.</summary>
    public static void UseFigures(CompanyData data, TaxRegistration reg, Gstr2bPurchase purchase, Gstr2bDocument document)
    {
        var expense = purchase.Expense;
        var oldTotal = expense.Total;
        decimal? rate = !expense.IsPendingConversion && oldTotal != 0 ? expense.TotalUSD / oldTotal : null;

        var parts = expense.TaxParts.Select(p => p.Clone()).ToList();
        var gst = parts.Where(p => p.AgencyId == reg.AgencyId).ToList();
        var ratio = purchase.Taxable != 0 ? document.Taxable / purchase.Taxable : 1m;
        foreach (var part in gst)
            part.Taxable = Round(part.Taxable * ratio);

        foreach (var (head, amount) in new[] { ("igst", document.Igst), ("cgst", document.Cgst), ("sgst", document.Sgst), ("cess", document.Cess) })
        {
            var inHead = gst.Where(p => (GstReturnBooks.HeadOf(p.PartId, p.Name) ?? "cess") == head).ToList();
            if (inHead.Count == 0)
                continue;
            var before = inHead.Sum(p => p.Amount);
            var given = 0m;
            for (var i = 0; i < inHead.Count; i++)
            {
                var share = i == inHead.Count - 1
                    ? amount - given
                    : Round(before != 0 ? inHead[i].Amount * amount / before : amount / inHead.Count);
                inHead[i].Amount = share;
                given += share;
            }
        }

        decimal Charged(IEnumerable<RecordedTaxPart> list) => list.Where(p => !p.ReverseCharge).Sum(p => p.Amount);
        var taxChange = Charged(parts) - Charged(expense.TaxParts);
        var valueChange = document.Taxable - purchase.Taxable;
        var lineChange = valueChange + (expense.PricesIncludeTax ? taxChange : 0m);

        if (lineChange != 0)
        {
            var lines = expense.LineItems.Select(l => l.Clone()).ToList();
            if (lines.Count > 0)
            {
                var line = lines.Where(l => l.Quantity != 0).MaxBy(l => l.Subtotal) ?? lines[0];
                var quantity = line.Quantity == 0 ? 1m : line.Quantity;
                line.Quantity = quantity;
                line.UnitPrice += lineChange / quantity;
                expense.LineItems = lines;
            }
            else
            {
                var quantity = expense.Quantity == 0 ? 1m : expense.Quantity;
                expense.UnitPrice += lineChange / quantity;
            }

            expense.Amount += lineChange;
        }

        expense.TaxParts = parts;
        expense.TaxAmount += taxChange;
        expense.Total += valueChange + taxChange;
        expense.UpdatedAt = DateTime.UtcNow;
        UsdConversion.Apply(data, expense, rate ?? UsdConversion.CachedRate(expense.OriginalCurrency, expense.Date));
    }

    #endregion

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
