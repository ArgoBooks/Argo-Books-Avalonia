using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Building;

/// <summary>What the builder reads besides the company and the invoice; tests hand in their own.</summary>
public sealed class EInvoiceBuildOptions
{
    public SalesTaxRulesService? Rules { get; init; }

    /// <summary>The rate from the invoice currency to the seller's VAT currency; null takes it from the rates the app already fetched.</summary>
    public Func<HomeCurrencyRate, decimal?>? TaxCurrencyRate { get; init; }
}

/// <summary>Builds the EN 16931 model of an invoice or corrective document from the invoice, the company and the customer.</summary>
public static class EInvoiceBuilder
{
    public static EInvoiceDocument FromInvoice(CompanyData data, Invoice invoice) => FromInvoice(data, invoice, new EInvoiceBuildOptions());

    public static EInvoiceDocument FromInvoice(CompanyData data, Invoice invoice, EInvoiceBuildOptions options)
    {
        var built = Build(data, invoice, options);
        EInvoiceCalculator.Complete(built.Document, built.PayableTarget, built.TaxCurrencyRate);
        return built.Document;
    }

    /// <summary>
    /// A corrective document for an invoice: a credit note (381) holds what is taken off, a debit note (383) what is added,
    /// and a corrected invoice (384) or new invoice (380) the whole invoice as it now stands. Each cites the original in BG-3.
    /// </summary>
    /// <param name="linesAfter">The invoice's lines as they should now be, in the original order; a missing line was removed and an extra one added.</param>
    /// <param name="precedingSystemId">The number the tax system gave the original, such as its KSeF number or MARK.</param>
    /// <param name="linesBefore">The lines as an earlier correction left them, when the difference is taken from those rather than the original.</param>
    public static EInvoiceDocument FromCorrection(CompanyData data, Invoice original, IReadOnlyList<LineItem> linesAfter, string typeCode,
        string number, DateTime issueDate, string? reason, string? precedingSystemId, EInvoiceBuildOptions? options = null,
        IReadOnlyList<LineItem>? linesBefore = null)
    {
        options ??= new EInvoiceBuildOptions();
        var before = Build(data, original, options, linesBefore);
        var after = Build(data, original, options, linesAfter);
        var (originalNumber, originalDate, originalDue) = (before.Document.Number, before.Document.IssueDate, before.Document.DueDate);

        var document = EInvoiceCodeLists.CreditNoteTypes.Contains(typeCode) || typeCode == EInvoiceTypeCodes.DebitNote
            ? Difference(before.Document, after.Document, credit: typeCode != EInvoiceTypeCodes.DebitNote)
            : after.Document;
        if (document == after.Document)
            for (var i = 0; i < document.Lines.Count && i < before.Document.Lines.Count; i++)
                document.Lines[i].Before = Clone(before.Document.Lines[i]);

        foreach (var (line, i) in document.Lines.Select((l, i) => (l, i)))
            line.Id = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        document.Number = CleanNumber(number);
        document.IssueDate = DateOnly.FromDateTime(issueDate);
        document.TypeCode = typeCode;
        document.CorrectionReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        document.Notes.RemoveAll(n => n.Text == original.Notes.Trim());
        document.PrecedingInvoices =
        [
            new EInvoicePrecedingInvoice
            {
                Number = originalNumber,
                IssueDate = originalDate,
                SystemId = string.IsNullOrWhiteSpace(precedingSystemId) ? null : precedingSystemId.Trim()
            }
        ];
        document.DueDate = typeCode == EInvoiceTypeCodes.CreditNote || originalDue is not { } due
            ? null
            : document.IssueDate.AddDays(Math.Max(0, due.DayNumber - originalDate.DayNumber));

        decimal? target = document == after.Document ? after.PayableTarget
            : before.PayableTarget is { } b && after.PayableTarget is { } a ? (typeCode == EInvoiceTypeCodes.DebitNote ? a - b : b - a) : null;
        EInvoiceCalculator.Complete(document, target, before.TaxCurrencyRate);
        return document;
    }

    private sealed record Built(EInvoiceDocument Document, decimal? PayableTarget, decimal? TaxCurrencyRate);

    /// <param name="linesInstead">A correction's lines, built in place of the invoice's own; without any amount left they cancel the discount, fee and shipping too.</param>
    private static Built Build(CompanyData data, Invoice invoice, EInvoiceBuildOptions options, IReadOnlyList<LineItem>? linesInstead = null)
    {
        var items = linesInstead ?? invoice.LineItems;
        var cancelled = linesInstead != null && items.All(l => l.Subtotal == 0);
        var rules = options.Rules ?? SalesTaxRulesService.Shared;
        var catalog = new TaxCodeCatalog(data, rules);
        var company = data.Settings.Company;
        var customer = data.Customers.FirstOrDefault(c => c.Id == invoice.CustomerId);
        var details = invoice.EInvoiceDetails;
        var taxPoint = InvoiceParticulars.TaxPoint(invoice);

        var document = new EInvoiceDocument
        {
            Number = CleanNumber(invoice.InvoiceNumber),
            IssueDate = DateOnly.FromDateTime(invoice.IssueDate),
            IssueTime = details?.IssueTime,
            TypeCode = string.IsNullOrWhiteSpace(details?.TypeCode) ? EInvoiceTypeCodes.Invoice : details.TypeCode.Trim(),
            Currency = string.IsNullOrWhiteSpace(invoice.OriginalCurrency) ? "USD" : invoice.OriginalCurrency.Trim().ToUpperInvariant(),
            DueDate = invoice.DueDate == default || invoice.DueDate.Date < invoice.IssueDate.Date ? null : DateOnly.FromDateTime(invoice.DueDate),
            BuyerReference = Trimmed(details?.BuyerReference) ?? Trimmed(customer?.EInvoicing?.BuyerReference),
            OrderReference = Trimmed(details?.OrderReference),
            ContractReference = Trimmed(details?.ContractReference),
            Seller = Seller(data, rules),
            Buyer = Buyer(data, customer, rules)
        };

        if (document.Seller.Address.CountryCode == "IT")
            document.Country.Italy = ItalyData(details, customer);
        if (document.Seller.Address.CountryCode == "RO")
            document.Country.Romania = new EInvoiceRomaniaData { BuyerTaxNumber = Trimmed(customer?.TaxNumber) };
        if (document.Seller.Address.CountryCode == "DE")
            document.Country.Germany = new EInvoiceGermanyData
            {
                Format = details?.GermanFormat ?? customer?.EInvoicing?.GermanFormat,
                IssuedFormat = invoice.EInvoice is { Country: EInvoicing.EInvoiceCountry.Germany, Status: not Records.EInvoiceStatus.Rejected } issued ? issued.Format : null,
                CustomerId = customer?.Id,
                TemplateId = string.IsNullOrEmpty(invoice.TemplateId) ? null : invoice.TemplateId,
                LogoId = invoice.LogoId
            };

        if (document.Seller.Address.CountryCode == "FR")
            document.Country.France = new EInvoiceFranceData
            {
                Category = details?.FranceCategory,
                Delivery = details?.FranceDelivery,
                SellerSiret = Trimmed(company.EInvoicing?.FranceSiret),
                BuyerSiret = Trimmed(customer?.EInvoicing?.FranceSiret),
                BuyerDirectoryAddress = customer?.EInvoicing?.FranceDirectory is { IsActive: true } entry ? Trimmed(entry.Identifier) : null,
                CustomerId = customer?.Id,
                TemplateId = string.IsNullOrEmpty(invoice.TemplateId) ? null : invoice.TemplateId,
                LogoId = invoice.LogoId
            };

        if (document.Seller.Address.CountryCode is "SA" or "AE")
            document.Country.Gulf = new EInvoiceGulfData
            {
                CustomerId = customer?.Id,
                SellerNameArabic = Trimmed(company.EInvoicing?.NameArabic),
                BuyerNameArabic = Trimmed(customer?.EInvoicing?.NameArabic),
                Seller = new EInvoiceNationalAddress
                {
                    BuildingNumber = Trimmed(company.EInvoicing?.BuildingNumber), AdditionalNumber = Trimmed(company.EInvoicing?.AdditionalNumber),
                    District = Trimmed(company.EInvoicing?.District)
                },
                Buyer = new EInvoiceNationalAddress
                {
                    BuildingNumber = Trimmed(customer?.EInvoicing?.BuildingNumber), AdditionalNumber = Trimmed(customer?.EInvoicing?.AdditionalNumber),
                    District = Trimmed(customer?.EInvoicing?.District)
                },
                BuyerIdScheme = Trimmed(customer?.EInvoicing?.SaudiIdScheme),
                BuyerRegistrationType = customer?.EInvoicing?.UaeRegistrationType,
                BuyerIssuingAuthority = Trimmed(customer?.EInvoicing?.UaeIssuingAuthority),
                BuyerEmirate = Trimmed(customer?.EInvoicing?.Emirate),
                TransactionFlags = Trimmed(details?.UaeTransactionFlags),
                ItemTypes = details?.UaeItemTypes
                            ?? items.Select(l => l.ProductId != null && data.GetProduct(l.ProductId) is { ItemType: not "Service" } ? "G" : "S").ToList()
            };

        // An empty type lets the Greek module pick the myDATA type from the customer and the lines.
        if (document.Seller.Address.CountryCode == "GR")
            document.Country.Greece = new EInvoiceGreeceData { InvoiceType = Trimmed(details?.GreeceInvoiceType) ?? string.Empty };

        if (document.Seller.Address.CountryCode == "HR")
            document.Country.Croatia = new EInvoiceCroatiaData
            {
                Premises = details?.CroatiaPremises ?? string.Empty, Device = details?.CroatiaDevice ?? string.Empty,
                OperatorOib = details?.CroatiaOperatorOib ?? string.Empty, PaymentMethod = details?.CroatiaPaymentMethod ?? "T"
            };

        if (customer == null)
            document.BuildProblems.Add(EInvoiceChecks.Problem(EInvoiceRules.CustomerMissing, null));
        if (invoice.TaxIsFixed && invoice.TaxRate != 0)
            document.BuildProblems.Add(EInvoiceChecks.Problem(EInvoiceRules.FlatTax, new Records.EInvoiceFieldRef { Target = Records.EInvoiceFieldTarget.Invoice, Name = nameof(Invoice.TaxRate) }));

        foreach (var note in Notes(data, invoice, rules))
            document.Notes.Add(new EInvoiceNote { Text = note });

        if (Preceding(data, details) is { } preceding)
            document.PrecedingInvoices.Add(preceding);

        if (invoice.SupplyDate is { } supplied)
            document.Delivery = new EInvoiceDelivery { Date = DateOnly.FromDateTime(supplied) };

        var payment = Payment(data, invoice, document);
        if (payment != null)
            document.PaymentInstructions.Add(payment);

        var sellerHasVat = !string.IsNullOrWhiteSpace(document.Seller.VatId);
        var taxes = items.Select(l => TaxOf(data, catalog, rules, l.TaxCodeId, taxPoint, invoice, sellerHasVat, document.Seller.Address.CountryCode)).ToList();
        var gross = invoice.PricesIncludeTax;

        for (var i = 0; i < items.Count; i++)
            document.Lines.Add(Line(data, items[i], taxes[i], i, gross, document.Seller.Address.CountryCode == "MX"));

        var amounts = cancelled ? (Discount: 0m, Fee: 0m, Shipping: 0m) : DocumentAmounts(invoice, items);
        AddDocumentAmounts(invoice, items, amounts, document, taxes, gross);
        AddReasons(document, taxes);

        if (document.Lines.Any(l => l.VatCategory == EInvoiceVatCategories.IntraCommunity))
        {
            document.Delivery ??= new EInvoiceDelivery();
            document.Delivery.Date ??= document.IssueDate;
            document.Delivery.Address ??= Copy(document.Buyer.Address);
        }

        decimal? rate = null;
        if (InvoiceParticulars.HomeCurrencyRateFor(invoice, data, rules) is { } need)
        {
            document.TaxCurrency = need.To;
            rate = options.TaxCurrencyRate != null ? options.TaxCurrencyRate(need) : InvoiceParticulars.ConversionRate(need)?.Rate;
            if (rate is not > 0)
                document.BuildProblems.Add(EInvoiceChecks.Problem(EInvoiceRules.RateMissing, null));
        }

        decimal? target = gross
            ? EInvoiceCalculator.Round(InvoiceMath.TaxableBase(InvoiceMath.Subtotal(items), amounts.Discount, amounts.Fee, amounts.Shipping))
            : null;
        return new Built(document, target, rate);
    }

    private static (decimal Discount, decimal Fee, decimal Shipping) DocumentAmounts(Invoice invoice, IReadOnlyList<LineItem> items)
    {
        var subtotal = InvoiceMath.Subtotal(items);
        return (InvoiceMath.Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent),
            InvoiceMath.CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent),
            Math.Max(0m, invoice.ShippingAmount));
    }

    /// <summary>The credit note or debit note between two states of an invoice: each line's change, and each document amount's.</summary>
    private static EInvoiceDocument Difference(EInvoiceDocument before, EInvoiceDocument after, bool credit)
    {
        EInvoiceCalculator.Complete(before);
        EInvoiceCalculator.Complete(after);
        var (from, to) = credit ? (before, after) : (after, before);

        var document = before;
        var lines = new List<EInvoiceLine>();
        var count = Math.Max(from.Lines.Count, to.Lines.Count);
        for (var i = 0; i < count; i++)
        {
            var was = i < from.Lines.Count ? from.Lines[i] : null;
            var now = i < to.Lines.Count ? to.Lines[i] : null;
            var original = i < before.Lines.Count ? before.Lines[i] : null;
            if (Changed(was, now) is { } change)
            {
                change.Before = original == null ? null : Clone(original);
                lines.Add(change);
            }
        }

        var charges = new List<EInvoiceAllowanceCharge>();
        foreach (var group in from.AllowancesCharges.Concat(to.AllowancesCharges)
                     .GroupBy(a => (a.IsCharge, a.Reason, a.VatCategory, a.VatRate)))
        {
            var amount = EInvoiceCalculator.Round(from.AllowancesCharges.Where(a => Same(a, group.Key)).Sum(a => a.Amount)
                                                  - to.AllowancesCharges.Where(a => Same(a, group.Key)).Sum(a => a.Amount));
            if (amount == 0)
                continue;
            var first = group.First();
            charges.Add(new EInvoiceAllowanceCharge
            {
                IsCharge = first.IsCharge, Amount = amount, VatCategory = first.VatCategory, VatRate = first.VatRate, Reason = first.Reason,
                ReasonCode = first.ReasonCode, VatCategoryName = first.VatCategoryName, TaxCodeId = first.TaxCodeId
            });
        }

        document.Lines = lines;
        document.AllowancesCharges = charges;
        document.VatBreakdown = before.VatBreakdown.Concat(after.VatBreakdown).ToList();
        document.Totals = new EInvoiceTotals();
        return document;

        static bool Same(EInvoiceAllowanceCharge a, (bool IsCharge, string? Reason, string? VatCategory, decimal? VatRate) key) =>
            a.IsCharge == key.IsCharge && a.Reason == key.Reason && a.VatCategory == key.VatCategory && a.VatRate == key.VatRate;
    }

    /// <summary>The line that takes <paramref name="now"/> to <paramref name="was"/>: the quantity that changed at the same price, or the whole amount when the price changed.</summary>
    private static EInvoiceLine? Changed(EInvoiceLine? was, EInvoiceLine? now)
    {
        var template = was ?? now;
        if (template == null)
            return null;

        var line = Clone(template);
        line.AllowancesCharges = [];
        var samePrice = was != null && now != null && was.NetPrice == now.NetPrice
                        && was.AllowancesCharges.Sum(a => a.IsCharge ? a.Amount : -a.Amount) == now.AllowancesCharges.Sum(a => a.IsCharge ? a.Amount : -a.Amount);
        if (samePrice || now == null || was == null)
        {
            var quantity = (was?.Quantity ?? 0m) - (now?.Quantity ?? 0m);
            if (quantity == 0)
                return null;
            line.Quantity = quantity;
            line.NetPrice = template.NetPrice;
            line.AllowancesCharges = now == null && was != null ? was.AllowancesCharges.Select(Clone).ToList()
                : was == null && now != null ? now.AllowancesCharges.Select(a => Negated(Clone(a))).ToList() : [];
            return line;
        }

        var amount = EInvoiceCalculator.Round(was.NetAmount - now.NetAmount);
        if (amount == 0)
            return null;
        line.Quantity = amount < 0 ? -1m : 1m;
        line.NetPrice = Math.Abs(amount);
        line.BaseQuantity = null;
        return line;

        static EInvoiceAllowanceCharge Negated(EInvoiceAllowanceCharge a)
        {
            a.Amount = -a.Amount;
            return a;
        }
    }

    private static EInvoiceParty Seller(CompanyData data, SalesTaxRulesService rules)
    {
        var company = data.Settings.Company;
        var identity = company.EInvoicing;
        var country = Countries.Find(company.Country)?.Code ?? string.Empty;
        var home = SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.IsHome && !r.IsOss && !string.IsNullOrWhiteSpace(r.Number));

        var party = new EInvoiceParty
        {
            Name = company.Name.Trim(),
            VatId = home?.Number == null ? null : VatId(home.Number, Countries.Find(home.Country)?.Code ?? country),
            TaxRegistrationId = Trimmed(identity?.NationalTaxId),
            LegalRegistrationId = Trimmed(identity?.LegalRegistrationId) is { } legal ? new EInvoiceId(legal) : null,
            Address = new EInvoiceAddress
            {
                Line1 = Trimmed(company.Address),
                City = Trimmed(company.City),
                PostCode = Trimmed(company.PostalCode),
                Subdivision = Trimmed(identity?.Subdivision) ?? Trimmed(company.ProvinceState),
                CountryCode = country
            },
            Contact = Contact(company.Name, company.Phone, company.Email)
        };

        if (Trimmed(identity?.ElectronicAddress) is { } address)
            party.ElectronicAddress = new EInvoiceId(address, Trimmed(identity!.ElectronicAddressScheme) ?? (address.Contains('@') ? "EM" : null));
        else if (Trimmed(company.Email) is { } email)
            party.ElectronicAddress = new EInvoiceId(email, "EM");

        return party;
    }

    private static EInvoiceParty Buyer(CompanyData data, Customer? customer, SalesTaxRulesService rules)
    {
        if (customer == null)
            return new EInvoiceParty();

        var details = customer.EInvoicing;
        var country = Countries.Find(InvoiceParticulars.CustomerCountry(data, customer))?.Code ?? string.Empty;
        var name = Trimmed(customer.CompanyName) ?? customer.Name.Trim();
        var party = new EInvoiceParty
        {
            Name = name,
            IsConsumer = Details.CustomerKind.IsConsumer(customer),
            VatId = string.IsNullOrWhiteSpace(customer.TaxNumber) ? null : VatId(customer.TaxNumber, country),
            TaxRegistrationId = Trimmed(details?.NationalTaxId),
            LegalRegistrationId = Trimmed(details?.LegalId) is { } legal ? new EInvoiceId(legal) : null,
            Address = new EInvoiceAddress
            {
                Line1 = Trimmed(customer.Address.Street),
                City = Trimmed(customer.Address.City),
                PostCode = Trimmed(customer.Address.ZipCode),
                Subdivision = Trimmed(details?.Subdivision) ?? Trimmed(customer.Address.State),
                CountryCode = country
            },
            Contact = Contact(Trimmed(customer.CompanyName) != null ? customer.Name : null, customer.Phone, customer.Email)
        };

        if (Trimmed(details?.ElectronicAddress) is { } address)
            party.ElectronicAddress = new EInvoiceId(address, Trimmed(details!.ElectronicAddressScheme) ?? (address.Contains('@') ? "EM" : null));
        else if (Trimmed(customer.Email) is { } email)
            party.ElectronicAddress = new EInvoiceId(email, "EM");

        return party;
    }

    private static EInvoiceContact? Contact(string? name, string? phone, string? email)
    {
        var contact = new EInvoiceContact { Name = Trimmed(name), Phone = Trimmed(phone), Email = Trimmed(email) };
        return contact.Name == null && contact.Phone == null && contact.Email == null ? null : contact;
    }

    private static IEnumerable<string> Notes(CompanyData data, Invoice invoice, SalesTaxRulesService rules)
    {
        if (Trimmed(invoice.Notes) is { } notes)
            yield return notes;
        foreach (var note in InvoiceParticulars.CashBasisNotes(data, rules).Distinct())
            yield return note;
    }

    private static EInvoicePrecedingInvoice? Preceding(CompanyData data, Details.InvoiceEInvoiceDetails? details)
    {
        if (string.IsNullOrWhiteSpace(details?.PrecedingInvoiceId) || data.Invoices.FirstOrDefault(i => i.Id == details.PrecedingInvoiceId) is not { } earlier)
            return null;

        var ids = earlier.EInvoice?.Ids;
        return new EInvoicePrecedingInvoice
        {
            Number = CleanNumber(earlier.InvoiceNumber),
            IssueDate = DateOnly.FromDateTime(earlier.IssueDate),
            SystemId = ids?.KsefNumber ?? ids?.Mark ?? ids?.SdiIdentifier ?? ids?.NavTransactionId ?? ids?.AnafUploadIndex ?? ids?.FinaElectronicId ?? ids?.B2BrouterId
        };
    }

    private static EInvoicePaymentInstruction? Payment(CompanyData data, Invoice invoice, EInvoiceDocument document)
    {
        var identity = data.Settings.Company.EInvoicing;
        var details = invoice.EInvoiceDetails;
        var iban = Trimmed(identity?.Iban)?.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        var code = Trimmed(details?.PaymentMeansCode) ?? (iban == null ? null : document.Currency == "EUR" ? "58" : "30");
        if (code == null)
            return null;

        var payment = new EInvoicePaymentInstruction
        {
            MeansCode = code,
            RemittanceInformation = Trimmed(details?.PaymentReference) ?? (iban == null ? null : document.Number)
        };
        if (iban != null && code is "30" or "58" or "31" or "42")
            payment.CreditTransfers.Add(new EInvoiceCreditTransfer
            {
                AccountId = iban,
                AccountName = Trimmed(data.Settings.Company.Name),
                ProviderId = Trimmed(identity?.Bic)?.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant()
            });
        return payment;
    }

    private static EInvoiceLine Line(CompanyData data, LineItem item, EInvoiceLineTax tax, int index, bool gross, bool mexican)
    {
        var divisor = gross ? 1m + tax.Percent / 100m : 1m;
        var price = Math.Max(0m, item.UnitPrice);
        var discount = Math.Clamp(item.Discount, 0m, Math.Max(0m, item.Quantity * price));
        var product = string.IsNullOrEmpty(item.ProductId) ? null : data.Products.FirstOrDefault(p => p.Id == item.ProductId);

        var line = new EInvoiceLine
        {
            Id = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Quantity = item.Quantity,
            UnitCode = mexican && Trimmed(item.UnitCode ?? product?.UnitCode) is { } satUnit && Mexican.SatCatalogs.IsUnitKey(satUnit)
                ? satUnit
                : UnitCodeFor(item.Unit, item.UnitCode ?? product?.UnitCode),
            NetPrice = Math.Round(price / divisor, 6, MidpointRounding.AwayFromZero),
            Name = item.Description.Trim(),
            SellerItemId = Trimmed(product?.Sku),
            Classifications =
            [
                .. Trimmed(product?.KpdCode) is { } kpd ? [new EInvoiceId(kpd, "CG")] : Array.Empty<EInvoiceId>(),
                .. Trimmed(product?.SatProductKey) is { } satKey ? [new EInvoiceId(satKey, Mexican.CfdiPayload.ProductKeyScheme)] : Array.Empty<EInvoiceId>()
            ],
            VatCategory = tax.Category,
            VatRate = tax.Rate,
            VatCategoryName = tax.CategoryName,
            TaxCodeId = item.TaxCodeId,
            IsService = product == null ? null : product.ItemType == "Service"
        };

        if (discount > 0)
            line.AllowancesCharges.Add(new EInvoiceAllowanceCharge
            {
                Amount = EInvoiceCalculator.Round(discount / divisor),
                Reason = "Discount",
                ReasonCode = "95"
            });
        line.NetAmount = EInvoiceCalculator.LineNet(line);
        return line;
    }

    /// <summary>The invoice's discount as allowances and its fee and shipping as charges, each split over the lines' VAT categories in proportion to their amounts.</summary>
    private static void AddDocumentAmounts(Invoice invoice, IReadOnlyList<LineItem> items, (decimal Discount, decimal Fee, decimal Shipping) amounts,
        EInvoiceDocument document, IReadOnlyList<EInvoiceLineTax> taxes, bool gross)
    {
        var (discount, fee, shipping) = amounts;
        if (discount == 0 && fee == 0 && shipping == 0)
            return;

        var groups = items.Select((item, i) => (Item: item, Tax: taxes[i]))
            .GroupBy(x => (x.Tax.Category, x.Tax.Rate))
            .Select(g => (Tax: g.First().Tax, Weight: g.Sum(x => x.Item.Subtotal)))
            .ToList();
        if (groups.Count == 0)
            return;

        var weights = groups.Select(g => g.Weight).ToList();
        void Add(decimal amount, bool isCharge, string reason, string? code)
        {
            if (amount <= 0)
                return;
            var shares = EInvoiceCalculator.Split(amount, weights);
            for (var i = 0; i < groups.Count; i++)
            {
                var tax = groups[i].Tax;
                var share = gross ? EInvoiceCalculator.Round(shares[i] / (1m + tax.Percent / 100m)) : shares[i];
                if (share == 0)
                    continue;
                document.AllowancesCharges.Add(new EInvoiceAllowanceCharge
                {
                    IsCharge = isCharge, Amount = share, Reason = reason, ReasonCode = code,
                    VatCategory = tax.Category, VatRate = tax.Rate, VatCategoryName = tax.CategoryName, TaxCodeId = tax.TaxCodeId
                });
            }
        }

        Add(discount, false, "Discount", "95");
        Add(fee, true, Trimmed(invoice.CustomFeeLabel) ?? "Fee", null);
        Add(shipping, true, "Shipping", "FC");
    }

    /// <summary>One exemption reason per VAT category and rate, since EN 16931 has one breakdown row for each; different reasons under one row are joined.</summary>
    private static void AddReasons(EInvoiceDocument document, IReadOnlyList<EInvoiceLineTax> taxes)
    {
        foreach (var group in taxes.Where(t => !EInvoiceLineTax.Taxed(t.Category) || t.ReasonCode != null).GroupBy(t => (t.Category, Rate: t.Rate ?? 0m)))
        {
            var reasons = group.Select(t => t.Reason).OfType<string>().Distinct().ToList();
            document.VatBreakdown.Add(new EInvoiceVatBreakdown
            {
                Category = group.Key.Category,
                Rate = group.Key.Rate,
                ExemptionReason = reasons.Count == 0 ? null : string.Join("; ", reasons),
                ExemptionReasonCode = group.Select(t => t.ReasonCode).OfType<string>().FirstOrDefault(),
                TaxCodeId = group.First().TaxCodeId,
                CategoryName = group.First().CategoryName
            });
        }

        foreach (var group in taxes.Where(t => EInvoiceLineTax.Taxed(t.Category) && t.CategoryName != null).GroupBy(t => (t.Category, Rate: t.Rate ?? 0m)))
        {
            document.VatBreakdown.Add(new EInvoiceVatBreakdown
            {
                Category = group.Key.Category, Rate = group.Key.Rate, TaxCodeId = group.First().TaxCodeId, CategoryName = group.First().CategoryName
            });
        }
    }

    private static EInvoiceLineTax TaxOf(CompanyData data, TaxCodeCatalog catalog, SalesTaxRulesService rules, string? codeId, DateTime taxPoint,
        Invoice invoice, bool sellerHasVat, string sellerCountry)
    {
        if (catalog.Resolve(codeId, taxPoint) is not { } code)
        {
            var percent = invoice.TaxIsFixed ? 0m : Math.Max(0m, invoice.TaxRate);
            var treatment = percent > 0 ? TaxTreatment.Standard : sellerHasVat ? TaxTreatment.ZeroRated : TaxTreatment.OutOfScope;
            var uncoded = new ResolvedTaxCode(codeId ?? string.Empty, string.Empty, treatment, sellerCountry, null,
                percent > 0 ? [new ResolvedPart(string.Empty, string.Empty, string.Empty, percent, 1m)] : [], null);
            return EInvoiceLineTax.From(uncoded, null, sellerCountry);
        }

        return EInvoiceLineTax.From(code, Codes.TaxCodeEInvoices.For(data, code.Id, taxPoint, rules), sellerCountry);
    }

    /// <summary>The UN/ECE Recommendation 20 code for a line's unit: a valid code saved with it, else the unit's own code, else C62 (one).</summary>
    internal static string UnitCodeFor(string? unit, string? unitCode) =>
        !string.IsNullOrWhiteSpace(unitCode) && Codes.UnitCodes.IsRec20(unitCode.Trim().ToUpperInvariant())
            ? unitCode.Trim().ToUpperInvariant()
            : Codes.UnitCodes.For(unit, null) ?? Codes.UnitCodes.For(unit?.Trim().ToUpperInvariant(), null) ?? Codes.UnitCodes.One;

    /// <summary>A VAT number with its country prefix, without the spaces and dots people type; Greece's prefix is EL.</summary>
    internal static string VatId(string number, string countryCode)
    {
        var clean = new string(number.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (clean.Length >= 2 && char.IsLetter(clean[0]) && char.IsLetter(clean[1]))
            return clean;
        var prefix = countryCode.ToUpperInvariant() == "GR" ? "EL" : countryCode.ToUpperInvariant();
        return prefix + clean;
    }

    /// <summary>The number as the invoice stores it, without the "#" the app shows in front of it.</summary>
    internal static string CleanNumber(string number) => number.Trim().TrimStart('#').Trim();

    // Copies, so the Italian module can work out the amounts without changing what is stored on the invoice.
    private static EInvoiceItalyData ItalyData(Details.InvoiceEInvoiceDetails? details, Customer? customer) => new()
    {
        CodiceDestinatario = Trimmed(customer?.EInvoicing?.CodiceDestinatario)?.ToUpperInvariant() ?? "0000000",
        PecDestinatario = Trimmed(customer?.EInvoicing?.Pec),
        BuyerCodiceFiscale = Trimmed(customer?.EInvoicing?.NationalTaxId)?.ToUpperInvariant(),
        HealthToPatient = details?.ItalyHealthToPatient == true,
        Withholding = details?.ItalyWithholding is { } w
            ? new EInvoiceItalyWithholding { Type = w.Type, Rate = w.Rate, Amount = w.Amount, PaymentReason = w.PaymentReason }
            : null,
        PensionFund = details?.ItalyPensionFund is { } p
            ? new EInvoiceItalyPensionFund { Type = p.Type, Rate = p.Rate, Amount = p.Amount, Base = p.Base, VatRate = p.VatRate, Natura = p.Natura }
            : null
    };

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static EInvoiceAddress Copy(EInvoiceAddress a) => new()
    {
        Line1 = a.Line1, Line2 = a.Line2, Line3 = a.Line3, City = a.City, PostCode = a.PostCode, Subdivision = a.Subdivision, CountryCode = a.CountryCode
    };

    private static EInvoiceLine Clone(EInvoiceLine line) => new()
    {
        Id = line.Id, Note = line.Note, ObjectId = line.ObjectId, Quantity = line.Quantity, UnitCode = line.UnitCode, NetAmount = line.NetAmount,
        OrderLineReference = line.OrderLineReference, AccountingCost = line.AccountingCost, Period = line.Period,
        AllowancesCharges = line.AllowancesCharges.Select(Clone).ToList(), NetPrice = line.NetPrice, PriceDiscount = line.PriceDiscount,
        GrossPrice = line.GrossPrice, BaseQuantity = line.BaseQuantity, BaseQuantityUnitCode = line.BaseQuantityUnitCode, VatCategory = line.VatCategory,
        VatRate = line.VatRate, VatCategoryName = line.VatCategoryName, Name = line.Name, Description = line.Description, SellerItemId = line.SellerItemId,
        BuyerItemId = line.BuyerItemId, StandardItemId = line.StandardItemId, Classifications = [.. line.Classifications], OriginCountry = line.OriginCountry,
        Attributes = [.. line.Attributes], TaxCodeId = line.TaxCodeId, IsService = line.IsService
    };

    private static EInvoiceAllowanceCharge Clone(EInvoiceAllowanceCharge a) => new()
    {
        IsCharge = a.IsCharge, Amount = a.Amount, BaseAmount = a.BaseAmount, Percent = a.Percent, VatCategory = a.VatCategory, VatRate = a.VatRate,
        Reason = a.Reason, ReasonCode = a.ReasonCode, VatCategoryName = a.VatCategoryName, TaxCodeId = a.TaxCodeId
    };
}
