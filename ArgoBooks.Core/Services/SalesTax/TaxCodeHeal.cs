using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Us;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>What one run of the tax code update did: whether it ran, and how many purchases had no part able to carry the claim they made before.</summary>
public sealed record TaxCodeHealResult(bool Ran, int ClaimsNotKept)
{
    public static TaxCodeHealResult NotRun { get; } = new(false, 0);
}

/// <summary>The one-time update that gives every saved record a tax code and tax parts, and the company its registrations, without changing a saved amount.</summary>
public static class TaxCodeHeal
{
    /// <summary>Runs the update once per file, leaving TaxRate, TaxAmount, every total and every filed amount as they are.</summary>
    public static TaxCodeHealResult HealIfNeeded(CompanyData data, SalesTaxRulesService rules)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(rules);

        // A file a later version already updated is left alone, so an older app never redoes its codes.
        int healed = VersionNumber(data.Settings.TaxCodesHealedVersion);
        if (healed >= VersionNumber(CompanyManager.TaxCodesHealVersion))
        {
            return TaxCodeHealResult.NotRun;
        }

        // A build holding no country's rules would give every record a custom code, so the file waits for a build that holds them.
        if (!rules.All().Any(r => r.Bloc == null))
        {
            return TaxCodeHealResult.NotRun;
        }

        string? country = data.Settings.Company.Country;
        string? code = rules.For(country)?.Country ?? Countries.Find(country)?.Code;
        if (code == null)
        {
            return TaxCodeHealResult.NotRun;
        }

        var healer = new Healer(data, rules, code);

        // The first version already gave every record its code, so a file it updated only has its recurring templates looked at again.
        if (healed >= FirstVersion ? healer.RedoTemplates() : healer.Run())
        {
            data.ChangesMade = true;
        }

        data.Settings.TaxCodesHealedVersion = CompanyManager.TaxCodesHealVersion;
        return new TaxCodeHealResult(true, healer.ClaimsNotKept);
    }

    private const int FirstVersion = 1;

    private static int VersionNumber(string? version) => int.TryParse(version, out int number) ? number : 0;

    /// <summary>A record waiting for its code: its date, the amounts its tax may have been charged on (most likely first), its saved tax, the percent typed on it if any, and where the result goes.</summary>
    private sealed record Job(DateTime Date, IReadOnlyList<decimal> Taxables, decimal Tax, decimal? TypedPercent, bool Purchase,
        Action<string?, List<RecordedTaxPart>> Apply);

    private sealed class Healer
    {
        private const string UnitedStates = "US";

        private readonly CompanyData _data;
        private readonly SalesTaxRulesService _rules;
        private readonly string _country;
        private readonly SalesTaxRules? _file;
        private readonly string? _region;
        private readonly string? _usState;
        private readonly TaxCodeCatalog _catalog;
        private readonly PurchaseTaxRule _oldPurchaseRule;
        private readonly Dictionary<Invoice, string?> _invoiceCodes = new(ReferenceEqualityComparer.Instance);
        private string _agency = string.Empty;
        private bool _changed;

        public int ClaimsNotKept { get; private set; }

        public Healer(CompanyData data, SalesTaxRulesService rules, string country)
        {
            _data = data;
            _rules = rules;
            _country = country;
            _file = rules.For(country);
            CompanyInfo company = data.Settings.Company;
            _region = RegionCodes.Normalize(company.Country, company.ProvinceState);
            _usState = country == UnitedStates ? UsStates.CodeOf(_region) : null;
            _catalog = new TaxCodeCatalog(data, rules);
            _oldPurchaseRule = PurchaseTax.RuleFor(company.Country, company.ProvinceState);
        }

        public bool Run()
        {
            AddRegistrations();
            _agency = _usState != null ? UsStateAgency(_usState) : HomeAgency();

            // The claim each purchase makes now, from the company's country and province, is the figure its parts must keep.
            var claims = new Dictionary<Expense, decimal>(ReferenceEqualityComparer.Instance);
            foreach (Expense expense in Purchases().Where(NeedsCode))
            {
                claims[expense] = PurchaseTax.Claimable(expense, _oldPurchaseRule);
            }

            // Records holding a rate come first and larger amounts next, so a custom code takes the rate its least rounded record shows.
            foreach (Job job in Jobs().OrderBy(j => j.TypedPercent == null).ThenByDescending(j => Math.Abs(j.Taxables[0])))
            {
                (string? codeId, List<RecordedTaxPart> parts) = Choose(job);
                job.Apply(codeId, parts);
                _changed = true;
            }

            foreach (Revenue revenue in _data.Revenues.Where(r => NeedsCode(r) && !string.IsNullOrEmpty(r.InvoiceId)))
            {
                FollowInvoice(revenue);
            }

            ClaimsNotKept = KeepClaims(claims);
            NameRegistrationsOnFilings();
            RedoTemplates();
            return _changed;
        }

        /// <summary>Gives each recurring template saved with no tax the code of the latest record it made, or for a sale template that made none the chooser's code, so its next records carry tax as its past ones did.</summary>
        public bool RedoTemplates()
        {
            var chooser = new TaxCodeChooser(_data, _catalog, _rules);
            foreach (RecurringTransaction schedule in _data.RecurringTransactions)
            {
                if (schedule.RevenueTemplate is { } revenue && LeftWithoutTax(revenue))
                {
                    Transaction? latest = Latest(_data.Revenues.Where(r => r.RecurringScheduleId == schedule.Id));
                    DateTime date = DateOr(revenue.Date, schedule.StartDate);
                    Product? product = FirstProduct(revenue);
                    Redo(revenue, date, latest, () => chooser.ForSale(new SaleContext(date, revenue.CustomerId, product?.Id, product?.ItemType == ServiceItem)));
                }

                // A purchase template's amount was copied from a bill and may already hold its tax, so only the records it made can give it a code.
                if (schedule.ExpenseTemplate is { } expense && LeftWithoutTax(expense)
                    && Latest(_data.Expenses.Where(e => e.RecurringScheduleId == schedule.Id)) is { } made)
                {
                    Redo(expense, DateOr(expense.Date, schedule.StartDate), made, null);
                }
            }

            return _changed;
        }

        private const string ServiceItem = "Service";

        private bool LeftWithoutTax(Transaction template) =>
            template.TaxAmount == 0 && template.TaxParts.Count == 0
            && (template.TaxCodeId == null || template.TaxCodeId == TaxCodeChooser.CustomNoTaxId || template.TaxCodeId.EndsWith(":none", StringComparison.Ordinal));

        private static Transaction? Latest(IEnumerable<Transaction> made) =>
            made.OrderByDescending(t => t.OccurrenceDate ?? t.Date).ThenByDescending(t => t.Date).FirstOrDefault();

        private Product? FirstProduct(Transaction template) =>
            template.LineItems.Select(l => l.ProductId).OfType<string>().Select(_data.GetProduct).FirstOrDefault(p => p != null);

        /// <summary>Prices the template with the code at its own date's rates, as a schedule prices each record it makes; a code with no tax leaves it as it is.</summary>
        private void Redo(Transaction template, DateTime date, Transaction? latest, Func<TaxChoice>? choose)
        {
            TaxChoice? choice = latest == null ? choose?.Invoke() : null;
            string? codeId = latest?.TaxCodeId ?? choice?.CodeId;
            if ((_catalog.Resolve(codeId, date) ?? (latest == null ? null : _catalog.Resolve(codeId, latest.Date))) is not { } code)
            {
                return;
            }

            decimal charged = template.Amount + template.ShippingCost + template.Fee - template.Discount;
            List<RecordedTaxPart> parts = TaxPartMath.Compute(code, charged, template.PricesIncludeTax);
            decimal tax = TaxPartMath.Tax(parts);
            if (tax == 0)
            {
                return;
            }

            decimal beforeTax = template.PricesIncludeTax ? charged - tax : charged;
            template.TaxCodeId = code.Id;
            template.TaxParts = parts;
            template.TaxAmount = tax;
            template.TaxRate = beforeTax <= 0 ? 0m : Math.Round(tax / beforeTax * 100m, 3, MidpointRounding.AwayFromZero);
            template.Total = charged + (template.PricesIncludeTax ? 0m : tax);
            template.SupplyPlace ??= latest?.SupplyPlace ?? choice?.Place;
            _changed = true;
        }

        private IEnumerable<Expense> Purchases() =>
            _data.Expenses.Concat(_data.RecurringTransactions.Select(t => t.ExpenseTemplate).OfType<Expense>());

        private static bool NeedsCode(Transaction txn) => txn.TaxCodeId == null && txn.TaxParts.Count == 0;

        private static bool NeedsCode(IReadOnlyList<LineItem> lines, List<RecordedTaxPart> parts) =>
            !InvoiceMath.HasTaxCodes(lines) && parts.Count == 0;

        private void AddRegistrations()
        {
            CompanyInfo company = _data.Settings.Company;
            if (company.SalesTaxRegistrations.Count > 0)
            {
                return;
            }

            List<TaxRegistration> suggested = RegistrationSuggestions.For(company.Country, company.ProvinceState, _rules);
            if (_usState != null && UsStateAgency(_usState) is var state && !state.StartsWith(TaxCodeCatalog.CustomPrefix, StringComparison.Ordinal)
                && suggested.All(r => r.AgencyId != state))
            {
                suggested =
                [
                    new TaxRegistration
                    {
                        Id = Guid.NewGuid().ToString("N"), Country = UnitedStates, AgencyId = state,
                        Frequency = SalesTaxFrequency.Quarterly, IsHome = true
                    }
                ];
            }
            else if (suggested.Count == 0 && RegistrationSuggestions.MissingRegion(company, _rules))
            {
                // A US company without a state gets custom codes, so a registration with their agency keeps its tax on the Sales Tax page.
                suggested =
                [
                    new TaxRegistration
                    {
                        Id = Guid.NewGuid().ToString("N"), Country = _country, AgencyId = TaxCodeCatalog.CustomPrefix + _country,
                        Frequency = SalesTaxFrequency.Quarterly, IsHome = true
                    }
                ];
            }

            foreach (TaxRegistration reg in suggested)
            {
                reg.Frequency = company.SalesTaxFrequency ?? reg.Frequency;
                reg.YearStartMonth = company.SalesTaxYearStartMonth is >= 1 and <= 12 and var month
                    ? month
                    : _file?.Agency(reg.AgencyId)?.DefaultYearStartMonth ?? SalesTaxPeriods.YearStartMonth(_data);
                company.SalesTaxRegistrations.Add(reg);
                _changed = true;
            }
        }

        /// <summary>The agency the first part of the home region's default sales code is owed to, or the custom agency of a country Argo Books hasn't checked.</summary>
        private string HomeAgency()
        {
            TaxCodeRule? code = _file?.Codes.FirstOrDefault(c => IsHomeDefault(c) && SameRegion(c.Region, _region))
                                ?? _file?.Codes.FirstOrDefault(c => IsHomeDefault(c) && c.Region == null && TaxCodeChooser.CountryWide(_file!, c, _region));
            return code != null && _file!.Part(code.Parts[0].PartId) is { } part
                ? TaxCodeCatalog.AgencyOf(part, _region)
                : TaxCodeCatalog.CustomPrefix + _country;
        }

        private static bool IsHomeDefault(TaxCodeRule code) =>
            code.IsDefault && code.ForSales && code.Parts.Count > 0 && code.Within != TaxCodeRule.OtherRegion && code.Supply != TaxCodeRule.Services;

        // A state the US file holds no agency for files with the owner's own agency, as a country Argo Books hasn't checked does.
        private string UsStateAgency(string state) =>
            _file?.Agencies.FirstOrDefault(a => !a.Optional && SameRegion(a.Region, state))?.Id
            ?? (_file == null ? "us-" + state.ToLowerInvariant() : TaxCodeCatalog.CustomPrefix + UnitedStates);

        private IEnumerable<Job> Jobs()
        {
            foreach (Revenue revenue in _data.Revenues.Where(r => NeedsCode(r) && string.IsNullOrEmpty(r.InvoiceId)))
            {
                yield return ForTransaction(revenue, revenue.Date, purchase: false);
            }

            foreach (Expense expense in _data.Expenses.Where(NeedsCode))
            {
                yield return ForTransaction(expense, expense.Date, purchase: true);
            }

            foreach (RecurringTransaction schedule in _data.RecurringTransactions)
            {
                if (schedule.ExpenseTemplate is { } expense && NeedsCode(expense))
                {
                    yield return ForTransaction(expense, DateOr(expense.Date, schedule.StartDate), purchase: true);
                }

                if (schedule.RevenueTemplate is { } revenue && NeedsCode(revenue))
                {
                    yield return ForTransaction(revenue, DateOr(revenue.Date, schedule.StartDate), purchase: false);
                }
            }

            foreach (Invoice invoice in _data.Invoices.Where(i => NeedsCode(i.LineItems, i.TaxParts)))
            {
                yield return ForInvoice(invoice, InvoiceTemplates.InvoiceParticulars.TaxPoint(invoice));
            }

            foreach (RecurringInvoice schedule in _data.RecurringInvoices)
            {
                if (schedule.Template is { } invoice && NeedsCode(invoice.LineItems, invoice.TaxParts))
                {
                    yield return ForInvoice(invoice, DateOr(invoice.IssueDate, schedule.StartDate));
                }
            }

            foreach (Quote quote in _data.Quotes.Where(q => NeedsCode(q.LineItems, q.TaxParts)))
            {
                decimal taxable = TaxableBase(quote.Subtotal, quote.LineItems, quote.DiscountAmount, quote.DiscountIsPercent,
                    quote.CustomFeeAmount, quote.CustomFeeIsPercent, quote.ShippingAmount);
                yield return new Job(quote.IssueDate, [taxable], quote.TaxAmount, Typed(quote.TaxRate, quote.TaxIsFixed), false, (codeId, parts) =>
                {
                    quote.LineItems.ForEach(l => l.TaxCodeId = codeId);
                    quote.TaxParts = parts;
                });
            }
        }

        private static DateTime DateOr(DateTime date, DateTime fallback) => date == default ? fallback : date;

        private static decimal? Typed(decimal percent, bool isFixed) => isFixed || percent == 0 ? null : percent;

        // A sale or purchase saves no taxable amount, so its tax is tried against everything before tax and against the items alone.
        private static Job ForTransaction(Transaction txn, DateTime date, bool purchase)
        {
            List<decimal> taxables = new[] { txn.Total - txn.TaxAmount, txn.Amount }.Where(t => t != 0).Distinct().ToList();
            return new Job(date, taxables.Count > 0 ? taxables : [0m], txn.TaxAmount, null, purchase, (codeId, parts) =>
            {
                txn.TaxCodeId = codeId;
                txn.TaxParts = parts;
            });
        }

        private Job ForInvoice(Invoice invoice, DateTime date)
        {
            decimal taxable = TaxableBase(invoice.Subtotal, invoice.LineItems, invoice.DiscountAmount, invoice.DiscountIsPercent,
                invoice.CustomFeeAmount, invoice.CustomFeeIsPercent, invoice.ShippingAmount);
            return new Job(date, [taxable], invoice.TaxAmount, Typed(invoice.TaxRate, invoice.TaxIsFixed), false, (codeId, parts) =>
            {
                invoice.LineItems.ForEach(l => l.TaxCodeId = codeId);
                invoice.TaxParts = parts;
                _invoiceCodes[invoice] = codeId;
            });
        }

        private static decimal TaxableBase(decimal subtotal, IReadOnlyList<LineItem> lines, decimal discount, bool discountIsPercent,
            decimal fee, bool feeIsPercent, decimal shipping)
        {
            decimal sub = subtotal != 0 ? subtotal : InvoiceMath.Subtotal(lines);
            return InvoiceMath.TaxableBase(sub, InvoiceMath.Discount(sub, discount, discountIsPercent),
                InvoiceMath.CustomFee(sub, fee, feeIsPercent), shipping);
        }

        private (string? CodeId, List<RecordedTaxPart> Parts) Choose(Job job)
        {
            if (job.Tax == 0)
            {
                return (NoTaxCodeId(), []);
            }

            foreach (ResolvedTaxCode code in Candidates(job))
            {
                if (TaxableFitting(code, job) is { } taxable)
                {
                    return (code.Id, Split(code, taxable, job.Tax));
                }
            }

            (decimal percent, decimal on) = NewPercent(job);
            ResolvedTaxCode created = _catalog.Resolve(CustomCode(percent), job.Date)!;
            return (created.Id, Split(created, on, job.Tax));
        }

        /// <summary>The typed percent, or the saved tax over each taxable amount to three decimals, the one with the fewest decimals first.</summary>
        private static (decimal Percent, decimal Taxable) NewPercent(Job job)
        {
            if (job.TypedPercent is { } typed)
            {
                return (Math.Round(typed, 3, MidpointRounding.AwayFromZero), job.Taxables[0]);
            }

            return job.Taxables
                .Select(t => (Percent: t == 0 ? 0m : Math.Round(job.Tax / t * 100m, 3, MidpointRounding.AwayFromZero), Taxable: t))
                .OrderBy(p => Decimals(p.Percent))
                .First();
        }

        private static int Decimals(decimal percent)
        {
            int places = 0;
            while (percent != decimal.Truncate(percent))
            {
                percent *= 10;
                places++;
            }

            return places;
        }

        /// <summary>The home file's codes for the home region and the whole country, then the custom codes this update makes, in the order they are tried.</summary>
        private IEnumerable<ResolvedTaxCode> Candidates(Job job)
        {
            if (_file != null && _usState == null)
            {
                // The company's own saved records are sales and purchases at home, so codes for other regions never fit them.
                IEnumerable<TaxCodeRule> usable = _file.Codes.Where(c =>
                    c.Treatment is TaxTreatment.Standard or TaxTreatment.Reduced && c.Parts.Count > 0 && c.Within != TaxCodeRule.OtherRegion
                    && c.ProductKind == null && c.PurchaseKind == null && c.Supply == null && (job.Purchase ? c.ForPurchases : c.ForSales));
                IEnumerable<TaxCodeRule> ordered = usable.Where(c => SameRegion(c.Region, _region)).OrderByDescending(c => c.IsDefault)
                    .Concat(usable.Where(c => c.Region == null && TaxCodeChooser.CountryWide(_file, c, _region)).OrderByDescending(c => c.IsDefault));
                foreach (TaxCodeRule code in ordered)
                {
                    if (_catalog.Resolve($"{_file.Country}:{code.Id}", job.Date) is { } resolved)
                    {
                        yield return resolved;
                    }
                }
            }

            foreach (TaxCode code in _data.TaxCodes.Where(IsCustomFamily).ToList())
            {
                if (_catalog.Resolve(code.Id, job.Date) is { } resolved)
                {
                    yield return resolved;
                }
            }
        }

        /// <summary>The taxable amount on which each of the code's parts gives its share of the saved tax within a cent, or the first when the code's percent is the one typed on the record; null when the code doesn't fit.</summary>
        private static decimal? TaxableFitting(ResolvedTaxCode code, Job job)
        {
            if (code.Parts.Count == 0 || code.Percent == 0)
            {
                return null;
            }

            if (job.TypedPercent is { } typed && Math.Round(typed, 3, MidpointRounding.AwayFromZero) == code.Percent)
            {
                return job.Taxables[0];
            }

            foreach (decimal taxable in job.Taxables)
            {
                List<RecordedTaxPart> split = TaxPartMath.SplitSaved(code, taxable, job.Tax);
                if (split.Select((part, i) => Math.Abs(part.Amount - TaxPartMath.Round(taxable * code.Parts[i].Percent / 100m))).All(d => d <= 0.01m))
                {
                    return taxable;
                }
            }

            return null;
        }

        /// <summary>The saved tax split over the code's parts, with any fraction of a cent in the saved figure kept on the largest part.</summary>
        private static List<RecordedTaxPart> Split(ResolvedTaxCode code, decimal taxable, decimal tax) =>
            TaxPartMath.KeepFraction(TaxPartMath.SplitSaved(code, taxable, tax), tax);

        private bool IsCustomFamily(TaxCode code) =>
            code.Id.StartsWith(TaxCodeCatalog.CustomPrefix, StringComparison.Ordinal)
            && code.Treatment == TaxTreatment.Standard
            && code.Parts.Count == 1 && code.Parts[0].AgencyId == _agency
            && string.Equals(code.Country, _country, StringComparison.OrdinalIgnoreCase)
            && (_usState != null ? SameRegion(code.Region, _usState) : string.IsNullOrWhiteSpace(code.Region));

        /// <summary>The custom code at the percent, made now if there is none: "{State} x%" for a US company, otherwise "Tax at x%".</summary>
        private string CustomCode(decimal percent)
        {
            if (_data.TaxCodes.FirstOrDefault(c => IsCustomFamily(c) && c.Parts[0].Percent == percent) is { } same)
            {
                return same.Id;
            }

            string number = percent.ToString("0.###", CultureInfo.InvariantCulture);
            string name = _usState != null
                ? $"{UsStates.Name(_usState)} {TaxCodeNames.Percent(percent)}"
                : $"Tax at {TaxCodeNames.Percent(percent)}";
            string id = TaxCodeCatalog.CustomPrefix + (_usState != null ? $"us-{_usState.ToLowerInvariant()}-{number}" : $"tax-{number}");
            if (_data.TaxCodes.Any(c => c.Id == id))
            {
                id = TaxCodeCatalog.CustomPrefix + Guid.NewGuid().ToString("N");
            }

            _data.TaxCodes.Add(new TaxCode
            {
                Id = id,
                Name = name,
                Treatment = TaxTreatment.Standard,
                Country = _country,
                Region = _usState,
                Parts =
                [
                    new TaxCodePart
                    {
                        Id = TaxCodePart.NewId(),
                        AgencyId = _agency,
                        Name = _usState != null ? "Sales tax" : "Tax",
                        Percent = percent,
                        // A sales tax and the tax of a country that claims none back are a cost of the purchase.
                        ClaimableShare = TaxCodeCatalog.DefaultClaimableShare(_country) == 0m || _oldPurchaseRule.ClaimableRate == 0m ? 0m : 1m
                    }
                ]
            });
            return id;
        }

        private string NoTaxCodeId()
        {
            if (_file?.Code("none") != null)
            {
                return $"{_file.Country}:none";
            }

            if (_data.TaxCodes.All(c => c.Id != TaxCodeChooser.CustomNoTaxId))
            {
                _data.TaxCodes.Add(new TaxCode
                {
                    Id = TaxCodeChooser.CustomNoTaxId,
                    Name = TaxCodeChooser.CustomNoTaxName,
                    Treatment = TaxTreatment.OutOfScope,
                    Country = _country
                });
            }

            return TaxCodeChooser.CustomNoTaxId;
        }

        /// <summary>Gives a sale made from an invoice the invoice's code and parts, scaled to its own tax when the two differ.</summary>
        private void FollowInvoice(Revenue revenue)
        {
            Invoice? invoice = _data.GetInvoice(revenue.InvoiceId!);
            string? codeId = invoice == null ? null
                : _invoiceCodes.TryGetValue(invoice, out string? healed) ? healed
                : invoice.LineItems.Select(l => l.TaxCodeId).FirstOrDefault(id => id != null);

            if (invoice != null && !revenue.IsKeptDeposit && codeId != null
                && (invoice.TaxParts.Count > 0 || revenue.TaxAmount == 0))
            {
                revenue.TaxCodeId = codeId;
                revenue.TaxParts = TaxPartMath.Tax(invoice.TaxParts) == revenue.TaxAmount
                    ? invoice.TaxParts.Select(p => p.Clone()).ToList()
                    : TaxPartMath.KeepFraction(TaxPartMath.ScaleTo(invoice.TaxParts, revenue.TaxAmount), revenue.TaxAmount);
            }
            else
            {
                Job job = ForTransaction(revenue, revenue.Date, purchase: false);
                (string? id, List<RecordedTaxPart> parts) = Choose(job);
                job.Apply(id, parts);
            }

            _changed = true;
        }

        /// <summary>Sets the claimable shares of the parts that give credits so each purchase claims back exactly what it claimed before, and counts the purchases with no such part to carry it.</summary>
        private int KeepClaims(Dictionary<Expense, decimal> claims)
        {
            PurchaseTaxRule rule = PurchaseTax.RuleFor(_data, _rules);
            int notKept = 0;
            foreach ((Expense expense, decimal claim) in claims)
            {
                if (expense.TaxParts.Count == 0 || PurchaseTax.Claimable(expense, rule) == claim)
                {
                    continue;
                }

                // A part the rules give no credit on, such as BC PST, never carries a claim, so the last part that does takes whatever is left.
                List<RecordedTaxPart> claiming = expense.TaxParts
                    .Where(p => !p.ReverseCharge && p.Amount != 0 && p.ClaimableShare > 0 && rule.Claims(p.AgencyId, expense))
                    .OrderByDescending(p => p.ClaimableShare)
                    .ToList();
                if (claiming.Count == 0)
                {
                    notKept++;
                    continue;
                }

                decimal left = claim;
                for (int i = 0; i < claiming.Count; i++)
                {
                    RecordedTaxPart part = claiming[i];
                    decimal take = i == claiming.Count - 1 ? left
                        : Math.Sign(part.Amount) != Math.Sign(left) ? 0m
                        : Math.Sign(left) * Math.Min(Math.Abs(left), Math.Abs(part.Amount));
                    part.ClaimableShare = take / part.Amount;
                    left -= take;
                }
            }

            return notKept;
        }

        private void NameRegistrationsOnFilings()
        {
            List<string> home = _data.Settings.Company.SalesTaxRegistrations.Where(r => r.IsHome).Select(r => r.Id).ToList();
            if (home.Count == 0)
            {
                return;
            }

            foreach (SalesTaxFiling filing in _data.SalesTaxFilings.Where(f => f.RegistrationIds.Count == 0))
            {
                filing.RegistrationIds = home.ToList();
                _changed = true;
            }
        }

        private static bool SameRegion(string? a, string? b) =>
            a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
