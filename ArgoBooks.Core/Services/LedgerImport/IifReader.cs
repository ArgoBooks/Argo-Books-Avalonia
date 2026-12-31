using System.Globalization;
using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.LedgerImport;

/// <summary>Reads an IIF file from QuickBooks Desktop or Reckon Accounts: its lists and its transactions, following Intuit's IIF Import Kit.</summary>
public sealed partial class IifReader
{
    private readonly LedgerText _t;
    private readonly LedgerFile _file = new();
    private readonly Dictionary<string, string[]> _headers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Type, decimal? Rate)> _itemTypes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _otherLists = new(StringComparer.OrdinalIgnoreCase);
    private bool _dayFirst;
    private int _depositsOfPayments;
    private int _itemsWithStock;

    private IifReader(LedgerText t) => _t = t;

    /// <summary>True when the text reads as an IIF file: tab-separated rows under a header row that starts with an exclamation mark.</summary>
    public static bool IsIif(string text)
    {
        var first = text.Split('\n').Select(l => l.Trim().TrimStart('\uFEFF')).FirstOrDefault(l => l.Length > 0);
        return first != null && first.StartsWith('!') && first.Contains('\t');
    }

    /// <summary>Reads the file's text into the shared shape, noting what cannot come in.</summary>
    public static LedgerFile Read(string text, string fileName, LedgerText? t = null) => Read([(text, fileName)], t);

    /// <summary>Reads several files as one, so transactions find the accounts and items a separate list file declares.</summary>
    public static LedgerFile Read(IEnumerable<(string Text, string FileName)> files, LedgerText? t = null)
    {
        var reader = new IifReader(t ?? new LedgerText());
        var texts = new List<string>();
        foreach (var (text, fileName) in files)
        {
            reader._file.FileNames.Add(fileName);
            texts.Add(text);
        }
        reader.ReadAll(string.Join("\n", texts));
        return reader._file;
    }

    private sealed record Row(string Keyword, Dictionary<string, string> Values)
    {
        public string this[string column] => Values.TryGetValue(column, out var value) ? value : string.Empty;
    }

    private void ReadAll(string text)
    {
        _file.Source = LedgerSource.QuickBooksDesktop;
        var rows = Rows(text);
        _dayFirst = DatesAreDayFirst(rows);

        foreach (var row in rows.Where(r => r.Keyword == "ACCNT"))
            Account(row);

        List<Row>? transaction = null;
        foreach (var row in rows)
        {
            switch (row.Keyword)
            {
                case "HDR":
                    if (row["PROD"].Contains("Reckon", StringComparison.OrdinalIgnoreCase))
                        _file.Source = LedgerSource.Reckon;
                    break;
                case "ACCNT":
                    break;
                case "CUST":
                    _file.Customers.Add(Contact(row, "BADDR"));
                    break;
                case "VEND":
                    _file.Suppliers.Add(Contact(row, "ADDR"));
                    break;
                case "INVITEM":
                    Item(row);
                    break;
                case "TRNS":
                    if (transaction != null)
                        Transaction(transaction);
                    transaction = [row];
                    break;
                case "SPL":
                    transaction?.Add(row);
                    break;
                case "ENDTRNS":
                    if (transaction != null)
                        Transaction(transaction);
                    transaction = null;
                    break;
                case "EMP" or "OTHERNAME" or "BUD" or "TIMEACT" or "TODO" or "SALESREP":
                    _otherLists[row.Keyword] = _otherLists.GetValueOrDefault(row.Keyword) + 1;
                    break;
            }
        }
        if (transaction != null)
            Transaction(transaction);

        if (_headers.TryGetValue("SPL", out var split) && split.Contains("TAXAMOUNT"))
            _file.Source = LedgerSource.Reckon;
        FoldJobs();
        NoteOtherLists();
    }

    // QuickBooks names a job "Customer:Job" and allows no colon in a name, so a job's sales belong to the customer before the colon.
    private void FoldJobs()
    {
        static string Root(string name) => name.Contains(':') ? name[..name.IndexOf(':')].Trim() : name;
        foreach (var job in _file.Customers.Where(c => c.Name.Contains(':')).ToList())
        {
            if (_file.Customers.Any(c => c != job && string.Equals(c.Name, Root(job.Name), StringComparison.OrdinalIgnoreCase)))
                _file.Customers.Remove(job);
            else
                job.Name = Root(job.Name);
        }
        foreach (var doc in _file.Documents.Where(d => d.Party?.Contains(':') == true && IsCustomerSide(d.Kind)))
            doc.Party = Root(doc.Party!);
    }

    private static bool IsCustomerSide(LedgerDocumentKind kind) =>
        kind is LedgerDocumentKind.Invoice or LedgerDocumentKind.CashSale or LedgerDocumentKind.CreditNote or LedgerDocumentKind.DebitNote
            or LedgerDocumentKind.CustomerPayment or LedgerDocumentKind.OtherIncome;

    private List<Row> Rows(string text)
    {
        var rows = new List<Row>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var cells = line.Split('\t').Select(Clean).ToArray();
            var keyword = cells[0].ToUpperInvariant();
            if (keyword.StartsWith('!'))
            {
                // A header names its columns by position; IIF files are known to write "NAMEIS TAXABLE" with a space.
                _headers[keyword[1..]] = cells.Skip(1).Select(c => c.Replace(" ", "").ToUpperInvariant()).ToArray();
                continue;
            }
            if (!_headers.TryGetValue(keyword, out var columns))
                continue;

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < columns.Length; i++)
            {
                if (columns[i].Length > 0 && !values.ContainsKey(columns[i]))
                    values[columns[i]] = i + 1 < cells.Length ? cells[i + 1] : string.Empty;
            }
            rows.Add(new Row(keyword, values));
        }
        return rows;
    }

    // Excel saves a cell holding a comma inside quotes, and a doubled quote stands for one.
    private static string Clean(string cell)
    {
        var value = cell.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            value = value[1..^1].Replace("\"\"", "\"").Trim();
        return value;
    }

    private void Account(Row row)
    {
        var name = row["NAME"];
        if (name.Length == 0 || _file.Account(name) != null)
            return;

        var type = row["ACCNTTYPE"].ToUpperInvariant();
        var extra = row["EXTRA"].ToUpperInvariant();
        var kind = type switch
        {
            "INC" or "EXINC" => LedgerAccountKind.Income,
            "EXP" or "EXEXP" => LedgerAccountKind.Expense,
            "COGS" => LedgerAccountKind.CostOfSales,
            "BANK" or "CCARD" => LedgerAccountKind.Bank,
            "AR" => LedgerAccountKind.Receivable,
            "AP" => LedgerAccountKind.Payable,
            "EQUITY" => LedgerAccountKind.Equity,
            "NONPOSTING" => LedgerAccountKind.NonPosting,
            "OCLIAB" when extra == "SALESTAX" || LooksLikeTax(name) => LedgerAccountKind.Tax,
            _ => LedgerAccountKind.OtherBalance
        };
        _file.Accounts.Add(new LedgerAccount
        {
            Name = name,
            Kind = kind,
            TaxHead = kind == LedgerAccountKind.Tax ? LedgerTaxHead.SalesTax : null,
            OpeningBalance = Amount(row["OBAMOUNT"])
        });
        if (Amount(row["OBAMOUNT"]) is var opening and not 0 && kind is not (LedgerAccountKind.Income or LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales))
            _file.LeftOut.Add(new LedgerLeftOut(name, _t.Tr("Its opening balance of {0} is left out, as Argo Books keeps no balance sheet accounts.", _t.Money(Math.Abs(opening)))));
    }

    private static bool LooksLikeTax(string name) =>
        name.Contains("Sales Tax", StringComparison.OrdinalIgnoreCase) || name.Contains("GST", StringComparison.OrdinalIgnoreCase)
        || name.Contains("HST", StringComparison.OrdinalIgnoreCase) || name.Contains("VAT", StringComparison.OrdinalIgnoreCase);

    // A transaction file can name accounts its own list never declared, so the usual QuickBooks names stand in for the list.
    private LedgerAccountKind KindOf(string account, LedgerAccountKind otherwise)
    {
        if (_file.Account(account) is { } known)
            return known.Kind;
        if (account.Contains("Receivable", StringComparison.OrdinalIgnoreCase))
            return LedgerAccountKind.Receivable;
        if (account.Contains("Payable", StringComparison.OrdinalIgnoreCase))
            return LooksLikeTax(account) ? LedgerAccountKind.Tax : LedgerAccountKind.Payable;
        if (account.Contains("Undeposited", StringComparison.OrdinalIgnoreCase))
            return LedgerAccountKind.OtherBalance;
        if (LooksLikeTax(account))
            return LedgerAccountKind.Tax;
        return otherwise;
    }

    private static bool IsUndeposited(string account) => account.Contains("Undeposited", StringComparison.OrdinalIgnoreCase);

    private LedgerContact Contact(Row row, string addressPrefix)
    {
        var name = row["NAME"];
        var contact = new LedgerContact
        {
            Name = name,
            CompanyName = NullIfEmpty(row["COMPANYNAME"]),
            ContactPerson = NullIfEmpty(row["CONT1"]),
            Email = NullIfEmpty(row["EMAIL"]),
            Phone = NullIfEmpty(row["PHONE1"]),
            TaxNumber = NullIfEmpty(row["TAXID"]),
            PaymentTerms = NullIfEmpty(row["TERMS"]),
            Notes = NullIfEmpty(row["NOTE"])
        };

        var person = $"{row["FIRSTNAME"]} {row["LASTNAME"]}".Trim();
        var skip = new[] { name, contact.CompanyName, contact.ContactPerson, row["PRINTAS"], person }
            .Where(s => !string.IsNullOrWhiteSpace(s)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lines = Enumerable.Range(1, 5).Select(i => row[addressPrefix + i]).Where(l => l.Length > 0).ToList();
        if (lines.Count > 0 && skip.Contains(lines[0]))
            lines.RemoveAt(0);
        Address(contact, lines);
        return contact;
    }

    private static readonly HashSet<string> Countries = new(StringComparer.OrdinalIgnoreCase)
    {
        "USA", "US", "U.S.A.", "United States", "United States of America", "Canada", "Australia", "New Zealand", "UK", "United Kingdom", "India"
    };

    // An address arrives as up to five lines; the city line reads "Anywhere, AZ 85740" in the US and "Sydney NSW 2000" in Australia.
    private static void Address(LedgerContact contact, List<string> lines)
    {
        if (lines.Count > 0 && Countries.Contains(lines[^1]))
        {
            contact.Country = lines[^1];
            lines.RemoveAt(lines.Count - 1);
        }
        var city = lines.Count > 0 ? CityLine().Match(lines[^1]) : Match.Empty;
        if (!city.Success && lines.Count > 0)
            city = AustralianCityLine().Match(lines[^1]);
        if (city.Success)
        {
            contact.City = city.Groups["city"].Value.Trim();
            contact.State = city.Groups["state"].Value.Trim();
            contact.PostalCode = city.Groups["zip"].Value.Trim();
            lines.RemoveAt(lines.Count - 1);
        }
        if (lines.Count > 0)
            contact.Street = string.Join(", ", lines);
    }

    [GeneratedRegex(@"^(?<city>[^,]+),\s*(?<state>[A-Za-z .]+?)\s+(?<zip>[A-Za-z0-9]{3,5}(?:[- ][A-Za-z0-9]{3,4})?)$")]
    private static partial Regex CityLine();

    [GeneratedRegex(@"^(?<city>.+?)\s+(?<state>[A-Z]{2,3})\s+(?<zip>\d{4,5}(?:-\d{4})?)$")]
    private static partial Regex AustralianCityLine();

    private void Item(Row row)
    {
        var name = row["NAME"];
        var type = row["INVITEMTYPE"].ToUpperInvariant();
        if (name.Length == 0)
            return;
        _itemTypes[name] = (type, Percent(row["PRICE"]));

        if (type == "GRP")
        {
            _file.LeftOut.Add(new LedgerLeftOut(name, _t.Tr("Argo Books has no item groups, so the items inside this group come in on their own.")));
            return;
        }
        if (type is not ("SERV" or "PART" or "INVENTORY" or "OTHC" or "NONINVENTORY" or "INVENTORYASSEMBLY" or "ASSEMBLY"))
            return;

        var quantity = Amount(row["QNTY"]);
        if (quantity != 0)
            _itemsWithStock++;
        _file.Items.Add(new LedgerItem
        {
            Name = name,
            Description = NullIfEmpty(row["DESC"]) ?? NullIfEmpty(row["PURCHASEDESC"]),
            IsService = type is "SERV" or "OTHC",
            Price = Amount(row["PRICE"]),
            Cost = Amount(row["COST"]),
            IncomeAccount = NullIfEmpty(row["ACCNT"]),
            CostAccount = NullIfEmpty(row["COGSACCNT"]),
            OpeningQuantity = quantity
        });
    }

    private bool IsTaxItem(string item) =>
        _itemTypes.TryGetValue(item, out var type) && type.Type is "STAX" or "COMPTAX";

    private bool IsSkippedItem(string item) =>
        _itemTypes.TryGetValue(item, out var type) && type.Type is "SUBT" or "GRP";

    private bool IsPaymentItem(string item) =>
        _itemTypes.TryGetValue(item, out var type) && type.Type == "PMT";

    private void Transaction(List<Row> rows)
    {
        var head = rows[0];
        var splits = rows.Skip(1).ToList();
        var type = head["TRNSTYPE"].ToUpperInvariant();
        var number = head["DOCNUM"];
        var date = Date(head["DATE"]);
        var label = Label(type, number, date);
        if (date == null)
        {
            _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It has no date Argo Books can read.")));
            return;
        }

        switch (type)
        {
            case "INVOICE" or "STMT CHG":
                Sale(head, splits, date.Value, label, LedgerDocumentKind.Invoice);
                break;
            case "CASH SALE":
                Sale(head, splits, date.Value, label, LedgerDocumentKind.CashSale);
                break;
            case "PAYMENT":
                CustomerPayment(head, splits, date.Value, label);
                break;
            case "BILL" or "ITEMRECEIPT" or "ITEM RECEIPT":
                Purchase(head, splits, date.Value, label, LedgerDocumentKind.Bill);
                break;
            case "BILL REFUND" or "CCARD REFUND":
                Purchase(head, splits, date.Value, label, LedgerDocumentKind.SupplierCredit);
                break;
            case "CHECK" or "CREDIT CARD":
                Spend(head, splits, date.Value, label, type == "CHECK" ? "Check" : "Credit Card");
                break;
            case "BILLPMT" or "BILLCCARD" or "BILL PMT":
                SupplierPayment(head, date.Value, label, type == "BILLCCARD" ? "Credit Card" : "Check");
                break;
            case "DEPOSIT":
                Deposit(head, splits, date.Value, label);
                break;
            case "GENERAL JOURNAL":
                Journal(head, splits, date.Value, label);
                break;
            case "CREDIT MEMO" or "CASH REFUND":
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Credits and refunds to customers are left out. Record it as a return or refund on its sale in Argo Books.")));
                break;
            case "ESTIMATE" or "ESTIMATES":
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Estimates do not change the books. Add any you still need as quotes.")));
                break;
            case "SALESORD":
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Sales orders do not change the books until they are billed. Add any still open as quotes.")));
                break;
            case "PURCHORD":
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Purchase orders do not change the books until they are billed. Add any still open as purchase orders.")));
                break;
            case "TRANSFER":
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It moves money between your own accounts, which Argo Books does not keep.")));
                break;
            case "SALESTAXPMT" or "TAX PAYMENT" or "LIAB CHECK":
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Tax payments are left out, as Argo Books records them when you mark the tax period filed.")));
                break;
            case "PAYCHECK":
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Pay runs are left out. Run payroll in Argo Books for pay from now on.")));
                break;
            default:
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Argo Books cannot bring in this kind of transaction.")));
                break;
        }
    }

    private string Label(string type, string number, DateTime? date)
    {
        var kind = type switch
        {
            "INVOICE" => _t.Tr("Invoice"),
            "STMT CHG" => _t.Tr("Statement charge"),
            "CASH SALE" => _t.Tr("Sales receipt"),
            "PAYMENT" => _t.Tr("Payment"),
            "BILL" => _t.Tr("Bill"),
            "ITEMRECEIPT" or "ITEM RECEIPT" => _t.Tr("Item receipt"),
            "BILL REFUND" => _t.Tr("Supplier credit"),
            "CCARD REFUND" => _t.Tr("Card refund"),
            "CHECK" => _t.Tr("Check"),
            "CREDIT CARD" => _t.Tr("Card charge"),
            "BILLPMT" or "BILLCCARD" or "BILL PMT" => _t.Tr("Bill payment"),
            "DEPOSIT" => _t.Tr("Deposit"),
            "GENERAL JOURNAL" => _t.Tr("Journal entry"),
            "CREDIT MEMO" => _t.Tr("Credit memo"),
            "CASH REFUND" => _t.Tr("Refund"),
            "ESTIMATE" or "ESTIMATES" => _t.Tr("Estimate"),
            "PURCHORD" => _t.Tr("Purchase order"),
            "SALESORD" => _t.Tr("Sales order"),
            "TRANSFER" => _t.Tr("Transfer"),
            "SALESTAXPMT" or "TAX PAYMENT" or "LIAB CHECK" => _t.Tr("Tax payment"),
            "PAYCHECK" => _t.Tr("Paycheck"),
            _ => type.Length > 0 ? type : _t.Tr("Transaction")
        };
        return LedgerLabels.Of(_t, kind, number, date);
    }

    private void Sale(Row head, List<Row> splits, DateTime date, string label, LedgerDocumentKind kind)
    {
        var doc = new LedgerDocument
        {
            Kind = kind,
            Date = date,
            Number = head["DOCNUM"],
            Party = NullIfEmpty(head["NAME"]) ?? splits.Select(s => s["NAME"]).FirstOrDefault(n => n.Length > 0),
            Memo = NullIfEmpty(head["MEMO"]),
            DueDate = Date(head["DUEDATE"]),
            Total = Amount(head["AMOUNT"]),
            MarkedPaid = head["PAID"].Equals("Y", StringComparison.OrdinalIgnoreCase),
            PaidThrough = kind == LedgerDocumentKind.CashSale ? NullIfEmpty(head["ACCNT"]) : null,
            Method = NullIfEmpty(head["PAYMETH"]),
            Label = label
        };

        foreach (var split in splits)
        {
            var item = split["INVITEM"];
            var account = split["ACCNT"];
            var amount = -Amount(split["AMOUNT"]);
            if (IsSkippedItem(item))
                continue;
            if (IsPaymentItem(item))
            {
                // A payment line on an invoice is money already taken against it.
                _file.Documents.Add(new LedgerDocument
                {
                    Kind = LedgerDocumentKind.CustomerPayment, Date = date, Number = doc.Number, Party = doc.Party, Total = -amount,
                    Label = label, Settles = { new LedgerSettlement(doc.Number, -amount) }
                });
                continue;
            }
            if (IsTaxItem(item) || split["EXTRA"].Equals("AUTOSTAX", StringComparison.OrdinalIgnoreCase)
                || KindOf(account, LedgerAccountKind.Income) == LedgerAccountKind.Tax)
            {
                if (amount != 0)
                    doc.Taxes.Add(new LedgerTaxLine { Head = LedgerTaxHead.SalesTax, Amount = amount, Rate = Percent(split["PRICE"]) ?? ItemRate(item) });
                continue;
            }

            var line = Line(split, amount, item, account);
            if (Amount(split["TAXAMOUNT"]) is var lineTax and not 0)
            {
                line.Tax = -lineTax;
                doc.Taxes.Add(new LedgerTaxLine { Head = LedgerTaxHead.SalesTax, Amount = -lineTax, Rate = line.TaxRate });
            }
            doc.Lines.Add(line);
        }

        if (doc.Total == 0)
            doc.Total = doc.Subtotal + doc.TaxTotal;
        if (doc.Lines.Count == 0)
        {
            _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It has no lines to bring in.")));
            return;
        }
        _file.Documents.Add(doc);
    }

    private decimal? ItemRate(string item) => _itemTypes.TryGetValue(item, out var type) ? type.Rate : null;

    private LedgerLine Line(Row split, decimal amount, string item, string account)
    {
        var quantity = Math.Abs(Amount(split["QNTY"]));
        var rate = Amount(split["PRICE"]);
        var line = new LedgerLine
        {
            Item = NullIfEmpty(item),
            Account = NullIfEmpty(account),
            Description = split["MEMO"],
            Quantity = quantity == 0 ? 1 : quantity,
            Rate = rate != 0 ? Math.Abs(rate) : quantity > 1 ? amount / quantity : amount,
            Amount = amount,
            TaxCode = NullIfEmpty(split["TAXCODE"]),
            TaxRate = Percent(split["TAXRATE"])
        };
        if (line.Description.Length == 0)
            line.Description = item.Length > 0 ? item : account;
        return line;
    }

    private void Purchase(Row head, List<Row> splits, DateTime date, string label, LedgerDocumentKind kind)
    {
        var money = KindOf(head["ACCNT"], LedgerAccountKind.Payable);
        var doc = new LedgerDocument
        {
            Kind = kind,
            Date = date,
            Number = head["DOCNUM"],
            Reference = NullIfEmpty(head["DOCNUM"]),
            Party = NullIfEmpty(head["NAME"]),
            Memo = NullIfEmpty(head["MEMO"]),
            DueDate = Date(head["DUEDATE"]),
            Total = Math.Abs(Amount(head["AMOUNT"])),
            MarkedPaid = head["PAID"].Equals("Y", StringComparison.OrdinalIgnoreCase),
            PaidThrough = money is LedgerAccountKind.Bank or LedgerAccountKind.Cash ? head["ACCNT"] : null,
            Label = label
        };
        var sign = kind == LedgerDocumentKind.SupplierCredit ? -1 : 1;
        if (!AddSpendLines(doc, splits, sign, label))
            return;
        _file.Documents.Add(doc);
    }

    // Spending lines are debits to expense accounts or items; tax goes to the tax account; anything else cannot come in.
    private bool AddSpendLines(LedgerDocument doc, List<Row> splits, int sign, string label)
    {
        foreach (var split in splits)
        {
            var item = split["INVITEM"];
            var account = split["ACCNT"];
            var amount = sign * Amount(split["AMOUNT"]);
            if (IsSkippedItem(item))
                continue;
            var kind = KindOf(account, LedgerAccountKind.Expense);
            if (IsTaxItem(item) || kind == LedgerAccountKind.Tax)
            {
                if (amount != 0)
                    doc.Taxes.Add(new LedgerTaxLine { Head = LedgerTaxHead.SalesTax, Amount = amount, Rate = Percent(split["PRICE"]) });
                continue;
            }
            if (kind is not (LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales or LedgerAccountKind.Income) && item.Length == 0)
            {
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("The {0} posted to {1} is left out, as Argo Books keeps no balance sheet accounts.", _t.Money(amount), account)));
                continue;
            }

            // Stock bought goes to the stock account in QuickBooks, so its cost is filed under the item's cost account.
            if (kind is not (LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales) && _file.Item(item)?.CostAccount is { } cost)
                account = cost;
            var line = Line(split, amount, item, account);
            if (Amount(split["TAXAMOUNT"]) is var lineTax and not 0)
            {
                line.Tax = sign * lineTax;
                doc.Taxes.Add(new LedgerTaxLine { Head = LedgerTaxHead.SalesTax, Amount = sign * lineTax, Rate = line.TaxRate });
            }
            doc.Lines.Add(line);
        }

        if (doc.Lines.Count == 0)
        {
            if (!_file.LeftOut.Any(l => l.What == label))
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It has no lines to bring in.")));
            return false;
        }
        if (doc.Total == 0)
            doc.Total = doc.Subtotal + doc.TaxTotal;
        return true;
    }

    private void CustomerPayment(Row head, List<Row> splits, DateTime date, string label)
    {
        var amount = Amount(head["AMOUNT"]);
        if (amount <= 0)
        {
            _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Its amount is zero or below, so there is nothing to bring in.")));
            return;
        }
        _file.Documents.Add(new LedgerDocument
        {
            Kind = LedgerDocumentKind.CustomerPayment,
            Date = date,
            Number = head["DOCNUM"],
            Reference = NullIfEmpty(head["DOCNUM"]),
            Party = NullIfEmpty(head["NAME"]) ?? splits.Select(s => s["NAME"]).FirstOrDefault(n => n.Length > 0),
            Memo = NullIfEmpty(head["MEMO"]),
            Total = amount,
            PaidThrough = NullIfEmpty(head["ACCNT"]),
            Method = NullIfEmpty(head["PAYMETH"]),
            Label = label
        });
    }

    private void SupplierPayment(Row head, DateTime date, string label, string method)
    {
        _file.Documents.Add(new LedgerDocument
        {
            Kind = LedgerDocumentKind.SupplierPayment,
            Date = date,
            Number = head["DOCNUM"],
            Party = NullIfEmpty(head["NAME"]),
            Memo = NullIfEmpty(head["MEMO"]),
            Total = Math.Abs(Amount(head["AMOUNT"])),
            PaidThrough = NullIfEmpty(head["ACCNT"]),
            Method = method,
            Label = label
        });
    }

    // A check or card charge pays for expenses, pays bills owed, or both.
    private void Spend(Row head, List<Row> splits, DateTime date, string label, string method)
    {
        var toBills = splits.Where(s => KindOf(s["ACCNT"], LedgerAccountKind.Expense) == LedgerAccountKind.Payable).ToList();
        var rest = splits.Except(toBills).ToList();
        var party = NullIfEmpty(head["NAME"]);
        if (toBills.Count > 0)
        {
            _file.Documents.Add(new LedgerDocument
            {
                Kind = LedgerDocumentKind.SupplierPayment, Date = date, Number = head["DOCNUM"], Party = party ?? NullIfEmpty(toBills[0]["NAME"]),
                Total = toBills.Sum(s => Amount(s["AMOUNT"])), PaidThrough = NullIfEmpty(head["ACCNT"]), Method = method, Label = label
            });
        }
        if (rest.Count == 0)
            return;

        var doc = new LedgerDocument
        {
            Kind = LedgerDocumentKind.Expense,
            Date = date,
            Number = head["DOCNUM"],
            Reference = NullIfEmpty(head["DOCNUM"]),
            Party = party,
            Memo = NullIfEmpty(head["MEMO"]),
            PaidThrough = NullIfEmpty(head["ACCNT"]),
            Method = method,
            Label = label
        };
        if (AddSpendLines(doc, rest, 1, label))
        {
            doc.Total = doc.Subtotal + doc.TaxTotal;
            _file.Documents.Add(doc);
        }
    }

    private void Deposit(Row head, List<Row> splits, DateTime date, string label)
    {
        var doc = new LedgerDocument
        {
            Kind = LedgerDocumentKind.OtherIncome, Date = date, Number = head["DOCNUM"], Memo = NullIfEmpty(head["MEMO"]),
            PaidThrough = NullIfEmpty(head["ACCNT"]), Label = label
        };
        foreach (var split in splits)
        {
            var account = split["ACCNT"];
            var amount = -Amount(split["AMOUNT"]);
            if (IsUndeposited(account))
            {
                _depositsOfPayments++;
                continue;
            }
            var kind = KindOf(account, LedgerAccountKind.OtherBalance);
            if (kind == LedgerAccountKind.Income)
            {
                doc.Party ??= NullIfEmpty(split["NAME"]);
                doc.Lines.Add(Line(split, amount, split["INVITEM"], account));
            }
            else if (kind == LedgerAccountKind.Tax)
            {
                doc.Taxes.Add(new LedgerTaxLine { Head = LedgerTaxHead.SalesTax, Amount = amount });
            }
            else
            {
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("The {0} from {1} is left out, as Argo Books keeps no balance sheet accounts.", _t.Money(amount), account)));
            }
        }
        if (doc.Lines.Count > 0)
        {
            doc.Total = doc.Subtotal + doc.TaxTotal;
            _file.Documents.Add(doc);
        }
    }

    // A journal brings in only what Argo Books can hold: costs debited to expenses and income credited to income.
    private void Journal(Row head, List<Row> splits, DateTime date, string label)
    {
        var all = new[] { head }.Concat(splits).ToList();
        var lines = all.Select(r => (Row: r, Kind: KindOf(r["ACCNT"], LedgerAccountKind.OtherBalance), Amount: Amount(r["AMOUNT"]))).ToList();
        if (lines.Any(l => (l.Kind is LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales && l.Amount < 0) || (l.Kind == LedgerAccountKind.Income && l.Amount > 0)))
        {
            _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It takes money back out of income or expenses. Enter the change by hand in Argo Books.")));
            return;
        }

        var costs = lines.Where(l => l.Kind is LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales).ToList();
        var income = lines.Where(l => l.Kind == LedgerAccountKind.Income).ToList();
        if (costs.Count == 0 && income.Count == 0)
        {
            _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It only moves amounts between balance sheet accounts, which Argo Books does not keep.")));
            return;
        }

        if (costs.Count > 0)
        {
            var doc = new LedgerDocument { Kind = LedgerDocumentKind.Expense, Date = date, Number = head["DOCNUM"], Memo = NullIfEmpty(head["MEMO"]), Label = label };
            foreach (var cost in costs)
            {
                doc.Party ??= NullIfEmpty(cost.Row["NAME"]);
                doc.Lines.Add(Line(cost.Row, cost.Amount, string.Empty, cost.Row["ACCNT"]));
            }
            doc.Total = doc.Subtotal;
            _file.Documents.Add(doc);
        }
        if (income.Count > 0)
        {
            var doc = new LedgerDocument { Kind = LedgerDocumentKind.OtherIncome, Date = date, Number = head["DOCNUM"], Memo = NullIfEmpty(head["MEMO"]), Label = label };
            foreach (var sale in income)
            {
                doc.Party ??= NullIfEmpty(sale.Row["NAME"]);
                doc.Lines.Add(Line(sale.Row, -sale.Amount, string.Empty, sale.Row["ACCNT"]));
            }
            doc.Total = doc.Subtotal;
            _file.Documents.Add(doc);
        }
    }

    private void NoteOtherLists()
    {
        if (_otherLists.GetValueOrDefault("EMP") is var employees and > 0)
            _file.LeftOut.Add(new LedgerLeftOut(_t.Tr("Employees: {0}", employees), _t.Tr("Employees are set up in Payroll, so add them there.")));
        if (_otherLists.GetValueOrDefault("OTHERNAME") is var others and > 0)
            _file.LeftOut.Add(new LedgerLeftOut(_t.Tr("Other names: {0}", others), _t.Tr("Names that are neither customers nor suppliers are left out.")));
        if (_otherLists.GetValueOrDefault("BUD") is var budgets and > 0)
            _file.LeftOut.Add(new LedgerLeftOut(_t.Tr("Budget rows: {0}", budgets), _t.Tr("Budgets are left out. Set them up again in Argo Books.")));
        if (_otherLists.GetValueOrDefault("TIMEACT") is var times and > 0)
            _file.LeftOut.Add(new LedgerLeftOut(_t.Tr("Time records: {0}", times), _t.Tr("Time records are left out.")));
        if (_depositsOfPayments > 0)
            _file.LeftOut.Add(new LedgerLeftOut(_t.Tr("Bank deposits of customer payments: {0}", _depositsOfPayments), _t.Tr("Argo Books counts the payments themselves, so the deposits that move them to the bank are not needed.")));
        if (_itemsWithStock > 0)
            _file.LeftOut.Add(new LedgerLeftOut(_t.Tr("Items with stock on hand: {0}", _itemsWithStock), _t.Tr("Count your stock in Inventory after the import, so the levels are right from that day.")));
    }

    private bool DatesAreDayFirst(List<Row> rows)
    {
        foreach (var row in rows)
        {
            foreach (var column in new[] { "DATE", "DUEDATE" })
            {
                var parts = row[column].Split('/', '-', '.');
                if (parts.Length == 3 && parts[0].Length <= 2 && int.TryParse(parts[0], out var first) && int.TryParse(parts[1], out var second) && first > 12 && second <= 12)
                    return true;
            }
        }
        return false;
    }

    private DateTime? Date(string text)
    {
        var parts = text.Split('/', '-', '.');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var a) || !int.TryParse(parts[1], out var b) || !int.TryParse(parts[2], out var c))
            return null;
        // The header's export date is written year first.
        var (year, month, day) = parts[0].Length == 4 ? (a, b, c) : _dayFirst ? (c, b, a) : (c, a, b);
        if (month == 0 || day == 0)
            return null;
        if (parts[0].Length != 4 && parts[2].Length <= 2)
            year = CultureInfo.InvariantCulture.Calendar.ToFourDigitYear(year);
        return year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateTime(year, month, day) : null;
    }

    internal static decimal Amount(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0m;
        var value = text.Trim();
        var negative = value.StartsWith('(') && value.EndsWith(')');
        value = value.Trim('(', ')').Replace(",", "").Replace("$", "").Replace("%", "").Trim();
        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            return 0m;
        return negative ? -amount : amount;
    }

    private static decimal? Percent(string text) =>
        text.EndsWith('%') && Amount(text) is var rate and not 0 ? rate : null;

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Names a document in a sentence the same way for every format.</summary>
public static class LedgerLabels
{
    public static string Of(LedgerText t, string kind, string number, DateTime? date) =>
        (number.Length > 0, date) switch
        {
            (true, { } d) => t.Tr("{0} {1} on {2}", kind, number, t.Date(d)),
            (false, { } d) => t.Tr("{0} on {1}", kind, t.Date(d)),
            (true, null) => t.Tr("{0} {1}", kind, number),
            _ => kind
        };
}
