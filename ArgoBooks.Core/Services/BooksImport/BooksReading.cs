namespace ArgoBooks.Core.Services.BooksImport;

/// <summary>The steps the Xero and MYOB readers share once their files are read.</summary>
internal static class BooksReading
{
    /// <summary>A name as two records are matched by: trimmed, in lower case, with each run of spaces as one.</summary>
    public static string NameKey(string? name) =>
        string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    /// <summary>Adds a contact, or merges it into one already read under the same name, as the same business can be in a customer file and a supplier file.</summary>
    public static void AddContact(BooksExport export, BooksContact contact)
    {
        if (NameKey(contact.Name).Length == 0)
            return;

        var same = export.Contacts.FirstOrDefault(c => NameKey(c.Name) == NameKey(contact.Name));
        if (same == null)
        {
            export.Contacts.Add(contact);
            return;
        }

        same.SideKnown |= contact.SideKnown;
        same.IsCustomer |= contact.IsCustomer;
        same.IsSupplier |= contact.IsSupplier;
        same.LooksLikeCustomer |= contact.LooksLikeCustomer;
        same.LooksLikeSupplier |= contact.LooksLikeSupplier;
        foreach (var (get, set) in Fields)
        {
            if (get(same).Length == 0)
                set(same, get(contact));
        }
    }

    private static readonly (Func<BooksContact, string> Get, Action<BooksContact, string> Set)[] Fields =
    [
        (c => c.Email, (c, v) => c.Email = v), (c => c.Phone, (c, v) => c.Phone = v), (c => c.Street, (c, v) => c.Street = v),
        (c => c.City, (c, v) => c.City = v), (c => c.Region, (c, v) => c.Region = v), (c => c.PostalCode, (c, v) => c.PostalCode = v),
        (c => c.Country, (c, v) => c.Country = v), (c => c.TaxNumber, (c, v) => c.TaxNumber = v),
        (c => c.ContactPerson, (c, v) => c.ContactPerson = v), (c => c.Website, (c, v) => c.Website = v), (c => c.Notes, (c, v) => c.Notes = v)
    ];

    /// <summary>Decides whether each contact is a customer, a supplier or both, from its file, else its transactions, else its defaults, and adds anyone a transaction names who is in no contact file.</summary>
    public static void SettleContacts(BooksExport export)
    {
        var sold = new HashSet<string>(StringComparer.Ordinal);
        var bought = new HashSet<string>(StringComparer.Ordinal);
        foreach (var document in export.Documents.Where(d => d.State is BooksDocumentState.Open or BooksDocumentState.Draft))
            (document.IsSale ? sold : bought).Add(NameKey(document.ContactName));
        foreach (var entry in export.Money)
            (entry.MoneyIn ? sold : bought).Add(NameKey(entry.ContactName));
        sold.Remove("");
        bought.Remove("");

        foreach (var contact in export.Contacts.Where(c => !c.SideKnown))
        {
            var key = NameKey(contact.Name);
            contact.IsCustomer = sold.Contains(key);
            contact.IsSupplier = bought.Contains(key);
            if (!contact.IsCustomer && !contact.IsSupplier)
            {
                contact.IsSupplier = contact.LooksLikeSupplier;
                contact.IsCustomer = contact.LooksLikeCustomer || !contact.LooksLikeSupplier;
            }
        }

        foreach (var contact in export.Contacts.Where(c => c.SideKnown))
        {
            var key = NameKey(contact.Name);
            contact.IsCustomer |= sold.Contains(key);
            contact.IsSupplier |= bought.Contains(key);
        }

        var known = export.Contacts.Select(c => NameKey(c.Name)).ToHashSet(StringComparer.Ordinal);
        foreach (var name in export.Documents.Select(d => d.ContactName).Concat(export.Money.Select(m => m.ContactName)))
        {
            var key = NameKey(name);
            if (key.Length == 0 || !known.Add(key))
                continue;
            export.Contacts.Add(new BooksContact { Name = name.Trim(), SideKnown = true, IsCustomer = sold.Contains(key), IsSupplier = bought.Contains(key) });
        }
    }

    /// <summary>One line of a journal: its account, its amount before tax with debits positive, and its tax.</summary>
    public readonly record struct JournalLine(string Account, decimal Amount, decimal Tax, string? TaxCode, string Memo);

    /// <summary>Keeps a journal that only moves money between a bank account and income, expense or owner's accounts as money spent or received, and counts any other in a note, since Argo Books keeps no journals.</summary>
    public static void AddJournal(BooksExport export, DateTime date, string memo, IReadOnlyList<JournalLine> lines)
    {
        if (lines.Count == 0)
            return;

        if (export.Accounts.Count == 0)
        {
            export.Note(BooksNoteKind.JournalsNeedChart, 1);
            return;
        }

        var bank = lines.Where(l => export.ClassOf(l.Account) == BooksAccountClass.Bank).ToList();
        var others = lines.Except(bank).ToList();
        var net = bank.Sum(l => l.Amount + l.Tax);
        var moneyIn = net > 0;
        var fits = bank.Count > 0 && net != 0 && others.Count > 0 && others.All(l =>
            export.ClassOf(l.Account) is var cls
            && (cls == BooksAccountClass.Equity || cls == (moneyIn ? BooksAccountClass.Income : BooksAccountClass.Expense))
            && (moneyIn ? l.Amount < 0 : l.Amount > 0));
        if (!fits)
        {
            export.Note(BooksNoteKind.Journals, 1);
            return;
        }

        var entry = new BooksMoneyEntry { MoneyIn = moneyIn, Date = date, Memo = memo };
        foreach (var line in others)
        {
            entry.Lines.Add(new BooksLine
            {
                AccountCode = line.Account,
                Description = line.Memo.Length > 0 ? line.Memo : memo,
                Amount = Math.Abs(line.Amount),
                UnitPrice = Math.Abs(line.Amount),
                Tax = Math.Abs(line.Tax),
                TaxCode = line.TaxCode
            });
        }
        export.Money.Add(entry);
    }

    /// <summary>The notes every move from either program carries, about what neither one exports.</summary>
    public static void AddStandingNotes(BooksExport export)
    {
        export.Note(BooksNoteKind.PayrollHistory);
        export.Note(BooksNoteKind.BankReconciliation);
        if (export.Source == BooksSource.Xero)
            export.Note(BooksNoteKind.XeroBankTransactions);
        if (export.Documents.Any(d => d.State == BooksDocumentState.Open && d.AmountPaid > 0))
            export.Note(BooksNoteKind.NoPaymentDates);
        var unknown = export.Documents.Count(d => d.State == BooksDocumentState.Open && d.AmountPaid == null);
        if (unknown > 0)
            export.Note(BooksNoteKind.PaymentStatusUnknown, unknown);
        if (export.Items.Any(i => i.Stocked))
            export.Note(BooksNoteKind.StockOnHand);
    }
}
