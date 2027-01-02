using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.AccountantExports;

namespace ArgoBooks.Core.Services.Brazil;

/// <summary>An account the file's entries book to: its key in Argo, its name and the contador's código reduzido, or empty while the owner has not given it.</summary>
public sealed record DominioAccount(string Key, string Name, string Code);

/// <summary>What a Domínio file of one period holds.</summary>
public sealed record DominioFile(string Text, int Customers, int Notes, int NotesWithheld, int Entries, decimal NotesTotal, IReadOnlyList<DominioAccount> Accounts)
{
    public int MissingCodes => Accounts.Count(a => a.Code.Length == 0);

    public static Encoding Encoding { get; } = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
}

/// <summary>
/// A period's NFS-e and money movements in the layout "Domínio Sistemas com Separador": the company (0000), the customers (0010), each
/// service note with its ISS and due date (3000, 3020, 3500), and the receipts and expenses as one-debit, one-credit entries (6000, 6100).
/// The contador imports it with Utilitários, Importação, Importação Padrão.
/// </summary>
public static class DominioExport
{
    public const string IssWithheldKey = "br:iss-withheld";
    public const string DasKey = "br:das";

    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    public static DominioFile Build(CompanyData data, DateTime from, DateTime to, DominioCodes codes)
    {
        var lines = new List<string>();
        var accounts = new Dictionary<string, DominioAccount>();
        string Account(string key, string name)
        {
            if (!accounts.TryGetValue(key, out var account))
                accounts[key] = account = new DominioAccount(key, name, codes.Accounts.TryGetValue(key, out var code) ? code.Trim() : string.Empty);
            return account.Code;
        }

        Line(lines, "0000", BrazilCompany.Cnpj(data) ?? string.Empty);
        var notes = data.Invoices.Where(i => i.EInvoice is { Status: EInvoiceStatus.Accepted } && i.IssueDate.Date >= from && i.IssueDate.Date <= to)
            .OrderBy(i => i.IssueDate).ThenBy(i => i.InvoiceNumber, StringComparer.Ordinal).ToList();
        var customers = notes.Select(n => data.GetCustomer(n.CustomerId)).OfType<Customer>().DistinctBy(c => c.Id).ToList();
        if (codes.Notes)
        {
            var receivables = Account(BookAccountKeys.Receivables, "Clientes");
            foreach (var customer in customers)
                CustomerLine(lines, customer, receivables);
            foreach (var note in notes)
                NoteLines(data, lines, note, codes);
        }

        var entries = 0;
        if (codes.Entries)
        {
            var bank = Account(DatevAccountKeys.Bank, "Banco conta movimento");
            var receivables = Account(BookAccountKeys.Receivables, "Clientes");
            foreach (var payment in data.Payments.Where(p => p.Date.Date >= from && p.Date.Date <= to).OrderBy(p => p.Date))
            {
                var invoice = data.GetInvoice(payment.InvoiceId);
                var who = DanfseHtml.CustomerName(data.GetCustomer(payment.CustomerId));
                entries += Entry(lines, payment.Date, bank, receivables, payment.Amount, $"Recebimento NFS-e {NumberOf(invoice)} {who}");
                if (invoice?.Brazil is { IssWithheld: true } brazil && !data.Payments.Any(p => p.InvoiceId == invoice.Id && p.Date < payment.Date))
                    entries += Entry(lines, payment.Date, Account(IssWithheldKey, "ISS retido pelo tomador"), receivables, brazil.IssAmount,
                        $"ISS retido NFS-e {NumberOf(invoice)} {who}");
            }
            foreach (var expense in data.Expenses.Where(e => e.CashDate is { } paid && paid.Date >= from && paid.Date <= to).OrderBy(e => e.CashDate))
            {
                var category = SimplesNacional.CategoryOf(data, expense);
                var name = category != null ? data.GetCategory(category)?.Name ?? "Despesas" : "Despesas gerais";
                var supplier = expense.SupplierId != null ? data.GetSupplier(expense.SupplierId)?.Name : null;
                var debit = Account(category != null ? BookAccountKeys.Expense(category) : "expense:", name);
                entries += Entry(lines, expense.CashDate!.Value, debit, bank, expense.Total,
                    supplier == null ? expense.Description : $"{expense.Description} {supplier}");
            }
            foreach (var das in data.Settings.Company.Brazil?.DasPayments.Where(p => p.PaidOn.Date >= from && p.PaidOn.Date <= to) ?? [])
                entries += Entry(lines, das.PaidOn, Account(DasKey, "Simples Nacional a recolher"), bank, das.Amount, $"Pagamento DAS {das.Month:00}/{das.Year}");
        }

        var text = string.Join("\r\n", lines) + "\r\n";
        return new DominioFile(text, codes.Notes ? customers.Count : 0, codes.Notes ? notes.Count : 0,
            codes.Notes ? notes.Count(n => n.Brazil?.IssWithheld == true) : 0, entries, notes.Where(n => !Cancelled(n)).Sum(n => n.Subtotal), [.. accounts.Values]);
    }

    // A replaced NFS-e is cancelled by the Sefin Nacional when its substitute is issued, so only the substitute carries the revenue.
    private static bool Cancelled(Invoice note) => note.EInvoice?.Ids is { } ids && (ids.NfseCancelledAt != null || ids.NfseReplacedBy != null);

    private static string NumberOf(Invoice? invoice) => invoice?.EInvoice?.Ids.NfseNumber ?? invoice?.InvoiceNumber ?? string.Empty;

    private static void CustomerLine(List<string> lines, Customer customer, string account)
    {
        var (street, number, complement, district) = SplitStreet(customer.Address.Street);
        var phone = BrazilCompany.NationalPhone(customer.Phone);
        var city = BrazilCities.Find(customer.Brazil?.MunicipalityCode);
        var company = BrazilCompany.IsCompany(customer);
        Line(lines, "0010", BrazilCompany.Digits(customer.TaxNumber), Text(DanfseHtml.CustomerName(customer), 150), Text(DanfseHtml.CustomerName(customer), 40),
            Text(street), number, Text(complement), Text(district), city?.Code ?? string.Empty, city?.State ?? customer.Address.State, string.Empty,
            BrazilCompany.Digits(customer.Address.ZipCode), string.Empty, customer.Brazil?.MunicipalRegistration ?? string.Empty, string.Empty,
            phone.Length >= 10 ? phone[..2] : string.Empty, phone.Length >= 10 ? phone[2..] : phone, string.Empty, Date(customer.CreatedAt),
            account, string.Empty, "N", company ? "7" : string.Empty, string.Empty, "N", string.Empty, string.Empty, "N", string.Empty,
            string.Empty, string.Empty, string.Empty, string.Empty);
    }

    private static void NoteLines(CompanyData data, List<string> lines, Invoice note, DominioCodes codes)
    {
        var customer = data.GetCustomer(note.CustomerId);
        var facts = note.Brazil ?? new Models.Brazil.InvoiceBrazil();
        var withheld = facts.IssWithheld;
        var cancelled = Cancelled(note);
        var home = BrazilCities.Find(BrazilCompany.HomeCity(data));
        var city = BrazilCities.Find(customer?.Brazil?.MunicipalityCode);
        var cfps = city?.Code == home?.Code ? codes.CfpsSameCity : city?.State == home?.State ? codes.CfpsOtherCity : codes.CfpsOtherState;
        var number = NumberOf(note);
        var value = cancelled ? 0m : note.Subtotal;
        var description = string.Join("; ", note.LineItems.Select(l => l.Description.Trim()).Where(d => d.Length > 0));
        Line(lines, "3000", codes.Species, BrazilCompany.Digits(customer?.TaxNumber), city?.State ?? string.Empty,
            withheld ? codes.AccumulatorWithheld : codes.Accumulator, string.Empty, number, string.Empty, number,
            Date(facts.Competence ?? note.IssueDate), Date(note.IssueDate), Amount(value), Text(description, 255), string.Empty, "E", "E", "E", "E",
            facts.IssCityCode, cancelled ? "2" : "11", cfps, string.Empty, string.Empty, customer?.Brazil?.MunicipalRegistration ?? string.Empty,
            note.EInvoice?.Ids.NfseKey ?? string.Empty, string.Empty, string.Empty, string.Empty, Amount(value), Amount(0m), "5", string.Empty);
        if (cancelled)
            return;
        if (withheld)
            Line(lines, "3020", "18", Amount(0m), Amount(value), Amount(facts.IssRate ?? 0m), Amount(facts.IssAmount), Amount(0m), Amount(0m), Amount(value),
                string.Empty, string.Empty);
        else
            Line(lines, "3020", "3", Amount(0m), Amount(value), Amount(0m), Amount(0m), Amount(0m), Amount(0m), Amount(value), string.Empty, string.Empty);
        Line(lines, "3500", Date(note.DueDate), Amount(value), Amount(0m), Amount(0m), Amount(0m), Amount(withheld ? facts.IssAmount : 0m), Amount(0m),
            Amount(0m), Amount(0m), Amount(0m), Amount(0m), Amount(0m), Amount(0m), Amount(0m), Amount(0m), Amount(0m), Amount(0m), Amount(0m),
            Amount(0m), number);
    }

    private static int Entry(List<string> lines, DateTime date, string debit, string credit, decimal amount, string history)
    {
        if (Math.Round(amount, 2) == 0)
            return 0;
        Line(lines, "6000", "X", string.Empty, string.Empty, string.Empty);
        Line(lines, "6100", Date(date), debit, credit, Amount(amount), string.Empty, Text(history, 255), string.Empty, string.Empty, string.Empty);
        return 1;
    }

    // Each line opens and closes with the separator, the way Domínio's importers read |NNNN| at the start.
    private static void Line(List<string> lines, params string[] fields) => lines.Add("|" + string.Join("|", fields) + "|");

    private static string Date(DateTime date) => date.ToString("dd/MM/yyyy", Br);

    private static string Amount(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.00", Br);

    // The separator and line breaks can't appear inside a field, so they become a backslash and a space.
    private static string Text(string? value, int max = 0)
    {
        var clean = (value ?? string.Empty).Replace('|', '\\').Replace("\r", " ").Replace("\n", " ").Trim();
        return max > 0 && clean.Length > max ? clean[..max] : clean;
    }

    /// <summary>A Brazilian street line, "Rua Harmonia, 412, sala 3 - Vila Madalena", as street, number, complement and district.</summary>
    public static (string Street, string Number, string Complement, string District) SplitStreet(string? line)
    {
        var text = line ?? string.Empty;
        var district = string.Empty;
        var dash = text.LastIndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            district = text[(dash + 3)..].Trim();
            text = text[..dash];
        }
        var parts = text.Split(',', 3, StringSplitOptions.TrimEntries);
        var number = parts.Length > 1 ? BrazilCompany.Digits(parts[1]) : string.Empty;
        return (parts[0], number, parts.Length > 2 ? parts[2] : string.Empty, district);
    }
}
