using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>Gathers a period's invoices, expenses, bank payments and contacts of a Czech business for its accountant's POHODA.</summary>
public sealed partial class PohodaExportBuilder
{
    private const string Crowns = "CZK";
    private const string ReverseChargeSale = "CZ:reverse-charge-sale";

    private readonly CompanyData _data;
    private readonly DateTime _start;
    private readonly DateTime _end;
    private readonly bool _vatPayer;
    private readonly SalesTaxRulesService? _rules;
    private readonly TaxCodeCatalog _catalog;
    private readonly Func<string, string, DateTime, decimal?>? _rate;
    private readonly Dictionary<string, PohodaContact> _contacts = new(StringComparer.Ordinal);
    private int _waiting;

    private PohodaExportBuilder(CompanyData data, DateTime start, DateTime end, SalesTaxRulesService? rules, Func<string, string, DateTime, decimal?>? rate)
    {
        _data = data;
        _start = start.Date;
        _end = end.Date;
        _vatPayer = CzechIds.IsVatPayer(data);
        _rules = rules;
        _catalog = new TaxCodeCatalog(data, rules).Remembering();
        _rate = rate;
    }

    /// <summary>The records dated in the period; <paramref name="rate"/> stands in for the app's own exchange rates.</summary>
    public static PohodaExport Build(CompanyData data, DateTime start, DateTime end, SalesTaxRulesService? rules = null,
        Func<string, string, DateTime, decimal?>? rate = null) =>
        new PohodaExportBuilder(data, start, end, rules, rate).Build();

    private PohodaExport Build()
    {
        var issued = IssuedInvoices();
        var received = ReceivedInvoices();
        var movements = MoneyIn().Concat(MoneyOut()).OrderBy(m => m.Date).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();
        var contacts = _contacts.Values
            .OrderBy(c => c.IsSupplier)
            .ThenBy(c => c.Company, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new PohodaExport(issued, received, movements, contacts, _vatPayer, _waiting);
    }

    private bool InPeriod(DateTime date) => date.Date >= _start && date.Date <= _end;

    private List<PohodaInvoice> IssuedInvoices()
    {
        var result = new List<PohodaInvoice>();
        // A cancelled invoice is not a sale, so it stays out of the books just as a draft does.
        foreach (var invoice in _data.Invoices.Where(i => i.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled)))
        {
            var taxDate = InvoiceParticulars.TaxPoint(invoice);
            // A VAT payer reports a sale in the period of its tax point, so the period picks invoices by it.
            if (!InPeriod(_vatPayer ? taxDate : invoice.IssueDate))
                continue;

            var currency = CurrencyOf(invoice.OriginalCurrency);
            var need = InvoiceParticulars.HomeCurrencyRateFor(invoice, _data, _rules) ?? new HomeCurrencyRate(currency, Crowns, taxDate, CzechIds.VatAgencyId);
            if (RateFor(currency, need) is not { } rate)
                continue;

            var subtotal = InvoiceMath.Subtotal(invoice.LineItems);
            var source = new Source(
                invoice.LineItems,
                Join(invoice.LineItems.Select(l => l.Description), "Faktura " + invoice.InvoiceNumber),
                subtotal, null, invoice.TaxRate, invoice.TaxIsFixed,
                invoice.PricesIncludeTax,
                InvoiceMath.Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent),
                InvoiceMath.CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent),
                string.IsNullOrWhiteSpace(invoice.CustomFeeLabel) ? "Poplatek" : invoice.CustomFeeLabel.Trim(),
                invoice.ShippingAmount, invoice.SecurityDeposit, invoice.Total, invoice.TaxParts, invoice.TaxAmount, taxDate, Issued: true);

            var customer = string.IsNullOrEmpty(invoice.CustomerId) ? null : _data.GetCustomer(invoice.CustomerId);
            var number = invoice.InvoiceNumber.Trim();
            result.Add(new PohodaInvoice(
                invoice.Id, true,
                number.Length is > 0 and <= 32 ? number : null,
                null,
                QrPlatba.VariableSymbol(number),
                invoice.IssueDate.Date, taxDate, invoice.DueDate.Date,
                Join(invoice.LineItems.Select(l => l.Description), "Faktura " + number),
                customer == null ? null : Contact(customer),
                "draft",
                currency == Crowns ? null : currency, rate,
                Items(source),
                Blank(invoice.Notes)));
        }

        return result.OrderBy(i => i.Date).ThenBy(i => i.Number, StringComparer.Ordinal).ToList();
    }

    private List<PohodaInvoice> ReceivedInvoices()
    {
        var result = new List<PohodaInvoice>();
        foreach (var expense in _data.Expenses.Where(e => InPeriod(e.Date)))
        {
            var currency = CurrencyOf(expense.OriginalCurrency);
            if (RateFor(currency, new HomeCurrencyRate(currency, Crowns, expense.Date.Date, CzechIds.VatAgencyId)) is not { } rate)
                continue;

            var supplier = string.IsNullOrEmpty(expense.SupplierId) ? null : _data.GetSupplier(expense.SupplierId);
            var text = Blank(expense.Description) ?? supplier?.Name ?? "Výdaj";
            var source = new Source(
                expense.LineItems,
                text,
                expense.Amount, expense.TaxCodeId, expense.TaxRate, false,
                expense.PricesIncludeTax,
                expense.Discount, expense.Fee, "Poplatek",
                expense.ShippingCost, 0m, expense.Total, expense.TaxParts, expense.TaxAmount, expense.Date.Date, Issued: false);

            var reference = Blank(expense.ReferenceNumber);
            result.Add(new PohodaInvoice(
                expense.Id, false,
                null,
                reference is { Length: <= 32 } ? reference : null,
                QrPlatba.VariableSymbol(reference),
                expense.Date.Date, expense.Date.Date, (expense.DueDate ?? expense.Date).Date,
                Cut(text, 240)!,
                supplier == null ? null : Contact(supplier),
                PaymentType(expense.PaymentMethod),
                currency == Crowns ? null : currency, rate,
                Items(source),
                Blank(expense.Notes)));
        }

        return result.OrderBy(i => i.Date).ThenBy(i => i.Id, StringComparer.Ordinal).ToList();
    }

    private IEnumerable<PohodaMovement> MoneyIn()
    {
        foreach (var payment in _data.Payments.Where(p => InPeriod(p.Date) && ThroughBank(p.PaymentMethod, p.BankMatched)))
        {
            if (payment.IsCreditNote || payment.IsBadDebt || payment.Amount == 0)
                continue;
            if (InCrowns(Math.Abs(payment.Amount), payment.OriginalCurrency, payment.Date) is not { } amount)
                continue;

            var invoice = string.IsNullOrEmpty(payment.InvoiceId) ? null : _data.GetInvoice(payment.InvoiceId);
            var customerId = invoice?.CustomerId is { Length: > 0 } id ? id : payment.CustomerId;
            var customer = string.IsNullOrEmpty(customerId) ? null : _data.GetCustomer(customerId);
            var moneyIn = !payment.IsRefund && payment.Amount > 0;
            var symbol = QrPlatba.VariableSymbol(invoice?.InvoiceNumber ?? payment.ReferenceNumber);
            var name = customer == null ? null : Contact(customer);
            var text = invoice != null
                ? (moneyIn ? "Úhrada faktury " : "Vrácení platby k faktuře ") + invoice.InvoiceNumber
                : Blank(payment.Notes) ?? name?.Company ?? (moneyIn ? "Příjem" : "Výdej");
            yield return new PohodaMovement(payment.Id, moneyIn, payment.Date.Date, amount, symbol, Cut(text, 96)!, name, Blank(payment.Notes));
        }
    }

    private IEnumerable<PohodaMovement> MoneyOut()
    {
        foreach (var expense in _data.Expenses)
        {
            if (expense.CashDate is not { } paid || !InPeriod(paid)
                || !ThroughBank(expense.PaymentMethod, expense.BankMatched || expense.PaidByBankLineId != null))
                continue;
            if (InCrowns(expense.Total, expense.OriginalCurrency, paid) is not { } amount || amount == 0)
                continue;

            var supplier = string.IsNullOrEmpty(expense.SupplierId) ? null : _data.GetSupplier(expense.SupplierId);
            var name = supplier == null ? null : Contact(supplier);
            var text = Blank(expense.Description) ?? name?.Company ?? "Výdaj";
            yield return new PohodaMovement(expense.Id, amount < 0, paid.Date, Math.Abs(amount),
                QrPlatba.VariableSymbol(expense.ReferenceNumber), Cut(text, 96)!, name, null);
        }
    }

    /// <summary>Whether the money went through the bank account: matched to a bank line, or paid by transfer, debit card or cheque.</summary>
    private static bool ThroughBank(PaymentMethod method, bool matched) =>
        matched || method is PaymentMethod.BankTransfer or PaymentMethod.DebitCard or PaymentMethod.Check;

    private static string PaymentType(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "cash",
        PaymentMethod.CreditCard or PaymentMethod.DebitCard => "creditcard",
        PaymentMethod.Check => "cheque",
        _ => "draft"
    };

    private static string CurrencyOf(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant();

    /// <summary>The crowns one unit of the document's currency is worth on its tax date: the Czech National Bank's rate once fetched, otherwise the app's own; null while neither is here.</summary>
    private decimal? RateFor(string currency, HomeCurrencyRate need)
    {
        if (currency == Crowns)
            return 1m;
        if (InvoiceParticulars.ConversionRate(need, rate: _rate) is { } found)
            return found.Rate;
        _waiting++;
        return null;
    }

    private decimal? InCrowns(decimal amount, string? currency, DateTime date)
    {
        var from = CurrencyOf(currency);
        if (from == Crowns)
            return Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        if ((_rate ?? InvoiceParticulars.CachedRate)(from, Crowns, date.Date) is { } rate and > 0)
            return Math.Round(amount * rate, 2, MidpointRounding.AwayFromZero);
        _waiting++;
        return null;
    }

    private PohodaContact Contact(Customer customer)
    {
        var key = "C:" + customer.Id;
        if (_contacts.TryGetValue(key, out var known))
            return known;

        var company = Blank(customer.CompanyName) ?? Blank(customer.Name) ?? customer.Id;
        var person = Blank(customer.Name) is { } name && name != company ? name : null;
        var ico = CzechIds.CleanIco(customer.EInvoicing?.LegalId);
        var contact = new PohodaContact(key, Cut(company, 255)!, Cut(person, 64),
            Cut(Blank(customer.Address.Street), 64), Cut(Blank(customer.Address.City), 45), Cut(Blank(customer.Address.ZipCode), 15),
            ForeignCountry(customer.Address.Country), ico.Length == 8 ? ico : null, Dic(customer.TaxNumber),
            Cut(Blank(customer.Phone), 40), Cut(Blank(customer.Email), 98), null, IsCustomer: true, IsSupplier: false);
        _contacts[key] = contact;
        return contact;
    }

    private PohodaContact Contact(Supplier supplier)
    {
        var key = "S:" + supplier.Id;
        if (_contacts.TryGetValue(key, out var known))
            return known;

        var company = Blank(supplier.Name) ?? supplier.Id;
        var person = Blank(supplier.ContactPerson) is { } name && name != company ? name : null;
        var (ico, dic) = SupplierNumbers(supplier.TaxNumber);
        var contact = new PohodaContact(key, Cut(company, 255)!, Cut(person, 64),
            Cut(Blank(supplier.Address.Street), 64), Cut(Blank(supplier.Address.City), 45), Cut(Blank(supplier.Address.ZipCode), 15),
            ForeignCountry(supplier.Address.Country), ico, dic,
            Cut(Blank(supplier.Phone), 40), Cut(Blank(supplier.Email), 98), Cut(Blank(supplier.Website), 96), IsCustomer: false, IsSupplier: true);
        _contacts[key] = contact;
        return contact;
    }

    /// <summary>A supplier's IČO and DIČ from the one tax number Argo keeps: eight digits are an IČO, a country prefix makes a DIČ, and a Czech legal entity's DIČ holds its IČO.</summary>
    private static (string? Ico, string? Dic) SupplierNumbers(string? taxNumber)
    {
        var number = Regex.Replace(taxNumber ?? "", @"\s", "").ToUpperInvariant();
        if (IcoPattern().IsMatch(number))
            return (number, null);
        if (!VatNumberPattern().IsMatch(number))
            return (null, null);
        return (number.StartsWith("CZ", StringComparison.Ordinal) && IcoPattern().IsMatch(number[2..]) ? number[2..] : null, number);
    }

    private static string? Dic(string? taxNumber) =>
        Regex.Replace(taxNumber ?? "", @"\s", "").ToUpperInvariant() is { Length: > 0 and <= 18 } dic ? dic : null;

    private static string? ForeignCountry(string? country) =>
        Countries.Find(country)?.Code is { } code && code != "CZ" ? code : null;

    [GeneratedRegex(@"^\d{8}$")]
    private static partial Regex IcoPattern();

    [GeneratedRegex(@"^[A-Z]{2}[0-9A-Z]{2,13}$")]
    private static partial Regex VatNumberPattern();

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Cut(string? text, int max) => text == null ? null : text.Length <= max ? text : text[..max].TrimEnd();

    private static string Join(IEnumerable<string> texts, string fallback) =>
        Cut(string.Join(", ", texts.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct()) is { Length: > 0 } joined ? joined : fallback, 240)!;

    // ---- Lines and VAT ----

    private enum LineKind
    {
        Taxed,
        ReverseCharge,
        NotClaimable
    }

    /// <summary>What a record holds for its lines and VAT, read the same way for an invoice and an expense.</summary>
    private sealed record Source(
        IReadOnlyList<LineItem> Lines,
        string FallbackText,
        decimal FallbackAmount,
        string? FallbackCode,
        decimal RecordPercent,
        bool TaxIsFixed,
        bool PricesIncludeTax,
        decimal Discount,
        decimal Fee,
        string FeeLabel,
        decimal Shipping,
        decimal Deposit,
        decimal Total,
        IReadOnlyList<RecordedTaxPart> Parts,
        decimal TaxAmount,
        DateTime TaxDate,
        bool Issued);

    /// <summary>A line before its VAT is split out, its amount on the record's price basis: with VAT when the prices include it.</summary>
    private sealed record Piece(string Text, decimal Quantity, string? Unit, decimal UnitPrice, decimal Amount, decimal Percent, LineKind Kind, bool Pdp);

    /// <summary>The record's lines with their VAT, adding up to exactly its total and its recorded VAT.</summary>
    private List<PohodaItem> Items(Source s)
    {
        var pieces = Pieces(s);
        var vat = ShareVat(s, pieces);
        var items = new List<PohodaItem>();
        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            var share = vat[i];
            decimal price, tax;
            if (piece.Kind == LineKind.Taxed && piece.Percent > 0)
            {
                tax = share;
                price = s.PricesIncludeTax ? piece.Amount - share : piece.Amount;
            }
            else
            {
                // VAT that cannot be claimed back is part of what the purchase cost.
                tax = 0m;
                price = s.PricesIncludeTax || piece.Kind != LineKind.NotClaimable ? piece.Amount : piece.Amount + share;
            }

            var note = piece.Kind switch
            {
                LineKind.ReverseCharge => $"Přenesení daňové povinnosti, sazba {piece.Percent:0.##} %",
                LineKind.NotClaimable => "DPH bez nároku na odpočet",
                _ => null
            };
            items.Add(new PohodaItem(piece.Text, piece.Quantity, piece.Unit, piece.UnitPrice,
                s.PricesIncludeTax && tax != 0, tax != 0 || (piece.Kind == LineKind.Taxed && _vatPayer) ? piece.Percent : 0m,
                price, tax, piece.Pdp || (piece.Kind == LineKind.ReverseCharge && s.Issued), piece.Kind == LineKind.NotClaimable, note));
        }

        // Rounding the record made on its own lands on its largest line, so the file adds up to the total the owner sees.
        var difference = Math.Round(s.Total - items.Sum(i => i.Total), 2);
        if (difference != 0 && items.Count > 0)
        {
            var largest = items.IndexOf(items.MaxBy(i => Math.Abs(i.Total))!);
            items[largest] = items[largest] with { Price = items[largest].Price + difference };
        }

        return items.Select(Priced).ToList();
    }

    /// <summary>The item with the quantity and unit price POHODA works its amounts out from: the line's own when they make its amount exactly, otherwise one of the whole amount.</summary>
    private static PohodaItem Priced(PohodaItem item)
    {
        var basis = item.PricesIncludeVat ? item.Total : item.Price;
        return item.Quantity > 0 && Math.Round(item.Quantity * item.UnitPrice, 2, MidpointRounding.AwayFromZero) == basis
            ? item
            : item with { Quantity = 1m, UnitPrice = basis };
    }

    private List<Piece> Pieces(Source s)
    {
        var pieces = new List<Piece>();
        var spread = s.TaxAmount != 0 && !InvoiceMath.HasTaxCodes(s.Lines) && !LineAllocation.HasLineTax(s.Lines);
        foreach (var line in s.Lines)
        {
            var (percent, kind, pdp) = RateOf(line.TaxCodeId, line.TaxRate != 0 ? line.TaxRate * 100m : spread ? RecordPercent(s) : 0m, s);
            pieces.Add(new Piece(Cut(Blank(line.Description) ?? s.FallbackText, 90)!, line.Quantity, Cut(Blank(line.Unit), 10),
                line.UnitPrice, line.Subtotal, percent, kind, pdp));
        }

        if (pieces.Count == 0)
        {
            var (percent, kind, pdp) = RateOf(s.FallbackCode, s.TaxAmount != 0 ? RecordPercent(s) : 0m, s);
            pieces.Add(new Piece(Cut(s.FallbackText, 90)!, 1m, null, s.FallbackAmount, s.FallbackAmount, percent, kind, pdp));
        }

        // The discount, fee and shipping are taxed with the lines in proportion, as Argo works out the tax.
        var groups = pieces.GroupBy(p => (p.Percent, p.Kind, p.Pdp)).Select(g => (g.Key, Amount: g.Sum(p => p.Amount))).ToList();
        AddShared(pieces, groups, -s.Discount, "Sleva");
        AddShared(pieces, groups, s.Fee, Cut(s.FeeLabel, 90)!);
        AddShared(pieces, groups, s.Shipping, "Doprava");
        if (s.Deposit != 0)
            pieces.Add(new Piece("Kauce", 1m, null, s.Deposit, s.Deposit, 0m, LineKind.Taxed, false));
        return pieces;
    }

    private static void AddShared(List<Piece> pieces, List<((decimal Percent, LineKind Kind, bool Pdp) Key, decimal Amount)> groups, decimal amount, string text)
    {
        if (amount == 0)
            return;
        var shares = Allocate(amount, groups.Select(g => g.Amount).ToList());
        for (var i = 0; i < groups.Count; i++)
            if (shares[i] != 0)
                pieces.Add(new Piece(text, 1m, null, shares[i], shares[i], groups[i].Key.Percent, groups[i].Key.Kind, groups[i].Key.Pdp));
    }

    /// <summary>A line's VAT percent and how its VAT is treated, from its code on the tax date, or the percent Argo stored when it has none.</summary>
    private (decimal Percent, LineKind Kind, bool Pdp) RateOf(string? codeId, decimal storedPercent, Source s)
    {
        if (!_vatPayer)
            return (0m, LineKind.Taxed, false);
        if (string.IsNullOrEmpty(codeId) || _catalog.Resolve(codeId, s.TaxDate) is not { } code)
            return (storedPercent, LineKind.Taxed, false);
        if (code.Treatment == TaxTreatment.ReverseCharge)
            return (code.Percent, LineKind.ReverseCharge, false);
        if (!s.Issued && code.Parts.Count > 0 && code.Parts.All(p => p.ClaimableShare == 0))
            return (code.Percent, LineKind.NotClaimable, false);
        return (code.Percent, LineKind.Taxed, s.Issued && code.Id == ReverseChargeSale);
    }

    /// <summary>The single percent the record charged, from its tax parts or its own rate, or zero.</summary>
    private static decimal RecordPercent(Source s)
    {
        var percents = s.Parts.Where(p => !p.ReverseCharge).Select(p => p.Percent).Distinct().ToList();
        if (percents.Count == 1)
            return percents[0];
        return s.TaxIsFixed ? 0m : s.RecordPercent;
    }

    /// <summary>Each piece's VAT: the recorded VAT of its rate, or the record's whole VAT shared by rate, then shared among the rate's pieces.</summary>
    private static decimal[] ShareVat(Source s, List<Piece> pieces)
    {
        var result = new decimal[pieces.Count];
        var groups = pieces.Select((p, i) => (Piece: p, Index: i))
            .Where(x => x.Piece.Percent > 0 && x.Piece.Kind != LineKind.ReverseCharge)
            .GroupBy(x => (x.Piece.Percent, x.Piece.Kind))
            .ToList();
        if (groups.Count == 0)
            return result;

        var natural = groups.Select(g => g.Sum(x => Natural(x.Piece, s.PricesIncludeTax))).ToList();
        var charged = s.Parts.Where(p => !p.ReverseCharge).ToList();
        List<decimal> totals;
        if (charged.Count > 0 && charged.All(p => groups.Any(g => Matches(p, g.Key))) && groups.All(g => charged.Any(p => Matches(p, g.Key))))
            totals = groups.Select(g => charged.Where(p => Matches(p, g.Key)).Sum(p => p.Amount)).ToList();
        else
            totals = Allocate(charged.Count > 0 ? charged.Sum(p => p.Amount) : s.TaxAmount, natural);

        for (var g = 0; g < groups.Count; g++)
        {
            var members = groups[g].ToList();
            var shares = Allocate(totals[g], members.Select(x => Natural(x.Piece, s.PricesIncludeTax)).ToList());
            for (var m = 0; m < members.Count; m++)
                result[members[m].Index] = shares[m];
        }

        return result;
    }

    private static bool Matches(RecordedTaxPart part, (decimal Percent, LineKind Kind) group) =>
        part.Percent == group.Percent && (part.ClaimableShare == 0) == (group.Kind == LineKind.NotClaimable);

    /// <summary>The VAT a piece carries on its own, worked out from below or, when the price includes VAT, from above as § 37 of the VAT Act does.</summary>
    private static decimal Natural(Piece piece, bool pricesIncludeTax) =>
        Math.Round(pricesIncludeTax ? piece.Amount - piece.Amount / (1m + piece.Percent / 100m) : piece.Amount * piece.Percent / 100m,
            2, MidpointRounding.AwayFromZero);

    /// <summary>Shares an amount in proportion to the weights, in cents, with what rounding leaves over on the largest weight.</summary>
    private static List<decimal> Allocate(decimal amount, IReadOnlyList<decimal> weights)
    {
        var shares = new List<decimal>(weights.Count);
        if (weights.Count == 0)
            return shares;
        var total = weights.Sum();
        for (var i = 0; i < weights.Count; i++)
            shares.Add(total == 0
                ? (i == 0 ? amount : 0m)
                : Math.Round(amount * weights[i] / total, 2, MidpointRounding.AwayFromZero));

        var left = amount - shares.Sum();
        if (left != 0)
        {
            var largest = 0;
            for (var i = 1; i < weights.Count; i++)
                if (Math.Abs(weights[i]) > Math.Abs(weights[largest]))
                    largest = i;
            shares[largest] += left;
        }

        return shares;
    }
}
