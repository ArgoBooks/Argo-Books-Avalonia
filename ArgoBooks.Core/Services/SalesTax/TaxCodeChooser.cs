using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A sale a tax code is chosen for; AmountBeforeTax, in the company's currency, counts the sale itself toward a bloc's distance-sales threshold.</summary>
public record SaleContext(DateTime Date, string? CustomerId, string? ProductId, bool IsService, decimal? AmountBeforeTax = null);

/// <summary>A purchase a tax code is chosen for.</summary>
public record PurchaseContext(DateTime Date, string? SupplierId, string? ProductId, string? CategoryId, bool IsService);

/// <summary>The code a sale or purchase starts with, the place it is taxed, and whether that place has no registration; OwedToAgencyId is the agency of the code's first part, or the OSS registration's, so callers read each part's agency from the parts.</summary>
public record TaxChoice(string? CodeId, SupplyPlace Place, string? OwedToAgencyId, bool Unregistered);

/// <summary>Chooses the tax code a new sale or purchase starts with, from where it is supplied and where the business is registered.</summary>
public class TaxCodeChooser(CompanyData data, TaxCodeCatalog catalog, SalesTaxRulesService rules)
{
    /// <summary>The id the company's own "No tax" code has when Argo Books hasn't checked its country.</summary>
    public const string CustomNoTaxId = TaxCodeCatalog.CustomPrefix + "none";

    /// <summary>The name of the company's own "No tax" code.</summary>
    public const string CustomNoTaxName = "No tax";

    private const string UnitedStates = "US";
    private const string DigitalServices = "digitalServices";
    private const string ServiceItem = "Service";

    private SalesTaxRules? HomeFile => rules.For(data.Settings.Company.Country);

    private IReadOnlyList<TaxRegistration> Registrations => SalesTaxRegistrations.Of(data);

    public bool PricesIncludeTaxByDefault() => HomeFile?.PricesIncludeTax ?? false;

    public TaxChoice ForSale(SaleContext ctx)
    {
        SalesTaxRules? homeFile = HomeFile;
        SupplyPlace home = HomePlace();
        Customer? customer = ctx.CustomerId is { } customerId ? data.GetCustomer(customerId) : null;
        SupplyPlace? destination = PlaceOf(customer?.Address, home);
        string? kind = ctx.ProductId is { } productId ? data.GetProduct(productId)?.TaxKind : null;
        bool toBusiness = !string.IsNullOrWhiteSpace(customer?.TaxNumber);
        PlaceException? exception = homeFile?.PlaceOfSupply.Exceptions.FirstOrDefault(e => kind != null && e.ProductKind == kind);
        string placeRule = exception?.Place ?? PlaceRule(homeFile, ctx.IsService);

        if (destination == null || SameCountry(destination.Country, home.Country))
        {
            SupplyPlace place = placeRule == PlaceOfSupplyRule.Customer && destination != null ? destination : home;
            return OwedAt(place, ctx.Date, customer, kind, viaBloc: false);
        }

        if (exception != null)
        {
            return OwedAt(exception.Place == PlaceOfSupplyRule.Business ? home : destination, ctx.Date, customer, kind, viaBloc: false);
        }

        SalesTaxRules? destinationFile = rules.For(destination.Country);
        ForeignSellerRule? foreign = destinationFile?.ForeignSellers;
        if (toBusiness && ctx.IsService)
        {
            return foreign?.ServicesToBusinesses == ForeignSellerRule.Owed
                ? OwedAt(destination, ctx.Date, customer, kind, viaBloc: false)
                : AtHome(homeFile?.PlaceOfSupply.BusinessServicesAbroadCode ?? homeFile?.PlaceOfSupply.ExportCode, home, ctx.Date);
        }

        if (!toBusiness && Taxes(foreign, ctx.IsService, kind))
        {
            if (homeFile?.MemberOf is { } member && destinationFile?.MemberOf == member)
            {
                return OwesDestinationInBloc(ctx, member, home)
                    ? OwedAt(destination, ctx.Date, customer, kind, viaBloc: true)
                    : OwedAt(home, ctx.Date, customer, kind, viaBloc: false);
            }

            return OwedAt(destination, ctx.Date, customer, kind, viaBloc: false);
        }

        return placeRule == PlaceOfSupplyRule.Business
            ? OwedAt(home, ctx.Date, customer, kind, viaBloc: false)
            : AtHome(homeFile?.PlaceOfSupply.ExportCode, home, ctx.Date);
    }

    public TaxChoice ForPurchase(PurchaseContext ctx)
    {
        SalesTaxRules? homeFile = HomeFile;
        SupplyPlace home = HomePlace();
        Supplier? supplier = ctx.SupplierId is { } supplierId ? data.GetSupplier(supplierId) : null;
        SupplyPlace place = PlaceOf(supplier?.Address, home) ?? home;
        Product? product = ctx.ProductId is { } productId ? data.GetProduct(productId) : null;
        Category? category = (ctx.CategoryId ?? product?.CategoryId) is { } categoryId ? data.GetCategory(categoryId) : null;

        if (catalog.Resolve(category?.TaxCodeId, ctx.Date) is { } own && SameCountry(own.Country, place.Country))
        {
            return Chosen(own, place);
        }

        if (category?.PurchaseKind is { } purchaseKind && rules.For(place.Country) is { } placeFile
            && InRegionOrCountry(placeFile, place, c => c.ForPurchases && c.PurchaseKind == purchaseKind)
                .Select(c => catalog.Resolve(CodeId(placeFile, c), ctx.Date)).FirstOrDefault(c => c != null) is { } kindCode)
        {
            return Chosen(kindCode, place);
        }

        if (ctx.IsService && !SameCountry(place.Country, home.Country) && RegisteredIn(home.Country)
            && homeFile?.PlaceOfSupply.ImportedServicesCode is { } imported
            && catalog.Resolve(CodeId(homeFile, imported), ctx.Date) is { } importedCode)
        {
            return Chosen(importedCode, home);
        }

        if (RegisteredIn(place.Country))
        {
            ResolvedTaxCode? code = rules.For(place.Country) is { } file
                ? InRegionOrCountry(file, place, c => c.IsDefault && c.ForPurchases)
                    .Select(c => catalog.Resolve(CodeId(file, c), ctx.Date)).FirstOrDefault(c => c != null)
                : catalog.Resolve(OwnerCode(place, ctx.Date), ctx.Date);
            if (code != null)
            {
                return Chosen(code, place);
            }
        }

        return new TaxChoice(NoTaxCode(), place, null, false);
    }

    /// <summary>A sale owed at a place: its default code where the business is registered, or no tax where it isn't.</summary>
    private TaxChoice OwedAt(SupplyPlace place, DateTime date, Customer? customer, string? kind, bool viaBloc)
    {
        SalesTaxRules? file = rules.For(place.Country);
        TaxRegistration? oss = null;
        ResolvedTaxCode? code = file == null ? null : DefaultSalesCode(file, place, date, null);
        if (code == null && file != null && viaBloc && Oss() is { } ossRegistration)
        {
            oss = ossRegistration;
            code = DefaultSalesCode(file, place, date, oss);
        }

        if (code == null && (file != null || !RegisteredIn(place.Country)))
        {
            return new TaxChoice(NoTaxCode(), place, null, true);
        }

        string? codeId = code?.Id;
        ResolvedTaxCode? kindCode = file != null && kind != null
            ? InRegionOrCountry(file, place, c => c.ForSales && c.ProductKind == kind)
                .Select(c => catalog.Resolve(CodeId(file, c), date))
                .FirstOrDefault(c => c != null && Covered(c, oss))
            : null;
        if (kindCode != null)
        {
            codeId = kindCode.Id;
        }
        else if (SameCountry(HomePlace().Country, UnitedStates) && SameCountry(place.Country, UnitedStates))
        {
            codeId = (customer == null ? null : LastUsedAt(place, date, customer.Id)) ?? OwnerCode(place, date) ?? codeId;
        }
        else if (file == null)
        {
            codeId = OwnerCode(place, date);
        }

        string? owedTo = oss?.AgencyId
                         ?? code?.Parts[0].AgencyId
                         ?? catalog.Resolve(codeId, date)?.Parts.FirstOrDefault()?.AgencyId
                         ?? RegistrationIn(place.Country)?.AgencyId;
        return new TaxChoice(codeId, place, owedTo, false);
    }

    private ResolvedTaxCode? DefaultSalesCode(SalesTaxRules file, SupplyPlace place, DateTime date, TaxRegistration? oss) =>
        InRegionOrCountry(file, place, c => c.IsDefault && c.ForSales)
            .Select(c => catalog.Resolve(CodeId(file, c), date))
            .FirstOrDefault(c => c != null && c.Parts.Count > 0 && Covered(c, oss));

    /// <summary>A sale reported at home under one of the home file's cross-border codes, such as an export.</summary>
    private TaxChoice AtHome(string? code, SupplyPlace home, DateTime date)
    {
        SalesTaxRules? homeFile = HomeFile;
        string? codeId = homeFile != null && code != null ? CodeId(homeFile, code) : NoTaxCode();
        return new TaxChoice(codeId, home, OwedAt(home, date, null, null, viaBloc: false).OwedToAgencyId, false);
    }

    private TaxChoice Chosen(ResolvedTaxCode code, SupplyPlace place) =>
        new(code.Id, place, code.Parts.FirstOrDefault()?.AgencyId ?? RegistrationIn(place.Country)?.AgencyId, false);

    // An OSS registration covers every part owed in another member country, so only direct registrations are checked part by part.
    private bool Covered(ResolvedTaxCode code, TaxRegistration? oss) =>
        oss != null || code.Parts.All(p => Registrations.Any(r => !r.IsOss && r.AgencyId == p.AgencyId));

    private TaxRegistration? Oss() => Registrations.FirstOrDefault(r => r.IsOss);

    private bool RegisteredIn(string country) => RegistrationIn(country) != null;

    private TaxRegistration? RegistrationIn(string country) =>
        Registrations.FirstOrDefault(r => !r.IsOss && SameCountry(r.Country, country));

    /// <summary>The code most recently used at the place on or before the date, by one customer or, with null, by any.</summary>
    private string? LastUsedAt(SupplyPlace place, DateTime date, string? customerId)
    {
        IEnumerable<(DateTime Date, string? CodeId)> sales = data.Revenues
            .Where(r => (customerId == null || r.CustomerId == customerId) && r.Date.Date <= date.Date && SamePlace(r.SupplyPlace, place))
            .Select(r => (r.Date, r.TaxCodeId));
        IEnumerable<(DateTime Date, string? CodeId)> invoices = data.Invoices
            .Where(i => (customerId == null || i.CustomerId == customerId) && i.IssueDate.Date <= date.Date
                        && i.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled) && SamePlace(i.SupplyPlace, place))
            .Select(i => (i.IssueDate, i.LineItems.Select(l => l.TaxCodeId).FirstOrDefault(id => id != null)));
        return sales.Concat(invoices)
            .Where(s => FitsAnySale(s.CodeId, date))
            .OrderBy(s => s.Date)
            .LastOrDefault().CodeId;
    }

    // A code tied to one product kind, a no-tax code or one owed to an agency the business has left says nothing about the next sale.
    private bool FitsAnySale(string? codeId, DateTime date)
    {
        if (codeId == null || IsNoTax(codeId) || ProductKindOf(codeId) != null)
        {
            return false;
        }

        return catalog.Resolve(codeId, date) is { } code && Covered(code, null);
    }

    /// <summary>The owner's code for the place: the one marked default, then the one last used there, then the first made.</summary>
    private string? OwnerCode(SupplyPlace place, DateTime date)
    {
        List<TaxCode> forPlace = data.TaxCodes.Where(c => c.Parts.Count > 0 && SameCountry(c.Country, place.Country)).ToList();
        List<TaxCode> codes = forPlace.Where(c => SameRegion(RegionCodes.Normalize(c.Country, c.Region), place.Region))
            .Concat(forPlace.Where(c => string.IsNullOrWhiteSpace(c.Region)))
            .ToList();
        return codes.FirstOrDefault(c => c.IsDefault)?.Id
               ?? LastUsedAt(place, date, null)
               ?? codes.FirstOrDefault()?.Id;
    }

    /// <summary>The home file's no-tax code, or the company's own "No tax" code when Argo Books hasn't checked its country.</summary>
    private string? NoTaxCode()
    {
        if (HomeFile is { } homeFile)
        {
            return CodeId(homeFile, "none");
        }

        string country = HomePlace().Country;
        return data.TaxCodes.FirstOrDefault(c => c.Parts.Count == 0 && SameCountry(c.Country, country)
                                                 && (c.Id == CustomNoTaxId || c.Name == CustomNoTaxName))?.Id;
    }

    private bool IsNoTax(string codeId) =>
        codeId == NoTaxCode() || codeId.EndsWith(":none", StringComparison.Ordinal);

    private string? ProductKindOf(string codeId)
    {
        int colon = codeId.IndexOf(':');
        return colon > 0 && !codeId.StartsWith(TaxCodeCatalog.CustomPrefix, StringComparison.Ordinal)
            ? rules.For(codeId[..colon])?.Code(codeId[(colon + 1)..])?.ProductKind
            : null;
    }

    // An OSS registration opts into the customer's country's tax from the first sale, and a missing bloc file leaves no threshold to pass.
    private bool OwesDestinationInBloc(SaleContext ctx, string member, SupplyPlace home)
    {
        if (Oss() != null)
        {
            return true;
        }

        if (rules.Bloc(member)?.Bloc is not { } bloc)
        {
            return false;
        }

        string currency = bloc.ThresholdCurrency;
        decimal current = ConsumerSalesInBloc(new DateTime(ctx.Date.Year, 1, 1), ctx.Date.Date, member, currency, home);
        if (ctx.AmountBeforeTax is { } amount)
        {
            current += DisplayCurrency.FromNative(amount, data.Settings.Localization.Currency, currency, ctx.Date) ?? amount;
        }

        decimal preceding = ConsumerSalesInBloc(new DateTime(ctx.Date.Year - 1, 1, 1), new DateTime(ctx.Date.Year - 1, 12, 31), member, currency, home);
        return current > bloc.DistanceSalesThreshold || preceding > bloc.DistanceSalesThreshold;
    }

    /// <summary>Sales before tax, less refunds, of what other member countries tax for a seller abroad, to consumers there, dated between the two days.</summary>
    private decimal ConsumerSalesInBloc(DateTime start, DateTime end, string member, string currency, SupplyPlace home)
    {
        decimal total = 0;
        foreach (Revenue sale in data.Revenues.Where(r => r.Date.Date >= start && r.Date.Date <= end))
        {
            if (DistanceShare(sale, sale.CustomerId, member, home) is { } share)
            {
                total += share * (string.Equals(sale.OriginalCurrency, currency, StringComparison.OrdinalIgnoreCase)
                    ? sale.Total - sale.TaxAmount
                    : DisplayCurrency.FromUSD(sale.EffectiveSubtotalUSD, currency, sale.Date));
            }
        }

        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        foreach (Payment refund in data.Payments.Where(p => p.IsRefund && !p.IsBadDebt && p.Date.Date >= start && p.Date.Date <= end))
        {
            Revenue? sale = data.Revenues.FirstOrDefault(r => r.Id == refund.RevenueId)
                            ?? (string.IsNullOrEmpty(refund.InvoiceId) ? null : data.Revenues.FirstOrDefault(r => r.InvoiceId == refund.InvoiceId));
            string? customerId = string.IsNullOrEmpty(refund.CustomerId) ? sale?.CustomerId : refund.CustomerId;
            if (DistanceShare(sale, customerId, member, home) is { } share)
            {
                decimal preTaxUsd = RefundAggregator.PreTaxPortionUSD(refund, invoices);
                total -= share * (string.Equals(refund.OriginalCurrency, currency, StringComparison.OrdinalIgnoreCase) && refund.EffectiveAmountUSD != 0
                    ? preTaxUsd / Math.Abs(refund.EffectiveAmountUSD) * Math.Abs(refund.Amount)
                    : DisplayCurrency.FromUSD(preTaxUsd, currency, refund.Date));
            }
        }

        return total;
    }

    /// <summary>The share of a sale the threshold counts, by line subtotal, or null when the sale is not to a consumer in another member country.</summary>
    private decimal? DistanceShare(Revenue? sale, string? customerId, string member, SupplyPlace home)
    {
        Customer? customer = customerId is { } id ? data.GetCustomer(id) : null;
        if (!string.IsNullOrWhiteSpace(customer?.TaxNumber))
        {
            return null;
        }

        SupplyPlace? place = PlaceOf(customer?.Address, home) ?? sale?.SupplyPlace;
        if (place == null || SameCountry(place.Country, home.Country) || rules.For(place.Country) is not { } file || file.MemberOf != member)
        {
            return null;
        }

        // A sale with no lines can't say what it sold, so it counts as goods.
        List<LineItem> lines = sale?.LineItems ?? [];
        decimal all = lines.Sum(l => l.Subtotal);
        if (all == 0)
        {
            return Taxes(file.ForeignSellers, false, null) ? 1 : 0;
        }

        decimal counted = lines.Where(l => TaxedForSellerAbroad(l, file.ForeignSellers)).Sum(l => l.Subtotal);
        return counted / all;
    }

    private bool TaxedForSellerAbroad(LineItem line, ForeignSellerRule? foreign)
    {
        Product? product = line.ProductId is { } productId ? data.GetProduct(productId) : null;
        return Taxes(foreign, product?.ItemType == ServiceItem, product?.TaxKind);
    }

    private static bool Taxes(ForeignSellerRule? foreign, bool isService, string? kind) =>
        isService
            ? foreign?.ServicesToConsumers == ForeignSellerRule.Owed
              || (foreign?.ServicesToConsumers == ForeignSellerRule.DigitalOnly && kind == DigitalServices)
            : foreign?.GoodsToConsumers == ForeignSellerRule.Owed;

    private static string PlaceRule(SalesTaxRules? homeFile, bool isService) =>
        homeFile == null
            ? PlaceOfSupplyRule.Customer
            : isService ? homeFile.PlaceOfSupply.Services : homeFile.PlaceOfSupply.Goods;

    private SupplyPlace HomePlace()
    {
        string? country = data.Settings.Company.Country;
        string code = HomeFile?.Country ?? Countries.Find(country)?.Code ?? country?.Trim().ToUpperInvariant() ?? string.Empty;
        return new SupplyPlace { Country = code, Region = RegionCodes.Normalize(country, data.Settings.Company.ProvinceState) };
    }

    // A customer in the home country with no region given is most likely local, so the business's own region stands in.
    private SupplyPlace? PlaceOf(Address? address, SupplyPlace home)
    {
        if (address == null || string.IsNullOrWhiteSpace(address.Country))
        {
            return null;
        }

        string country = rules.For(address.Country)?.Country ?? Countries.Find(address.Country)?.Code ?? address.Country.Trim().ToUpperInvariant();
        string? region = RegionCodes.Normalize(country, address.State);
        if (region == null && SameCountry(country, home.Country))
        {
            region = home.Region;
        }

        return new SupplyPlace { Country = country, Region = region };
    }

    private static IEnumerable<TaxCodeRule> InRegionOrCountry(SalesTaxRules file, SupplyPlace place, Func<TaxCodeRule, bool> match) =>
        file.Codes.Where(c => match(c) && SameRegion(c.Region, place.Region))
            .Concat(file.Codes.Where(c => match(c) && c.Region == null));

    private static string CodeId(SalesTaxRules file, TaxCodeRule code) => CodeId(file, code.Id);

    private static string CodeId(SalesTaxRules file, string id) => $"{file.Country}:{id}";

    private static bool SamePlace(SupplyPlace? saved, SupplyPlace place) =>
        saved != null && SameCountry(saved.Country, place.Country)
                      && string.Equals(RegionCodes.Normalize(saved.Country, saved.Region), place.Region, StringComparison.OrdinalIgnoreCase);

    private static bool SameCountry(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool SameRegion(string? a, string? b) =>
        a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
