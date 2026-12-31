using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ArgoBooks.Core.Services.LedgerImport;

/// <summary>Reads a TallyPrime or Tally.ERP 9 XML export: its masters (groups, ledgers, stock items, units) and its vouchers.</summary>
public sealed class TallyXmlReader
{
    private readonly LedgerText _t;
    private readonly LedgerFile _file = new() { Source = LedgerSource.Tally };
    private readonly Dictionary<string, string> _groupParents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _groupReserved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _voucherTypeParents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _unitCodes = new(StringComparer.OrdinalIgnoreCase);
    private int _itemsWithStock;

    private TallyXmlReader(LedgerText t) => _t = t;

    /// <summary>True when the text is a Tally export: an ENVELOPE holding Tally messages, masters or vouchers.</summary>
    public static bool IsTally(string text) =>
        text.Contains("<ENVELOPE", StringComparison.OrdinalIgnoreCase)
        && (text.Contains("TALLYMESSAGE", StringComparison.OrdinalIgnoreCase) || text.Contains("<VOUCHER", StringComparison.OrdinalIgnoreCase)
            || text.Contains("<LEDGER", StringComparison.OrdinalIgnoreCase));

    /// <summary>The file's text, whichever encoding Tally wrote it in; Tally writes Unicode exports as UTF-16, sometimes with no byte order mark.</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 4 && bytes[0] != 0 && bytes[1] == 0 && bytes[2] != 0 && bytes[3] == 0)
            return Encoding.Unicode.GetString(bytes);
        if (bytes.Length >= 4 && bytes[0] == 0 && bytes[1] != 0 && bytes[2] == 0 && bytes[3] != 0)
            return Encoding.BigEndianUnicode.GetString(bytes);
        return TextFileDecoder.Decode(bytes);
    }

    /// <summary>Reads an export's bytes into the shared shape, noting what cannot come in.</summary>
    public static LedgerFile Read(byte[] bytes, string fileName, LedgerText? t = null) => Read(Decode(bytes), fileName, t);

    /// <summary>Reads an export's text into the shared shape, noting what cannot come in.</summary>
    public static LedgerFile Read(string text, string fileName, LedgerText? t = null) => Read([(text, fileName)], t);

    /// <summary>Reads several exports as one, so the vouchers in a Day Book find the ledgers a separate masters file holds.</summary>
    public static LedgerFile Read(IEnumerable<(string Text, string FileName)> files, LedgerText? t = null)
    {
        var reader = new TallyXmlReader(t ?? new LedgerText());
        var documents = new List<XDocument>();
        foreach (var (text, fileName) in files)
        {
            reader._file.FileNames.Add(fileName);
            documents.Add(Load(text));
        }
        reader.ReadAll(documents);
        return reader._file;
    }

    // Tally marks its own names with the character 4, as in "&#4; Primary", which strict XML refuses.
    private static XDocument Load(string text)
    {
        var settings = new XmlReaderSettings { CheckCharacters = false, DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true };
        using var reader = XmlReader.Create(new StringReader(text.TrimStart('\uFEFF')), settings);
        return XDocument.Load(reader);
    }

    private static readonly string[] MasterTags = ["GROUP", "LEDGER", "STOCKITEM", "UNIT", "VOUCHERTYPE", "VOUCHER"];

    private void ReadAll(List<XDocument> documents)
    {
        var objects = documents.SelectMany(d => d.Descendants())
            .Where(e => MasterTags.Contains(Up(e)) && !e.Ancestors().Any(a => MasterTags.Contains(Up(a))))
            .ToList();

        foreach (var group in objects.Where(e => Up(e) == "GROUP"))
        {
            var name = NameOf(group);
            if (name.Length == 0)
                continue;
            _groupParents[name] = Value(group, "PARENT");
            if (group.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals("RESERVEDNAME", StringComparison.OrdinalIgnoreCase))?.Value.Trim() is { Length: > 0 } reserved)
                _groupReserved[name] = reserved;
        }
        foreach (var type in objects.Where(e => Up(e) == "VOUCHERTYPE"))
        {
            var name = NameOf(type);
            if (name.Length > 0)
                _voucherTypeParents[name] = Value(type, "PARENT");
        }
        foreach (var unit in objects.Where(e => Up(e) == "UNIT"))
            Unit(unit);
        foreach (var ledger in objects.Where(e => Up(e) == "LEDGER"))
            Ledger(ledger);
        foreach (var item in objects.Where(e => Up(e) == "STOCKITEM"))
            StockItem(item);
        foreach (var voucher in objects.Where(e => Up(e) == "VOUCHER").OrderBy(v => Date(Value(v, "DATE")) ?? DateTime.MaxValue))
            Voucher(voucher);

        if (_itemsWithStock > 0)
            _file.LeftOut.Add(new LedgerLeftOut(_t.Tr("Items with stock on hand: {0}", _itemsWithStock), _t.Tr("Count your stock in Inventory after the import, so the levels are right from that day.")));
    }

    #region XML helpers

    private static string Up(XElement e) => e.Name.LocalName.ToUpperInvariant();

    private static IEnumerable<XElement> Kids(XElement e, string name) =>
        e.Elements().Where(k => string.Equals(k.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));

    private static XElement? Kid(XElement e, string name) => Kids(e, name).FirstOrDefault();

    private static string Value(XElement? e, string name) => e == null ? string.Empty : Clean(Kid(e, name)?.Value);

    // Tally writes "&#4; Not Applicable" and "&#4; Any" where nothing is set.
    private static string Clean(string? text)
    {
        var value = (text ?? string.Empty).Replace("\u0004", "").Trim();
        return value is "Not Applicable" or "Any" or "Primary" ? string.Empty : value;
    }

    private static string NameOf(XElement master)
    {
        var attribute = master.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, "NAME", StringComparison.OrdinalIgnoreCase))?.Value;
        if (!string.IsNullOrWhiteSpace(attribute))
            return attribute.Replace("\u0004", "").Trim();
        var listed = master.Descendants().FirstOrDefault(d => Up(d) == "NAME.LIST") is { } list ? Value(list, "NAME") : string.Empty;
        return listed.Length > 0 ? listed : Value(master, "NAME");
    }

    private static bool Yes(XElement e, string name) => Value(e, name).Equals("Yes", StringComparison.OrdinalIgnoreCase);

    // Release 3 keeps GST and mailing details in lists dated from when each applies, so the latest one is the one in force.
    private static XElement? Latest(XElement e, string list) =>
        Kids(e, list).OrderBy(k => Date(Value(k, "APPLICABLEFROM")) ?? DateTime.MinValue).LastOrDefault();

    internal static decimal Number(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0m;
        var value = text.Contains('=') ? text[(text.LastIndexOf('=') + 1)..] : text;
        if (value.Contains('/'))
            value = value[..value.IndexOf('/')];
        var digits = new string(value.Where(c => char.IsDigit(c) || c is '-' or '.').ToArray());
        return decimal.TryParse(digits, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : 0m;
    }

    // A quantity reads " 2 Nos" and a rate "12000.00/Nos": the number, then the unit.
    private static string UnitIn(string text)
    {
        var value = text.Contains('/') ? text[(text.IndexOf('/') + 1)..] : text;
        return new string(value.SkipWhile(c => char.IsDigit(c) || c is '-' or '.' or ' ' or ',').ToArray()).Trim();
    }

    internal static DateTime? Date(string text)
    {
        if (DateTime.TryParseExact(text.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date;
        return DateTime.TryParseExact(text.Trim(), ["d-MMM-yyyy", "d-MMM-yy", "dd-MM-yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
            ? date : null;
    }

    // A credit period reads "30 Days", or is the due date itself.
    private static DateTime? DueFrom(string period, DateTime from)
    {
        if (string.IsNullOrWhiteSpace(period))
            return null;
        if (Date(period) is { } on)
            return on;
        var days = (int)Number(period);
        return days > 0 ? from.AddDays(days) : null;
    }

    #endregion

    #region Masters

    private void Unit(XElement unit)
    {
        var name = NameOf(unit);
        var code = Value(Latest(unit, "REPORTINGUQCDETAILS.LIST"), "REPORTINGUQCNAME");
        if (code.Length == 0)
            code = Value(unit, "GSTREPUOM");
        if (name.Length > 0 && code.Length > 0)
            _unitCodes[name] = code.Split('-')[0].Trim().ToUpperInvariant();
    }

    private static readonly Dictionary<string, LedgerAccountKind> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sundry Debtors"] = LedgerAccountKind.Receivable,
        ["Sundry Creditors"] = LedgerAccountKind.Payable,
        ["Bank Accounts"] = LedgerAccountKind.Bank,
        ["Bank OD A/c"] = LedgerAccountKind.Bank,
        ["Bank OCC A/c"] = LedgerAccountKind.Bank,
        ["Cash-in-hand"] = LedgerAccountKind.Cash,
        ["Duties & Taxes"] = LedgerAccountKind.Tax,
        ["Sales Accounts"] = LedgerAccountKind.Income,
        ["Direct Incomes"] = LedgerAccountKind.Income,
        ["Indirect Incomes"] = LedgerAccountKind.Income,
        ["Income (Direct)"] = LedgerAccountKind.Income,
        ["Income (Indirect)"] = LedgerAccountKind.Income,
        ["Purchase Accounts"] = LedgerAccountKind.CostOfSales,
        ["Direct Expenses"] = LedgerAccountKind.Expense,
        ["Indirect Expenses"] = LedgerAccountKind.Expense,
        ["Expenses (Direct)"] = LedgerAccountKind.Expense,
        ["Expenses (Indirect)"] = LedgerAccountKind.Expense,
        ["Capital Account"] = LedgerAccountKind.Equity,
        ["Reserves & Surplus"] = LedgerAccountKind.Equity,
        ["Current Assets"] = LedgerAccountKind.OtherBalance,
        ["Current Liabilities"] = LedgerAccountKind.OtherBalance,
        ["Fixed Assets"] = LedgerAccountKind.OtherBalance,
        ["Investments"] = LedgerAccountKind.OtherBalance,
        ["Loans (Liability)"] = LedgerAccountKind.OtherBalance,
        ["Secured Loans"] = LedgerAccountKind.OtherBalance,
        ["Unsecured Loans"] = LedgerAccountKind.OtherBalance,
        ["Deposits (Asset)"] = LedgerAccountKind.OtherBalance,
        ["Loans & Advances (Asset)"] = LedgerAccountKind.OtherBalance,
        ["Misc. Expenses (ASSET)"] = LedgerAccountKind.OtherBalance,
        ["Provisions"] = LedgerAccountKind.OtherBalance,
        ["Stock-in-hand"] = LedgerAccountKind.OtherBalance,
        ["Suspense A/c"] = LedgerAccountKind.OtherBalance,
        ["Branch / Divisions"] = LedgerAccountKind.OtherBalance
    };

    // A ledger's group may sit under groups of the user's own, so the chain is walked up to one of Tally's own groups.
    private LedgerAccountKind? GroupKind(string group)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var name = group; name.Length > 0 && seen.Add(name); name = _groupParents.GetValueOrDefault(name) ?? string.Empty)
        {
            // A renamed group of Tally's own keeps its original name as its reserved name.
            if (Reserved.TryGetValue(_groupReserved.GetValueOrDefault(name) ?? name, out var kind) || Reserved.TryGetValue(name, out kind))
                return kind;
        }
        return null;
    }

    private void Ledger(XElement ledger)
    {
        var name = NameOf(ledger);
        if (name.Length == 0)
            return;
        var kind = GroupKind(Value(ledger, "PARENT")) ?? GuessKind(name);
        if (kind is LedgerAccountKind.Income or LedgerAccountKind.Expense && name.Contains("round", StringComparison.OrdinalIgnoreCase))
            kind = LedgerAccountKind.RoundOff;

        var taxType = Value(ledger, "TAXTYPE");
        LedgerTaxHead? head = null;
        if (kind == LedgerAccountKind.Tax)
        {
            head = HeadOf(Value(ledger, "GSTDUTYHEAD"), name);
            // TDS and TCS sit under Duties & Taxes too, but they are not GST.
            if (taxType.Length > 0 && !taxType.Equals("GST", StringComparison.OrdinalIgnoreCase) && head == null)
                kind = LedgerAccountKind.OtherBalance;
            else
                head ??= LedgerTaxHead.SalesTax;
        }

        // Tally writes a debit as a negative amount.
        var opening = -Number(Value(ledger, "OPENINGBALANCE"));
        _file.Accounts.Add(new LedgerAccount { Name = name, Kind = kind, TaxHead = head, OpeningBalance = opening });

        if (kind is LedgerAccountKind.Receivable or LedgerAccountKind.Payable)
        {
            var contact = Party(ledger, name, opening);
            (kind == LedgerAccountKind.Receivable ? _file.Customers : _file.Suppliers).Add(contact);
        }
        else if (opening != 0 && kind is not (LedgerAccountKind.Income or LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales or LedgerAccountKind.RoundOff))
        {
            _file.LeftOut.Add(new LedgerLeftOut(name, _t.Tr("Its opening balance of {0} is left out, as Argo Books keeps no balance sheet accounts.", _t.Money(Math.Abs(opening)))));
        }
    }

    // With no masters in the file, a ledger's name is all there is to go on.
    private static LedgerAccountKind GuessKind(string name)
    {
        if (HeadOf(string.Empty, name) is not null)
            return LedgerAccountKind.Tax;
        if (name.Contains("round", StringComparison.OrdinalIgnoreCase))
            return LedgerAccountKind.RoundOff;
        if (name.Contains("Cash", StringComparison.OrdinalIgnoreCase))
            return LedgerAccountKind.Cash;
        if (name.Contains("Bank", StringComparison.OrdinalIgnoreCase))
            return LedgerAccountKind.Bank;
        if (name.Contains("Sales", StringComparison.OrdinalIgnoreCase) || name.Contains("Income", StringComparison.OrdinalIgnoreCase))
            return LedgerAccountKind.Income;
        if (name.Contains("Purchase", StringComparison.OrdinalIgnoreCase))
            return LedgerAccountKind.CostOfSales;
        if (name.Contains("Expense", StringComparison.OrdinalIgnoreCase))
            return LedgerAccountKind.Expense;
        return LedgerAccountKind.OtherBalance;
    }

    private static LedgerTaxHead? HeadOf(string dutyHead, string ledgerName)
    {
        foreach (var text in new[] { dutyHead, ledgerName })
        {
            var t = text.ToUpperInvariant();
            if (t.Contains("CENTRAL TAX") || t.Contains("CGST"))
                return LedgerTaxHead.Cgst;
            if (t.Contains("STATE TAX") || t.Contains("SGST") || t.Contains("UTGST") || t.Contains("UT TAX"))
                return LedgerTaxHead.Sgst;
            if (t.Contains("INTEGRATED TAX") || t.Contains("IGST"))
                return LedgerTaxHead.Igst;
            if (t.Contains("CESS"))
                return LedgerTaxHead.Cess;
        }
        return null;
    }

    private LedgerContact Party(XElement ledger, string name, decimal opening)
    {
        var mailing = Latest(ledger, "LEDMAILINGDETAILS.LIST");
        var registration = Latest(ledger, "LEDGSTREGDETAILS.LIST");
        var addressFrom = mailing != null && Kid(mailing, "ADDRESS.LIST") != null ? mailing : ledger;
        var lines = Kid(addressFrom, "ADDRESS.LIST") is { } list
            ? Kids(list, "ADDRESS").Select(a => Clean(a.Value)).Where(a => a.Length > 0).ToList()
            : [];
        var mailingName = Value(mailing, "MAILINGNAME") is { Length: > 0 } m ? m : Value(ledger, "MAILINGNAME");

        var contact = new LedgerContact
        {
            Name = name,
            CompanyName = mailingName.Length > 0 && !mailingName.Equals(name, StringComparison.OrdinalIgnoreCase) ? mailingName : null,
            ContactPerson = NullIfEmpty(Value(ledger, "LEDGERCONTACT")),
            Email = NullIfEmpty(Value(ledger, "EMAIL")),
            Phone = NullIfEmpty(Value(ledger, "LEDGERMOBILE")) ?? NullIfEmpty(Value(ledger, "LEDGERPHONE")),
            Street = lines.Count > 0 ? string.Join(", ", lines) : null,
            State = NullIfEmpty(Value(mailing, "STATE")) ?? NullIfEmpty(Value(ledger, "LEDSTATENAME")) ?? NullIfEmpty(Value(ledger, "STATENAME")),
            PostalCode = NullIfEmpty(Value(mailing, "PINCODE")) ?? NullIfEmpty(Value(ledger, "PINCODE")),
            Country = NullIfEmpty(Value(mailing, "COUNTRY")) ?? NullIfEmpty(Value(ledger, "COUNTRYNAME")) ?? NullIfEmpty(Value(ledger, "COUNTRYOFRESIDENCE")),
            TaxNumber = NullIfEmpty(Value(registration, "GSTIN")) ?? NullIfEmpty(Value(ledger, "PARTYGSTIN")),
            GstRegistrationType = NullIfEmpty(Value(registration, "GSTREGISTRATIONTYPE")) ?? NullIfEmpty(Value(ledger, "GSTREGISTRATIONTYPE")),
            Pan = NullIfEmpty(Value(ledger, "INCOMETAXNUMBER")),
            PaymentTerms = Number(Value(ledger, "BILLCREDITPERIOD")) is var days and > 0 ? $"Net {days:0}" : null,
            Notes = NullIfEmpty(Value(ledger, "NARRATION"))
        };
        contact.State ??= NullIfEmpty(Value(registration, "STATE"));

        foreach (var bill in Kids(ledger, "BILLALLOCATIONS.LIST"))
        {
            var amount = -Number(Value(bill, "OPENINGBALANCE"));
            if (amount == 0)
                continue;
            var date = Date(Value(bill, "BILLDATE"));
            contact.OpeningBills.Add(new LedgerOpeningBill
            {
                Name = Value(bill, "NAME"),
                Date = date,
                Amount = amount,
                DueDate = date is { } d ? DueFrom(Value(bill, "BILLCREDITPERIOD"), d) : null
            });
        }
        var billed = contact.OpeningBills.Sum(b => b.Amount);
        contact.OpeningBalance = opening - billed;
        return contact;
    }

    private void StockItem(XElement item)
    {
        var name = NameOf(item);
        if (name.Length == 0)
            return;
        var gst = Latest(item, "GSTDETAILS.LIST");
        var hsn = Value(Latest(item, "HSNDETAILS.LIST"), "HSNCODE") is { Length: > 0 } h ? h : Value(gst, "HSNCODE");
        var taxability = Value(gst, "TAXABILITY");
        var unit = Value(item, "BASEUNITS");
        var quantity = Number(Value(item, "OPENINGBALANCE"));
        if (quantity != 0)
            _itemsWithStock++;

        _file.Items.Add(new LedgerItem
        {
            Name = name,
            Description = NullIfEmpty(Value(item, "DESCRIPTION")),
            IsService = Value(item, "GSTTYPEOFSUPPLY").Equals("Services", StringComparison.OrdinalIgnoreCase),
            Price = Kids(item, "STANDARDPRICELIST.LIST").Select(p => Number(Value(p, "RATE"))).LastOrDefault(),
            Cost = Kids(item, "STANDARDCOSTLIST.LIST").Select(p => Number(Value(p, "RATE"))).LastOrDefault() is var cost and > 0 ? cost : Number(Value(item, "OPENINGRATE")),
            Unit = NullIfEmpty(unit),
            GstUnit = _unitCodes.GetValueOrDefault(unit),
            Hsn = NullIfEmpty(hsn),
            GstRate = taxability.Equals("Exempt", StringComparison.OrdinalIgnoreCase) || taxability.Contains("Nil", StringComparison.OrdinalIgnoreCase) ? 0m : RateOf(gst),
            IsExempt = taxability.Equals("Exempt", StringComparison.OrdinalIgnoreCase),
            OpeningQuantity = quantity
        });
    }

    // The integrated rate is the whole GST rate; without one, the central rate is half of it.
    private static decimal? RateOf(XElement? gst)
    {
        if (gst == null)
            return null;
        var rates = gst.Descendants().Where(d => Up(d) == "RATEDETAILS.LIST")
            .Select(r => (Head: Value(r, "GSTRATEDUTYHEAD").ToUpperInvariant(), Rate: Number(Value(r, "GSTRATE"))))
            .ToList();
        if (rates.FirstOrDefault(r => r.Head is "IGST" or "INTEGRATED TAX") is { Rate: > 0 } igst)
            return igst.Rate;
        if (rates.FirstOrDefault(r => r.Head is "CGST" or "CENTRAL TAX") is { Rate: > 0 } cgst)
            return cgst.Rate * 2;
        return rates.Count > 0 ? 0m : null;
    }

    #endregion

    #region Vouchers

    private enum VoucherBase
    {
        Sales, Purchase, Receipt, Payment, Journal, Contra, CreditNote, DebitNote, SalesOrder, PurchaseOrder, Order, StockMovement, Memorandum, Payroll, Other
    }

    private static readonly (string Name, VoucherBase Base)[] BaseNames =
    [
        ("Sales Order", VoucherBase.SalesOrder), ("Purchase Order", VoucherBase.PurchaseOrder), ("Job Work In Order", VoucherBase.Order), ("Job Work Out Order", VoucherBase.Order),
        ("Sales Return", VoucherBase.CreditNote), ("Purchase Return", VoucherBase.DebitNote),
        ("Credit Note", VoucherBase.CreditNote), ("Debit Note", VoucherBase.DebitNote),
        ("Delivery Note", VoucherBase.StockMovement), ("Receipt Note", VoucherBase.StockMovement), ("Rejections In", VoucherBase.StockMovement),
        ("Rejections Out", VoucherBase.StockMovement), ("Stock Journal", VoucherBase.StockMovement), ("Physical Stock", VoucherBase.StockMovement),
        ("Material In", VoucherBase.StockMovement), ("Material Out", VoucherBase.StockMovement),
        ("Reversing Journal", VoucherBase.Memorandum), ("Memorandum", VoucherBase.Memorandum),
        ("Payroll", VoucherBase.Payroll), ("Attendance", VoucherBase.Payroll),
        ("Sales", VoucherBase.Sales), ("Purchase", VoucherBase.Purchase), ("Receipt", VoucherBase.Receipt), ("Payment", VoucherBase.Payment),
        ("Contra", VoucherBase.Contra), ("Journal", VoucherBase.Journal)
    ];

    // A voucher type of the user's own, such as "GST Sales", sits under one of Tally's own types.
    private VoucherBase BaseOf(string type)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var name = type; name.Length > 0 && seen.Add(name); name = _voucherTypeParents.GetValueOrDefault(name) ?? string.Empty)
        {
            foreach (var (known, kind) in BaseNames)
            {
                if (string.Equals(name, known, StringComparison.OrdinalIgnoreCase))
                    return kind;
            }
        }
        foreach (var (known, kind) in BaseNames)
        {
            if (type.Contains(known, StringComparison.OrdinalIgnoreCase))
                return kind;
        }
        return VoucherBase.Other;
    }

    private sealed record Posting(string Ledger, decimal Debit, LedgerAccountKind Kind, XElement Entry)
    {
        public decimal Credit => -Debit;
    }

    private LedgerAccountKind KindOf(string ledger) => _file.Account(ledger)?.Kind ?? GuessKind(ledger);

    private void Voucher(XElement voucher)
    {
        var typeName = Value(voucher, "VOUCHERTYPENAME") is { Length: > 0 } named
            ? named
            : voucher.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals("VCHTYPE", StringComparison.OrdinalIgnoreCase))?.Value.Trim() ?? string.Empty;
        var number = Value(voucher, "VOUCHERNUMBER");
        var date = Date(Value(voucher, "DATE"));
        var label = LedgerLabels.Of(_t, typeName.Length > 0 ? typeName : _t.Tr("Voucher"), number, date);

        if (Yes(voucher, "ISDELETED"))
            return;
        if (Yes(voucher, "ISCANCELLED"))
        {
            _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It is cancelled in Tally, so there is nothing to bring in.")));
            return;
        }
        if (Yes(voucher, "ISOPTIONAL"))
        {
            _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It is marked optional in Tally, so it is not part of the books.")));
            return;
        }
        if (date == null)
        {
            _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It has no date Argo Books can read.")));
            return;
        }

        var kind = BaseOf(typeName);
        KnowParty(voucher, kind);
        var postings = Postings(voucher);
        var context = new VoucherContext(voucher, typeName, number, date.Value, label, postings);
        switch (kind)
        {
            case VoucherBase.Sales:
                Sale(context, LedgerDocumentKind.Invoice);
                break;
            case VoucherBase.CreditNote:
                Sale(context, LedgerDocumentKind.CreditNote);
                break;
            case VoucherBase.Purchase:
                Purchase(context, LedgerDocumentKind.Bill);
                break;
            case VoucherBase.DebitNote:
                if (Party(context) is { } party && KindOf(party.Ledger) == LedgerAccountKind.Receivable)
                    Sale(context, LedgerDocumentKind.DebitNote);
                else
                    Purchase(context, LedgerDocumentKind.SupplierCredit);
                break;
            case VoucherBase.Receipt:
                Receipt(context);
                break;
            case VoucherBase.Payment:
                Payment(context);
                break;
            case VoucherBase.Journal:
                Journal(context);
                break;
            case VoucherBase.Contra:
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It moves money between your own bank and cash accounts, which Argo Books does not keep.")));
                break;
            case VoucherBase.SalesOrder:
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Sales orders do not change the books until they are billed. Add any still open as quotes.")));
                break;
            case VoucherBase.PurchaseOrder:
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Purchase orders do not change the books until they are billed. Add any still open as purchase orders.")));
                break;
            case VoucherBase.Order:
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Orders do not change the books until they are billed.")));
                break;
            case VoucherBase.StockMovement:
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("It moves stock without changing the books. Count your stock in Inventory after the import.")));
                break;
            case VoucherBase.Memorandum:
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Memorandum and reversing journals are not part of the books.")));
                break;
            case VoucherBase.Payroll:
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Pay runs are left out. Run payroll in Argo Books for pay from now on.")));
                break;
            default:
                _file.LeftOut.Add(new LedgerLeftOut(label, _t.Tr("Argo Books cannot bring in this kind of voucher.")));
                break;
        }
    }

    // Without masters, the party a sale or purchase names is taken to be a customer or supplier, unless its name says it is cash or a bank.
    private void KnowParty(XElement voucher, VoucherBase kind)
    {
        var name = Value(voucher, "PARTYLEDGERNAME");
        if (name.Length == 0 || _file.Account(name) != null || GuessKind(name) != LedgerAccountKind.OtherBalance)
            return;
        var party = kind switch
        {
            VoucherBase.Sales or VoucherBase.CreditNote => LedgerAccountKind.Receivable,
            VoucherBase.Purchase or VoucherBase.DebitNote => LedgerAccountKind.Payable,
            _ => (LedgerAccountKind?)null
        };
        if (party is { } known)
            _file.Accounts.Add(new LedgerAccount { Name = name, Kind = known });
    }

    private sealed record VoucherContext(XElement Voucher, string TypeName, string Number, DateTime Date, string Label, List<Posting> Postings);

    // Tally writes the entries as ALLLEDGERENTRIES in some views and LEDGERENTRIES in others, never meaning both.
    private List<Posting> Postings(XElement voucher)
    {
        var entries = Kids(voucher, "ALLLEDGERENTRIES.LIST").ToList();
        if (entries.Count == 0)
            entries = Kids(voucher, "LEDGERENTRIES.LIST").ToList();
        var postings = entries
            .Select(e => (Ledger: Value(e, "LEDGERNAME"), Entry: e))
            .Where(e => e.Ledger.Length > 0)
            .Select(e => new Posting(e.Ledger, -Number(Value(e.Entry, "AMOUNT")), KindOf(e.Ledger), e.Entry))
            .ToList();
        var listed = postings.Select(p => p.Ledger).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // In an item invoice the sales or purchase ledger's amount sits under each item, unless the ledger entries list it too.
        foreach (var inventory in InventoryEntries(voucher))
        {
            foreach (var allocation in Kids(inventory, "ACCOUNTINGALLOCATIONS.LIST"))
            {
                var ledger = Value(allocation, "LEDGERNAME");
                if (ledger.Length > 0 && !listed.Contains(ledger))
                    postings.Add(new Posting(ledger, -Number(Value(allocation, "AMOUNT")), KindOf(ledger), allocation));
            }
        }
        return postings;
    }

    private static List<XElement> InventoryEntries(XElement voucher)
    {
        var entries = Kids(voucher, "ALLINVENTORYENTRIES.LIST").ToList();
        return entries.Count > 0 ? entries : Kids(voucher, "INVENTORYENTRIES.LIST").ToList();
    }

    private Posting? Party(VoucherContext v)
    {
        var name = Value(v.Voucher, "PARTYLEDGERNAME");
        return v.Postings.FirstOrDefault(p => name.Length > 0 && p.Ledger.Equals(name, StringComparison.OrdinalIgnoreCase))
               ?? v.Postings.FirstOrDefault(p => Value(p.Entry, "ISPARTYLEDGER").Equals("Yes", StringComparison.OrdinalIgnoreCase))
               ?? v.Postings.FirstOrDefault(p => p.Kind is LedgerAccountKind.Receivable or LedgerAccountKind.Payable);
    }

    private static bool IsMoney(LedgerAccountKind kind) => kind is LedgerAccountKind.Bank or LedgerAccountKind.Cash;

    private static bool IsCategory(LedgerAccountKind kind) => kind is LedgerAccountKind.Income or LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales;

    /// <summary>A sale, a credit note or a debit note to a customer; <paramref name="sign"/> turns the voucher's credits into amounts.</summary>
    private void Sale(VoucherContext v, LedgerDocumentKind kind)
    {
        // A sale credits income; a credit note debits it back.
        var sign = kind == LedgerDocumentKind.CreditNote ? -1 : 1;
        var party = Party(v);
        if (party == null || !(party.Kind == LedgerAccountKind.Receivable || IsMoney(party.Kind) || party.Kind == LedgerAccountKind.OtherBalance))
        {
            _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("It names no customer or cash account to bring it in against.")));
            return;
        }
        if (IsMoney(party.Kind) && kind != LedgerDocumentKind.Invoice)
        {
            _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("Credits and refunds to customers are left out. Record it as a return or refund on its sale in Argo Books.")));
            return;
        }

        var doc = Document(v, kind == LedgerDocumentKind.Invoice && IsMoney(party.Kind) ? LedgerDocumentKind.CashSale : kind, party);
        AddLines(v, doc, party, sign, isSale: true);
        if (doc.Lines.Count == 0)
        {
            _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("It has no lines to bring in.")));
            return;
        }
        NoteParty(v, doc, _file.Customers);
        _file.Documents.Add(doc);
    }

    private void Purchase(VoucherContext v, LedgerDocumentKind kind)
    {
        // A purchase debits costs; a debit note to a supplier credits them back.
        var sign = kind == LedgerDocumentKind.SupplierCredit ? -1 : 1;
        var party = Party(v);
        if (party == null || !(party.Kind == LedgerAccountKind.Payable || IsMoney(party.Kind) || party.Kind == LedgerAccountKind.OtherBalance))
        {
            _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("It names no supplier or cash account to bring it in against.")));
            return;
        }

        var doc = Document(v, kind == LedgerDocumentKind.Bill && IsMoney(party.Kind) ? LedgerDocumentKind.Expense : kind, party);
        doc.Reference = NullIfEmpty(Value(v.Voucher, "REFERENCE"));
        AddLines(v, doc, party, sign, isSale: false);
        if (doc.Lines.Count == 0)
        {
            _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("It has no lines to bring in.")));
            return;
        }
        NoteParty(v, doc, _file.Suppliers);
        _file.Documents.Add(doc);
    }

    private LedgerDocument Document(VoucherContext v, LedgerDocumentKind kind, Posting party)
    {
        var doc = new LedgerDocument
        {
            Kind = kind,
            Date = v.Date,
            Number = v.Number,
            Reference = NullIfEmpty(Value(v.Voucher, "REFERENCE")),
            Party = IsMoney(party.Kind) ? NullIfEmpty(Value(v.Voucher, "PARTYNAME")) is { } buyer && !buyer.Equals(party.Ledger, StringComparison.OrdinalIgnoreCase) ? buyer : null : party.Ledger,
            Memo = NullIfEmpty(Value(v.Voucher, "NARRATION")),
            PaidThrough = IsMoney(party.Kind) ? party.Ledger : null,
            PlaceOfSupply = NullIfEmpty(Value(v.Voucher, "PLACEOFSUPPLY")) ?? NullIfEmpty(Value(v.Voucher, "STATENAME")),
            Total = Math.Abs(party.Debit),
            Label = v.Label
        };
        foreach (var bill in Kids(party.Entry, "BILLALLOCATIONS.LIST"))
        {
            var type = Value(bill, "BILLTYPE");
            var name = Value(bill, "NAME");
            if (type.Equals("New Ref", StringComparison.OrdinalIgnoreCase) && name.Length > 0)
            {
                doc.BillName ??= name;
                doc.DueDate ??= DueFrom(Value(bill, "BILLCREDITPERIOD"), v.Date);
            }
            else if (type.Equals("Agst Ref", StringComparison.OrdinalIgnoreCase) && name.Length > 0)
            {
                doc.Settles.Add(new LedgerSettlement(name, Math.Abs(Number(Value(bill, "AMOUNT")))));
            }
        }
        return doc;
    }

    private void AddLines(VoucherContext v, LedgerDocument doc, Posting party, int sign, bool isSale)
    {
        var items = InventoryEntries(v.Voucher);
        var allocated = new HashSet<XElement>(items.SelectMany(i => Kids(i, "ACCOUNTINGALLOCATIONS.LIST")));
        var itemLedgers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in items)
        {
            var ledger = Kids(entry, "ACCOUNTINGALLOCATIONS.LIST").Select(a => Value(a, "LEDGERNAME")).FirstOrDefault(l => l.Length > 0);
            if (ledger != null)
                itemLedgers.Add(ledger);
            doc.Lines.Add(ItemLine(entry, ledger, sign, isSale));
        }

        foreach (var posting in v.Postings.Where(p => !ReferenceEquals(p, party) && !allocated.Contains(p.Entry)
                     && !(IsCategory(p.Kind) && itemLedgers.Contains(p.Ledger))))
        {
            // A sale's amounts are credits and a purchase's are debits; sign turns notes the other way.
            var amount = sign * (isSale ? posting.Credit : posting.Debit);
            var nested = Kids(posting.Entry, "INVENTORYALLOCATIONS.LIST").ToList();
            switch (posting.Kind)
            {
                case LedgerAccountKind.Tax when HeadOf(string.Empty, posting.Ledger) is not null || _file.Account(posting.Ledger)?.TaxHead is not null:
                    doc.Taxes.Add(new LedgerTaxLine { Head = _file.Account(posting.Ledger)?.TaxHead ?? HeadOf(string.Empty, posting.Ledger)!.Value, Amount = amount });
                    break;
                case LedgerAccountKind.RoundOff:
                    doc.RoundOff += amount;
                    break;
                case var k when IsCategory(k) && nested.Count > 0:
                    foreach (var item in nested)
                        doc.Lines.Add(ItemLine(item, posting.Ledger, sign, isSale));
                    break;
                case var k when IsCategory(k):
                    doc.Lines.Add(new LedgerLine { Account = posting.Ledger, Description = posting.Ledger, Quantity = 1, Rate = amount, Amount = amount });
                    break;
                default:
                    if (amount != 0)
                        _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("The {0} posted to {1} is left out, as Argo Books keeps no balance sheet accounts.", _t.Money(Math.Abs(amount)), posting.Ledger)));
                    break;
            }
        }
    }

    private LedgerLine ItemLine(XElement entry, string? ledger, int sign, bool isSale)
    {
        var name = Value(entry, "STOCKITEMNAME");
        var item = _file.Item(name);
        // Item amounts follow the ledger they post to: a credit on a sale, a debit on a purchase.
        var amount = sign * (isSale ? Number(Value(entry, "AMOUNT")) : -Number(Value(entry, "AMOUNT")));
        var billed = Value(entry, "BILLEDQTY") is { Length: > 0 } b ? b : Value(entry, "ACTUALQTY");
        var quantity = Math.Abs(Number(billed));
        var rate = Math.Abs(Number(Value(entry, "RATE")));
        // Tally keeps no sales account on a stock item, so the item is filed under the first sales ledger it is sold through.
        if (item != null && isSale && ledger != null && _file.Account(ledger)?.Kind == LedgerAccountKind.Income)
            item.IncomeAccount ??= ledger;
        return new LedgerLine
        {
            Item = name,
            Account = ledger,
            Description = NullIfEmpty(Value(entry, "DESCRIPTION")) ?? (Kid(entry, "BASICUSERDESCRIPTION.LIST") is { } d ? NullIfEmpty(Value(d, "BASICUSERDESCRIPTION")) : null) ?? name,
            Quantity = quantity == 0 ? 1 : quantity,
            Rate = rate != 0 ? rate : quantity > 0 ? amount / quantity : amount,
            Amount = amount,
            Unit = NullIfEmpty(UnitIn(billed)) ?? item?.Unit,
            Hsn = NullIfEmpty(Value(entry, "GSTHSNNAME")) ?? item?.Hsn,
            TaxRate = Number(Value(entry, "GSTRATE")) is var r and > 0 ? r : item?.GstRate
        };
    }

    // A party missing from the masters is added from what the voucher says about it, GSTIN and state included.
    private void NoteParty(VoucherContext v, LedgerDocument doc, List<LedgerContact> list)
    {
        if (doc.Party == null || _file.Customers.Concat(_file.Suppliers).Any(c => c.Name.Equals(doc.Party, StringComparison.OrdinalIgnoreCase)))
            return;
        list.Add(new LedgerContact
        {
            Name = doc.Party,
            TaxNumber = NullIfEmpty(Value(v.Voucher, "PARTYGSTIN")),
            State = NullIfEmpty(Value(v.Voucher, "STATENAME")),
            GstRegistrationType = NullIfEmpty(Value(v.Voucher, "GSTREGISTRATIONTYPE")),
            Country = NullIfEmpty(Value(v.Voucher, "COUNTRYOFRESIDENCE"))
        });
    }

    private void Receipt(VoucherContext v)
    {
        var money = v.Postings.Where(p => IsMoney(p.Kind) && p.Debit > 0).ToList();
        var paidThrough = money.FirstOrDefault()?.Ledger;
        var income = new LedgerDocument { Kind = LedgerDocumentKind.OtherIncome, Date = v.Date, Number = v.Number, Memo = NullIfEmpty(Value(v.Voucher, "NARRATION")), PaidThrough = paidThrough, Label = v.Label };
        foreach (var posting in v.Postings.Where(p => !money.Contains(p)))
        {
            switch (posting.Kind)
            {
                case LedgerAccountKind.Receivable when posting.Credit > 0:
                    _file.Documents.Add(Payment(v, posting, LedgerDocumentKind.CustomerPayment, posting.Credit, paidThrough));
                    break;
                case LedgerAccountKind.Payable:
                    _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("Refunds from suppliers are left out. Record it as a supplier credit in Argo Books.")));
                    break;
                case LedgerAccountKind.Income:
                    income.Lines.Add(new LedgerLine { Account = posting.Ledger, Description = posting.Ledger, Rate = posting.Credit, Amount = posting.Credit });
                    break;
                case LedgerAccountKind.Tax when posting.Credit != 0 && income.Lines.Count > 0:
                    income.Taxes.Add(new LedgerTaxLine { Head = _file.Account(posting.Ledger)?.TaxHead ?? LedgerTaxHead.SalesTax, Amount = posting.Credit });
                    break;
                default:
                    if (posting.Debit != 0)
                        _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("The {0} posted to {1} is left out, as Argo Books keeps no balance sheet accounts.", _t.Money(Math.Abs(posting.Debit)), posting.Ledger)));
                    break;
            }
        }
        if (income.Lines.Count > 0)
        {
            income.Total = income.Subtotal + income.TaxTotal;
            _file.Documents.Add(income);
        }
    }

    private LedgerDocument Payment(VoucherContext v, Posting party, LedgerDocumentKind kind, decimal amount, string? paidThrough)
    {
        var doc = new LedgerDocument
        {
            Kind = kind, Date = v.Date, Number = v.Number, Reference = NullIfEmpty(Value(v.Voucher, "REFERENCE")), Party = party.Ledger,
            Memo = NullIfEmpty(Value(v.Voucher, "NARRATION")), Total = amount, PaidThrough = paidThrough, Label = v.Label
        };
        var bank = Kids(party.Entry, "BANKALLOCATIONS.LIST").FirstOrDefault()
                   ?? v.Postings.Where(p => IsMoney(p.Kind)).Select(p => Kids(p.Entry, "BANKALLOCATIONS.LIST").FirstOrDefault()).FirstOrDefault(b => b != null);
        doc.Method = NullIfEmpty(Value(bank, "TRANSACTIONTYPE")) ?? (paidThrough != null && KindOf(paidThrough) == LedgerAccountKind.Cash ? "Cash" : null);
        foreach (var bill in Kids(party.Entry, "BILLALLOCATIONS.LIST"))
        {
            var type = Value(bill, "BILLTYPE");
            var name = Value(bill, "NAME");
            var billAmount = Math.Abs(Number(Value(bill, "AMOUNT")));
            if (type.Equals("Agst Ref", StringComparison.OrdinalIgnoreCase) && name.Length > 0)
                doc.Settles.Add(new LedgerSettlement(name, billAmount));
        }
        return doc;
    }

    private void Payment(VoucherContext v)
    {
        var money = v.Postings.Where(p => IsMoney(p.Kind) && p.Credit > 0).ToList();
        var paidThrough = money.FirstOrDefault()?.Ledger;
        var expense = new LedgerDocument { Kind = LedgerDocumentKind.Expense, Date = v.Date, Number = v.Number, Memo = NullIfEmpty(Value(v.Voucher, "NARRATION")), PaidThrough = paidThrough, Label = v.Label };
        foreach (var posting in v.Postings.Where(p => !money.Contains(p)))
        {
            switch (posting.Kind)
            {
                case LedgerAccountKind.Payable when posting.Debit > 0:
                    _file.Documents.Add(Payment(v, posting, LedgerDocumentKind.SupplierPayment, posting.Debit, paidThrough));
                    break;
                case LedgerAccountKind.Receivable:
                    _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("Credits and refunds to customers are left out. Record it as a return or refund on its sale in Argo Books.")));
                    break;
                case LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales or LedgerAccountKind.RoundOff:
                    expense.Lines.Add(new LedgerLine { Account = posting.Ledger, Description = posting.Ledger, Rate = posting.Debit, Amount = posting.Debit });
                    break;
                case LedgerAccountKind.Tax when expense.Lines.Count > 0 && posting.Debit != 0 && _file.Account(posting.Ledger)?.TaxHead is { } head:
                    expense.Taxes.Add(new LedgerTaxLine { Head = head, Amount = posting.Debit });
                    break;
                case LedgerAccountKind.Tax:
                    _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("Tax payments are left out, as Argo Books records them when you mark the tax period filed.")));
                    break;
                default:
                    if (posting.Debit != 0)
                        _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("The {0} posted to {1} is left out, as Argo Books keeps no balance sheet accounts.", _t.Money(Math.Abs(posting.Debit)), posting.Ledger)));
                    break;
            }
        }
        if (expense.Lines.Count > 0)
        {
            expense.Party = NullIfEmpty(Value(v.Voucher, "PARTYLEDGERNAME")) is { } p && KindOf(p) == LedgerAccountKind.Payable ? p : null;
            expense.Total = expense.Subtotal + expense.TaxTotal;
            _file.Documents.Add(expense);
        }
    }

    // A journal brings in only what Argo Books can hold: costs debited to expenses and income credited to income.
    private void Journal(VoucherContext v)
    {
        var postings = v.Postings;
        if (postings.Any(p => (p.Kind is LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales && p.Debit < 0) || (p.Kind == LedgerAccountKind.Income && p.Credit < 0)))
        {
            _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("It takes money back out of income or expenses. Enter the change by hand in Argo Books.")));
            return;
        }
        var costs = postings.Where(p => p.Kind is LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales).ToList();
        var income = postings.Where(p => p.Kind == LedgerAccountKind.Income).ToList();
        if (costs.Count == 0 && income.Count == 0)
        {
            _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("It only moves amounts between balance sheet accounts, which Argo Books does not keep.")));
            return;
        }

        var memo = NullIfEmpty(Value(v.Voucher, "NARRATION"));
        if (costs.Count > 0)
        {
            // A cost owed to a supplier is a bill; any other is spent.
            var supplier = postings.FirstOrDefault(p => p.Kind == LedgerAccountKind.Payable && p.Credit > 0);
            var doc = new LedgerDocument
            {
                Kind = supplier != null ? LedgerDocumentKind.Bill : LedgerDocumentKind.Expense, Date = v.Date, Number = v.Number, Party = supplier?.Ledger,
                Memo = memo, Label = v.Label, BillName = supplier != null ? Kids(supplier.Entry, "BILLALLOCATIONS.LIST").Select(b => Value(b, "NAME")).FirstOrDefault(n => n.Length > 0) : null
            };
            doc.Lines.AddRange(costs.Select(c => new LedgerLine { Account = c.Ledger, Description = c.Ledger, Rate = c.Debit, Amount = c.Debit }));
            doc.Total = doc.Subtotal;
            _file.Documents.Add(doc);
        }
        if (income.Count > 0)
        {
            var customer = postings.FirstOrDefault(p => p.Kind == LedgerAccountKind.Receivable && p.Debit > 0);
            var doc = new LedgerDocument
            {
                Kind = customer != null ? LedgerDocumentKind.Invoice : LedgerDocumentKind.OtherIncome, Date = v.Date, Number = v.Number, Party = customer?.Ledger,
                Memo = memo, Label = v.Label, BillName = customer != null ? Kids(customer.Entry, "BILLALLOCATIONS.LIST").Select(b => Value(b, "NAME")).FirstOrDefault(n => n.Length > 0) : null
            };
            doc.Lines.AddRange(income.Select(c => new LedgerLine { Account = c.Ledger, Description = c.Ledger, Rate = c.Credit, Amount = c.Credit }));
            doc.Total = doc.Subtotal;
            _file.Documents.Add(doc);
        }
        foreach (var other in postings.Where(p => !IsCategory(p.Kind) && p.Kind is not (LedgerAccountKind.Receivable or LedgerAccountKind.Payable) && p.Debit != 0))
        {
            if (!IsMoney(other.Kind))
                _file.LeftOut.Add(new LedgerLeftOut(v.Label, _t.Tr("The {0} posted to {1} is left out, as Argo Books keeps no balance sheet accounts.", _t.Money(Math.Abs(other.Debit)), other.Ledger)));
        }
    }

    #endregion

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
