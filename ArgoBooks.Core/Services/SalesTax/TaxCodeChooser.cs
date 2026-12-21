using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A sale a tax code is chosen for.</summary>
public record SaleContext(DateTime Date, string? CustomerId, string? ProductId, bool IsService);

/// <summary>A purchase a tax code is chosen for.</summary>
public record PurchaseContext(DateTime Date, string? SupplierId, string? ProductId, string? CategoryId, bool IsService);

/// <summary>The code a sale or purchase starts with, the place it is taxed, the agency it is owed to, and whether that place has no registration.</summary>
public record TaxChoice(string? CodeId, SupplyPlace Place, string? OwedToAgencyId, bool Unregistered);

/// <summary>Chooses the tax code a new sale or purchase starts with, from where it is supplied and where the business is registered.</summary>
public class TaxCodeChooser(CompanyData data, TaxCodeCatalog catalog, SalesTaxRulesService rules)
{
    private const string UnitedStates = "US";
    private const string DigitalServices = "digitalServices";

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
        string placeRule = PlaceRule(homeFile, kind, ctx.IsService);

        if (destination == null || SameCountry(destination.Country, home.Country))
        {
            SupplyPlace place = placeRule == PlaceOfSupplyRule.Customer && destination != null ? destination : home;
            return OwedAt(place, ctx.Date, customer, kind, viaBloc: false);
        }

        SalesTaxRules? destinationFile = rules.For(destination.Country);
        ForeignSellerRule? foreign = destinationFile?.ForeignSellers;
        if (toBusiness && ctx.IsService)
        {
            return foreign?.ServicesToBusinesses == ForeignSellerRule.Owed
                ? OwedAt(destination, ctx.Date, customer, kind, viaBloc: false)
                : AtHome(homeFile?.PlaceOfSupply.BusinessServicesAbroadCode ?? homeFile?.PlaceOfSupply.ExportCode, home, ctx.Date);
        }

        bool owedThere = !toBusiness && (ctx.IsService
            ? foreign?.ServicesToConsumers == ForeignSellerRule.Owed
              || (foreign?.ServicesToConsumers == ForeignSellerRule.DigitalOnly && kind == DigitalServices)
            : foreign?.GoodsToConsumers == ForeignSellerRule.Owed);
        if (owedThere)
        {
            if (BlocOf(homeFile, destinationFile) is { } bloc)
            {
                return ConsumerSalesInBloc(ctx.Date, homeFile!.MemberOf!, bloc.ThresholdCurrency, home) > bloc.DistanceSalesThreshold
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
                : OwnerCode(place, ctx.Date);
            if (code != null)
            {
                return Chosen(code, place);
            }
        }

        return new TaxChoice(NoTaxCode(homeFile), place, null, false);
    }

    /// <summary>A sale owed at a place: its default code where the business is registered, or no tax where it isn't.</summary>
    private TaxChoice OwedAt(SupplyPlace place, DateTime date, Customer? customer, string? kind, bool viaBloc)
    {
        SalesTaxRules? file = rules.For(place.Country);
        TaxRegistration? oss = null;
        ResolvedTaxCode? code = file == null ? null : DefaultSalesCode(file, place, date, null);
        if (code == null && file != null && viaBloc && Registrations.FirstOrDefault(r => r.IsOss) is { } ossRegistration)
        {
            oss = ossRegistration;
            code = DefaultSalesCode(file, place, date, oss);
        }

        if (code == null && (file != null || !RegisteredIn(place.Country)))
        {
            return new TaxChoice(NoTaxCode(HomeFile), place, null, true);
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
        else if (SameCountry(HomePlace().Country, UnitedStates))
        {
            codeId = LastUsed(customer, place, date) ?? OwnerCode(place, date)?.Id ?? codeId;
        }
        else if (file == null)
        {
            codeId = OwnerCode(place, date)?.Id;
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
        string? codeId = homeFile != null && code != null ? CodeId(homeFile, code) : NoTaxCode(homeFile);
        return new TaxChoice(codeId, home, OwedAt(home, date, null, null, viaBloc: false).OwedToAgencyId, false);
    }

    private TaxChoice Chosen(ResolvedTaxCode code, SupplyPlace place) =>
        new(code.Id, place, code.Parts.FirstOrDefault()?.AgencyId ?? RegistrationIn(place.Country)?.AgencyId, false);

    // An OSS registration covers every part owed in another member country, so only direct registrations are checked part by part.
    private bool Covered(ResolvedTaxCode code, TaxRegistration? oss) =>
        oss != null || code.Parts.All(p => Registrations.Any(r => !r.IsOss && r.AgencyId == p.AgencyId));

    private bool RegisteredIn(string country) => RegistrationIn(country) != null;

    private TaxRegistration? RegistrationIn(string country) =>
        Registrations.FirstOrDefault(r => !r.IsOss && SameCountry(r.Country, country));

    /// <summary>The code the customer's last sale at the place used, from the company's saved sales and invoices.</summary>
    private string? LastUsed(Customer? customer, SupplyPlace place, DateTime date)
    {
        if (customer == null)
        {
            return null;
        }

        IEnumerable<(DateTime Date, string? CodeId)> sales = data.Revenues
            .Where(r => r.CustomerId == customer.Id && SamePlace(r.SupplyPlace, place))
            .Select(r => (r.Date, r.TaxCodeId));
        IEnumerable<(DateTime Date, string? CodeId)> invoices = data.Invoices
            .Where(i => i.CustomerId == customer.Id && SamePlace(i.SupplyPlace, place))
            .Select(i => (i.IssueDate, i.LineItems.Select(l => l.TaxCodeId).FirstOrDefault(id => id != null)));
        return sales.Concat(invoices)
            .Where(s => s.CodeId != null && catalog.Resolve(s.CodeId, date) != null)
            .OrderBy(s => s.Date)
            .LastOrDefault().CodeId;
    }

    /// <summary>The owner's own code for the place: one for its region first, then one for the whole country.</summary>
    private ResolvedTaxCode? OwnerCode(SupplyPlace place, DateTime date)
    {
        List<TaxCode> codes = data.TaxCodes.Where(c => c.Parts.Count > 0 && SameCountry(c.Country, place.Country)).ToList();
        TaxCode? code = codes.FirstOrDefault(c => SameRegion(RegionCodes.Normalize(c.Country, c.Region), place.Region))
                        ?? codes.FirstOrDefault(c => string.IsNullOrWhiteSpace(c.Region));
        return code == null ? null : catalog.Resolve(code.Id, date);
    }

    /// <summary>The home file's no-tax code, or the company's own one when Argo Books hasn't checked its country.</summary>
    private string? NoTaxCode(SalesTaxRules? homeFile) =>
        homeFile != null
            ? CodeId(homeFile, "none")
            : data.TaxCodes.FirstOrDefault(c => c.Treatment == TaxTreatment.OutOfScope && c.Parts.Count == 0)?.Id;

    /// <summary>Sales before tax to consumers in other member countries of the bloc, from the start of the date's calendar year to the date.</summary>
    private decimal ConsumerSalesInBloc(DateTime date, string bloc, string currency, SupplyPlace home)
    {
        var start = new DateTime(date.Year, 1, 1);
        decimal total = 0;
        foreach (Revenue sale in data.Revenues.Where(r => r.Date >= start && r.Date.Date <= date.Date))
        {
            Customer? customer = sale.CustomerId is { } id ? data.GetCustomer(id) : null;
            if (!string.IsNullOrWhiteSpace(customer?.TaxNumber))
            {
                continue;
            }

            SupplyPlace? place = PlaceOf(customer?.Address, home) ?? sale.SupplyPlace;
            if (place == null || SameCountry(place.Country, home.Country) || rules.For(place.Country)?.MemberOf != bloc)
            {
                continue;
            }

            total += string.Equals(sale.OriginalCurrency, currency, StringComparison.OrdinalIgnoreCase)
                ? sale.Total - sale.TaxAmount
                : DisplayCurrency.FromUSD(sale.EffectiveSubtotalUSD, currency, sale.Date);
        }

        return total;
    }

    private BlocRules? BlocOf(SalesTaxRules? homeFile, SalesTaxRules? destinationFile) =>
        homeFile?.MemberOf is { } member && destinationFile?.MemberOf == member ? rules.Bloc(member)?.Bloc : null;

    private static string PlaceRule(SalesTaxRules? homeFile, string? kind, bool isService)
    {
        if (homeFile == null)
        {
            return PlaceOfSupplyRule.Customer;
        }

        PlaceOfSupplyRule rule = homeFile.PlaceOfSupply;
        return rule.Exceptions.FirstOrDefault(e => kind != null && e.ProductKind == kind)?.Place
               ?? (isService ? rule.Services : rule.Goods);
    }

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
