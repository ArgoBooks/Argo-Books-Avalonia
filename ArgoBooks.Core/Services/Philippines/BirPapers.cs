using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>A paper the business sends its RDO to register Argo Books as its CAS, or to tell the RDO about a change.</summary>
public enum BirPaper
{
    SystemDescription,
    SampleInvoice,
    SampleBooks,
    AuditTrail,
    ChangeNotice
}

/// <summary>The registration papers Argo Books prints: the system description the Sworn Statement attaches (Annex C-1 of RMO 9-2021) and the written notice of a limited change.</summary>
public static class BirPapers
{
    private static string Day(DateTime date) => date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    public static byte[] SystemDescription(CompanyData data, BirHeader header)
    {
        var company = data.Settings.Company;
        CompanyPhilippines ph = company.Philippines ?? new CompanyPhilippines();
        BirCasRegistration cas = ph.Cas ?? new BirCasRegistration();
        string rdo = string.Join(" ", new[] { ph.Rdo, ph.RdoName }.Where(p => !string.IsNullOrWhiteSpace(p)));

        List<BirDocuments.Section> sections =
        [
            new("Part I. Taxpayer",
            [
                ("Registered name", company.Name),
                ("TIN and branch code", BirBooks.FormatTin(ph.Tin, ph.BranchCode)),
                ("Registered address", header.Address),
                ("Revenue District Office", rdo),
                ("Line of business", company.Industry ?? string.Empty),
            ]),
            new("Part II. System",
            [
                ("Software name and version", header.Software),
                ("Kind of system", "Computerized Accounting System, bought software with no service contract"),
                ("Developer", "Argo Books"),
                ("Runs on", "The taxpayer's own computers, Windows 10 or later, or macOS 13 or later"),
                ("Data kept in", "One encrypted company file at the principal place of business"),
                ("Backups", "A copy after each session, kept for ten (10) years"),
            ]),
            new("Part III. Modules",
            [
                ("Sales", "Service invoices, customers, collections and the tax customers withhold"),
                ("Purchases", "Supplier bills, payments and input tax"),
                ("Books", "General Journal, General Ledger, Sales, Purchase, Cash Receipts and Cash Disbursements Journals"),
                ("Reports", "Audit trail, Summary List of Sales and Purchases, VAT return figures"),
            ]),
            new("Part IV. Users and access", [.. UsersLines(cas)], "The company file opens only with its password. Each computer that opens it is set to the name of the person who uses it, and every record and printout carries that name."),
            new("Part V. Invoices",
            [
                ("Document", "Service Invoice, printed in duplicate, the original to the buyer"),
                ("Series", $"{cas.SeriesFrom} to {cas.SeriesTo}, six running digits, numbered by the system"),
                ("Shown on each invoice", "VAT REG TIN, buyer's name, TIN and address, VATable sales, VAT, zero-rated and exempt sales, withholding tax, Acknowledgement Certificate number, date issued and series range"),
                ("Copies after the first", "Marked REPRINT"),
            ]),
            new("Part VI. Books and reports",
            [
                ("Journals", "Date, reference, description, account title and code, debit, credit"),
                ("Sales Journal", "Date, customer's TIN, name and address, description, invoice number, amount, discount, output tax, net sales"),
                ("Purchase Journal", "Date, supplier's TIN, name and address, description, reference, amount, discount, input tax, net purchases"),
                ("Files for BIR", ".csv files of each book, registered through ORUS within 30 days after the year ends"),
                ("Every printout shows", "Registered name, address, VAT REG TIN, software name and version, who printed it and when"),
            ]),
            new("Part VII. Controls",
            [
                ("Posted records", "Voided, never changed; a correction is a new entry or a credit memo"),
                ("Audit trail", "Every addition, change and void, with the person, date and time, and the values before and after"),
                ("Numbering", "Invoice numbers come from the system and cannot be typed over"),
                ("Books and reports", "Made from the records each time they are printed or saved, so they cannot be edited"),
                ("Balancing", "Every entry balances before it posts, and the ledger totals are checked against the journals"),
            ]),
        ];

        return BirDocuments.Letter(header, "System Description", "Summary of System Description, Invoices, Forms, Records and Reports Specification, attached to the Sworn Statement (Annex C-1 of RMO No. 9-2021).",
            sections, cas.SignatoryPosition, cas.Signatory);
    }

    private static IEnumerable<(string, string)> UsersLines(BirCasRegistration cas) =>
        cas.Users.Count > 0 ? cas.Users.Select(u => (u.Name, u.Role)) : [("", "No users added yet")];

    /// <summary>The written notice a limited change needs: the RDO is told what changed, from when, and that the core of the system did not.</summary>
    public static byte[] ChangeNotice(CompanyData data, BirHeader header, BirSystemChange change, DateTime on)
    {
        var company = data.Settings.Company;
        CompanyPhilippines ph = company.Philippines ?? new CompanyPhilippines();
        BirCasRegistration cas = ph.Cas ?? new BirCasRegistration();
        string rdo = string.Join(" ", new[] { ph.Rdo, ph.RdoName }.Where(p => !string.IsNullOrWhiteSpace(p)));
        string intro = $"{Day(on)}\n\nThe Revenue District Officer\nRevenue District Office No. {rdo}\n\n" +
                       $"Subject: Notice of limited system change, Computerized Accounting System under Acknowledgement Certificate No. {cas.AcNumber}";

        List<BirDocuments.Section> sections =
        [
            new("The change", [], change.What),
            new("What stays the same", [],
                "Invoice numbering, the recording of sales, the system's architecture, database structure, security and audit trail do not change. " +
                "The change is a Limited System Change under RMC No. 112-2026, which needs this written notice and no new Acknowledgement Certificate."),
            new("System",
            [
                ("Software name and version", header.Software),
                ("Acknowledgement Certificate", $"{cas.AcNumber}, issued {cas.AcIssuedOn?.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture)}"),
                ("Invoice series", $"{cas.SeriesFrom} to {cas.SeriesTo}"),
            ]),
        ];

        return BirDocuments.Letter(header, "Notice of System Change", intro, sections, $"{cas.SignatoryPosition}, {company.Name}", cas.Signatory);
    }

    /// <summary>The change every CAS registered before 16 October 2026 tells its RDO about: the withholding tax line on invoices, due by 30 April 2027 under RMC 123-2026.</summary>
    public static BirSystemChange WithholdingLineChange() => new()
    {
        What = "Our system-generated invoices now show the creditable withholding tax as a separate item, \"Less: Withholding Tax\", after the total amount, followed by the net amount due, as RR No. 6-2026 and RMC No. 112-2026 ask.",
        DueBy = new DateTime(2027, 4, 30),
    };
}
