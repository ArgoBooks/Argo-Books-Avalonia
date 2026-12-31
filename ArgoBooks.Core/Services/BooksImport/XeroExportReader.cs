using System.Globalization;

namespace ArgoBooks.Core.Services.BooksImport;

/// <summary>Reads the CSV exports and reports Xero produces (docs/sources/xero-import) into what Argo Books can bring in.</summary>
public static class XeroExportReader
{
    /// <summary>Which Xero export a file is, from its column headings.</summary>
    public static BooksFileKind Recognize(string path) => BooksTable.Read(path) is { } table ? Kind(table) : BooksFileKind.Unknown;

    internal static BooksFileKind Kind(BooksTable table)
    {
        if (table.HasAll("invoicenumber", "contactname") && table.Has("invoicedate"))
            return IsBillsFile(table) ? BooksFileKind.Bills : BooksFileKind.SalesInvoices;
        if (table.HasAll("itemcode", "itemname"))
            return BooksFileKind.Items;
        if (table.HasAll("code", "name", "type") && table.Has("taxcode", "dashboard", "expenseclaims", "enablepayments", "reportingname"))
            return BooksFileKind.Accounts;
        if (table.HasAll("narration", "accountcode", "amount"))
            return BooksFileKind.Journals;
        if (table.Has("contactname") && table.Has("emailaddress", "firstname", "poaddressline1", "phonenumber", "taxnumber"))
            return table.FileName.Contains("supplier") ? BooksFileKind.Suppliers
                : table.FileName.Contains("customer") ? BooksFileKind.Customers
                : BooksFileKind.Contacts;
        if (TrialBalanceHeading(table) >= 0)
            return BooksFileKind.TrialBalance;
        return BooksFileKind.Unknown;
    }

    /// <summary>Whether an invoice-shaped file holds bills: from its Type column, else from the branding theme only sales have, else from its name.</summary>
    private static bool IsBillsFile(BooksTable table)
    {
        var types = table.Rows.Select(r => table.Text(r, "type").ToLowerInvariant()).Where(t => t.Length > 0).ToList();
        if (types.Count > 0)
            return types.Count(IsBillType) * 2 > types.Count;
        if (table.Has("brandingtheme"))
            return false;
        var name = table.FileName;
        return name.Contains("bill") || name.Contains("purchase") || name.Contains("payable");
    }

    private static bool IsBillType(string type) => type.Contains("bill") || type.Contains("accpay") || type.Contains("purchase");

    /// <summary>Reads every file into one set of books. <paramref name="dayFirst"/> is how number-only dates read when a file does not settle it.</summary>
    public static BooksExport Read(IEnumerable<string> paths, bool dayFirst = true)
    {
        var export = new BooksExport { Source = BooksSource.Xero };
        var tables = new List<(BooksFileKind Kind, BooksTable Table)>();
        foreach (var path in paths)
        {
            if (BooksTable.Read(path) is { } table && Kind(table) is var kind and not BooksFileKind.Unknown)
                tables.Add((kind, table));
            else
                export.Note(BooksNoteKind.UnknownFiles, 1);
        }

        // The chart comes first, since the other files are read against its accounts.
        foreach (var (_, table) in tables.Where(t => t.Kind == BooksFileKind.Accounts))
            ReadAccounts(export, table);
        foreach (var (kind, table) in tables.Where(t => t.Kind is BooksFileKind.Contacts or BooksFileKind.Customers or BooksFileKind.Suppliers))
            ReadContacts(export, table, kind);
        foreach (var (_, table) in tables.Where(t => t.Kind == BooksFileKind.Items))
            ReadItems(export, table);
        foreach (var (kind, table) in tables.Where(t => t.Kind is BooksFileKind.SalesInvoices or BooksFileKind.Bills))
            ReadDocuments(export, table, kind == BooksFileKind.SalesInvoices, dayFirst);
        foreach (var (_, table) in tables.Where(t => t.Kind == BooksFileKind.Journals))
            ReadJournals(export, table, dayFirst);
        foreach (var (_, table) in tables.Where(t => t.Kind == BooksFileKind.TrialBalance))
            ReadTrialBalance(export, table);

        BooksReading.SettleContacts(export);
        BooksReading.AddStandingNotes(export);
        return export;
    }

    private static void ReadAccounts(BooksExport export, BooksTable table)
    {
        foreach (var row in table.Rows)
        {
            var name = table.Text(row, "name");
            var code = table.Text(row, "code");
            if (name.Length == 0)
                continue;
            if (code.Length == 0)
                code = name;
            if (export.Account(code) != null)
                continue;

            var taxCode = table.Text(row, "taxcode");
            export.Accounts.Add(new BooksAccount(code, name, ClassOf(table.Text(row, "type")), taxCode.Length > 0 ? taxCode : null));
        }
    }

    /// <summary>The kind of a Xero account from its Type, as listed on Xero's chart of accounts page.</summary>
    internal static BooksAccountClass ClassOf(string type) => BooksTable.Key(type) switch
    {
        "bank" => BooksAccountClass.Bank,
        "revenue" or "sales" or "otherincome" => BooksAccountClass.Income,
        "directcosts" or "expense" or "overhead" or "overheads" or "depreciation" => BooksAccountClass.Expense,
        "equity" => BooksAccountClass.Equity,
        "currentliability" or "liability" or "noncurrentliability" or "termliability" => BooksAccountClass.Liability,
        "currentasset" or "fixedasset" or "inventory" or "noncurrentasset" or "prepayment" => BooksAccountClass.OtherAsset,
        _ => BooksAccountClass.Unknown
    };

    private static void ReadContacts(BooksExport export, BooksTable table, BooksFileKind kind)
    {
        foreach (var row in table.Rows)
        {
            var name = table.Text(row, "contactname");
            if (name.Length == 0)
                continue;

            var person = string.Join(' ', new[] { table.Text(row, "firstname"), table.Text(row, "lastname") }.Where(p => p.Length > 0));
            var po = table.Text(row, "poaddressline1").Length > 0 || table.Text(row, "pocity").Length > 0;
            var prefix = po ? "po" : "sa";
            var phone = string.Join(' ', new[] { table.Text(row, "phonecountrycode", "phonecountry"), table.Text(row, "phoneareacode", "phonearea"), table.Text(row, "phonenumber") }.Where(p => p.Length > 0));
            if (phone.Length == 0)
                phone = table.Text(row, "mobilenumber");

            BooksReading.AddContact(export, new BooksContact
            {
                Name = name,
                Email = table.Text(row, "emailaddress"),
                Phone = phone,
                Street = string.Join(", ", Enumerable.Range(1, 4).Select(n => table.Text(row, $"{prefix}addressline{n}")).Where(l => l.Length > 0)),
                City = table.Text(row, prefix + "city"),
                Region = table.Text(row, prefix + "region"),
                PostalCode = table.Text(row, prefix + "postalcode", prefix + "zipcode"),
                Country = table.Text(row, prefix + "country"),
                TaxNumber = table.Text(row, "taxnumber"),
                ContactPerson = person,
                Website = table.Text(row, "website"),
                SideKnown = kind != BooksFileKind.Contacts,
                IsCustomer = kind == BooksFileKind.Customers,
                IsSupplier = kind == BooksFileKind.Suppliers,
                LooksLikeCustomer = new[] { "accountsreceivabletaxcodename", "salesaccount", "defaulttaxsales", "duedatesalesday" }.Any(k => table.Text(row, k).Length > 0),
                LooksLikeSupplier = new[] { "accountspayabletaxcodename", "purchasesaccount", "defaulttaxbills", "duedatebillday" }.Any(k => table.Text(row, k).Length > 0)
            });
        }
    }

    private static void ReadItems(BooksExport export, BooksTable table)
    {
        foreach (var row in table.Rows)
        {
            var code = table.Text(row, "itemcode");
            var name = table.Text(row, "itemname");
            if (code.Length == 0 && name.Length == 0)
                continue;
            if (export.Items.Any(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase)))
                continue;

            var salesAccount = table.Text(row, "salesaccount");
            var purchaseAccount = table.Text(row, "purchasesaccount");
            var salePrice = table.Amount(row, "salesunitprice");
            var costPrice = table.Amount(row, "purchasesunitprice");
            var description = table.Text(row, "salesdescription");
            export.Items.Add(new BooksItem
            {
                Code = code.Length > 0 ? code : name,
                Name = name.Length > 0 ? name : code,
                Description = description.Length > 0 ? description : table.Text(row, "purchasesdescription"),
                SalePrice = salePrice,
                CostPrice = costPrice,
                SalesAccount = salesAccount.Length > 0 ? salesAccount : null,
                PurchaseAccount = purchaseAccount.Length > 0 ? purchaseAccount : null,
                Sells = salePrice != null || salesAccount.Length > 0,
                Buys = costPrice != null || purchaseAccount.Length > 0,
                Stocked = table.Text(row, "inventoryassetaccount").Length > 0
            });
        }
    }

    /// <summary>Reads invoices or bills, which Xero writes one line to a row with the invoice's own details repeated on each.</summary>
    private static void ReadDocuments(BooksExport export, BooksTable table, bool salesFile, bool dayFirst)
    {
        dayFirst = BooksTable.DayFirst(table.Rows.SelectMany(r => new[] { table.Text(r, "invoicedate"), table.Text(r, "duedate") }), dayFirst);

        var groups = new List<List<BooksRow>>();
        var keys = new Dictionary<string, List<BooksRow>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in table.Rows)
        {
            var number = table.Text(row, "invoicenumber");
            var key = number.Length > 0
                ? number + "|" + BooksReading.NameKey(table.Text(row, "contactname"))
                : string.Join("|", table.Text(row, "contactname"), table.Text(row, "invoicedate"), table.Text(row, "reference"), groups.Count);
            if (!keys.TryGetValue(key, out var group))
            {
                keys[key] = group = [];
                groups.Add(group);
            }
            group.Add(row);
        }

        foreach (var group in groups)
        {
            var first = group[0];
            var type = table.Text(first, "type").ToLowerInvariant();
            var isSale = type.Length > 0 ? !IsBillType(type) : salesFile;
            var number = table.Text(first, "invoicenumber");
            if (number.Length > 0 && export.Documents.Any(d => d.IsSale == isSale && d.Number == number && BooksReading.NameKey(d.ContactName) == BooksReading.NameKey(table.Text(first, "contactname"))))
                continue;

            var document = new BooksDocument
            {
                IsSale = isSale,
                Number = number,
                ContactName = table.Text(first, "contactname"),
                Date = BooksTable.ParseDate(table.Text(first, "invoicedate"), dayFirst) ?? DateTime.MinValue,
                DueDate = BooksTable.ParseDate(table.Text(first, "duedate"), dayFirst),
                Reference = table.Text(first, "reference"),
                Currency = NullIfEmpty(table.Text(first, "currency", "currencycode"))
            };
            if (document.Date == DateTime.MinValue)
                continue;

            foreach (var row in group)
            {
                if (ReadLine(table, row) is { } line)
                    document.Lines.Add(line);
            }

            var lineSum = document.Lines.Sum(l => l.Amount);
            var lineTax = document.Lines.Sum(l => l.Tax);
            document.Tax = table.Amount(first, "taxtotal") ?? lineTax;
            var total = table.Amount(first, "total");
            // Xero leaves out whether the amounts held the tax, but the total says: lines that add up to it on their own held it.
            document.PricesIncludeTax = total is { } given && document.Tax != 0
                                        && Math.Abs(lineSum + document.Tax - given) > 0.02m && Math.Abs(lineSum - given) <= 0.02m;
            document.Total = total ?? (document.PricesIncludeTax ? lineSum : lineSum + document.Tax);

            var paid = table.Amount(first, "invoiceamountpaid", "amountpaid");
            var due = table.Amount(first, "invoiceamountdue", "amountdue");
            var status = BooksTable.Key(table.Text(first, "status"));
            document.AmountPaid = paid ?? (due is { } owed ? document.Total - owed : status == "paid" ? document.Total : null);
            document.State = type.Contains("credit") || document.Total < 0 ? BooksDocumentState.CreditNote
                : status is "voided" or "void" or "deleted" ? BooksDocumentState.Void
                : status is "draft" or "submitted" or "awaitingapproval" ? BooksDocumentState.Draft
                : BooksDocumentState.Open;
            Count(export, document);
            export.Documents.Add(document);
        }
    }

    /// <summary>Counts what will not come in, so the window can say so before anything is saved.</summary>
    private static void Count(BooksExport export, BooksDocument document)
    {
        switch (document.State)
        {
            case BooksDocumentState.CreditNote:
                export.Note(BooksNoteKind.CreditNotes, 1);
                break;
            case BooksDocumentState.Void:
                export.Note(BooksNoteKind.VoidedDocuments, 1);
                break;
            case BooksDocumentState.Draft when !document.IsSale:
                export.Note(BooksNoteKind.DraftBills, 1);
                break;
        }
    }

    private static BooksLine? ReadLine(BooksTable table, BooksRow row)
    {
        var description = table.Text(row, "description");
        var quantity = table.Amount(row, "quantity") ?? 1m;
        var unit = table.Amount(row, "unitamount");
        var given = table.Amount(row, "lineamount");
        var itemCode = table.Text(row, "inventoryitemcode", "itemcode");
        if (description.Length == 0 && unit == null && given == null && itemCode.Length == 0)
            return null;

        if (quantity == 0)
            quantity = 1;
        var gross = Math.Round(quantity * (unit ?? 0m), 2, MidpointRounding.AwayFromZero);
        var percent = table.Amount(row, "discount") ?? 0m;
        var amount = given ?? Math.Round(gross * (1 - percent / 100m), 2, MidpointRounding.AwayFromZero);
        if (unit == null)
        {
            unit = amount / quantity;
            gross = amount;
        }

        return new BooksLine
        {
            ItemCode = NullIfEmpty(itemCode),
            AccountCode = NullIfEmpty(table.Text(row, "accountcode")),
            Description = description,
            Quantity = quantity,
            UnitPrice = unit.Value,
            Discount = Math.Max(0m, gross - amount),
            Amount = amount,
            Tax = table.Amount(row, "taxamount") ?? 0m,
            TaxCode = NullIfEmpty(table.Text(row, "taxtype", "taxrate"))
        };
    }

    /// <summary>Reads a manual journal file in Xero's import layout, where a row with no narration or date carries on the journal above it.</summary>
    private static void ReadJournals(BooksExport export, BooksTable table, bool dayFirst)
    {
        dayFirst = BooksTable.DayFirst(table.Rows.Select(r => table.Text(r, "date")), dayFirst);

        var lines = new List<BooksReading.JournalLine>();
        var date = DateTime.MinValue;
        var memo = "";
        void Flush()
        {
            if (date != DateTime.MinValue)
                BooksReading.AddJournal(export, date, memo, lines);
            lines = [];
        }

        foreach (var row in table.Rows)
        {
            var narration = table.Text(row, "narration");
            var dateText = table.Text(row, "date");
            if (narration.Length > 0 || dateText.Length > 0)
            {
                Flush();
                memo = narration;
                date = BooksTable.ParseDate(dateText, dayFirst) ?? DateTime.MinValue;
            }

            var account = table.Text(row, "accountcode");
            if (account.Length > 0 && table.Amount(row, "amount") is { } amount)
                lines.Add(new BooksReading.JournalLine(account, amount, 0m, null, table.Text(row, "description")));
        }
        Flush();
    }

    /// <summary>The row of a Trial Balance report with its Account, Debit and Credit headings, or -1 when the file is not one.</summary>
    internal static int TrialBalanceHeading(BooksTable table)
    {
        var named = table.FileName.Contains("trial");
        for (var i = 0; i < Math.Min(table.All.Count, 15); i++)
        {
            var keys = table.All[i].Cells.Select(BooksTable.Key).ToList();
            if (keys.Contains("trialbalance"))
                named = true;
            if (named && keys.Contains("account") && keys.Any(k => k.Contains("debit")) && keys.Any(k => k.Contains("credit")))
                return i;
        }

        return -1;
    }

    /// <summary>Takes the bank accounts' balances from a Trial Balance as the money in the bank on the day the report is at.</summary>
    private static void ReadTrialBalance(BooksExport export, BooksTable table)
    {
        var heading = TrialBalanceHeading(table);
        var keys = table.All[heading].Cells.Select(BooksTable.Key).ToList();
        var account = keys.IndexOf("account");
        var code = keys.FindIndex(k => k is "accountcode" or "code");
        int Pick(string side) =>
            keys.FindIndex(k => k.Contains(side) && (k.Contains("yeartodate") || k.Contains("ytd"))) is var ytd and >= 0 ? ytd : keys.FindIndex(k => k.Contains(side));
        var debit = Pick("debit");
        var credit = Pick("credit");

        var date = table.All.Take(heading).SelectMany(r => r.Cells).Select(AsAtDate).FirstOrDefault(d => d != null)
                   ?? File.GetLastWriteTime(table.Path).Date;

        if (export.Accounts.Count == 0)
        {
            export.Note(BooksNoteKind.BalancesNeedChart);
            return;
        }

        decimal bank = 0;
        var bankAccounts = 0;
        var others = 0;
        foreach (var row in table.All.Skip(heading + 1))
        {
            var name = BooksTable.Text(row, account);
            if (name.Length == 0 || name.StartsWith("Total", StringComparison.OrdinalIgnoreCase))
                continue;

            var balance = (BooksTable.ParseAmount(BooksTable.Text(row, debit)) ?? 0m) - (BooksTable.ParseAmount(BooksTable.Text(row, credit)) ?? 0m);
            var found = (code >= 0 ? export.Account(BooksTable.Text(row, code)) : null) ?? AccountNamed(export, name);
            if (found?.Class == BooksAccountClass.Bank)
            {
                bank += balance;
                bankAccounts++;
            }
            else if (found?.Class is BooksAccountClass.OtherAsset or BooksAccountClass.Liability or BooksAccountClass.Equity && balance != 0)
                others++;
        }

        // The report's balance holds the whole of its last day, so the opening balance starts the day after.
        if (bankAccounts > 0)
            export.OpeningBalance = new BooksOpeningBalance(bank, date.AddDays(1), bankAccounts);
        if (others > 0)
            export.Note(BooksNoteKind.OtherBalances, others);
    }

    /// <summary>The chart's account a report row names, written as "Name (code)" or by its name alone.</summary>
    private static BooksAccount? AccountNamed(BooksExport export, string text)
    {
        var open = text.LastIndexOf('(');
        if (open > 0 && text.EndsWith(')') && export.Account(text[(open + 1)..^1]) is { } byCode)
            return byCode;
        var name = open > 0 && text.EndsWith(')') ? text[..open].Trim() : text;
        return export.Accounts.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The date in a report's "As at 31 December 2026" line, or null.</summary>
    private static DateTime? AsAtDate(string cell)
    {
        var at = cell.IndexOf("as at", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return null;
        var text = cell[(at + 5)..].Trim();
        return DateTime.TryParseExact(text, ["d MMMM yyyy", "dd MMMM yyyy", "d MMM yyyy", "dd MMM yyyy", "MMMM d, yyyy"],
            CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            ? date.Date
            : BooksTable.ParseDate(text, dayFirst: true);
    }

    private static string? NullIfEmpty(string text) => text.Length > 0 ? text : null;
}
