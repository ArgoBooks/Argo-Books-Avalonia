using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Singapore;

/// <summary>One GST code's part of a submission: the value before GST and the GST, negative for a refund.</summary>
public sealed record IrasDataLine(string GstCode, decimal Amount, decimal Gst);

/// <summary>
/// A submission as the books make it today, with its lines, the customer's or supplier's UEN when there is one, and for a supplier's
/// InvoiceNow invoice the access point's id for it.
/// </summary>
public sealed record IrasDataItem(IrasDataSubmission Submission, IReadOnlyList<IrasDataLine> Lines, string? PartyUen, string? ReceivedId)
{
    /// <summary>True when what the books say now differs from what went to IRAS, so it goes again under the same UUID.</summary>
    public bool DiffersFrom(IrasDataSubmission sent) =>
        sent.Kind != Submission.Kind || sent.Amount != Submission.Amount || sent.Gst != Submission.Gst || sent.GstCode != Submission.GstCode || sent.Party != Submission.Party
        || sent.DocumentNumber != Submission.DocumentNumber || sent.DocumentDate.Date != Submission.DocumentDate.Date
        || !sent.RecordIds.Order(StringComparer.Ordinal).SequenceEqual(Submission.RecordIds.Order(StringComparer.Ordinal));
}

/// <summary>What IRAS should have under the GST InvoiceNow Requirement, worked out from the same figures as the GST F5.</summary>
public static class IrasDataPlan
{
    /// <summary>The first day the requirement applies: the date the owner entered from IRAS's letter, else the day the GST registration took effect.</summary>
    public static DateTime? RequirementStart(CompanyData data) =>
        (data.Settings.EInvoicing?.Singapore?.RequirementFrom ?? SgGstDueDates.RegistrationOf(data)?.SchemeStart)?.Date;

    /// <summary>The first day the company's books have a sale or purchase, or null when they have none yet.</summary>
    public static DateTime? BooksStart(CompanyData data) =>
        data.Revenues.Select(r => r.Date).Concat(data.Expenses.Select(e => e.Date)).Concat(data.Invoices.Select(i => i.IssueDate))
            .Where(d => d.Year >= 1900).Select(d => (DateTime?)d.Date).Min();

    /// <summary>The data of each sale and each purchase GST is claimed on, dated from <paramref name="from"/> through <paramref name="through"/>.</summary>
    public static List<IrasDataItem> For(CompanyData data, DateTime from, DateTime through, SalesTaxRulesService? rules = null)
    {
        if (SgGstDueDates.RegistrationOf(data) is not { } reg || through.Date < from.Date)
            return [];
        var books = SalesTaxFormBooks.For(data, reg, new SalesTaxPeriods.Period(from.Date, through.Date, null), rules ?? SalesTaxRulesService.Shared);
        var summarise = data.Settings.EInvoicing?.Singapore?.SummariseDailySales ?? true;
        var revenues = data.Revenues.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var invoices = data.Invoices.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var payments = data.Payments.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var expenses = data.Expenses.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        var received = (data.IncomingEInvoices ?? [])
            .Where(i => i.Country == EInvoiceCountry.Singapore && i.SystemId != null && i.ExpenseId != null && i.Source == Incoming.IncomingEInvoiceSource.TaxSystem)
            .GroupBy(i => i.ExpenseId!).ToDictionary(g => g.Key, g => g.First().SystemId!);
        // A credit note that went over InvoiceNow reaches IRAS with its delivery, like the invoice it corrects.
        var creditedOnNetwork = CorrectionNotes.All(data).Where(n => Delivered(n.EInvoice)).Select(n => n.InvoiceId).ToHashSet(StringComparer.Ordinal);

        var groups = new Dictionary<string, Group>(StringComparer.Ordinal);
        foreach (FormAmount amount in books.Amounts.Where(a => a.Own && a.RecordId != null))
        {
            if (amount.Kind is FormRecordKind.Sale or FormRecordKind.Refund)
            {
                if (SaleCode(amount) is not { } code)
                    continue;
                var sign = amount.Kind == FormRecordKind.Refund ? -1m : 1m;
                Group? group = amount.Kind == FormRecordKind.Refund
                    ? RefundGroup(amount)
                    : amount.InvoiceId is { } invoiceId && invoices.TryGetValue(invoiceId, out var invoice) ? InvoiceGroup(invoice)
                    : revenues.TryGetValue(amount.RecordId!, out var revenue) ? RevenueGroup(revenue)
                    : null;
                group?.Add(amount.RecordId!, code, sign * amount.BeforeTax, sign * amount.Tax);
            }
            else if (amount.Kind == FormRecordKind.Purchase && amount.ReverseCharge == 0 && amount.Claimed != 0
                     && expenses.TryGetValue(amount.RecordId!, out var expense) && data.GetSupplier(expense.SupplierId ?? string.Empty) is not { IsSingaporeCustoms: true })
            {
                // Only the part of the GST the business claims goes to IRAS, with the value that part was charged on.
                var value = amount.Tax > 0 ? Math.Round(amount.BeforeTax * amount.Claimed / amount.Tax, 2, MidpointRounding.AwayFromZero) : amount.BeforeTax;
                var supplier = data.GetSupplier(expense.SupplierId ?? string.Empty);
                var onNetwork = received.TryGetValue(expense.Id, out var receivedId);
                Take("EXP-" + expense.Id, () => new Group(onNetwork ? IrasDataKind.PurchaseOnNetwork : IrasDataKind.PurchaseOffNetwork, expense.Date,
                        Number(expense.ReferenceNumber, expense.Id), supplier?.Name is { Length: > 0 } name ? name : SingaporeIds.Unnamed,
                        SingaporeIds.Uen(supplier?.TaxNumber), onNetwork ? receivedId : null))
                    .Add(expense.Id, "TX", value, amount.Claimed);
            }
        }

        return groups.Where(g => g.Value.Lines.Values.Any(l => l.Amount != 0 || l.Gst != 0)).Select(g => g.Value.Item(g.Key)).ToList();

        Group Take(string key, Func<Group> make) => groups.TryGetValue(key, out var found) ? found : groups[key] = make();

        Group InvoiceGroup(Invoice invoice)
        {
            var onNetwork = Delivered(invoice.EInvoice);
            var (party, uen) = Party(data.GetCustomer(invoice.CustomerId));
            return Take("INV-" + invoice.Id, () => new Group(onNetwork ? IrasDataKind.SaleOnNetwork : IrasDataKind.SaleOffNetwork, invoice.IssueDate,
                invoice.InvoiceNumber, party, uen, null, invoice.EInvoice?.Ids.Uuid));
        }

        Group RevenueGroup(Revenue revenue)
        {
            var (party, uen) = Party(revenue.CustomerId is { } customerId ? data.GetCustomer(customerId) : null);
            if (party == SingaporeIds.Unnamed && summarise)
            {
                var day = revenue.Date.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                return Take("DAY-" + day, () => new Group(IrasDataKind.SaleOffNetwork, revenue.Date.Date, "SALES-" + day, party, null, null));
            }
            return Take("REV-" + revenue.Id, () => new Group(IrasDataKind.SaleOffNetwork, revenue.Date, Number(revenue.ReferenceNumber, revenue.Id), party, uen, null));
        }

        Group? RefundGroup(FormAmount amount)
        {
            if (!payments.TryGetValue(amount.RecordId!, out var payment) || (amount.InvoiceId is { } invoiceId && creditedOnNetwork.Contains(invoiceId)))
                return null;
            var (party, uen) = Party(data.GetCustomer(payment.CustomerId));
            return Take("PAY-" + payment.Id, () => new Group(IrasDataKind.SaleOffNetwork, payment.Date, Number(payment.ReferenceNumber, payment.Id), party, uen, null));
        }
    }

    /// <summary>IRAS's code for a sale's GST, or null for a sale the requirement leaves out: out of scope, under the reverse charge, or an exempt financial service.</summary>
    private static string? SaleCode(FormAmount amount) => amount.Treatment switch
    {
        _ when amount.CodeId?.EndsWith("exempt-financial", StringComparison.Ordinal) == true => null,
        TaxTreatment.ZeroRated => "ZR",
        TaxTreatment.Exempt => "ES33",
        TaxTreatment.OutOfScope or TaxTreatment.ReverseCharge => null,
        null when amount.Tax == 0 => null,
        _ => "SR"
    };

    /// <summary>A customer IRAS takes by name, with their UEN when they have one; a person is "NA".</summary>
    private static (string Party, string? Uen) Party(Customer? customer)
    {
        if (customer == null || customer.EInvoicing?.IsConsumer == true)
            return (SingaporeIds.Unnamed, null);
        var uen = SingaporeIds.Uen(customer.EInvoicing?.LegalId) ?? SingaporeIds.Uen(customer.TaxNumber);
        var business = uen != null || !string.IsNullOrWhiteSpace(customer.CompanyName) || !string.IsNullOrWhiteSpace(customer.TaxNumber);
        return business ? (customer.CompanyName is { Length: > 0 } company ? company : customer.Name, uen) : (SingaporeIds.Unnamed, null);
    }

    /// <summary>True once InvoiceNow delivered the document, which passes its data to IRAS; until then, or after a failed delivery, the business sends the data itself.</summary>
    private static bool Delivered(Records.EInvoiceRecord? record) =>
        record is { Country: EInvoiceCountry.Singapore, Ids.AccessPointId: not null, Status: Records.EInvoiceStatus.Accepted or Records.EInvoiceStatus.RejectedByCustomer };

    private static string Number(string? reference, string id) => string.IsNullOrWhiteSpace(reference) ? id : reference.Trim();

    private sealed class Group(IrasDataKind kind, DateTime date, string number, string party, string? uen, string? receivedId, string? uuid = null)
    {
        public Dictionary<string, (decimal Amount, decimal Gst)> Lines { get; } = new(StringComparer.Ordinal);
        private readonly List<string> _records = [];

        public void Add(string recordId, string code, decimal amount, decimal gst)
        {
            if (!_records.Contains(recordId))
                _records.Add(recordId);
            var (had, hadGst) = Lines.GetValueOrDefault(code);
            Lines[code] = (had + amount, hadGst + gst);
        }

        public IrasDataItem Item(string key)
        {
            var lines = Lines.Select(l => new IrasDataLine(l.Key, Cents(l.Value.Amount), Cents(l.Value.Gst))).OrderBy(l => l.GstCode, StringComparer.Ordinal).ToList();
            var main = lines.OrderByDescending(l => Math.Abs(l.Amount)).First();
            return new IrasDataItem(new IrasDataSubmission
            {
                Id = "IRAS-" + key, Kind = kind, RecordIds = [.._records], DocumentDate = date.Date, DocumentNumber = number, Party = party,
                GstCode = main.GstCode, Amount = lines.Sum(l => l.Amount), Gst = lines.Sum(l => l.Gst), Uuid = uuid ?? string.Empty, PartyUen = uen
            }, lines, uen, receivedId);
        }

        private static decimal Cents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
