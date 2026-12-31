namespace ArgoBooks.Core.Services.BooksImport;

/// <summary>Reads the text files MYOB AccountRight's File > Export Data writes (docs/sources/myob-import) into what Argo Books can bring in.</summary>
public static class MyobExportReader
{
    /// <summary>Which MYOB export a file is, from its column headings.</summary>
    public static BooksFileKind Recognize(string path) => BooksTable.Read(path) is { } table ? Kind(table) : BooksFileKind.Unknown;

    private static readonly string[] CustomerMarks = ["salesperson", "receiptmemo", "pricelevel", "usecustomerstaxcode", "termsmonthlycharge"];
    private static readonly string[] SupplierMarks = ["paymentmemo", "costperhour", "usesupplierstaxcode", "remittance", "reporttaxablepayments"];
    private static readonly string[] EmployeeMarks = ["taxfilenumber", "paybasis", "payfrequency", "employmentbasis", "dateofbirth", "wagesexpenseaccount", "superannuationfund"];
    private static readonly string[] JournalTaxKeys = ["taxcode", "taxamount", "inclusive", "taxbasreporting", "taxreporting", "debitextaxamount", "creditextaxamount"];

    internal static BooksFileKind Kind(BooksTable table)
    {
        bool Marked(string[] marks) => table.Keys.Any(k => marks.Any(m => k.StartsWith(m, StringComparison.Ordinal)));
        var dated = table.Has("date");

        if (table.HasAll("chequeaccount", "allocationaccountno"))
            return BooksFileKind.SpendMoney;
        if (table.HasAll("depositaccount", "allocationaccountno"))
            return BooksFileKind.ReceiveMoney;
        if (dated && table.Has("purchaseno"))
            return BooksFileKind.Bills;
        if (dated && table.Has("invoiceno") && table.Has("colastname", "cardid") && !table.Has("amountapplied", "extaxamountapplied"))
            return BooksFileKind.SalesInvoices;
        if (dated && table.Has("accountnumber") && table.Has("journalnumber", "memo"))
            return table.Has(JournalTaxKeys) ? BooksFileKind.Journals : BooksFileKind.TransactionJournals;
        if (table.HasAll("jobnumber", "jobname"))
            return BooksFileKind.Jobs;
        // Cards come before the accounts list, as a card's bank details are under Account Number and Account Name headings too.
        if (!dated && table.Has("colastname"))
        {
            var name = table.FileName;
            if (Marked(EmployeeMarks) || name.Contains("emp"))
                return BooksFileKind.Employees;
            if (Marked(CustomerMarks) || name.Contains("cust"))
                return BooksFileKind.Customers;
            if (Marked(SupplierMarks) || name.Contains("supp") || name.Contains("vend"))
                return BooksFileKind.Suppliers;
            return name.Contains("pers") ? BooksFileKind.OtherList : BooksFileKind.Contacts;
        }
        if (!dated && table.HasAll("accountnumber", "accountname"))
            return BooksFileKind.Accounts;
        if (!dated && table.HasAll("itemnumber", "itemname"))
            return BooksFileKind.Items;
        if (!dated && table.HasAll("taxcode", "rate"))
            return BooksFileKind.TaxCodes;
        if (table.Has("activityid", "slipid", "timesheetdate", "budget"))
            return BooksFileKind.OtherList;
        return BooksFileKind.Unknown;
    }

    /// <summary>Reads every file into one set of books. <paramref name="dayFirst"/> is how number-only dates read when a file does not settle it.</summary>
    public static BooksExport Read(IEnumerable<string> paths, bool dayFirst = true)
    {
        var export = new BooksExport { Source = BooksSource.Myob };
        var tables = new List<(BooksFileKind Kind, BooksTable Table)>();
        foreach (var path in paths)
        {
            if (BooksTable.Read(path) is { } table && Kind(table) is var kind and not BooksFileKind.Unknown)
                tables.Add((kind, table));
            else
                export.Note(BooksNoteKind.UnknownFiles, 1);
        }

        IEnumerable<BooksTable> Of(params BooksFileKind[] kinds) => tables.Where(t => kinds.Contains(t.Kind)).Select(t => t.Table);

        foreach (var table in Of(BooksFileKind.TaxCodes))
            ReadTaxCodes(export, table);
        foreach (var table in Of(BooksFileKind.Accounts))
            ReadAccounts(export, table);
        foreach (var (kind, table) in tables.Where(t => t.Kind is BooksFileKind.Contacts or BooksFileKind.Customers or BooksFileKind.Suppliers))
            ReadCards(export, table, kind);
        foreach (var table in Of(BooksFileKind.Items))
            ReadItems(export, table);
        foreach (var (kind, table) in tables.Where(t => t.Kind is BooksFileKind.SalesInvoices or BooksFileKind.Bills))
            ReadDocuments(export, table, kind == BooksFileKind.SalesInvoices, dayFirst);
        foreach (var (kind, table) in tables.Where(t => t.Kind is BooksFileKind.SpendMoney or BooksFileKind.ReceiveMoney))
            ReadMoney(export, table, kind == BooksFileKind.ReceiveMoney, dayFirst);
        foreach (var table in Of(BooksFileKind.Journals))
            ReadJournals(export, table, dayFirst);

        if (Of(BooksFileKind.TransactionJournals).Any())
            export.Note(BooksNoteKind.TransactionJournals);
        if (Of(BooksFileKind.Jobs).Any())
            export.Note(BooksNoteKind.Jobs);
        if (Of(BooksFileKind.Employees).Any())
            export.Note(BooksNoteKind.Employees);
        if (Of(BooksFileKind.OtherList).Any())
            export.Note(BooksNoteKind.OtherLists);

        BooksReading.SettleContacts(export);
        BooksReading.AddStandingNotes(export);
        return export;
    }

    private static void ReadTaxCodes(BooksExport export, BooksTable table)
    {
        foreach (var row in table.Rows)
        {
            var code = table.Text(row, "taxcode");
            if (code.Length > 0 && table.Amount(row, "rate") is { } rate)
                export.TaxRates[code] = rate;
        }
    }

    private static void ReadAccounts(BooksExport export, BooksTable table)
    {
        decimal bank = 0;
        var bankAccounts = 0;
        foreach (var row in table.Rows)
        {
            var number = export.AccountCode(table.Text(row, "accountnumber"));
            var name = table.Text(row, "accountname");
            if (number.Length == 0 || BooksTable.Flag(table.Text(row, "header")) || export.Account(number) != null)
                continue;

            var accountClass = ClassOf(table.Text(row, "accounttype"), number);
            var taxCode = table.Text(row, "taxcode");
            var inactive = BooksTable.Flag(table.Text(row, "inactiveaccount", "inactive"));
            export.Accounts.Add(new BooksAccount(number, name.Length > 0 ? name : number, accountClass, taxCode.Length > 0 ? taxCode : null, inactive));

            if (accountClass == BooksAccountClass.Bank && table.Amount(row, "balance") is { } balance)
            {
                bank += balance;
                bankAccounts++;
            }
        }

        // The export holds each account's balance on the day it was made, so the opening balance starts the day after.
        if (bankAccounts > 0)
            export.OpeningBalance = new BooksOpeningBalance(bank, File.GetLastWriteTime(table.Path).Date.AddDays(1), bankAccounts);
    }

    /// <summary>The kind of a MYOB account from its Account Type, or from its number when the type was not exported.</summary>
    internal static BooksAccountClass ClassOf(string type, string number) => BooksTable.Key(type) switch
    {
        "bank" => BooksAccountClass.Bank,
        "accountsreceivable" or "othercurrentasset" or "fixedasset" or "otherasset" or "asset" => BooksAccountClass.OtherAsset,
        "creditcard" or "accountspayable" or "othercurrentliability" or "longtermliability" or "otherliability" or "liability" => BooksAccountClass.Liability,
        "equity" => BooksAccountClass.Equity,
        "income" or "otherincome" => BooksAccountClass.Income,
        "costofsales" or "expense" or "otherexpense" => BooksAccountClass.Expense,
        _ => BooksExport.MyobClass(number, isBank: false)
    };

    /// <summary>A card's name as MYOB shows it: the company name alone, or a person's first name before their last.</summary>
    private static string CardName(BooksTable table, BooksRow row)
    {
        var last = table.Text(row, "colastname");
        var first = table.Text(row, "firstname");
        return first.Length > 0 && last.Length > 0 ? first + " " + last : last.Length > 0 ? last : first;
    }

    private static void ReadCards(BooksExport export, BooksTable table, BooksFileKind kind)
    {
        foreach (var row in table.Rows)
        {
            var name = CardName(table, row);
            if (name.Length == 0)
                continue;

            var taxNumber = table.Text(row, "abn");
            BooksReading.AddContact(export, new BooksContact
            {
                Name = name,
                Email = table.Text(row, "addr1email"),
                Phone = table.Text(row, "addr1phoneno1"),
                Street = string.Join(", ", Enumerable.Range(1, 4).Select(n => table.Text(row, $"addr1line{n}")).Where(l => l.Length > 0)),
                City = table.Text(row, "addr1city"),
                Region = table.Text(row, "addr1state"),
                PostalCode = table.Text(row, "addr1postcode"),
                Country = table.Text(row, "addr1country"),
                TaxNumber = taxNumber.Length > 0 ? taxNumber : table.Text(row, "taxidno"),
                ContactPerson = table.Text(row, "addr1contactname"),
                Website = table.Text(row, "addr1www"),
                Notes = table.Text(row, "notes"),
                Inactive = BooksTable.Flag(table.Text(row, "cardstatus")),
                SideKnown = kind != BooksFileKind.Contacts,
                IsCustomer = kind == BooksFileKind.Customers,
                IsSupplier = kind == BooksFileKind.Suppliers
            });
        }
    }

    private static void ReadItems(BooksExport export, BooksTable table)
    {
        foreach (var row in table.Rows)
        {
            var code = table.Text(row, "itemnumber");
            var name = table.Text(row, "itemname");
            if (code.Length == 0 || export.Items.Any(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase)))
                continue;

            var price = table.Amount(row, "sellingprice");
            // A selling price marked inclusive holds the tax, which comes off so every price is stored the same way.
            if (price is { } inclusive && BooksTable.Flag(table.Text(row, "sellpriceinclusive")))
                price = Math.Round(inclusive / (1 + RateOf(export, table.Text(row, "taxcodewhensold")) / 100m), 2, MidpointRounding.AwayFromZero);

            var income = table.Text(row, "incomeacct");
            var expense = table.Text(row, "expensecosacct");
            export.Items.Add(new BooksItem
            {
                Code = code,
                Name = name.Length > 0 ? name : code,
                Description = table.Text(row, "description"),
                SalePrice = price,
                CostPrice = table.Amount(row, "standardcost"),
                SalesAccount = income.Length > 0 ? export.AccountCode(income) : null,
                PurchaseAccount = expense.Length > 0 ? export.AccountCode(expense) : null,
                Sells = BooksTable.Flag(table.Text(row, "sell")),
                Buys = BooksTable.Flag(table.Text(row, "buy")),
                Stocked = BooksTable.Flag(table.Text(row, "inventory")),
                Inactive = BooksTable.Flag(table.Text(row, "inactiveitem"))
            });
        }
    }

    /// <summary>The rate of a tax code: from the exported tax code list, else MYOB's standard GST codes.</summary>
    private static decimal RateOf(BooksExport export, string code)
    {
        if (export.TaxRates.TryGetValue(code, out var rate))
            return rate;
        return code.ToUpperInvariant() switch
        {
            "GST" or "CAP" => 10m,
            "S15" or "S" => 15m,
            _ => 0m
        };
    }

    /// <summary>Splits rows into transactions at each blank line, and wherever the number or card changes in case the blank lines were lost.</summary>
    private static List<List<BooksRow>> Transactions(BooksTable table, Func<BooksRow, string> number, Func<BooksRow, string> card)
    {
        var groups = new List<List<BooksRow>>();
        List<BooksRow>? current = null;
        string currentNumber = "", currentCard = "";
        foreach (var row in table.Rows)
        {
            var rowNumber = number(row);
            var rowCard = card(row);
            var changed = (rowNumber.Length > 0 && currentNumber.Length > 0 && rowNumber != currentNumber)
                          || (rowCard.Length > 0 && currentCard.Length > 0 && !string.Equals(rowCard, currentCard, StringComparison.OrdinalIgnoreCase));
            if (current == null || row.AfterBlank || changed)
            {
                current = [];
                groups.Add(current);
                currentNumber = "";
                currentCard = "";
            }
            current.Add(row);
            if (rowNumber.Length > 0)
                currentNumber = rowNumber;
            if (rowCard.Length > 0)
                currentCard = rowCard;
        }

        return groups;
    }

    /// <summary>An amount before tax, from its ex-tax column, else from the amount less its tax when the transaction is marked inclusive.</summary>
    private static decimal ExTax(BooksTable table, BooksRow row, bool inclusive, decimal tax, string exKey, string incKey, string plainKey)
    {
        if (table.Has(exKey))
            return table.Amount(row, exKey) ?? 0m;
        if (!table.Has(plainKey) && table.Has(incKey))
            return (table.Amount(row, incKey) ?? 0m) - tax;
        var amount = table.Amount(row, plainKey) ?? 0m;
        return inclusive && !table.Has(incKey) ? amount - tax : amount;
    }

    private static void ReadDocuments(BooksExport export, BooksTable table, bool isSale, bool dayFirst)
    {
        dayFirst = BooksTable.DayFirst(table.Rows.Select(r => table.Text(r, "date")), dayFirst);
        var numberKey = isSale ? "invoiceno" : "purchaseno";
        var itemLayout = table.Has("itemnumber");

        foreach (var rows in Transactions(table, r => table.Text(r, numberKey), r => CardName(table, r)))
        {
            var first = rows[0];
            var date = BooksTable.ParseDate(table.Text(first, "date"), dayFirst);
            if (date == null)
                continue;

            var inclusive = BooksTable.Flag(table.Text(first, "inclusive"));
            var document = new BooksDocument
            {
                IsSale = isSale,
                Number = table.Text(first, numberKey),
                ContactName = CardName(table, first),
                Date = date.Value,
                Reference = table.Text(first, isSale ? "customerpo" : "supplierinvoiceno"),
                Currency = table.Text(first, "currencycode") is { Length: > 0 } currency ? currency : null
            };

            foreach (var row in rows)
            {
                var tax = table.Amount(row, "taxamount") ?? 0m;
                var line = itemLayout ? ItemLine(table, row, inclusive, tax) : AccountLine(export, table, row, inclusive, tax);
                if (line != null)
                    document.Lines.Add(line);
            }

            var freightTax = table.Amount(first, "freighttaxamount") ?? 0m;
            document.Freight = ExTax(table, first, inclusive, freightTax, "freightextaxamount", "inctaxfreightamount", "freightamount");
            document.FreightTax = freightTax;
            document.Tax = document.Lines.Sum(l => l.Tax) + freightTax;
            document.Total = document.Lines.Sum(l => l.Amount) + document.Freight + document.Tax;
            document.AmountPaid = table.Amount(first, "amountpaid");
            document.DueDate = DueDate(table, first, document.Date);

            var status = table.Text(first, isSale ? "salestatus" : "purchasestatus").ToUpperInvariant();
            document.State = status is "O" or "Q" ? BooksDocumentState.QuoteOrOrder
                : document.Total < 0 ? BooksDocumentState.CreditNote
                : BooksDocumentState.Open;
            if (document.State == BooksDocumentState.QuoteOrOrder)
                export.Note(BooksNoteKind.QuotesAndOrders, 1);
            else if (document.State == BooksDocumentState.CreditNote)
                export.Note(BooksNoteKind.CreditNotes, 1);
            export.Documents.Add(document);
        }
    }

    /// <summary>A line of an item sale or purchase, whose price and total MYOB writes before tax unless the inclusive columns were exported.</summary>
    private static BooksLine? ItemLine(BooksTable table, BooksRow row, bool inclusive, decimal tax)
    {
        var code = table.Text(row, "itemnumber");
        var description = table.Text(row, "description");
        var quantity = table.Amount(row, "quantity", "billed", "received") ?? 1m;
        var price = table.Amount(row, "price");
        var total = table.Amount(row, "total");
        if (inclusive && price == null && table.Amount(row, "inctaxprice") is { } incPrice && quantity != 0)
            price = Math.Round(incPrice - tax / quantity, 4);
        if (inclusive && total == null && table.Amount(row, "inctaxtotal") is { } incTotal)
            total = incTotal - tax;
        if (code.Length == 0 && description.Length == 0 && total == null)
            return null;

        if (quantity == 0)
            quantity = 1;
        var amount = total ?? Math.Round(quantity * (price ?? 0m), 2, MidpointRounding.AwayFromZero);
        var unit = price ?? amount / quantity;
        return new BooksLine
        {
            ItemCode = code.Length > 0 ? code : null,
            Description = description,
            Quantity = quantity,
            UnitPrice = unit,
            Discount = Math.Max(0m, Math.Round(quantity * unit, 2, MidpointRounding.AwayFromZero) - amount),
            Amount = amount,
            Tax = tax,
            TaxCode = table.Text(row, "taxcode") is { Length: > 0 } taxCode ? taxCode : null
        };
    }

    /// <summary>A line of a service, professional or miscellaneous sale or purchase, which posts an amount to an account.</summary>
    private static BooksLine? AccountLine(BooksExport export, BooksTable table, BooksRow row, bool inclusive, decimal tax)
    {
        var account = table.Text(row, "accountno", "accountnumber");
        var description = table.Text(row, "description");
        if (account.Length == 0 && description.Length == 0)
            return null;

        var amount = ExTax(table, row, inclusive, tax, "extaxamount", "inctaxamount", "amount");
        return new BooksLine
        {
            AccountCode = account.Length > 0 ? export.AccountCode(account) : null,
            Description = description,
            UnitPrice = amount,
            Amount = amount,
            Tax = tax,
            TaxCode = table.Text(row, "taxcode") is { Length: > 0 } taxCode ? taxCode : null
        };
    }

    /// <summary>When a sale or purchase falls due under the terms it was exported with, or null when the export left them out.</summary>
    internal static DateTime? DueDate(BooksTable table, BooksRow row, DateTime date)
    {
        var code = table.Text(row, "termspaymentisdue", "paymentisdue");
        if (code.Length == 0)
            return null;
        var days = (int)(table.Amount(row, "termsbalanceduedays", "balanceduedays") ?? 0m);
        DateTime DayOf(DateTime month) => new(month.Year, month.Month, Math.Clamp(days, 1, DateTime.DaysInMonth(month.Year, month.Month)));
        var endOfMonth = new DateTime(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month));

        return code switch
        {
            "0" or "1" => date,
            "2" => date.AddDays(days),
            "3" => DayOf(date) is var due && due >= date ? due : DayOf(date.AddMonths(1)),
            "4" => endOfMonth.AddDays(days),
            "5" => DayOf(date.AddMonths(1)),
            _ => null
        };
    }

    private static void ReadMoney(BooksExport export, BooksTable table, bool moneyIn, bool dayFirst)
    {
        dayFirst = BooksTable.DayFirst(table.Rows.Select(r => table.Text(r, "date")), dayFirst);
        var numberKey = moneyIn ? "idno" : "chequeno";

        foreach (var rows in Transactions(table, r => table.Text(r, numberKey), r => CardName(table, r)))
        {
            var first = rows[0];
            if (BooksTable.ParseDate(table.Text(first, "date"), dayFirst) is not { } date)
                continue;

            var inclusive = BooksTable.Flag(table.Text(first, "inclusive"));
            var memo = table.Text(first, "memo");
            var entry = new BooksMoneyEntry
            {
                MoneyIn = moneyIn,
                Date = date,
                ContactName = CardName(table, first),
                Reference = table.Text(first, numberKey),
                Memo = memo,
                Currency = table.Text(first, "currencycode") is { Length: > 0 } currency ? currency : null
            };

            foreach (var row in rows)
            {
                var account = table.Text(row, "allocationaccountno");
                if (account.Length == 0)
                    continue;
                var tax = table.Amount(row, "taxamount") ?? 0m;
                var amount = ExTax(table, row, inclusive, tax, "extaxamount", "inctaxamount", "amount");
                var lineMemo = table.Text(row, "allocationmemo");
                entry.Lines.Add(new BooksLine
                {
                    AccountCode = export.AccountCode(account),
                    Description = lineMemo.Length > 0 ? lineMemo : memo,
                    UnitPrice = amount,
                    Amount = amount,
                    Tax = tax,
                    TaxCode = table.Text(row, "taxcode") is { Length: > 0 } taxCode ? taxCode : null
                });
            }

            if (entry.Lines.Count > 0)
                export.Money.Add(entry);
        }
    }

    /// <summary>Reads general journal entries, in either the debit and credit columns of older versions or the amount and Is Credit flag of current ones.</summary>
    private static void ReadJournals(BooksExport export, BooksTable table, bool dayFirst)
    {
        dayFirst = BooksTable.DayFirst(table.Rows.Select(r => table.Text(r, "date")), dayFirst);
        foreach (var rows in Transactions(table, r => table.Text(r, "journalnumber"), _ => ""))
        {
            var first = rows[0];
            if (BooksTable.ParseDate(table.Text(first, "date"), dayFirst) is not { } date)
                continue;

            var inclusive = BooksTable.Flag(table.Text(first, "inclusive"));
            var lines = new List<BooksReading.JournalLine>();
            foreach (var row in rows)
            {
                var account = table.Text(row, "accountnumber");
                if (account.Length == 0)
                    continue;

                var tax = Math.Abs(table.Amount(row, "taxamount") ?? 0m);
                decimal amount;
                if (table.Has("debitextaxamount", "creditextaxamount"))
                    amount = (table.Amount(row, "debitextaxamount") ?? 0m) - (table.Amount(row, "creditextaxamount") ?? 0m);
                else
                {
                    var value = Math.Abs(table.Amount(row, "amount") ?? 0m);
                    if (inclusive)
                        value -= tax;
                    amount = table.Text(row, "iscredit").Equals("Y", StringComparison.OrdinalIgnoreCase) ? -value : value;
                }

                lines.Add(new BooksReading.JournalLine(export.AccountCode(account), amount, amount < 0 ? -tax : tax,
                    table.Text(row, "taxcode") is { Length: > 0 } code ? code : null, table.Text(row, "allocationmemo")));
            }

            BooksReading.AddJournal(export, date, table.Text(first, "memo"), lines);
        }
    }
}
