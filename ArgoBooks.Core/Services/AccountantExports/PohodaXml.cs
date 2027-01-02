using System.Globalization;
using System.Text;
using System.Xml;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>Writes a POHODA XML 2.0 data pack in Windows-1250, laid out as Stormware's import samples and schemas describe.</summary>
public static class PohodaXml
{
    public const string Extension = ".xml";
    public const string DataNamespace = "http://www.stormware.cz/schema/version_2/data.xsd";
    public const string InvoiceNamespace = "http://www.stormware.cz/schema/version_2/invoice.xsd";
    public const string BankNamespace = "http://www.stormware.cz/schema/version_2/bank.xsd";
    public const string AddressBookNamespace = "http://www.stormware.cz/schema/version_2/addressbook.xsd";
    public const string TypeNamespace = "http://www.stormware.cz/schema/version_2/type.xsd";
    public const string FilterNamespace = "http://www.stormware.cz/schema/version_2/filter.xsd";

    /// <summary>The Windows-1250 code page of Stormware's samples; a character it lacks is written as an XML character reference.</summary>
    public static Encoding Encoding { get; } = CodePagesEncodingProvider.Instance.GetEncoding(1250)!;

    /// <summary>The data pack's id, the same for every file of one company, as POHODA checks duplicates by it and each item's id.</summary>
    public static string PackId(string ico) => "ArgoBooks-" + ico;

    /// <summary>Writes the chosen parts for the company with this IČO and returns how many records the file holds.</summary>
    public static int Write(Stream stream, PohodaExport export, string ico, PohodaBooks books, PohodaParts parts, DateTime start, DateTime end)
    {
        var settings = new XmlWriterSettings { Encoding = Encoding, Indent = true, IndentChars = "  ", CloseOutput = false };
        using var w = XmlWriter.Create(stream, settings);
        w.WriteStartDocument();
        w.WriteStartElement("dat", "dataPack", DataNamespace);
        w.WriteAttributeString("version", "2.0");
        w.WriteAttributeString("id", PackId(ico));
        w.WriteAttributeString("ico", ico);
        w.WriteAttributeString("application", "Argo Books");
        w.WriteAttributeString("note", $"Argo Books {Day(start)} až {Day(end)}");
        w.WriteAttributeString("xmlns", "inv", null, InvoiceNamespace);
        w.WriteAttributeString("xmlns", "bnk", null, BankNamespace);
        w.WriteAttributeString("xmlns", "adb", null, AddressBookNamespace);
        w.WriteAttributeString("xmlns", "ftr", null, FilterNamespace);
        w.WriteAttributeString("xmlns", "typ", null, TypeNamespace);

        var records = 0;
        // The address book goes first, so the documents after it link to the contacts it adds.
        if (parts.HasFlag(PohodaParts.Contacts))
            foreach (var contact in export.Contacts)
                Item(w, "ADR-" + contact.Id, () => AddressBook(w, contact), ref records);
        if (parts.HasFlag(PohodaParts.IssuedInvoices))
            foreach (var invoice in export.Issued)
                Item(w, "FV-" + invoice.Id, () => Invoice(w, invoice, export.VatPayer, books), ref records);
        if (parts.HasFlag(PohodaParts.ReceivedInvoices))
            foreach (var invoice in export.Received)
                Item(w, "FP-" + invoice.Id, () => Invoice(w, invoice, export.VatPayer, books), ref records);
        if (parts.HasFlag(PohodaParts.Bank))
            foreach (var movement in export.Movements)
                Item(w, (movement.MoneyIn ? "BP-" : "BV-") + movement.Id, () => Bank(w, movement, books), ref records);

        w.WriteEndElement();
        w.WriteEndDocument();
        return records;
    }

    private static void Item(XmlWriter w, string id, Action content, ref int records)
    {
        w.WriteStartElement("dat", "dataPackItem", DataNamespace);
        w.WriteAttributeString("version", "2.0");
        w.WriteAttributeString("id", Cut(id, 64));
        content();
        w.WriteEndElement();
        records++;
    }

    private static void AddressBook(XmlWriter w, PohodaContact contact)
    {
        w.WriteStartElement("adb", "addressbook", AddressBookNamespace);
        w.WriteAttributeString("version", "2.0");

        // Stormware: "Pokud bude nalezen alespoň jeden záznam, import nebude proveden", so a contact already in POHODA is left as it is.
        w.WriteStartElement("adb", "actionType", AddressBookNamespace);
        w.WriteStartElement("adb", "add", AddressBookNamespace);
        w.WriteStartElement("ftr", "filter", FilterNamespace);
        if (contact.Ico != null)
            w.WriteElementString("ftr", "ico", FilterNamespace, contact.Ico);
        else
            w.WriteElementString("ftr", "company", FilterNamespace, contact.Company);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteStartElement("adb", "addressbookHeader", AddressBookNamespace);
        w.WriteStartElement("adb", "identity", AddressBookNamespace);
        Address(w, contact, link: false);
        w.WriteEndElement();
        Optional(w, "adb", "phone", AddressBookNamespace, contact.Phone);
        Optional(w, "adb", "email", AddressBookNamespace, contact.Email);
        Optional(w, "adb", "web", AddressBookNamespace, contact.Web);
        if (contact.IsSupplier)
            w.WriteElementString("adb", "p1", AddressBookNamespace, "true");
        if (contact.IsCustomer)
            w.WriteElementString("adb", "p2", AddressBookNamespace, "true");
        w.WriteEndElement();

        w.WriteEndElement();
    }

    /// <summary>A contact as a typ:address; linked, POHODA ties the document to the address book entry with the same IČO, DIČ or name.</summary>
    private static void Address(XmlWriter w, PohodaContact contact, bool link)
    {
        w.WriteStartElement("typ", "address", TypeNamespace);
        if (link)
            w.WriteAttributeString("linkToAddress", "true");
        w.WriteElementString("typ", "company", TypeNamespace, contact.Company);
        Optional(w, "typ", "name", TypeNamespace, contact.Name);
        Optional(w, "typ", "city", TypeNamespace, contact.City);
        Optional(w, "typ", "street", TypeNamespace, contact.Street);
        Optional(w, "typ", "zip", TypeNamespace, contact.Zip);
        Optional(w, "typ", "ico", TypeNamespace, contact.Ico);
        Optional(w, "typ", "dic", TypeNamespace, contact.Dic);
        if (contact.Country != null)
        {
            w.WriteStartElement("typ", "country", TypeNamespace);
            w.WriteElementString("typ", "ids", TypeNamespace, contact.Country);
            w.WriteEndElement();
        }

        w.WriteEndElement();
    }

    private static void Invoice(XmlWriter w, PohodaInvoice invoice, bool vatPayer, PohodaBooks books)
    {
        const string ns = InvoiceNamespace;
        w.WriteStartElement("inv", "invoice", ns);
        w.WriteAttributeString("version", "2.0");

        w.WriteStartElement("inv", "invoiceHeader", ns);
        w.WriteElementString("inv", "invoiceType", ns, invoice.Issued ? "issuedInvoice" : "receivedInvoice");
        if (invoice.Number != null)
        {
            w.WriteStartElement("inv", "number", ns);
            w.WriteElementString("typ", "numberRequested", TypeNamespace, invoice.Number);
            w.WriteEndElement();
        }

        Optional(w, "inv", "symVar", ns, invoice.VariableSymbol);
        Optional(w, "inv", "originalDocument", ns, invoice.OriginalDocument);
        // Stormware: the pairing symbol "se používá jen v účetnictví", where it pairs the invoice with its payment in the ledger.
        if (books == PohodaBooks.DoubleEntry)
            Optional(w, "inv", "symPar", ns, invoice.VariableSymbol);
        w.WriteElementString("inv", "date", ns, Date(invoice.Date));
        if (vatPayer)
            w.WriteElementString("inv", "dateTax", ns, Date(invoice.TaxDate));
        if (invoice.DueDate is { } due)
            w.WriteElementString("inv", "dateDue", ns, Date(due));
        Classification(w, "inv", ns, vatPayer ? "inland" : "nonSubsume");
        w.WriteElementString("inv", "text", ns, invoice.Text);
        if (invoice.Partner != null)
        {
            w.WriteStartElement("inv", "partnerIdentity", ns);
            Address(w, invoice.Partner, link: true);
            w.WriteEndElement();
        }

        w.WriteStartElement("inv", "paymentType", ns);
        w.WriteElementString("typ", "paymentType", TypeNamespace, invoice.PaymentType);
        w.WriteEndElement();
        Optional(w, "inv", "note", ns, invoice.Note);
        w.WriteEndElement();

        w.WriteStartElement("inv", "invoiceDetail", ns);
        foreach (var item in invoice.Items)
            InvoiceItem(w, item, invoice, vatPayer);
        w.WriteEndElement();

        w.WriteStartElement("inv", "invoiceSummary", ns);
        w.WriteElementString("inv", "roundingDocument", ns, "none");
        w.WriteElementString("inv", "roundingVAT", ns, "none");
        if (invoice.ForeignCurrency != null)
        {
            w.WriteStartElement("inv", "foreignCurrency", ns);
            w.WriteStartElement("typ", "currency", TypeNamespace);
            w.WriteElementString("typ", "ids", TypeNamespace, invoice.ForeignCurrency);
            w.WriteEndElement();
            w.WriteElementString("typ", "rate", TypeNamespace, invoice.Rate.ToString("0.######", CultureInfo.InvariantCulture));
            w.WriteElementString("typ", "amount", TypeNamespace, "1");
            w.WriteEndElement();
        }

        w.WriteEndElement();
        w.WriteEndElement();
    }

    private static void InvoiceItem(XmlWriter w, PohodaItem item, PohodaInvoice invoice, bool vatPayer)
    {
        const string ns = InvoiceNamespace;
        var (rate, historic) = RateVat(item.Percent, invoice.TaxDate);
        w.WriteStartElement("inv", "invoiceItem", ns);
        w.WriteElementString("inv", "text", ns, Cut(item.Text, 90));
        w.WriteElementString("inv", "quantity", ns, item.Quantity.ToString("0.####", CultureInfo.InvariantCulture));
        Optional(w, "inv", "unit", ns, item.Unit);
        w.WriteElementString("inv", "payVAT", ns, item.PricesIncludeVat ? "true" : "false");
        w.WriteElementString("inv", "rateVAT", ns, rate);
        if (historic is { } percent)
            w.WriteElementString("inv", "percentVAT", ns, percent.ToString("0.##", CultureInfo.InvariantCulture));

        // Stormware: with a foreign currency "je tuzemská částka při importu ignorována", so the amounts go in that currency.
        w.WriteStartElement("inv", invoice.ForeignCurrency == null ? "homeCurrency" : "foreignCurrency", ns);
        w.WriteElementString("typ", "unitPrice", TypeNamespace, Money(item.UnitPrice));
        w.WriteElementString("typ", "price", TypeNamespace, Money(item.Price));
        w.WriteElementString("typ", "priceVAT", TypeNamespace, Money(item.Vat));
        w.WriteEndElement();

        Optional(w, "inv", "note", ns, item.Note == null ? null : Cut(item.Note, 90));
        if (vatPayer && item.LeftOutOfVat)
            Classification(w, "inv", ns, "nonSubsume");
        if (item.ReverseCharge && invoice.Issued)
            w.WriteElementString("inv", "PDP", ns, "true");
        w.WriteEndElement();
    }

    private static void Bank(XmlWriter w, PohodaMovement movement, PohodaBooks books)
    {
        const string ns = BankNamespace;
        w.WriteStartElement("bnk", "bank", ns);
        w.WriteAttributeString("version", "2.0");

        w.WriteStartElement("bnk", "bankHeader", ns);
        w.WriteElementString("bnk", "bankType", ns, movement.MoneyIn ? "receipt" : "expense");
        Optional(w, "bnk", "symVar", ns, movement.VariableSymbol);
        w.WriteElementString("bnk", "dateStatement", ns, Date(movement.Date));
        w.WriteElementString("bnk", "datePayment", ns, Date(movement.Date));
        // The VAT is reported from the invoices, so the payment that settles one is left out of the VAT return.
        Classification(w, "bnk", ns, "nonSubsume");
        w.WriteElementString("bnk", "text", ns, Cut(movement.Text, 96));
        if (movement.Partner != null)
        {
            w.WriteStartElement("bnk", "partnerIdentity", ns);
            Address(w, movement.Partner, link: true);
            w.WriteEndElement();
        }

        // Stormware: the movement's own pairing symbol is for "pouze JU nebo DE"; double-entry books pair each line of the movement instead.
        if (books == PohodaBooks.TaxRecords)
            Optional(w, "bnk", "symPar", ns, movement.VariableSymbol);
        Optional(w, "bnk", "note", ns, movement.Note);
        w.WriteEndElement();

        if (books == PohodaBooks.DoubleEntry)
        {
            w.WriteStartElement("bnk", "bankDetail", ns);
            w.WriteStartElement("bnk", "bankItem", ns);
            w.WriteElementString("bnk", "text", ns, Cut(movement.Text, 90));
            w.WriteStartElement("bnk", "homeCurrency", ns);
            w.WriteElementString("bnk", "unitPrice", ns, Money(movement.Amount));
            w.WriteEndElement();
            Optional(w, "bnk", "symPar", ns, movement.VariableSymbol);
            w.WriteEndElement();
            w.WriteEndElement();
        }

        w.WriteStartElement("bnk", "bankSummary", ns);
        w.WriteElementString("bnk", "roundingDocument", ns, "none");
        w.WriteElementString("bnk", "roundingVAT", ns, "none");
        if (books == PohodaBooks.TaxRecords)
        {
            w.WriteStartElement("bnk", "homeCurrency", ns);
            w.WriteElementString("typ", "priceNone", TypeNamespace, Money(movement.Amount));
            w.WriteEndElement();
        }

        w.WriteEndElement();
        w.WriteEndElement();
    }

    private static void Classification(XmlWriter w, string prefix, string ns, string type)
    {
        w.WriteStartElement(prefix, "classificationVAT", ns);
        w.WriteElementString("typ", "classificationVATType", TypeNamespace, type);
        w.WriteEndElement();
    }

    /// <summary>The rateVAT POHODA reads for a percent on the tax date, and the percent itself when only a historic rate can carry it.</summary>
    public static (string Rate, decimal? Historic) RateVat(decimal percent, DateTime taxDate)
    {
        if (percent == 0)
            return ("none", null);
        if (percent == 21)
            return ("high", null);
        // Stormware: for documents from 1. 1. 2024 "low" is the reduced 12 %; up to 31. 12. 2023 "low" is 15 % and "third" is 10 %.
        if (taxDate >= new DateTime(2024, 1, 1))
        {
            if (percent == 12)
                return ("low", null);
        }
        else if (percent == 15)
            return ("low", null);
        else if (percent == 10)
            return ("third", null);

        return (percent > 12 ? "historyHigh" : "historyLow", percent);
    }

    private static void Optional(XmlWriter w, string prefix, string name, string ns, string? value)
    {
        if (!string.IsNullOrEmpty(value))
            w.WriteElementString(prefix, name, ns, value);
    }

    private static string Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.##", CultureInfo.InvariantCulture);

    private static string Date(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Day(DateTime date) => date.ToString("d. M. yyyy", CultureInfo.InvariantCulture);

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd();
}
