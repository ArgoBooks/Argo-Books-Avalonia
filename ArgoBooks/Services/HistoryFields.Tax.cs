using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.ViewModels;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Services;

public static partial class HistoryFields
{
    /// <summary>A sales tax return as the Sales Tax page records it. A return not filed reads as null.</summary>
    public static readonly HistoryFields<SalesTaxFiling?> SalesTaxReturn = new HistoryFields<SalesTaxFiling?>()
        .Text("Status", f => f == null ? "Not filed" : f.PaidAhead ? "Paid" : "Filed")
        .Date("Paid on", f => f?.PaidDate)
        .Text("Paid by", f => f?.PaymentMethod)
        .Text("Confirmation number", f => f?.ConfirmationNumber)
        .YesNo("Locked", f => f is { Unlocked: false, PaidAhead: false })
        .Date("GST F7 filed on", f => f?.CorrectedOn);

    /// <summary>A GST return, payment or amendment marked as filed on the GST Returns page. One not filed reads as null.</summary>
    public static readonly HistoryFields<GstFiledReturn?> GstReturn = new HistoryFields<GstFiledReturn?>()
        .Text("Status", r => r == null ? "Not filed" : r.ReturnId == Gstr1Amendments.AmendedId ? "Amended" : "Filed")
        .Date("Filed on", r => r?.FiledOn)
        .Text("ARN", r => r?.Arn)
        .Text("Challan number (CPIN)", r => r?.Challan)
        .Text("Paid by", r => r?.SalesTaxFilingId is { } id ? Data?.SalesTaxFilings.FirstOrDefault(f => f.Id == id)?.PaymentMethod : null)
        .YesNo("Filed by SMS", r => r?.BySms == true);

    public static readonly HistoryFields<CorrectionNote> CorrectionNote = new HistoryFields<CorrectionNote>(NoteCurrency)
        .Date("Date", n => n.Date)
        .Text("Reason", n => CorrectionNotes.ReasonText(n))
        .Lines("Lines", n => n.Lines, l => l.Description, new HistoryFields<CorrectionNoteLine>()
            .Number("Qty", l => l.Quantity)
            .Money("Amount", l => l.Taxable))
        .YesNo("Put back in stock", n => n.PutBackInStock)
        .Text("Status", n => Words(n.Status));

    public static readonly HistoryFields<Invoice> EwayBill = new HistoryFields<Invoice>()
        .Text("Vehicle", i => i.India?.VehicleNumber)
        .Text("E-way bill", i => i.India?.EwayBillNumber);

    public static readonly HistoryFields<Gstr2bStatement?> Gstr2bImport = new HistoryFields<Gstr2bStatement?>()
        .Text("File", s => s?.FileName)
        .Date("Made on", s => s?.GeneratedOn)
        .Number("Documents", s => s?.Documents.Count)
        .Date("Imported on", s => s?.ImportedOn);

    public static readonly HistoryFields<TaxCode> DefaultTaxCode = new HistoryFields<TaxCode>()
        .YesNo("Default", c => c.IsDefault);

    public static readonly HistoryFields<CompanyData> DocumentNumbers = new HistoryFields<CompanyData>()
        .YesNo("Start again at 1 each April", d => new DocumentNumbering(d).RestartEachApril)
        .Lines("Document", d => DocumentNumbering.SeriesKinds.Select(kind => (Books: d, Kind: kind)), s => DocumentNumbersEditor.NameOf(s.Kind),
            new HistoryFields<(CompanyData Books, DocumentKind Kind)>()
                .Text("Pattern", s => new DocumentNumbering(s.Books).PatternOf(s.Kind))
                .Text("Next number", s => NextDocumentNumber(s.Books, s.Kind)));

    private static readonly HistoryFields<SupplierTdsDeposit?> TdsDeposit = TaxDepositFields("TDS");

    private static readonly HistoryFields<SupplierTdsDeposit?> TcsDeposit = TaxDepositFields("TCS");

    private static readonly HistoryFields<SupplierTdsReturn?> TdsStatementFiled = new HistoryFields<SupplierTdsReturn?>()
        .Text("Status", r => r == null ? "Not filed" : "Filed")
        .Date("Filed on", r => r?.FiledOn)
        .Text("Token number", r => r?.Token);

    private static readonly HistoryFields<SupplierTdsCertificate?> TdsCertificateSent = new HistoryFields<SupplierTdsCertificate?>()
        .Text("Status", c => c == null ? "Not sent" : "Sent")
        .Date("Sent on", c => c?.SentOn);

    private static readonly HistoryFields<SalesTcsCertificate?> TcsCertificateSent = new HistoryFields<SalesTcsCertificate?>()
        .Text("Status", c => c == null ? "Not sent" : "Sent")
        .Date("Sent on", c => c?.SentOn);

    private static readonly HistoryFields<TdsResponsibleDetails?> TdsPerson = new HistoryFields<TdsResponsibleDetails?>()
        .Text("Name", p => p?.Name)
        .Text("Position", p => p?.Designation);

    private static readonly HistoryFields<TaxCategoryLine?> TaxCategoryLineFields = new HistoryFields<TaxCategoryLine?>()
        .Text("Line", TaxLineName);

    // A year with nothing stored works out the same as one with every figure at nought, so both read alike.
    private static readonly HistoryFields<TaxSummaryYear?> TaxYearFields = new HistoryFields<TaxSummaryYear?>()
        .Field("Vehicle used for business", (y, _) => Percent(y?.VehiclePercent ?? 0))
        .Field("Home used for business", (y, _) => Percent(y?.HomePercent ?? 0))
        .Field("Your home", (y, _) => $"{Number(y?.HomeSquareFeet ?? 0)} square feet")
        .Field("Used for business", (y, _) => $"{Number(y?.BusinessSquareFeet ?? 0)} square feet")
        .YesNo("Use the standard mileage rate", y => y?.UseStandardMileageRate == true);

    private static readonly HistoryFields<TaxSummaryYear?> IndiaTaxYearFields = new HistoryFields<TaxSummaryYear?>(_ => "INR")
        .Text("Use the presumptive scheme", y => y?.IndiaPresumptive is { } presumptive ? presumptive ? "Yes" : "No" : null)
        .Text("Tax regime", y => y?.IndiaOldRegime == true ? "Old regime" : "New regime")
        .Field("Depreciation", (y, c) => y?.IndiaDepreciation is { } depreciation ? Money(depreciation, c) : null)
        .Field("Cash in hand", (y, c) => y?.IndiaCashInHand is { } cash ? Money(cash, c) : null)
        .Field("Tax others took from your sales", (y, c) => Money(y?.IndiaTaxCredited ?? 0, c));

    private static readonly HistoryFields<AdvanceTaxPayment?> AdvanceTaxFields = new HistoryFields<AdvanceTaxPayment?>(_ => "INR")
        .Date("Paid on", p => p?.Date)
        .Field("Amount", (p, c) => p == null ? null : Money(p.Amount, c))
        .Text("BSR code", p => p?.BsrCode)
        .Text("Challan no.", p => p?.ChallanNumber);

    /// <summary>The tax return summary's category lines and yearly figures, copied when its window opens to compare with when it closes.</summary>
    public sealed record TaxSummaryState(List<TaxCategoryLine> Lines, List<TaxSummaryYear> Years);

    public static TaxSummaryState CaptureTaxSummary(CompanyData data) =>
        JsonSerializer.Deserialize<TaxSummaryState>(JsonSerializer.Serialize(new TaxSummaryState(data.TaxCategoryLines, data.TaxSummaryYears)))!;

    /// <summary>Hands the version history what a visit to the tax return summary changed, for the undo step recorded next.</summary>
    public static void NoteTaxSummary(TaxSummaryState before, CompanyData after, bool india)
    {
        var changes = new Dictionary<string, FieldChange>();
        Keyed(changes, TaxCategoryLineFields, before.Lines, after.TaxCategoryLines, l => Category(l.CategoryId));
        if (india)
        {
            Keyed(changes, IndiaTaxYearFields, before.Years, after.TaxSummaryYears, y => IndiaFinancialYear.NameOf(new DateTime(y.Year - 1, 4, 1)), () => new TaxSummaryYear());
            Keyed(changes, AdvanceTaxFields, before.Years.SelectMany(y => y.AdvanceTaxPayments), after.TaxSummaryYears.SelectMany(y => y.AdvanceTaxPayments),
                p => $"Advance tax {DateFormatService.Format(p.Date)}");
        }
        else
        {
            Keyed(changes, TaxYearFields, before.Years, after.TaxSummaryYears, y => y.Year.ToString(CultureInfo.InvariantCulture), () => new TaxSummaryYear());
        }
        Note(changes);
    }

    /// <summary>What a change on the TDS window did to its payments, statements and certificates, and to the person responsible for TDS.</summary>
    public static Dictionary<string, FieldChange> SupplierTdsChanges(
        SupplierTdsRecords? before, TdsResponsibleDetails? personBefore, SupplierTdsRecords? after, TdsResponsibleDetails? personAfter)
    {
        var changes = new Dictionary<string, FieldChange>();
        Keyed(changes, TdsDeposit, before?.Deposits, after?.Deposits, d => DepositName("TDS payment", d));
        Keyed(changes, TdsStatementFiled, before?.Returns, after?.Returns, r => $"Form 140 {QuarterName(r.TaxYear, r.Quarter)}");
        Keyed(changes, TdsCertificateSent, before?.Certificates, after?.Certificates, c => $"Form 131 {QuarterName(c.TaxYear, c.Quarter)}, {Supplier(c.SupplierId)}");
        Keyed(changes, TcsDeposit, before?.TcsDeposits, after?.TcsDeposits, d => DepositName("TCS payment", d));
        Keyed(changes, TdsStatementFiled, before?.TcsReturns, after?.TcsReturns, r => $"Form 143 {QuarterName(r.TaxYear, r.Quarter)}");
        Keyed(changes, TcsCertificateSent, before?.TcsCertificates, after?.TcsCertificates, c => $"Form 133 {QuarterName(c.TaxYear, c.Quarter)}, {Customer(c.CustomerId)}");
        foreach (var (label, change) in TdsPerson.Changes(personBefore, personAfter))
            changes[$"Person responsible for TDS, {label}"] = change;
        Concealed(changes, "Person responsible for TDS, PAN", personBefore?.Pan, personAfter?.Pan);
        return changes;
    }

    /// <summary>The purchase matching choices that changed on a GSTR-2B, each under the document <paramref name="documentOf"/> names for its key.</summary>
    public static Dictionary<string, FieldChange> Gstr2bChoices(IReadOnlyList<Gstr2bChoice> before, IReadOnlyList<Gstr2bChoice> after, Func<string, string> documentOf)
    {
        var changes = new Dictionary<string, FieldChange>();
        foreach (var key in before.Concat(after).Select(c => c.Key).Distinct())
        {
            var old = ChoiceText(before, key);
            var now = ChoiceText(after, key);
            if (old != now)
                changes[$"{documentOf(key)}, Choice"] = new FieldChange { OldValue = old, NewValue = now };
        }
        return changes;
    }

    /// <summary>The contractor slip amounts that changed, each under the contractor and tax year, in <paramref name="currency"/>.</summary>
    public static void SlipAmounts(Dictionary<string, FieldChange> changes, IEnumerable<(string SupplierId, int TaxYear, decimal Amount)> before,
        IEnumerable<(string SupplierId, int TaxYear, decimal Amount)> after, string currency)
    {
        Dictionary<string, string> Shown(IEnumerable<(string SupplierId, int TaxYear, decimal Amount)> amounts) => amounts
            .GroupBy(a => $"{Supplier(a.SupplierId)} {a.TaxYear}")
            .ToDictionary(g => g.Key, g => Money(g.First().Amount, currency));

        var old = Shown(before);
        var now = Shown(after);
        foreach (var key in old.Keys.Union(now.Keys))
            AddIfDifferent(changes, $"Slip amount ({key})", old.GetValueOrDefault(key), now.GetValueOrDefault(key));
    }

    /// <summary>One field's change, for a step whose record has no field list of its own.</summary>
    public static Dictionary<string, FieldChange> OneChange(string label, string? before, string? after)
    {
        var changes = new Dictionary<string, FieldChange>();
        AddIfDifferent(changes, label, before, after);
        return changes;
    }

    /// <summary>Adds a field that reads differently after an edit, for an edit that keeps its own copy of what was there.</summary>
    public static void AddIfDifferent(Dictionary<string, FieldChange> changes, string label, string? before, string? after)
    {
        var old = before?.Trim() ?? string.Empty;
        var now = after?.Trim() ?? string.Empty;
        if (old != now)
            changes[label] = new FieldChange { OldValue = old, NewValue = now };
    }

    /// <summary>Adds a change to a number the history must not hold in full, such as a PAN, a tax number or an account number, shown by its last four characters.</summary>
    public static void Concealed(Dictionary<string, FieldChange> changes, string label, string? before, string? after)
    {
        var old = before?.Trim() ?? string.Empty;
        var now = after?.Trim() ?? string.Empty;
        if (old == now)
            return;

        var shownOld = LastFour(old);
        var shownNow = LastFour(now);
        // Two numbers that end alike would read as no change, so the history says only that it changed.
        changes[label] = shownOld == shownNow
            ? new FieldChange { NewValue = "changed" }
            : new FieldChange { OldValue = shownOld, NewValue = shownNow };
    }

    /// <summary>Adds a change to free text that can hold bank account numbers, such as payment instructions, saying only that it changed.</summary>
    public static void ChangedOnly(Dictionary<string, FieldChange> changes, string label, string? before, string? after)
    {
        if ((before?.Trim() ?? string.Empty) != (after?.Trim() ?? string.Empty))
            changes[label] = new FieldChange { NewValue = "changed" };
    }

    /// <summary>Hands the version history a record that the step brings into the books, its fields shown against blanks.</summary>
    public static void NoteAdded<T>(HistoryFields<T?> fields, T record) where T : class =>
        fields.Note(fields.Capture(null), record);

    /// <summary>Compares two lists entry by entry, pairing them by name, so an entry added or taken away still shows its values. A missing entry reads as <paramref name="blank"/>, or as null.</summary>
    public static void Keyed<T>(Dictionary<string, FieldChange> changes, HistoryFields<T?> fields, IEnumerable<T>? before, IEnumerable<T>? after,
        Func<T, string> name, Func<T>? blank = null) where T : class
    {
        var old = Named(before, name);
        var now = Named(after, name);
        foreach (var key in old.Keys.Union(now.Keys))
        {
            foreach (var (label, change) in fields.Changes(old.GetValueOrDefault(key) ?? blank?.Invoke(), now.GetValueOrDefault(key) ?? blank?.Invoke()))
                changes[$"{label} ({key})"] = change;
        }
    }

    private static Dictionary<string, T> Named<T>(IEnumerable<T>? items, Func<T, string> name) where T : class
    {
        var named = new Dictionary<string, T>();
        foreach (var item in items ?? [])
        {
            var first = name(item);
            var key = first;
            for (var n = 2; named.ContainsKey(key); n++)
                key = $"{first} {n}";
            named[key] = item;
        }
        return named;
    }

    /// <summary>A sales tax registration's fields as its window shows them, for Edit Company's history.</summary>
    private static HistoryFields<TaxRegistration> RegistrationFields() => new HistoryFields<TaxRegistration>()
        .Text("Country", r => TaxRegistrationText.CountryName(r.Country, SalesTaxRulesService.Shared))
        .Text("How often you file", r => TaxRegistrationText.Frequency(r.Frequency))
        .Text("Tax year starts in", r => TaxRegistrationText.Month(r.YearStartMonth))
        .Text("Filing method", FilingMethodName)
        .Text("Scheme rate", SchemeRateName)
        .Text("Surcharge rate", SurchargeName)
        .Date("Date you registered for VAT", r => r.SchemeStart)
        .YesNo("Count tax when it is paid (cash basis)", r => r.CashBasis)
        .YesNo("Longer time to file", r => r.DueExtended)
        .Text("Registration options", RegistrationOptionNames)
        .Text("Payments on account", r => string.Join(", ", r.Advances?.Select(a => $"{a.Year}: {Number(a.Amount)}") ?? []))
        .Text("Registration number", r => r.Number)
        .Text("Legal name", r => r.India?.LegalName)
        .Text("Trade name", r => r.India?.TradeName)
        .Date("Registered from", r => r.India?.RegisteredFrom)
        .Date("Composition from", r => r.India?.CompositionFrom)
        .Date("Composition until", r => r.India?.CompositionUntil)
        .Text("Monthly tax payment", r => r.India == null || r.Frequency != SalesTaxFrequency.Quarterly ? null
            : r.India.PaysSelfAssessed ? "Self-assessed" : "Fixed sum")
        .Text("LUT for exports", r => string.Join(", ", r.India?.Luts?.Select(l => $"{IndiaFinancialYear.NameOf(new DateTime(l.Year, 4, 1))}: {l.Arn}") ?? []));

    private static string RegistrationName(TaxRegistration registration) =>
        TaxRegistrationText.AgencyName(registration, SalesTaxRulesService.Shared);

    private static TaxAgencyRule? AgencyOf(TaxRegistration r) => SalesTaxRulesService.Shared.For(r.Country)?.Agency(r.AgencyId);

    private static FilingMethodRule? FilingMethodOf(TaxRegistration r) =>
        SalesTaxRulesService.Shared.For(r.Country)?.FilingMethods.FirstOrDefault(m => m.Id == r.FilingMethodId);

    private static string? FilingMethodName(TaxRegistration r) => r.IsOss ? null : FilingMethodOf(r)?.Name ?? r.FilingMethodId;

    private static string? SchemeRateName(TaxRegistration r)
    {
        if (string.IsNullOrEmpty(r.SchemeOption))
            return null;
        var names = FilingMethodOf(r)?.Rates.Where(rate => rate.Option == r.SchemeOption).Select(rate => rate.Name).ToList();
        return names is { Count: > 0 } ? TaxRegistrationText.OptionName(names) : r.SchemeOption;
    }

    private static string? SurchargeName(TaxRegistration r) => r.SurchargeOption == null ? null
        : AgencyOf(r)?.Surcharges?.SelectMany(s => s.Rates).FirstOrDefault(rate => rate.Option == r.SurchargeOption)?.Name ?? r.SurchargeOption;

    private static string RegistrationOptionNames(TaxRegistration r) => string.Join(", ", r.Options?.Select(id =>
        AgencyOf(r)?.RegistrationOptions?.FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id) ?? []);

    private static string NoteCurrency(CorrectionNote note) =>
        Data?.Invoices.FirstOrDefault(i => i.Id == note.InvoiceId)?.OriginalCurrency is { Length: > 0 } currency ? currency : "INR";

    /// <summary>The next number in full, as the Document numbers window shows it.</summary>
    private static string NextDocumentNumber(CompanyData data, DocumentKind kind)
    {
        var numbering = new DocumentNumbering(data);
        var today = DateTime.Today;
        return DocumentNumbering.Format(numbering.PatternOf(kind), DocumentNumbering.FinancialYearOf(today), Math.Max(numbering.NextRunningNumber(kind, today), 1));
    }

    private static HistoryFields<SupplierTdsDeposit?> TaxDepositFields(string tax) => new HistoryFields<SupplierTdsDeposit?>(_ => "INR")
        .Date("Paid on", d => d?.PaidOn)
        .Field(tax, (d, c) => d == null ? null : Money(d.Tax, c))
        .Field("Interest", (d, c) => d == null ? null : Money(d.Interest, c))
        .Field("Fee", (d, c) => d is { Fee: not 0 } ? Money(d.Fee, c) : null)
        .Text("BSR code", d => d?.BsrCode)
        .Text("Challan no.", d => d?.ChallanNumber);

    private static string DepositName(string kind, SupplierTdsDeposit deposit)
    {
        var month = deposit.Month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        return deposit.Form141Supplier is { } supplier ? $"{kind} {month}, Form 141 for {Supplier(supplier)}" : $"{kind} {month}";
    }

    private static string QuarterName(int taxYear, int quarter) =>
        $"Q{quarter} {IndiaFinancialYear.NameOf(new DateTime(taxYear, 4, 1))}";

    private static string? TaxLineName(TaxCategoryLine? line) => line == null ? null
        : line.Line == TaxLines.LeftOut ? "Leave out (not deductible)"
        : TaxLines.Find(line.Form, line.Line) is { } found ? $"{found.Number} {found.Name}".Trim()
        : line.Line;

    private static string ChoiceText(IEnumerable<Gstr2bChoice> choices, string key) => string.Join(", ", choices
        .Where(c => c.Key == key)
        .Select(c => c.Kind switch
        {
            Gstr2bChoiceKind.KeepMine => "Keep mine",
            Gstr2bChoiceKind.RejectInIms => "Reject in IMS",
            Gstr2bChoiceKind.Wait => "Wait for the next GSTR-2B",
            Gstr2bChoiceKind.Link => c.ExpenseId is { } id ? $"Linked to {id}" : "Linked",
            _ => "Unmatched"
        }));

    private static string LastFour(string number) => number.Length == 0 ? string.Empty
        : number.Length <= 4 ? "••••"
        : "•••• " + number[^4..];
}
