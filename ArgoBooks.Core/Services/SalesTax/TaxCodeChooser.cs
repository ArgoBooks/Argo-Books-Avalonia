using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A sale a tax code is chosen for; AmountBeforeTax, in the company's currency, counts the sale itself toward a bloc's distance-sales threshold, Place, when set, is where the sale goes in place of the customer's address, and UnitPrice is the line's own price, which a code limited to cheaper items reads ahead of the product's list price.</summary>
public record SaleContext(DateTime Date, string? CustomerId, string? ProductId, bool IsService, decimal? AmountBeforeTax = null, SupplyPlace? Place = null,
    decimal? UnitPrice = null);

/// <summary>What is sold: the product's tax kind, its own price, which a code limited to cheaper items reads, and the codes its own rate charges, such as an Indian product's GST rate.</summary>
internal readonly record struct SoldItem(string? Kind, decimal? Price, IReadOnlyList<string>? RateCodeIds = null)
{
    public static SoldItem None => new(null, null);
}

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

    private SalesTaxRules? HomeFile => rules.For(data.Settings.Company.Country);

    private IReadOnlyList<TaxRegistration> Registrations => SalesTaxRegistrations.Of(data);

    public bool PricesIncludeTaxByDefault() => HomeFile?.PricesIncludeTax ?? false;

    /// <summary>Whether a new document for the customer starts with prices holding the tax: a business is quoted the price before tax, because the rule for showing the tax inside the price protects consumers only.</summary>
    public bool PricesIncludeTaxByDefault(string? customerId) =>
        PricesIncludeTaxByDefault() && !InvoiceTemplates.InvoiceParticulars.IsBusiness(string.IsNullOrEmpty(customerId) ? null : data.GetCustomer(customerId), rules);

    /// <summary>The code a line of a new invoice or quote starts with, from where the customer is and what the product is; <paramref name="unsavedBeforeTax"/>, in the company's currency, is the document's own sale while it is not saved, which a distance-sales threshold counts.</summary>
    public static TaxChoice ForSaleLine(CompanyData data, SalesTaxRulesService rules, DateTime date, string? customerId, string? productId,
        decimal? unsavedBeforeTax = null, decimal? unitPrice = null, SupplyPlace? place = null)
    {
        Product? product = productId is { Length: > 0 } ? data.GetProduct(productId) : null;
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules)
            .ForSale(new SaleContext(date, string.IsNullOrEmpty(customerId) ? null : customerId, product?.Id, product?.ItemType == "Service",
                unsavedBeforeTax, place, unitPrice));
    }

    public TaxChoice ForSale(SaleContext ctx) => PeruHospitality(ChooseSale(ctx), ctx.Date);

    // A small Peruvian restaurant or hotel that switched on Ley 32219's reduced rate charges it in place of the standard IGV.
    private TaxChoice PeruHospitality(TaxChoice choice, DateTime date) =>
        choice.CodeId == "PE:standard" && EInvoicing.Peruvian.PeruRelease.Ready && data.Settings.EInvoicing?.Peru is { HospitalityRate: true }
        && catalog.Resolve("PE:mype-hospitality", date) is { Parts.Count: > 0 }
            ? choice with { CodeId = "PE:mype-hospitality" }
            : choice;

    private TaxChoice ChooseSale(SaleContext ctx)
    {
        SalesTaxRules? homeFile = HomeFile;
        SupplyPlace home = HomePlace();
        Customer? customer = ctx.CustomerId is { } customerId ? data.GetCustomer(customerId) : null;
        SupplyPlace? destination = ctx.Place ?? PlaceOf(customer?.Address, home);
        Product? product = ctx.ProductId is { } productId ? data.GetProduct(productId) : null;
        string? kind = product?.TaxKind;
        if (Franchise.FranchiseRelease.Ready && product?.CategoryId is { } categoryId
            && FranchiseAccountCategory(data, categoryId) is { TaxCodeId: { } franchiseCode }
            && catalog.Resolve(franchiseCode, ctx.Date) is { Parts.Count: 0 })
        {
            // Head office's template puts some accounts outside the tax, such as gift cards sold, which are taxed only when spent.
            return new TaxChoice(franchiseCode, destination ?? home, null, false);
        }

        // A price of 0 is one never entered, so it says nothing about whether the item is under a code's limit.
        var item = new SoldItem(kind, ctx.UnitPrice is > 0 ? ctx.UnitPrice : product?.UnitPrice is > 0 ? product.UnitPrice : null,
            India.IndiaGstRates.SaleCodeIds(product?.India));
        bool toBusiness = !string.IsNullOrWhiteSpace(customer?.TaxNumber);
        PlaceException? exception = homeFile?.PlaceOfSupply.Exceptions.FirstOrDefault(e => kind != null && e.ProductKind == kind);
        string placeRule = exception?.Place ?? PlaceRule(homeFile, ctx.IsService);

        if (destination == null || SameCountry(destination.Country, home.Country))
        {
            if (destination != null && !ctx.IsService && placeRule == PlaceOfSupplyRule.Customer && homeFile != null
                && OtherTerritory(homeFile, home.Region, destination.Region))
            {
                return AtHome(homeFile.PlaceOfSupply.ExportCode, home, ctx.Date);
            }

            SupplyPlace place = placeRule == PlaceOfSupplyRule.Customer && destination != null ? destination : home;
            return OwedAt(place, ctx.Date, customer, item, ctx.IsService, viaBloc: false);
        }

        bool sameBloc = homeFile?.MemberOf is { } bloc && rules.MemberOf(destination.Country) == bloc;
        // Within a bloc only a number that can be the member's VAT number makes the customer a business, since that is what zero-rates the sale.
        if (sameBloc && toBusiness && !VatNumbers.CouldBeFrom(rules.For(destination.Country)?.Country ?? destination.Country, customer!.TaxNumber))
        {
            toBusiness = false;
        }

        ForeignSellerRule? foreign = rules.ForeignSellersIn(destination.Country, homeFile?.MemberOf);

        // A business buying digital services is supplied where it is under the general rule, so it gets that rule's reverse charge.
        if (exception != null && !(exception.Place == PlaceOfSupplyRule.Customer && toBusiness && ctx.IsService && kind == DigitalServices))
        {
            // The bloc's distance-sales threshold decides where its consumers' digital services are taxed, as it does for goods.
            if (exception.Place == PlaceOfSupplyRule.Customer && sameBloc && !toBusiness && BlocDistanceSales.Taxes(foreign, ctx.IsService, kind))
            {
                return OwesDestinationInBloc(ctx, homeFile!.MemberOf!, home)
                    ? OwedAt(destination, ctx.Date, customer, item, ctx.IsService, viaBloc: true)
                    : OwedAt(home, ctx.Date, customer, item, ctx.IsService, viaBloc: false);
            }

            return OwedAt(exception.Place == PlaceOfSupplyRule.Business ? home : destination, ctx.Date, customer, item, ctx.IsService, viaBloc: false);
        }

        if (toBusiness && ctx.IsService)
        {
            PlaceOfSupplyRule? homeRule = homeFile?.PlaceOfSupply;
            TaxChoice atHome = AtHome(!sameBloc && homeRule?.BusinessServicesOutsideBlocCode is { } outside
                ? outside
                : homeRule?.BusinessServicesAbroadCode ?? homeRule?.ExportCode, home, ctx.Date);
            return foreign?.ServicesToBusinesses == ForeignSellerRule.Owed
                ? OwedAbroad(destination, ctx.Date, customer, item, ctx.IsService, atHome)
                : atHome;
        }

        if (toBusiness && !ctx.IsService && sameBloc && homeFile?.PlaceOfSupply.BusinessGoodsInBlocCode is { } inBloc)
        {
            return AtHome(inBloc, home, ctx.Date);
        }

        if (!toBusiness && BlocDistanceSales.Taxes(foreign, ctx.IsService, kind))
        {
            if (sameBloc)
            {
                return OwesDestinationInBloc(ctx, homeFile!.MemberOf!, home)
                    ? OwedAt(destination, ctx.Date, customer, item, ctx.IsService, viaBloc: true)
                    : OwedAt(home, ctx.Date, customer, item, ctx.IsService, viaBloc: false);
            }

            return OwedAbroad(destination, ctx.Date, customer, item, ctx.IsService, HomeTreatment(homeFile, placeRule, home, ctx.Date, customer, item, ctx.IsService));
        }

        return HomeTreatment(homeFile, placeRule, home, ctx.Date, customer, item, ctx.IsService);
    }

    /// <summary>A sale abroad as the home country treats it: taxed at home where the seller's place decides, otherwise an export.</summary>
    private TaxChoice HomeTreatment(SalesTaxRules? homeFile, string placeRule, SupplyPlace home, DateTime date, Customer? customer, SoldItem item, bool isService) =>
        placeRule == PlaceOfSupplyRule.Business
            ? OwedAt(home, date, customer, item, isService, viaBloc: false)
            : AtHome(homeFile?.PlaceOfSupply.ExportCode, home, date);

    /// <summary>A sale the destination taxes: its code where the business is registered there, else <paramref name="atHome"/> placed there and marked unregistered so the may-need-to-register list counts it.</summary>
    private TaxChoice OwedAbroad(SupplyPlace destination, DateTime date, Customer? customer, SoldItem item, bool isService, TaxChoice atHome)
    {
        TaxChoice owed = OwedAt(destination, date, customer, item, isService, viaBloc: false);
        return owed.Unregistered ? atHome with { Place = destination, Unregistered = true } : owed;
    }

    public TaxChoice ForPurchase(PurchaseContext ctx)
    {
        SalesTaxRules? homeFile = HomeFile;
        SupplyPlace home = HomePlace();
        Supplier? supplier = ctx.SupplierId is { } supplierId ? data.GetSupplier(supplierId) : null;
        SupplyPlace place = PlaceOf(supplier?.Address, home) ?? home;
        Product? product = ctx.ProductId is { } productId ? data.GetProduct(productId) : null;
        Category? category = (ctx.CategoryId ?? product?.CategoryId) is { } categoryId ? data.GetCategory(categoryId) : null;

        // The law makes the buyer pay the GST on some supplies, such as an unregistered landlord's shop rent, which is taxed where the shop is.
        if (homeFile != null && India.ReverseChargePurchases.SupplyFor(data, supplier) is { } reverseCharge)
        {
            SupplyPlace taxedAt = reverseCharge == Models.India.ReverseChargeSupply.ShopRent ? home : place;
            if (InRegionOrCountry(homeFile, taxedAt, c => c.ForPurchases && c.Treatment == TaxTreatment.ReverseCharge && c.Within != null
                    && India.ReverseChargePurchases.CodeFits(reverseCharge, c.Id))
                    .Select(c => catalog.Resolve(CodeId(homeFile, c), ctx.Date)).FirstOrDefault(c => c != null) is { } reverseChargeCode)
            {
                return Chosen(reverseChargeCode, taxedAt);
            }
        }

        if (catalog.Resolve(category?.TaxCodeId, ctx.Date) is { } own && SameCountry(own.Country, place.Country))
        {
            return Chosen(own, place);
        }

        if (!ctx.IsService && homeFile != null && SameCountry(place.Country, home.Country) && OtherTerritory(homeFile, home.Region, place.Region))
        {
            return new TaxChoice(CodeId(homeFile, "none"), place, null, false);
        }

        if (PurchaseKindOf(category) is { } purchaseKind && rules.For(place.Country) is { } placeFile
            && InRegionOrCountry(placeFile, place, c => c.ForPurchases && c.PurchaseKind == purchaseKind)
                .Select(c => catalog.Resolve(CodeId(placeFile, c), ctx.Date)).FirstOrDefault(c => c != null) is { } kindCode)
        {
            return Chosen(kindCode, place);
        }

        if (ctx.IsService && !SameCountry(place.Country, home.Country) && RegisteredIn(home.Country)
            && homeFile?.PlaceOfSupply.ImportedServicesCode is { } imported
            && homeFile.Code(imported) is { } importedRule && CountryWide(homeFile, importedRule, home.Region)
            && catalog.Resolve(CodeId(homeFile, imported), ctx.Date) is { } importedCode)
        {
            return Chosen(importedCode, home);
        }

        if (RegisteredIn(place.Country))
        {
            ResolvedTaxCode? code = rules.For(place.Country) is { } file
                ? Defaults(InRegionOrCountry(file, place, c => c.IsDefault && c.ForPurchases), ctx.IsService)
                    .Select(c => catalog.Resolve(CodeId(file, c), ctx.Date)).FirstOrDefault(c => c != null)
                : catalog.Resolve(OwnerCode(place, ctx.Date), ctx.Date);
            if (code != null)
            {
                return Chosen(code, place);
            }
        }

        return new TaxChoice(NoTaxCode(), place, null, false);
    }

    // A category with no kind picked goes by the kind its name suggests.
    private static string? PurchaseKindOf(Category? category) =>
        category == null ? null : category.PurchaseKind ?? SalesTaxKinds.GuessPurchaseKind(category.Name);

    /// <summary>A sale owed at a place: its default code where the business is registered, or no tax where it isn't.</summary>
    private TaxChoice OwedAt(SupplyPlace place, DateTime date, Customer? customer, SoldItem item, bool isService, bool viaBloc)
    {
        SalesTaxRules? file = rules.For(place.Country);
        TaxRegistration? oss = null;
        ResolvedTaxCode? code = file == null ? null : DefaultSalesCode(file, place, date, null, isService);
        if (code == null && file != null && viaBloc && Oss() is { } ossRegistration)
        {
            oss = ossRegistration;
            code = DefaultSalesCode(file, place, date, oss, isService);
        }

        // A place the file gives a default code is unregistered when that code isn't covered, so only a place with none takes the owner's code.
        if (code == null && file != null && !viaBloc && !InRegionOrCountry(file, place, c => c.IsDefault && c.ForSales).Any()
            && catalog.Resolve(OwnerCodeInRegion(place), date) is { Parts.Count: > 0 } owner && Covered(owner, null))
        {
            code = owner;
        }

        (TaxCodeRule Rule, ResolvedTaxCode Code)? kindCode = file == null ? null : KindCode(file, place, date, item, oss) ?? RateCode(file, place, date, item, oss);

        // A place with no tax on most sales, such as New Hampshire, still taxes the kinds it lists for a business registered for them.
        if (code == null && kindCode is { Code.Parts.Count: > 0 } listed)
        {
            return new TaxChoice(listed.Code.Id, place, listed.Code.Parts.FirstOrDefault()?.AgencyId, false);
        }

        if (code == null && (file != null || !RegisteredIn(place.Country)))
        {
            return new TaxChoice(NoTaxCode(), place, null, true);
        }

        if (file != null && code != null && MethodSalesCode(file, code) is { } methodCode)
        {
            return new TaxChoice(CodeId(file, methodCode), place, code.Parts[0].AgencyId, false);
        }

        string? codeId = code?.Id;
        bool usSale = SameCountry(HomePlace().Country, UnitedStates) && SameCountry(place.Country, UnitedStates);
        if (kindCode is { } byKind)
        {
            codeId = byKind.Code.Id;
            if (usSale && byKind.Rule.KeepsLocalTax && !LocalExempts(file!, byKind.Rule) && ((customer == null ? null : LastUsedAt(place, date, customer.Id)) ?? OwnerCode(place, date)) is { } ownerCodeId
                && data.TaxCodes.Any(c => c.Id == ownerCodeId)
                && catalog.Resolve(TaxCodeCatalog.WithLocalTax(byKind.Code.Id, ownerCodeId), date) is { } withLocal && withLocal.Parts.Count > byKind.Code.Parts.Count)
            {
                codeId = withLocal.Id;
            }
        }
        else if (usSale)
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

    /// <summary>The code the place gives the item's kind, where the business is registered for it and the item's price is within the code's limit.</summary>
    private (TaxCodeRule Rule, ResolvedTaxCode Code)? KindCode(SalesTaxRules file, SupplyPlace place, DateTime date, SoldItem item, TaxRegistration? oss)
    {
        if (item.Kind == null)
        {
            return null;
        }

        foreach (TaxCodeRule rule in InRegionOrCountry(file, place, c => c.ForSales && c.ProductKind == item.Kind
                                                                          && (c.PriceUnder == null || item.Price < c.PriceUnder)))
        {
            if (catalog.Resolve(CodeId(file, rule), date) is { } code && Covered(code, oss))
            {
                return (rule, code);
            }
        }

        return null;
    }

    /// <summary>The code for the product's own rate at the place, where the business is registered for it. The rate is one of the home country's, so it says nothing abroad.</summary>
    private (TaxCodeRule Rule, ResolvedTaxCode Code)? RateCode(SalesTaxRules file, SupplyPlace place, DateTime date, SoldItem item, TaxRegistration? oss)
    {
        if (item.RateCodeIds is not { Count: > 0 } ids || !SameCountry(file.Country, HomeFile?.Country))
        {
            return null;
        }

        foreach (TaxCodeRule rule in InRegionOrCountry(file, place, c => c.ForSales && ids.Contains(c.Id)))
        {
            if (catalog.Resolve(CodeId(file, rule), date) is { } code && Covered(code, oss))
            {
                return (rule, code);
            }
        }

        return null;
    }

    /// <summary>Whether the business ticked the registration option saying its locality charges no local tax on the code's kind.</summary>
    private bool LocalExempts(SalesTaxRules file, TaxCodeRule rule) =>
        rule.LocalExemptOption is { } option
        && Registrations.Any(r => !r.IsOss && r.Options?.Contains(option, StringComparer.OrdinalIgnoreCase) == true
                                  && file.Agency(r.AgencyId)?.RegistrationOptions?.Any(o => o.Id == option) == true);

    private ResolvedTaxCode? DefaultSalesCode(SalesTaxRules file, SupplyPlace place, DateTime date, TaxRegistration? oss, bool isService) =>
        Defaults(InRegionOrCountry(file, place, c => c.IsDefault && c.ForSales), isService)
            .Select(c => catalog.Resolve(CodeId(file, c), date))
            .FirstOrDefault(c => c != null && c.Parts.Count > 0 && Covered(c, oss));

    /// <summary>The defaults that fit the supply, the place's own region first and, within it, a goods or services default ahead of the general one.</summary>
    private static IEnumerable<TaxCodeRule> Defaults(IEnumerable<TaxCodeRule> codes, bool isService)
    {
        string supply = isService ? TaxCodeRule.Services : TaxCodeRule.Goods;
        return codes.Where(c => c.Supply == null || c.Supply == supply).OrderBy(c => c.Region == null).ThenBy(c => c.Supply == null);
    }

    /// <summary>The code the filing method of the registration owing the code's first part starts every sale with, such as a composition dealer's no-tax code.</summary>
    private string? MethodSalesCode(SalesTaxRules file, ResolvedTaxCode code) =>
        code.Parts.Count > 0 && Registrations.FirstOrDefault(r => !r.IsOss && r.AgencyId == code.Parts[0].AgencyId) is { } registration
            ? file.FilingMethods.FirstOrDefault(m => m.Id == registration.FilingMethodId)?.DefaultSalesCode
            : null;

    /// <summary>A sale reported at home under one of the home file's cross-border codes, such as an export.</summary>
    private TaxChoice AtHome(string? code, SupplyPlace home, DateTime date)
    {
        SalesTaxRules? homeFile = HomeFile;
        string? codeId = homeFile != null && code != null ? CodeId(homeFile, code) : NoTaxCode();
        return new TaxChoice(codeId, home, OwedAt(home, date, null, SoldItem.None, false, viaBloc: false).OwedToAgencyId, false);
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
        _history ??= new SaleHistory(data);
        return _history.Latest(place, date, customerId).FirstOrDefault(codeId => FitsAnySale(codeId, date));
    }

    private SaleHistory? _history;

    /// <summary>How many sales and invoices finding last-used codes has read so far.</summary>
    internal long SalesRead => _history?.Reads ?? 0;

    /// <summary>Notes that an import changed a saved sale's place, customer or date, so the next choice finds it where it is now.</summary>
    public void Remember(Revenue revenue) => _history?.Remember(revenue);

    /// <summary>Notes that an import changed a saved invoice's place, customer or date, so the next choice finds it where it is now.</summary>
    public void Remember(Invoice invoice) => _history?.Remember(invoice);

    // A code tied to one product kind, a no-tax code or one owed to an agency the business has left says nothing about the next sale.
    private bool FitsAnySale(string? codeId, DateTime date)
    {
        if (codeId == null || IsNoTax(codeId) || ProductKindOf(codeId) != null)
        {
            return false;
        }

        return catalog.Resolve(codeId, date) is { } code && Covered(code, null)
               && !(data.TaxCodes.FirstOrDefault(c => c.Id == codeId) is { } own && StandIn(own));
    }

    /// <summary>The owner's code for the place: the one marked default, then the one last used there, then the first made.</summary>
    private string? OwnerCode(SupplyPlace place, DateTime date)
    {
        List<TaxCode> forPlace = data.TaxCodes.Where(c => c.Parts.Count > 0 && SameCountry(c.Country, place.Country) && !StandIn(c)).ToList();
        List<TaxCode> codes = forPlace.Where(c => SameRegion(RegionCodes.Normalize(c.Country, c.Region), place.Region))
            .Concat(forPlace.Where(c => string.IsNullOrWhiteSpace(c.Region)))
            .ToList();
        return codes.FirstOrDefault(c => c.IsDefault)?.Id
               ?? LastUsedAt(place, date, null)
               ?? codes.FirstOrDefault()?.Id;
    }

    /// <summary>The owner's code made for the place's own region: the one marked default, then the first made.</summary>
    private string? OwnerCodeInRegion(SupplyPlace place)
    {
        List<TaxCode> codes = data.TaxCodes
            .Where(c => c.Parts.Count > 0 && SameCountry(c.Country, place.Country) && SameRegion(RegionCodes.Normalize(c.Country, c.Region), place.Region) && !StandIn(c))
            .ToList();
        return (codes.FirstOrDefault(c => c.IsDefault) ?? codes.FirstOrDefault())?.Id;
    }

    /// <summary>Whether the code is owed to a custom agency in a country with rules, such as the update's codes for a US company with no state; a code for a region the file holds no agency for is the owner's own.</summary>
    private bool StandIn(TaxCode code) => StandIn(code, rules);

    private static bool StandIn(TaxCode code, SalesTaxRulesService rules) =>
        rules.For(code.Country) is { } file && code.Parts.Any(p => p.AgencyId.StartsWith(TaxCodeCatalog.CustomPrefix, StringComparison.Ordinal))
        && !RegistrationSuggestions.IsUnchecked(file, RegionCodes.Known(code.Country, code.Region));

    /// <summary>Whether marking the owner's code as the default changes what new sales start with: only where no file picks the code, which is a country without rules or a US place with the owner's own rates.</summary>
    public static bool OwnersDefaultCounts(TaxCode code, SalesTaxRulesService rules) =>
        rules.For(code.Country) == null || (SameCountry(rules.For(code.Country)!.Country, UnitedStates) && !StandIn(code, rules));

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
        codeId = TaxCodeCatalog.KindPart(codeId);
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
        decimal current = BlocDistanceSales.Between(data, rules, new DateTime(ctx.Date.Year, 1, 1), ctx.Date.Date, member, currency, home).Sum(s => s.Amount);
        if (ctx.AmountBeforeTax is { } amount)
        {
            current += DisplayCurrency.FromNative(amount, data.Settings.Localization.Currency, currency, ctx.Date) ?? amount;
        }

        decimal preceding = BlocDistanceSales.Between(data, rules, new DateTime(ctx.Date.Year - 1, 1, 1), new DateTime(ctx.Date.Year - 1, 12, 31), member, currency, home)
            .Sum(s => s.Amount);
        return current > bloc.DistanceSalesThreshold || preceding > bloc.DistanceSalesThreshold;
    }

    private static string PlaceRule(SalesTaxRules? homeFile, bool isService) =>
        homeFile == null
            ? PlaceOfSupplyRule.Customer
            : isService ? homeFile.PlaceOfSupply.Services : homeFile.PlaceOfSupply.Goods;

    private SupplyPlace HomePlace() => BlocDistanceSales.HomePlace(data, rules);

    private SupplyPlace? PlaceOf(Address? address, SupplyPlace home) => BlocDistanceSales.PlaceOf(address, home, rules);

    private IEnumerable<TaxCodeRule> InRegionOrCountry(SalesTaxRules file, SupplyPlace place, Func<TaxCodeRule, bool> match) =>
        file.Codes.Where(c => match(c) && SameRegion(c.Region, place.Region) && Within(file, c, place))
            .Concat(file.Codes.Where(c => match(c) && c.Region == null && Within(file, c, place) && CountryWide(file, c, place.Region)));

    // A territory outside the main one, such as the Canary Islands, has its own tax, so the country's taxed codes never reach it.
    internal static bool CountryWide(SalesTaxRules file, TaxCodeRule code, string? region) =>
        code.Parts.Count == 0 || !InOtherTerritory(file, region);

    /// <summary>Whether the region is in one of the file's territories apart from the main one, and those territories charge a tax of their own.</summary>
    internal static bool InOtherTerritory(SalesTaxRules file, string? region) =>
        file.PlaceOfSupply.TerritoriesTaxedApart && file.PlaceOfSupply.Territories is { Count: > 0 } territories && Territory(territories, region) != -1;

    // The business's own region exists only in its own country, so every place in another country is another region.
    private bool Within(SalesTaxRules file, TaxCodeRule code, SupplyPlace place)
    {
        if (code.Within == null)
        {
            return true;
        }

        SupplyPlace home = HomePlace();
        bool homeRegion = SameCountry(home.Country, file.Country)
                          && string.Equals(RegionCodes.Normalize(file.Country, place.Region) ?? string.Empty,
                              RegionCodes.Normalize(file.Country, home.Region) ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return code.Within switch
        {
            TaxCodeRule.HomeRegion => homeRegion,
            TaxCodeRule.OtherRegion => !homeRegion,
            _ => false
        };
    }

    private static bool OtherTerritory(SalesTaxRules file, string? from, string? to) =>
        file.PlaceOfSupply.Territories is { Count: > 0 } territories && Territory(territories, from) != Territory(territories, to);

    // A region named in no group is in the main territory, numbered -1.
    private static int Territory(List<List<string>> territories, string? region) =>
        string.IsNullOrWhiteSpace(region)
            ? -1
            : territories.FindIndex(g => g.Any(name => string.Equals(name.Trim(), region.Trim(), StringComparison.OrdinalIgnoreCase)));

    private static string CodeId(SalesTaxRules file, TaxCodeRule code) => CodeId(file, code.Id);

    private static string CodeId(SalesTaxRules file, string id) => $"{file.Country}:{id}";

    internal static bool SamePlace(SupplyPlace? saved, SupplyPlace place) =>
        saved != null && SameCountry(saved.Country, place.Country)
                      && string.Equals(RegionCodes.Normalize(saved.Country, saved.Region), place.Region, StringComparison.OrdinalIgnoreCase);

    private static bool SameCountry(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool SameRegion(string? a, string? b) =>
        a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The template account a category files under: itself, or the nearest parent head office's template gave an account number.</summary>
    private static Category? FranchiseAccountCategory(CompanyData company, string categoryId)
    {
        var category = company.GetCategory(categoryId);
        while (category is { FranchiseAccount: null, ParentId: { } parent })
            category = company.GetCategory(parent);
        return category?.FranchiseAccount == null ? null : category;
    }
}
