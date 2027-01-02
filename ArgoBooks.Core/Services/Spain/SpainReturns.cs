using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Spain;

/// <summary>Works out a Spanish business's returns from its books: IVA (303 and 390), the autónomo's IRPF payments (130), the IRPF it withheld (111, 115, 190, 180) and its operations with third parties (347).</summary>
public static class SpainReturns
{
    /// <summary>Modelo 347 lists a customer or supplier once the year's operations with them, IVA included, pass this amount (RGAT article 31).</summary>
    public const decimal ThirdPartyThreshold = 3005.06m;

    /// <summary>The returns the business files for a year, in the order the page lists them.</summary>
    public static List<SpainPeriod> For(CompanyData data, int year)
    {
        var periods = new List<SpainPeriod>();
        var spain = SpainCompany.Details(data);
        var files130 = spain.IncomeTax != SpainIncomeTax.Company && !spain.MostlyWithheld;
        for (var quarter = 1; quarter <= 4; quarter++)
        {
            periods.Add(new SpainPeriod(SpainModel.M303, year, quarter));
            if (files130)
                periods.Add(new SpainPeriod(SpainModel.M130, year, quarter));
            var period = new SpainPeriod(SpainModel.M111, year, quarter);
            if (Withheld(data, period, SpainWithholdingKind.Professional).Any())
                periods.Add(period);
            period = new SpainPeriod(SpainModel.M115, year, quarter);
            if (Withheld(data, period, SpainWithholdingKind.Rent).Any())
                periods.Add(period);
        }
        periods.Add(new SpainPeriod(SpainModel.M390, year, 0));
        var all = new SpainPeriod(SpainModel.M190, year, 0);
        if (Withheld(data, all, SpainWithholdingKind.Professional).Any())
            periods.Add(all);
        if (Withheld(data, all, SpainWithholdingKind.Rent).Any())
            periods.Add(new SpainPeriod(SpainModel.M180, year, 0));
        periods.Add(new SpainPeriod(SpainModel.M347, year, 0));
        return periods;
    }

    public static SpainReturnForm Build(CompanyData data, SpainPeriod period, ITranslationProvider t)
    {
        var form = period.Model switch
        {
            SpainModel.M303 => Vat303(data, period, t),
            SpainModel.M130 => Irpf130(data, period, t),
            SpainModel.M111 => Withholding111(data, period, t),
            SpainModel.M115 => Rent115(data, period, t),
            SpainModel.M390 => Vat390(data, period, t),
            SpainModel.M190 => Summary190(data, period, t),
            SpainModel.M180 => Summary180(data, period, t),
            _ => ThirdParties347(data, period, t)
        };
        AddCurrencyNote(form, data, t);
        return form;
    }

    /// <summary>The filing the business recorded for this return, or null while it isn't filed.</summary>
    public static SpainFiledReturn? Filed(CompanyData data, SpainPeriod period) =>
        data.SpainFiledReturns?.LastOrDefault(f => f.Model == period.Code && f.Year == period.Year && f.Quarter == period.Quarter);

    #region Books

    private sealed record Part(decimal Rate, decimal Base, decimal Tax);

    private static bool Issued(Invoice invoice) => invoice.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled) && invoice.EInvoice?.Ids.Cancellation != true;

    // The returns are in euros, so a document in another currency stays out and the form says how many did.
    private static bool InEuros(string? currency) => string.Equals(currency, "EUR", StringComparison.OrdinalIgnoreCase);

    private static bool InEuros(CompanyData data, CorrectionNote note) => InEuros(data.GetInvoice(note.InvoiceId)?.OriginalCurrency);

    private static IEnumerable<Invoice> AnyInvoices(CompanyData data, DateTime from, DateTime to) =>
        data.Invoices.Where(i => Issued(i) && i.IssueDate.Date >= from && i.IssueDate.Date <= to);

    private static IEnumerable<CorrectionNote> AnyNotes(CompanyData data, DateTime from, DateTime to) =>
        (data.CorrectionNotes ?? []).Where(n => n.Status == CorrectionNoteStatus.Issued && n.Date.Date >= from && n.Date.Date <= to);

    // A debit note's sale has no invoice of its own but is counted with the note.
    private static IEnumerable<Revenue> AnyTakings(CompanyData data, DateTime from, DateTime to) =>
        data.Revenues.Where(r => r.InvoiceId == null && r.Date.Date >= from && r.Date.Date <= to && !(data.CorrectionNotes ?? []).Any(n => n.RevenueId == r.Id));

    private static IEnumerable<Expense> AnyExpenses(CompanyData data, DateTime from, DateTime to) =>
        data.Expenses.Where(e => e.Date.Date >= from && e.Date.Date <= to);

    private static IEnumerable<Invoice> Invoices(CompanyData data, DateTime from, DateTime to) => AnyInvoices(data, from, to).Where(i => InEuros(i.OriginalCurrency));

    private static IEnumerable<CorrectionNote> Notes(CompanyData data, DateTime from, DateTime to) => AnyNotes(data, from, to).Where(n => InEuros(data, n));

    private static IEnumerable<Revenue> Takings(CompanyData data, DateTime from, DateTime to) => AnyTakings(data, from, to).Where(r => InEuros(r.OriginalCurrency));

    private static IEnumerable<Expense> Expenses(CompanyData data, DateTime from, DateTime to) => AnyExpenses(data, from, to).Where(e => InEuros(e.OriginalCurrency));

    private static int OtherCurrencies(CompanyData data, SpainModel model, DateTime from, DateTime to)
    {
        var bills = AnyExpenses(data, from, to).Where(e => !InEuros(e.OriginalCurrency));
        if (model is SpainModel.M111 or SpainModel.M115 or SpainModel.M190 or SpainModel.M180)
            return bills.Count(e => e.Spain != null);
        return bills.Count() + AnyInvoices(data, from, to).Count(i => !InEuros(i.OriginalCurrency)) + AnyNotes(data, from, to).Count(n => !InEuros(data, n))
               + (model == SpainModel.M347 ? 0 : AnyTakings(data, from, to).Count(r => !InEuros(r.OriginalCurrency)));
    }

    private static void AddCurrencyNote(SpainReturnForm form, CompanyData data, ITranslationProvider t)
    {
        var period = form.Period;
        var count = OtherCurrencies(data, period.Model, period.Model == SpainModel.M130 ? new DateTime(period.Year, 1, 1) : period.Start, period.End);
        if (count == 0)
            return;
        var note = string.Format(t.Translate("Documents in another currency are left out ({0}). Convert each to euros at the European Central Bank's rate for its date and add it to these figures."), count);
        if (form.Sections.Count > 0)
            form.Sections[0] = form.Sections[0] with { Note = Joined(form.Sections[0].Note, note) };
        else if (form.Tables.Count > 0)
            form.Tables[0] = form.Tables[0] with { Note = Joined(form.Tables[0].Note, note) };
    }

    private static string Joined(string? first, string second) => string.IsNullOrEmpty(first) ? second : first + " " + second;

    private static decimal NetOf(Transaction record) => record.Total - record.TaxAmount;

    private static decimal NoteSign(CorrectionNote note) => note.Kind == DocumentKind.CreditNote ? -1m : 1m;

    private static IEnumerable<(Expense Expense, ExpenseSpain Withheld)> Withheld(CompanyData data, SpainPeriod period, SpainWithholdingKind kind) =>
        Expenses(data, period.Start, period.End).Where(e => e.Spain?.Kind == kind).Select(e => (e, e.Spain!));

    /// <summary>The IRPF customers withheld from the business's invoices between the dates, as the rectificativas left it.</summary>
    public static decimal WithheldByCustomers(CompanyData data, DateTime from, DateTime to) =>
        R(Invoices(data, from, to).Sum(i => i.Spain?.IrpfAmount ?? 0m) + Notes(data, from, to).Sum(n => n.IrpfChange));

    private static decimal Turnover(CompanyData data, DateTime from, DateTime to) =>
        Invoices(data, from, to).Sum(SpainCompany.NetBase) + Takings(data, from, to).Sum(NetOf) + Notes(data, from, to).Sum(n => NoteSign(n) * n.Taxable);

    private static decimal R(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    #endregion

    #region Modelo 303

    private enum Box303
    {
        General, Surcharge, IntraEuPurchase, OtherReverseCharge, Modification, SurchargeModification,
        Deductible, DeductibleIntraEu, IntraEuSale, Export, NotSubjectHere, ReverseChargeSale, NoBox
    }

    private sealed record Entry303(Box303 Box, decimal Rate, decimal Base, decimal Tax, string Title, string? Detail, string Document, bool IsBill = false);

    private sealed record Lines303(List<SpainLine> Charged, List<SpainLine> Deducted, List<SpainLine> Information, decimal Charged27, decimal Deducted45, decimal Untaxed)
    {
        public decimal Result46 => Charged27 - Deducted45;
    }

    private static bool IsSurcharge(string partId) => partId == "es-re" || partId.StartsWith("es-re-", StringComparison.Ordinal);

    // IGIC is the Canary Islands' tax and the farming compensation isn't IVA, so neither goes on Modelo 303.
    private static bool OffThe303(string partId) => partId.StartsWith("es-igic", StringComparison.Ordinal) || partId.StartsWith("es-reagp", StringComparison.Ordinal);

    private static string CountryOf(Address? address) => Countries.Find(address?.Country)?.Code ?? "ES";

    private static bool InTheEu(string country) => country != "ES" && SpainModule.EuCountries.Contains(country);

    private static Box303 UntaxedSale(ResolvedTaxCode code, string country)
    {
        if (code.Id.Contains("reverse-charge", StringComparison.OrdinalIgnoreCase))
            return country == "ES" ? Box303.ReverseChargeSale : InTheEu(country) ? Box303.IntraEuSale : Box303.NotSubjectHere;
        if (code.Treatment == TaxTreatment.ZeroRated)
            return InTheEu(country) ? Box303.IntraEuSale : Box303.Export;
        return code.Treatment == TaxTreatment.OutOfScope && country != "ES" ? Box303.NotSubjectHere : Box303.NoBox;
    }

    // Each untaxed line takes its share of the invoice's discount, fee and shipping, as the taxed parts do.
    private static IEnumerable<(ResolvedTaxCode Code, decimal Net)> UntaxedLines(Invoice invoice, TaxCodeCatalog catalog)
    {
        var lines = invoice.LineItems;
        var subtotal = InvoiceMath.Subtotal(lines);
        var discount = InvoiceMath.Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent);
        var fee = InvoiceMath.CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent);
        var taxPoint = InvoiceParticulars.TaxPoint(invoice);
        foreach (var line in lines.Where(l => l.TaxCodeId is { Length: > 0 }))
            if (catalog.Resolve(line.TaxCodeId, taxPoint) is { Parts.Count: 0 } code)
                yield return (code, line.Subtotal + (fee + invoice.ShippingAmount - discount) * (subtotal > 0 ? line.Subtotal / subtotal : 1m / lines.Count));
    }

    private static List<Entry303> Entries303(CompanyData data, DateTime from, DateTime to, ITranslationProvider t)
    {
        var catalog = new TaxCodeCatalog(data, SalesTaxRulesService.Shared);
        var entries = new List<Entry303>();
        foreach (var invoice in Invoices(data, from, to))
        {
            var customer = data.GetCustomer(invoice.CustomerId);
            var party = SpainCompany.PartyName(customer);
            var country = CountryOf(customer?.Address);
            Entry303 Entry(Box303 box, decimal rate, decimal taxBase, decimal tax) => new(box, rate, taxBase, tax, invoice.InvoiceNumber, party, invoice.Id);
            if (!InvoiceMath.HasTaxCodes(invoice.LineItems))
            {
                entries.Add(Entry(Box303.General, invoice.TaxRate, SpainCompany.NetBase(invoice), invoice.TaxAmount));
                continue;
            }
            foreach (var part in invoice.TaxParts.Where(p => !p.ReverseCharge && !OffThe303(p.PartId)))
                entries.Add(Entry(IsSurcharge(part.PartId) ? Box303.Surcharge : Box303.General, part.Percent, part.Taxable, part.Amount));
            foreach (var (code, net) in UntaxedLines(invoice, catalog))
                entries.Add(Entry(UntaxedSale(code, country), 0m, net, 0m));
        }

        foreach (var takings in Takings(data, from, to))
        {
            var parts = takings.TaxParts.Count > 0
                ? takings.TaxParts.Where(p => !p.ReverseCharge && !OffThe303(p.PartId)).Select(p => new Part(p.Percent, p.Taxable, p.Amount))
                : takings.TaxAmount != 0 ? [new Part(takings.TaxRate, NetOf(takings), takings.TaxAmount)] : [];
            entries.AddRange(parts.Select(p => new Entry303(Box303.General, p.Rate, p.Base, p.Tax, t.Translate("Shop takings"),
                t.Translate("Sales recorded without an invoice from Argo"), takings.Id)));
        }

        foreach (var note in Notes(data, from, to))
        {
            var sign = NoteSign(note);
            var customer = data.GetCustomer(note.CustomerId);
            var party = SpainCompany.PartyName(customer);
            var country = CountryOf(customer?.Address);
            Entry303 Entry(Box303 box, decimal rate, decimal taxBase, decimal tax) => new(box, rate, sign * taxBase, sign * tax, note.Number, party, note.Id);
            var coded = note.Lines.Where(l => l.TaxCodeId is { Length: > 0 }).ToList();
            foreach (var part in note.TaxParts.Where(p => !p.ReverseCharge && !OffThe303(p.PartId)))
                entries.Add(Entry(IsSurcharge(part.PartId) ? Box303.SurchargeModification : Box303.Modification, part.Percent, part.Taxable, part.Amount));
            if (note.TaxParts.Count == 0 && (note.Tax != 0 || coded.Count == 0))
                entries.Add(Entry(Box303.Modification, 0m, note.Taxable, note.Tax));
            foreach (var line in coded)
                if (catalog.Resolve(line.TaxCodeId, note.Date) is { Parts.Count: 0 } code)
                    entries.Add(Entry(UntaxedSale(code, country), 0m, line.Taxable, 0m));
        }

        foreach (var bill in Expenses(data, from, to))
        {
            var supplier = bill.SupplierId is { } id ? data.GetSupplier(id) : null;
            var title = supplier?.Name ?? bill.Description;
            var fromTheEu = InTheEu(CountryOf(supplier?.Address));
            Entry303 Entry(Box303 box, decimal rate, decimal taxBase, decimal tax) => new(box, rate, taxBase, tax, title, null, bill.Id, IsBill: true);
            if (bill.TaxParts.Count == 0)
            {
                if (bill.TaxAmount != 0)
                    entries.Add(Entry(Box303.Deductible, bill.TaxRate, NetOf(bill), bill.TaxAmount));
                continue;
            }
            foreach (var part in bill.TaxParts.Where(p => !OffThe303(p.PartId)))
            {
                // A reverse-charge purchase charges the IVA to the business and lets it deduct it again in the same return.
                if (part.ReverseCharge)
                    entries.Add(Entry(fromTheEu ? Box303.IntraEuPurchase : Box303.OtherReverseCharge, part.Percent, part.Taxable, part.Amount));
                var deducted = Entry(part.ReverseCharge && fromTheEu ? Box303.DeductibleIntraEu : Box303.Deductible, part.Percent,
                    part.Taxable * part.ClaimableShare, part.Amount * part.ClaimableShare);
                if (deducted.Base != 0 || deducted.Tax != 0)
                    entries.Add(deducted);
            }
        }
        return entries;
    }

    private static (string Base, string Percent, string Tax, int Order) GeneralBoxes(decimal rate) => rate switch
    {
        0m => ("150", "151", "152", 0),
        2m => ("165", "166", "167", 1),
        4m => ("01", "02", "03", 2),
        10m => ("04", "05", "06", 4),
        21m => ("07", "08", "09", 5),
        _ => ("153", "154", "155", 3)
    };

    private static (string Base, string Percent, string Tax, int Order) SurchargeBoxes(decimal rate) => rate switch
    {
        1.75m => ("156", "157", "158", 0),
        0.5m => ("168", "169", "170", 1),
        1.4m => ("19", "20", "21", 3),
        5.2m => ("22", "23", "24", 4),
        _ => ("16", "17", "18", 2)
    };

    private static IReadOnlyList<SpainSource> SourcesOf(IEnumerable<Entry303> entries, ITranslationProvider t) =>
        entries.GroupBy(e => (e.Title, e.IsBill))
            .Select(g => (Group: g, Tax: g.Sum(e => e.Tax)))
            .OrderByDescending(x => x.Group.Key.IsBill ? Math.Abs(x.Tax) : 0m)
            .Select(x => new SpainSource(x.Group.Key.Title,
                x.Group.Key.IsBill ? string.Format(t.Translate("{0} bills"), x.Group.Select(e => e.Document).Distinct().Count()) : x.Group.First().Detail,
                [R(x.Group.Sum(e => e.Base)), null, R(x.Tax)]))
            .ToList();

    private static SpainLine Rated(string label, string wording, (string Base, string Percent, string Tax, int Order) boxes, decimal rate, List<Entry303> entries, ITranslationProvider t) =>
        new(label, wording, [new SpainBox(boxes.Base, R(entries.Sum(e => e.Base))), new SpainBox(boxes.Percent, rate, SpainBoxKind.Percent), new SpainBox(boxes.Tax, R(entries.Sum(e => e.Tax)))])
        {
            Sources = SourcesOf(entries, t)
        };

    private static SpainLine Pair(string label, string wording, string baseBox, string taxBox, List<Entry303> entries, ITranslationProvider t) =>
        new(label, wording, [new SpainBox(baseBox, R(entries.Sum(e => e.Base))), null, new SpainBox(taxBox, R(entries.Sum(e => e.Tax)))])
        {
            Sources = SourcesOf(entries, t)
        };

    private static Lines303 Work303(CompanyData data, DateTime from, DateTime to, ITranslationProvider t)
    {
        var entries = Entries303(data, from, to, t);
        List<Entry303> Of(Box303 box) => entries.Where(e => e.Box == box).ToList();

        var charged = new List<SpainLine>();
        var general = Of(Box303.General);
        foreach (var rate in general.Select(e => e.Rate).Append(21m).Distinct().OrderBy(r => GeneralBoxes(r).Order).ThenBy(r => r))
            charged.Add(Rated(string.Format(t.Translate("Sales at {0}%"), rate.ToString("0.##")), $"Régimen general {rate:0.##} %",
                GeneralBoxes(rate), rate, general.Where(e => e.Rate == rate).ToList(), t));
        if (Of(Box303.IntraEuPurchase) is { Count: > 0 } intraEu)
            charged.Add(Pair(t.Translate("Purchases from EU businesses"), "Adquisiciones intracomunitarias de bienes y servicios", "10", "11", intraEu, t));
        if (Of(Box303.OtherReverseCharge) is { Count: > 0 } reverse)
            charged.Add(Pair(t.Translate("Other purchases with reverse charge"), "Otras operaciones con inversión del sujeto pasivo (excepto adq. intracom.)", "12", "13", reverse, t));
        if (Of(Box303.Modification) is { Count: > 0 } modified)
            charged.Add(Pair(t.Translate("Rectifying invoices"), "Modificación bases y cuotas", "14", "15", modified, t));
        var surcharge = Of(Box303.Surcharge);
        foreach (var rate in surcharge.Select(e => e.Rate).Distinct().OrderBy(r => SurchargeBoxes(r).Order).ThenBy(r => r))
            charged.Add(Rated(string.Format(t.Translate("Equivalence surcharge at {0}%"), rate.ToString("0.##")), $"Recargo de equivalencia {rate:0.##} %",
                SurchargeBoxes(rate), rate, surcharge.Where(e => e.Rate == rate).ToList(), t));
        if (Of(Box303.SurchargeModification) is { Count: > 0 } surchargeModified)
            charged.Add(Pair(t.Translate("Rectifying invoices, equivalence surcharge"), "Modificación bases y cuotas del recargo de equivalencia", "25", "26", surchargeModified, t));
        var charged27 = charged.Sum(l => l.Boxes[2]?.Value ?? 0m);
        charged.Add(new SpainLine(t.Translate("Total IVA charged"), "Total cuota devengada", [null, null, new SpainBox("27", charged27)], IsTotal: true));

        var deducted = new List<SpainLine>
        {
            Pair(t.Translate("Purchases and expenses"), "Operaciones interiores corrientes", "28", "29", Of(Box303.Deductible), t)
        };
        if (Of(Box303.DeductibleIntraEu) is { Count: > 0 } deductedIntraEu)
            deducted.Add(Pair(t.Translate("Purchases from EU businesses"), "Adquisiciones intracomunitarias de bienes y servicios corrientes", "36", "37", deductedIntraEu, t));
        var deducted45 = deducted.Sum(l => l.Boxes[2]?.Value ?? 0m);
        deducted.Add(new SpainLine(t.Translate("Total to deduct"), "Total a deducir", [null, null, new SpainBox("45", deducted45)], IsTotal: true));

        var information = new List<SpainLine>();
        foreach (var (box, number, label, wording) in new[]
                 {
                     (Box303.IntraEuSale, "59", "Sales to EU businesses", "Entregas intracomunitarias de bienes y prestaciones de servicios"),
                     (Box303.Export, "60", "Exports", "Exportaciones y operaciones asimiladas"),
                     (Box303.NotSubjectHere, "120", "Sales not taxed in Spain", "Operaciones no sujetas por reglas de localización"),
                     (Box303.ReverseChargeSale, "122", "Sales where the customer pays the IVA", "Operaciones sujetas con inversión del sujeto pasivo")
                 })
            if (Of(box) is { Count: > 0 } at)
                information.Add(new SpainLine(t.Translate(label), wording, [new SpainBox(number, R(at.Sum(e => e.Base)))])
                {
                    Sources = SourcesOf(at, t).Select(s => s with { Values = [s.Values[0]] }).ToList()
                });

        return new Lines303(charged, deducted, information, charged27, deducted45, R(Of(Box303.NoBox).Sum(e => e.Base)));
    }

    /// <summary>The result of a quarter's 303 before any earlier credit is used, which later quarters carry forward.</summary>
    private static decimal Result303(CompanyData data, SpainPeriod period) => Work303(data, period.Start, period.End, DefaultTranslationProvider.Instance).Result46;

    private static SpainReturnForm Vat303(CompanyData data, SpainPeriod period, ITranslationProvider t)
    {
        var lines = Work303(data, period.Start, period.End, t);
        var general = lines.Result46;
        var credit = Credit303(data, period);
        var used = general > 0 ? Math.Min(credit, general) : 0m;
        var result = general - used;
        var results = new List<SpainLine>
        {
            new(t.Translate("Result of the general regime"), "Resultado régimen general", [new SpainBox("46", general)]),
            new(t.Translate("Sum of results"), "Suma de resultados", [new SpainBox("64", general)]),
            new(t.Translate("Share taxed by the State"), "% Atribución Estado", [new SpainBox("65", 100m, SpainBoxKind.Percent)]),
            new(t.Translate("Owed to the State"), "Atribuible a la Administración del Estado", [new SpainBox("66", general)])
        };
        if (credit > 0)
        {
            results.Add(new SpainLine(t.Translate("Credit from earlier quarters"), "Cuotas a compensar pendientes de periodos anteriores", [new SpainBox("110", credit)]));
            results.Add(new SpainLine(t.Translate("Credit used now"), "Cuotas a compensar aplicadas en este periodo", [new SpainBox("78", used)]));
            results.Add(new SpainLine(t.Translate("Credit left for later"), "Cuotas pendientes para periodos posteriores", [new SpainBox("87", credit - used)]));
        }
        results.Add(new SpainLine(t.Translate("Result of the return"), "Resultado de la autoliquidación", [new SpainBox("69", result)]));
        results.Add(new SpainLine(t.Translate("Result"), "Resultado de la liquidación", [new SpainBox("71", result)], IsTotal: true));

        var columns = new[] { t.Translate("Base"), t.Translate("Rate"), t.Translate("IVA") };
        var form = new SpainReturnForm
        {
            Period = period,
            ResultBox = result > 0 ? "I" : period.Quarter == 4 ? "73" : "72",
            Result = result,
            ResultKind = result > 0 ? SpainResultKind.ToPay : result == 0 ? SpainResultKind.Nothing
                : period.Quarter == 4 ? SpainResultKind.ToRefund : SpainResultKind.ToCarryForward
        };
        var untaxed = lines.Untaxed != 0
            ? string.Format(t.Translate("Sales exempt from IVA or outside it in Spain, {0} this quarter, have no box on Modelo 303. They count on Modelo 390."),
                lines.Untaxed.ToString("#,##0.00", CultureInfo.CurrentCulture) + " €")
            : null;
        form.Sections.Add(new SpainSection("1", t.Translate("IVA charged"), columns, lines.Charged, untaxed));
        form.Sections.Add(new SpainSection("2", t.Translate("IVA you can deduct"), columns, lines.Deducted,
            t.Translate("Only the IVA on bills for the business counts. Bills without a full invoice in your name stay out.")));
        form.Sections.Add(new SpainSection("3", t.Translate("Result"), [t.Translate("Amount")], results));
        if (lines.Information.Count > 0)
            form.Sections.Add(new SpainSection("4", t.Translate("Additional information"), [t.Translate("Amount")], lines.Information));
        form.Steps.AddRange(FilingSteps(period, t));
        return form;
    }

    // Each quarter that ended below zero leaves a credit the next quarters of the year use first.
    private static decimal Credit303(CompanyData data, SpainPeriod period)
    {
        var credit = 0m;
        for (var quarter = 1; quarter < period.Quarter; quarter++)
        {
            var result = Result303(data, period with { Quarter = quarter });
            credit = result < 0 ? credit - result : Math.Max(0, credit - result);
        }
        return credit;
    }

    #endregion

    #region Modelo 130

    private sealed record Figures130(decimal Income, decimal Books, decimal HardToJustify, decimal Net, decimal Rate, decimal Share, decimal Earlier,
        decimal Withheld, decimal Quarter, decimal Reduction, decimal Carried, decimal Result)
    {
        public decimal AfterReduction => Quarter - Reduction;
    }

    /// <summary>Income and expenses from 1 January to the quarter's end, as Modelo 130 counts them.</summary>
    private static Figures130 Work130(CompanyData data, SpainPeriod period)
    {
        var from = new DateTime(period.Year, 1, 1);
        var income = R(Turnover(data, from, period.End));
        var books = R(Expenses(data, from, period.End).Sum(e => NetOf(e) + e.TaxParts.Sum(p => p.Amount * (1 - p.ClaimableShare))));
        var spain = SpainCompany.Details(data);
        var hard = 0m;
        if (spain.IncomeTax == SpainIncomeTax.DirectSimplified && income - books > 0)
        {
            // Additional provision 67 LIRPF raises the percentage by 5 points for 2026, counted in the fourth quarter's payment.
            var (share, cap) = period.Year == 2026 && period.Quarter == 4 ? (0.10m, 3000m) : (0.05m, 2000m);
            hard = Math.Min(R((income - books) * share), cap);
        }
        var net = income - books - hard;
        var rate = Rate130(data, period.Year, income, period.End);
        var share130 = net > 0 ? R(net * rate / 100m) : 0m;
        var earlier = 0m;
        var negatives = 0m;
        for (var quarter = 1; quarter < period.Quarter; quarter++)
        {
            var before = Work130(data, period with { Quarter = quarter });
            earlier += Math.Max(0, before.Quarter);
            negatives += before.Result < 0 ? -before.Result : 0;
            negatives -= before.Carried;
        }
        var withheld = WithheldByCustomers(data, from, period.End);
        var quarterResult = share130 - earlier - withheld;
        var reduction = spain.LastYearNetIncome switch
        {
            null => 0m,
            <= 9000m => 100m,
            <= 10000m => 75m,
            <= 11000m => 50m,
            <= 12000m => 25m,
            _ => 0m
        };
        var afterReduction = quarterResult - reduction;
        // Box 15 takes the earlier quarters' negative results only from a positive box 14, and never more than it.
        var carried = afterReduction > 0 ? Math.Min(negatives, afterReduction) : 0m;
        return new Figures130(income, books, hard, net, rate, share130, earlier, withheld, quarterResult, reduction, carried, afterReduction - carried);
    }

    /// <summary>Box 04's percentage: from 2027, 19% when turnover two years back (or this year, if not in the books) is under €250,000.</summary>
    internal static decimal Rate130(CompanyData data, int year, decimal incomeSoFar, DateTime soFarTo)
    {
        if (year < 2027)
            return 20m;
        var start = new DateTime(year - 2, 1, 1);
        var end = new DateTime(year - 2, 12, 31);
        var began = SpainCompany.Details(data).ActivityStart?.Date;
        if (began > end)
            return 19m;
        var turnover = Turnover(data, start, end);
        var counted = Invoices(data, start, end).Any() || Takings(data, start, end).Any();
        if (!counted)
        {
            var days = (soFarTo - new DateTime(year, 1, 1)).Days + 1;
            turnover = days > 0 ? incomeSoFar * 365m / days : 0m;
        }
        else if (began > start)
        {
            // An activity that started during the reference year has its turnover raised to a full year.
            turnover = turnover * 365m / ((end - began.Value).Days + 1);
        }
        return turnover < 250_000m ? 19m : 20m;
    }

    private static SpainReturnForm Irpf130(CompanyData data, SpainPeriod period, ITranslationProvider t)
    {
        var f = Work130(data, period);
        var from = new DateTime(period.Year, 1, 1);
        var notes = Notes(data, from, period.End).ToList();
        var amount = new[] { t.Translate("Amount") };
        var form = new SpainReturnForm
        {
            Period = period,
            ResultBox = "19",
            Result = f.Result,
            ResultKind = f.Result > 0 ? SpainResultKind.ToPay : f.Result < 0 && period.Quarter < 4 ? SpainResultKind.ToCarryForward : SpainResultKind.Nothing
        };
        form.Sections.Add(new SpainSection("I", t.Translate("Your activity from 1 January"), amount,
        [
            new SpainLine(t.Translate("Income"), "Ingresos computables", [new SpainBox("01", f.Income)])
            {
                Sources =
                [
                    new SpainSource(t.Translate("Invoices issued"), string.Format(t.Translate("{0} invoices, before IVA"), Invoices(data, from, period.End).Count()),
                        [R(Invoices(data, from, period.End).Sum(SpainCompany.NetBase))]),
                    .. Takings(data, from, period.End).Any()
                        ? new[] { new SpainSource(t.Translate("Shop takings"), t.Translate("Sales recorded without an invoice from Argo"), [R(Takings(data, from, period.End).Sum(NetOf))]) }
                        : [],
                    .. notes.Count > 0
                        ? new[] { new SpainSource(t.Translate("Rectifying invoices"), null, [R(notes.Sum(n => NoteSign(n) * n.Taxable))]) }
                        : []
                ]
            },
            new SpainLine(t.Translate("Deductible expenses"), "Gastos fiscalmente deducibles", [new SpainBox("02", f.Books + f.HardToJustify)])
            {
                Sources =
                [
                    new SpainSource(t.Translate("Expenses in your books"), t.Translate("Before the IVA you deduct on Modelo 303"), [f.Books]),
                    .. f.HardToJustify > 0
                        ? new[] { new SpainSource(t.Translate("Provisions and hard-to-justify expenses"),
                            period.Year == 2026 && period.Quarter == 4 ? t.Translate("10% of net income for 2026, up to 3,000 €") : t.Translate("5% of net income, up to 2,000 €"),
                            [f.HardToJustify]) }
                        : []
                ]
            },
            new SpainLine(t.Translate("Net income"), "Rendimiento neto", [new SpainBox("03", f.Net)], IsTotal: true),
            new SpainLine(string.Format(t.Translate("{0}% of net income"), f.Rate.ToString("0")), $"{f.Rate:0} % del importe de la casilla 03", [new SpainBox("04", f.Share)]),
            new SpainLine(t.Translate("Paid in earlier quarters"), "Pagos fraccionados de trimestres anteriores", [new SpainBox("05", f.Earlier)]),
            new SpainLine(t.Translate("IRPF your customers withheld"), "Retenciones e ingresos a cuenta", [new SpainBox("06", f.Withheld)])
            {
                Sources =
                [
                    .. Invoices(data, from, period.End).Where(i => i.Spain is { IrpfAmount: > 0 })
                        .GroupBy(i => SpainCompany.PartyName(data.GetCustomer(i.CustomerId)))
                        .Select(g => new SpainSource(g.Key, string.Format(t.Translate("{0} invoices"), g.Count()), [R(g.Sum(i => i.Spain!.IrpfAmount))])),
                    .. notes.Any(n => n.IrpfChange != 0)
                        ? new[] { new SpainSource(t.Translate("Rectifying invoices"), null, [R(notes.Sum(n => n.IrpfChange))]) }
                        : []
                ]
            },
            new SpainLine(t.Translate("This quarter's payment"), "Pago fraccionado previo del trimestre", [new SpainBox("07", f.Quarter)], IsTotal: true)
        ]));
        var total = new List<SpainLine>
        {
            new(t.Translate("Payment before reductions"), "Suma de pagos fraccionados previos del trimestre", [new SpainBox("12", f.Quarter)]),
            new(t.Translate("Reduction for low income"), "Minoración por aplicación de la deducción del artículo 110.3 c)", [new SpainBox("13", f.Reduction)]),
            new(t.Translate("Difference"), "Diferencia", [new SpainBox("14", f.AfterReduction)]),
            new(t.Translate("Negative results of earlier quarters"), "A deducir: resultados negativos de trimestres anteriores", [new SpainBox("15", f.Carried)]),
            new(t.Translate("Home loan deduction"), "Pago de préstamos para la adquisición o rehabilitación de la vivienda habitual", [new SpainBox("16", 0m)]),
            new(t.Translate("Total"), "Total", [new SpainBox("17", f.Result)]),
            new(t.Translate("Result"), "Resultado de la autoliquidación", [new SpainBox("19", f.Result)], IsTotal: true)
        };
        form.Sections.Add(new SpainSection("III", t.Translate("Payment"), amount, total,
            f.Result < 0 && period.Quarter < 4 ? t.Translate("A negative result pays nothing now and comes off the next positive payment this year, in box 15.") : null));
        form.Steps.AddRange(FilingSteps(period, t));
        return form;
    }

    #endregion

    #region Modelos 111, 115, 190 and 180

    private static SpainReturnForm Withholding111(CompanyData data, SpainPeriod period, ITranslationProvider t)
    {
        var withheld = Withheld(data, period, SpainWithholdingKind.Professional).ToList();
        var payees = withheld.Select(w => w.Expense.SupplierId).Distinct().Count();
        var total = R(withheld.Sum(w => w.Withheld.Amount));
        var columns = new[] { t.Translate("Payees"), t.Translate("Amount paid"), t.Translate("Withheld") };
        var form = new SpainReturnForm { Period = period, ResultBox = "30", Result = total, ResultKind = total > 0 ? SpainResultKind.ToPay : SpainResultKind.Nothing };
        form.Sections.Add(new SpainSection("I", t.Translate("Employees"), columns,
        [
            new SpainLine(t.Translate("Wages paid in money"), "Rendimientos del trabajo. Dinerarios",
                [new SpainBox("01", 0, SpainBoxKind.Count), new SpainBox("02", 0), new SpainBox("03", 0)])
        ], t.Translate("Argo has no Spanish payroll yet. If a gestoría runs yours, add its figures to these boxes.")));
        form.Sections.Add(new SpainSection("II", t.Translate("Professionals you paid"), columns,
        [
            new SpainLine(t.Translate("Fees paid in money"), "Rendimientos de actividades económicas. Dinerarios",
                [new SpainBox("07", payees, SpainBoxKind.Count), new SpainBox("08", R(withheld.Sum(w => w.Withheld.Base))), new SpainBox("09", total)])
            {
                Sources = withheld.Select(w => new SpainSource(data.GetSupplier(w.Expense.SupplierId ?? "")?.Name ?? w.Expense.Description,
                    $"{w.Expense.ReferenceNumber} · {w.Withheld.Rate:0} %", [null, w.Withheld.Base, w.Withheld.Amount])).ToList()
            }
        ]));
        form.Sections.Add(new SpainSection("III", t.Translate("Result"), [t.Translate("Amount")],
        [
            new SpainLine(t.Translate("Total withheld"), "Suma de retenciones e ingresos a cuenta", [new SpainBox("28", total)]),
            new SpainLine(t.Translate("Result"), "Resultado a ingresar", [new SpainBox("30", total)], IsTotal: true)
        ]));
        form.Steps.AddRange(FilingSteps(period, t));
        return form;
    }

    private static SpainReturnForm Rent115(CompanyData data, SpainPeriod period, ITranslationProvider t)
    {
        var withheld = Withheld(data, period, SpainWithholdingKind.Rent).ToList();
        var total = R(withheld.Sum(w => w.Withheld.Amount));
        var form = new SpainReturnForm { Period = period, ResultBox = "05", Result = total, ResultKind = total > 0 ? SpainResultKind.ToPay : SpainResultKind.Nothing };
        form.Sections.Add(new SpainSection("", t.Translate("Rent of premises"), [t.Translate("Amount")],
        [
            new SpainLine(t.Translate("Landlords"), "Número de perceptores", [new SpainBox("01", withheld.Select(w => w.Expense.SupplierId).Distinct().Count(), SpainBoxKind.Count)]),
            new SpainLine(t.Translate("Rent before IVA"), "Base de las retenciones e ingresos a cuenta", [new SpainBox("02", R(withheld.Sum(w => w.Withheld.Base)))])
            {
                Sources = withheld.Select(w => new SpainSource(w.Expense.Description, w.Expense.Date.ToString("MMMM yyyy"), [w.Withheld.Base])).ToList()
            },
            new SpainLine(t.Translate("Withheld at 19%"), "Retenciones e ingresos a cuenta", [new SpainBox("03", total)]),
            new SpainLine(t.Translate("Paid in an earlier return for this quarter"), "A deducir (exclusivamente en caso de autoliquidación complementaria)", [new SpainBox("04", 0m)]),
            new SpainLine(t.Translate("Result"), "Resultado a ingresar", [new SpainBox("05", total)], IsTotal: true)
        ]));
        form.Steps.AddRange(FilingSteps(period, t));
        return form;
    }

    private static SpainReturnForm Summary190(CompanyData data, SpainPeriod period, ITranslationProvider t)
    {
        var rows = Withheld(data, period, SpainWithholdingKind.Professional)
            .GroupBy(w => w.Expense.SupplierId ?? "")
            .Select(g => (Supplier: data.GetSupplier(g.Key), Base: R(g.Sum(w => w.Withheld.Base)), Amount: R(g.Sum(w => w.Withheld.Amount))))
            .OrderBy(r => r.Supplier?.Name)
            .Select(r => (IReadOnlyList<SpainCell>)
            [
                new(r.Supplier?.TaxNumber), new(r.Supplier?.Name), new(SpainCompany.ProvinceCode(r.Supplier?.Address.ZipCode)), new("G 01"),
                new(null, r.Base), new(null, r.Amount)
            ]).ToList();
        var form = new SpainReturnForm { Period = period, Result = rows.Sum(r => r[5].Amount ?? 0), ResultKind = SpainResultKind.Informative };
        form.Tables.Add(new SpainTable(t.Translate("Payees"),
            [t.Translate("NIF"), t.Translate("Name"), t.Translate("Province"), t.Translate("Key"), t.Translate("Amount paid"), t.Translate("Withheld")], rows,
            t.Translate("Key G, subkey 01: professional fees at the general rate.")));
        form.Steps.AddRange(FilingSteps(period, t));
        return form;
    }

    private static SpainReturnForm Summary180(CompanyData data, SpainPeriod period, ITranslationProvider t)
    {
        var rows = Withheld(data, period, SpainWithholdingKind.Rent)
            .GroupBy(w => w.Expense.SupplierId ?? "")
            .Select(g => (Supplier: data.GetSupplier(g.Key), Premises: g.Select(w => w.Withheld.CadastralReference).FirstOrDefault(c => c != null),
                Base: R(g.Sum(w => w.Withheld.Base)), Amount: R(g.Sum(w => w.Withheld.Amount))))
            .Select(r => (IReadOnlyList<SpainCell>)
            [
                new(r.Supplier?.TaxNumber), new(r.Supplier?.Name), new(SpainCompany.ProvinceCode(r.Supplier?.Address.ZipCode)),
                new(r.Premises), new(null, r.Base), new(null, r.Amount)
            ]).ToList();
        var form = new SpainReturnForm { Period = period, Result = rows.Sum(r => r[5].Amount ?? 0), ResultKind = SpainResultKind.Informative };
        form.Tables.Add(new SpainTable(t.Translate("Landlords"),
            [t.Translate("NIF"), t.Translate("Name"), t.Translate("Province"), t.Translate("Cadastral reference"), t.Translate("Rent"), t.Translate("Withheld")], rows));
        form.Steps.AddRange(FilingSteps(period, t));
        return form;
    }

    #endregion

    #region Modelo 390

    private static IEnumerable<Part> Parts(Invoice invoice) => invoice.TaxParts.Count > 0
        ? invoice.TaxParts.Where(p => !p.ReverseCharge).Select(p => new Part(p.Percent, p.Taxable, p.Amount))
        : [new Part(invoice.TaxRate, SpainCompany.NetBase(invoice), invoice.TaxAmount)];

    private static IEnumerable<Part> Parts(Transaction record, decimal net) => record.TaxParts.Count > 0
        ? record.TaxParts.Where(p => !p.ReverseCharge).Select(p => new Part(p.Percent, p.Taxable * p.ClaimableShare, p.Amount * p.ClaimableShare))
        : record.TaxAmount != 0 ? [new Part(record.TaxRate, net, record.TaxAmount)] : [];

    private static List<Part> SalesParts(CompanyData data, DateTime from, DateTime to) =>
        [.. Invoices(data, from, to).SelectMany(Parts), .. Takings(data, from, to).SelectMany(r => Parts(r, NetOf(r)))];

    private static List<Part> NoteParts(CompanyData data, DateTime from, DateTime to) =>
        Notes(data, from, to).SelectMany(n => n.TaxParts.Count > 0
            ? n.TaxParts.Select(p => new Part(p.Percent, NoteSign(n) * p.Taxable, NoteSign(n) * p.Amount))
            : [new Part(0, NoteSign(n) * n.Taxable, NoteSign(n) * n.Tax)]).ToList();

    private static List<Part> PurchaseParts(CompanyData data, DateTime from, DateTime to) =>
        Expenses(data, from, to).SelectMany(e => Parts(e, NetOf(e))).ToList();

    private static SpainReturnForm Vat390(CompanyData data, SpainPeriod period, ITranslationProvider t)
    {
        var sales = SalesParts(data, period.Start, period.End);
        var notes = NoteParts(data, period.Start, period.End);
        var purchases = PurchaseParts(data, period.Start, period.End);
        var columns = new[] { t.Translate("Base"), t.Translate("IVA") };

        var charged = new List<SpainLine>();
        foreach (var (rate, baseBox, taxBox) in new[] { (4m, "01", "02"), (10m, "03", "04"), (21m, "05", "06") })
        {
            var atRate = sales.Where(p => p.Rate == rate).ToList();
            if (atRate.Count == 0 && rate != 21m)
                continue;
            charged.Add(new SpainLine(string.Format(t.Translate("Sales at {0}%"), rate.ToString("0.##")), $"Régimen ordinario {rate:0.##} %",
                [new SpainBox(baseBox, R(atRate.Sum(p => p.Base))), new SpainBox(taxBox, R(atRate.Sum(p => p.Tax)))]));
        }
        if (notes.Count > 0)
            charged.Add(new SpainLine(t.Translate("Rectifying invoices"), "Modificación de bases y cuotas",
                [new SpainBox("29", R(notes.Sum(p => p.Base))), new SpainBox("30", R(notes.Sum(p => p.Tax)))]));
        var totalBase = charged.Sum(l => l.Boxes[0]!.Value);
        var totalTax = charged.Sum(l => l.Boxes[1]!.Value);
        charged.Add(new SpainLine(t.Translate("Total bases and IVA"), "Total bases y cuotas IVA", [new SpainBox("33", totalBase), new SpainBox("34", totalTax)], IsTotal: true));
        charged.Add(new SpainLine(t.Translate("Total IVA charged"), "Total cuotas IVA y recargo de equivalencia", [null, new SpainBox("47", totalTax)], IsTotal: true));

        var deductible = R(purchases.Sum(p => p.Tax));
        var deducted = new List<SpainLine>
        {
            new(t.Translate("Purchases and expenses"), "Operaciones interiores corrientes", [new SpainBox("48", R(purchases.Sum(p => p.Base))), new SpainBox("49", deductible)]),
            new(t.Translate("Total deductions"), "Suma de deducciones", [null, new SpainBox("64", deductible)], IsTotal: true)
        };

        var general = totalTax - deductible;
        var quarters = Enumerable.Range(1, 4).Select(q => Result303(data, period with { Model = SpainModel.M303, Quarter = q })).ToList();
        var paid = quarters.Where(q => q > 0).Sum();
        var last = quarters[3];
        var result = new List<SpainLine>
        {
            new(t.Translate("Result of the general regime"), "Resultado régimen general", [new SpainBox("65", general)]),
            new(t.Translate("Sum of results"), "Suma de resultados", [new SpainBox("84", general)]),
            new(t.Translate("Result of the year"), "Resultado de la liquidación", [new SpainBox("86", general)], IsTotal: true),
            new(t.Translate("Paid with the year's Modelo 303"), "Total resultados a ingresar en las autoliquidaciones de IVA del ejercicio", [new SpainBox("95", paid)]),
            new(t.Translate("Credit left in the last quarter"), "Resultado de la última autoliquidación: a compensar", [new SpainBox("97", last < 0 ? -last : 0m)]),
            new(t.Translate("Refund asked for in the last quarter"), "Resultado de la última autoliquidación: a devolver", [new SpainBox("98", 0m)])
        };
        var volume = new List<SpainLine>
        {
            new(t.Translate("Sales in the general regime"), "Operaciones en régimen general", [new SpainBox("99", totalBase)]),
            new(t.Translate("Total turnover"), "Total volumen de operaciones", [new SpainBox("108", totalBase)], IsTotal: true)
        };
        var spain = SpainCompany.Details(data);
        var form = new SpainReturnForm { Period = period, Result = general, ResultKind = SpainResultKind.Informative };
        form.Sections.Add(new SpainSection("9", t.Translate("IVA charged in the year"), columns, charged));
        form.Sections.Add(new SpainSection("10", t.Translate("IVA deducted in the year"), columns, deducted));
        form.Sections.Add(new SpainSection("11", t.Translate("Results"), [t.Translate("Amount")], result,
            string.Format(t.Translate("Matches your four Modelo 303 returns for {0}, whose results add up to box 86."), period.Year)));
        form.Sections.Add(new SpainSection("12", t.Translate("Turnover"), [t.Translate("Amount")], volume,
            string.Format(t.Translate("Activity key {0}{1}."), spain.ActivityKey ?? (spain.Professional ? "A05" : "A03"),
                string.IsNullOrWhiteSpace(spain.IaeHeading) ? "" : ", IAE " + spain.IaeHeading)));
        form.Steps.AddRange(FilingSteps(period, t));
        return form;
    }

    #endregion

    #region Modelo 347

    private static SpainReturnForm ThirdParties347(CompanyData data, SpainPeriod period, ITranslationProvider t)
    {
        var rows = new List<(string? Nif, string Name, string Province, string Key, decimal[] Quarters)>();

        // Invoices a customer withheld IRPF from are on the customer's Modelo 190, so they stay off this one (RGAT article 33.2.i).
        foreach (var group in Invoices(data, period.Start, period.End).Where(i => i.Spain is not { IrpfAmount: > 0 }).GroupBy(i => i.CustomerId))
        {
            var quarters = new decimal[4];
            foreach (var invoice in group)
                quarters[(invoice.IssueDate.Month - 1) / 3] += invoice.Total;
            foreach (var note in Notes(data, period.Start, period.End).Where(n => n.CustomerId == group.Key))
                quarters[(note.Date.Month - 1) / 3] += NoteSign(note) * note.Total;
            var customer = data.GetCustomer(group.Key);
            rows.Add((customer?.TaxNumber, SpainCompany.PartyName(customer), SpainCompany.ProvinceCode(customer?.Address.ZipCode), "B", quarters));
        }
        // Bills the business withheld IRPF from are on its own Modelo 190 or 180.
        foreach (var group in Expenses(data, period.Start, period.End).Where(e => e.SupplierId != null && e.Spain == null && e.TaxAmount > 0).GroupBy(e => e.SupplierId!))
        {
            var quarters = new decimal[4];
            foreach (var expense in group)
                quarters[(expense.Date.Month - 1) / 3] += expense.Total;
            var supplier = data.GetSupplier(group.Key);
            rows.Add((supplier?.TaxNumber, supplier?.Name ?? "", SpainCompany.ProvinceCode(supplier?.Address.ZipCode), "A", quarters));
        }

        var declared = rows.Where(r => r.Quarters.Sum() > ThirdPartyThreshold)
            .OrderBy(r => r.Key).ThenBy(r => r.Name)
            .Select(r => (IReadOnlyList<SpainCell>)
            [
                new(r.Nif), new(r.Name), new(r.Province), new(r.Key), new(null, R(r.Quarters.Sum())),
                new(null, R(r.Quarters[0])), new(null, R(r.Quarters[1])), new(null, R(r.Quarters[2])), new(null, R(r.Quarters[3]))
            ]).ToList();
        var form = new SpainReturnForm { Period = period, Result = declared.Count, ResultKind = SpainResultKind.Informative };
        form.Tables.Add(new SpainTable(t.Translate("Customers and suppliers over 3,005.06 €"),
            [t.Translate("NIF"), t.Translate("Name"), t.Translate("Province"), t.Translate("Key"), t.Translate("Year"), "1T", "2T", "3T", "4T"], declared,
            t.Translate("Amounts include IVA. Key A is what you bought from them, key B what you sold them. Shop takings without the buyer's NIF, rent and fees you withheld IRPF from stay out.")));
        form.Steps.AddRange(FilingSteps(period, t));
        return form;
    }

    #endregion

    private static IEnumerable<string> FilingSteps(SpainPeriod period, ITranslationProvider t)
    {
        yield return string.Format(t.Translate("In the AEAT's Sede electrónica, open Modelo {0} for {1} and sign in with your electronic certificate or Cl@ve."), period.Code, period.PeriodText);
        if (period.Model is SpainModel.M347 or SpainModel.M190 or SpainModel.M180)
        {
            yield return t.Translate("Add each row shown here, with the details and amounts in its columns.");
            yield return t.Translate("Check the totals the AEAT shows against these, then sign and send.");
        }
        else
        {
            yield return t.Translate("Type each figure into the box with the same number. Click a figure here to copy it.");
            if (period.DebitBy is { } debit)
                yield return string.Format(t.Translate("To have the payment taken from your account, file by {0} and choose domiciliación. After that, pay at your bank with an NRC."),
                    debit.ToString("d MMMM"));
        }
        yield return t.Translate("Save the justificante the AEAT gives you, and mark the return as filed here.");
    }
}
