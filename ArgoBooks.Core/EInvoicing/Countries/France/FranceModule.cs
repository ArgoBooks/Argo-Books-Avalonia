using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.EInvoicing.Routes
{
    public static partial class EInvoiceModules
    {
        static partial void RegisterFrance(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new FranceModule());
    }
}

namespace ArgoBooks.Core.EInvoicing.French
{
    /// <summary>
    /// France (CGI art. 289 bis): an invoice to a French business is Factur-X EN 16931 with the French mentions, sent through the
    /// business's own registered platform; a sale to a household or a foreign customer gets the PDF and goes into e-reporting.
    /// </summary>
    public sealed class FranceModule : IEInvoiceCountryModule, IEInvoiceCoreProfile
    {
        public const string FranchiseReasonCode = "VATEX-FR-FRANCHISE";

        // The texts are constants because the details window translates them when it shows them.
        public const string SellerSirenText = "Your SIREN is missing or isn't 9 valid digits, and every French e-invoice carries it.";
        public const string SellerSirenStep = "In Settings, E-invoicing, enter your SIREN, the 9 digits on your Kbis or INSEE notice.";
        public const string BuyerSirenText = "The customer's SIREN is missing, so the platform can't find where to send the invoice.";
        public const string BuyerSirenStep = "Open the customer and look them up in the national directory, or enter their SIREN.";
        public const string BuyerNotReceivingText = "The national directory has no live address for this customer yet.";
        public const string BuyerNotReceivingStep = "Check the SIREN with the customer. Every French business has had to receive e-invoices since 1 September 2026.";
        public const string DeliveryText = "The delivery address needs a street, a postcode and a town.";
        public const string DeliveryStep = "Complete the delivery address on the invoice, or clear it when the work was done at the customer's own address.";
        public const string PlatformText = "Argo isn't connected to your platform yet.";
        public const string PlatformStep = "In Settings, E-invoicing, enter the client ID and secret of your platform's API application and press Test connection.";

        public EInvoiceCountry Country => EInvoiceCountry.France;

        public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => EInvoiceProfile.ZugferdEn16931;

        /// <summary>Whether the invoice travels between platforms: a sale to a business established in France. Others are e-reported.</summary>
        public static bool NeedsEInvoice(EInvoiceDocument document) => !document.Buyer.IsConsumer && BuyerCountry(document) == "FR";

        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => NeedsEInvoice(document) ? EInvoiceFormat.FacturX : EInvoiceFormat.PdfOnly;

        public void Prepare(CompanyData data, EInvoiceDocument document)
        {
            var france = document.Country.France ??= new EInvoiceFranceData();
            var settings = Settings(data);

            if (Siren(document.Seller) is { } seller)
            {
                document.Seller.LegalRegistrationId = new EInvoiceId(seller, FrenchIds.SirenScheme);
                document.Seller.ElectronicAddress = new EInvoiceId(
                    Address(settings?.ReceivingAddress) ?? seller, FrenchIds.DirectoryScheme);
                AddSiret(document.Seller, france.SellerSiret, seller);
            }

            if (!document.Buyer.IsConsumer && Siren(document.Buyer) is { } buyer && BuyerCountry(document) == "FR")
            {
                document.Buyer.LegalRegistrationId = new EInvoiceId(buyer, FrenchIds.SirenScheme);
                document.Buyer.ElectronicAddress = new EInvoiceId(Address(france.BuyerDirectoryAddress) ?? buyer, FrenchIds.DirectoryScheme);
                AddSiret(document.Buyer, france.BuyerSiret, buyer);
            }

            france.Category ??= CategoryOf(document);
            document.BusinessProcess = FrenchMentions.CategoryLetter(france.Category.Value) + "1";

            if (france.Delivery is { } delivery)
            {
                document.Delivery ??= new EInvoiceDelivery();
                document.Delivery.PartyName = delivery.Name;
                document.Delivery.Address = new EInvoiceAddress
                {
                    Line1 = delivery.Line1, PostCode = delivery.PostCode, City = delivery.City, CountryCode = delivery.CountryCode
                };
            }

            Franchise(document, settings);

            // VAT on services falls due when they're paid unless the business opted for the débits, which BT-8 states as paid to date.
            if (settings is { VatOnDebits: false, VatRegime: not FrenchVatRegime.Franchise } && france.Category != FrenchOperationCategory.Goods
                && document.TaxPointDate == null)
                document.TaxPointDateCode = "432";
        }

        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
        {
            var problems = new List<EInvoiceProblem>();
            if (Siren(document.Seller) == null)
                problems.Add(Problem("ARGO-FR-SIREN", SellerSirenText, SellerSirenStep, EInvoiceFieldTarget.Settings, "LegalRegistrationId"));
            if (!NeedsEInvoice(document))
                return problems;
            if (Siren(document.Buyer) == null)
                problems.Add(Problem("ARGO-FR-BUYER-SIREN", BuyerSirenText, BuyerSirenStep, EInvoiceFieldTarget.Customer, "LegalId"));
            else if (data.Customers.FirstOrDefault(c => c.Id == document.Country.France?.CustomerId)?.EInvoicing?.FranceDirectory is { IsActive: false })
                problems.Add(Problem("ARGO-FR-DIRECTORY", BuyerNotReceivingText, BuyerNotReceivingStep, EInvoiceFieldTarget.Customer, "FranceDirectory"));
            if (document.Country.France?.Delivery is { } delivery
                && (string.IsNullOrWhiteSpace(delivery.Line1) || string.IsNullOrWhiteSpace(delivery.PostCode) || string.IsNullOrWhiteSpace(delivery.City)))
                problems.Add(Problem("ARGO-FR-DELIVERY", DeliveryText, DeliveryStep, EInvoiceFieldTarget.Invoice, "FranceDelivery"));
            if (Settings(data) is not { ClientId.Length: > 0 } || string.IsNullOrWhiteSpace(data.Settings.EInvoicing?.Credentials.FrenchPlatformSecret))
                problems.Add(Problem("ARGO-FR-PLATFORM", PlatformText, PlatformStep, EInvoiceFieldTarget.Settings, "FrenchPlatformSecret"));
            return problems;
        }

        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
        {
            var xml = CiiWriter.Write(document, EInvoiceProfile.ZugferdEn16931);
            var readable = FrenchInvoicePdf.Render(document, LookFor(data, document), Settings(data), pdfA: true);
            if (NeedsEInvoice(document))
                (record.France ??= new FrenchInvoiceTrack()).RecipientAddress ??= RecipientAddress(document);
            return new EInvoiceFile
            {
                Content = ZugferdPdf.Attach(document, xml, readable),
                FileName = FileName(document),
                Format = EInvoiceFormat.FacturX,
                MediaType = "application/pdf"
            };
        }

        public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
            context.Settings is FranceEInvoiceSettings { Route: EInvoiceRouteChoice.Live } ? new FranceRoute(context) : null;

        /// <summary>The customer's directory address the invoice goes to, such as 0225:534072194, as BT-49 carries it.</summary>
        public static string? RecipientAddress(EInvoiceDocument document) =>
            document.Buyer.ElectronicAddress is { Value.Length: > 0 } address
                ? (address.Scheme is { Length: > 0 } scheme ? $"{scheme}:{address.Value}" : address.Value)
                : null;

        public static FranceEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.France;

        /// <summary>The category from the invoice's products: services when every line is a service, goods when none is, both otherwise.</summary>
        public static FrenchOperationCategory CategoryOf(EInvoiceDocument document)
        {
            var known = document.Lines.Where(l => l.IsService != null).Select(l => l.IsService!.Value).Distinct().ToList();
            return known switch
            {
                [true] => FrenchOperationCategory.Services,
                [false] => FrenchOperationCategory.Goods,
                [] => FrenchOperationCategory.Services,
                _ => FrenchOperationCategory.Both
            };
        }

        // The establishment's SIRET goes in BT-29 or BT-46 under scheme 0009, and only when it belongs to the party's SIREN.
        private static void AddSiret(EInvoiceParty party, string? siret, string siren)
        {
            var digits = FrenchIds.Digits(siret);
            if (FrenchIds.IsSiret(digits) && digits.StartsWith(siren, StringComparison.Ordinal) && party.Identifiers.All(i => i.Scheme != FrenchIds.SiretScheme))
                party.Identifiers.Add(new EInvoiceId(digits, FrenchIds.SiretScheme));
        }

        public static string BuyerCountry(EInvoiceDocument document) =>
            document.Buyer.Address.CountryCode is { Length: 2 } code ? code.ToUpperInvariant()
            : document.Buyer.VatId?.Trim() is { Length: >= 2 } vat ? vat[..2].ToUpperInvariant() : string.Empty;

        /// <summary>The party's SIREN: its legal registration, else the 9 digits inside a French VAT number.</summary>
        public static string? Siren(EInvoiceParty party)
        {
            if (FrenchIds.Digits(party.LegalRegistrationId?.Value) is { } legal && FrenchIds.IsSiren(legal))
                return legal;
            if (FrenchIds.IsSiret(party.LegalRegistrationId?.Value))
                return FrenchIds.Digits(party.LegalRegistrationId!.Value)[..9];
            return party.VatId?.Trim() is { Length: 13 } vat && vat.StartsWith("FR", StringComparison.OrdinalIgnoreCase) && FrenchIds.IsSiren(vat[4..])
                ? vat[4..]
                : null;
        }

        public static string FileName(EInvoiceDocument document) =>
            "Facture " + string.Concat(document.Number.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)) + ".pdf";

        public static GermanInvoicePdf.Look LookFor(CompanyData data, EInvoiceDocument document)
        {
            var france = document.Country.France;
            var template = (france?.TemplateId is { } id ? data.InvoiceTemplates.FirstOrDefault(t => t.Id == id) : null)
                           ?? InvoiceTemplateFactory.TemplateOf(new Invoice(), data);
            return new GermanInvoicePdf.Look(template, LogoHistory.LogoFor(france?.LogoId, data.Settings, template));
        }

        // Franchise en base is an exemption in the French data (VATEX-FR-FRANCHISE), where the tax code keeps it out of scope.
        private static void Franchise(EInvoiceDocument document, FranceEInvoiceSettings? settings)
        {
            var franchiseLines = document.Lines.Where(l => l.TaxCodeId == "FR:franchise").ToList();
            if (franchiseLines.Count == 0)
                return;
            var mention = string.IsNullOrWhiteSpace(settings?.FranchiseMention) ? FrenchMentions.Franchise : settings.FranchiseMention.Trim();
            foreach (var line in franchiseLines)
            {
                line.VatCategory = EInvoiceVatCategories.Exempt;
                line.VatRate = 0m;
            }
            foreach (var row in document.VatBreakdown.Where(b => b.TaxCodeId == "FR:franchise"))
            {
                row.Category = EInvoiceVatCategories.Exempt;
                row.Rate = 0m;
                row.ExemptionReasonCode = FranchiseReasonCode;
                row.ExemptionReason = mention;
            }
        }

        private static string? Address(string? directoryAddress) =>
            directoryAddress?.Trim() is { Length: > 0 } value ? (value.StartsWith(FrenchIds.DirectoryScheme + ":", StringComparison.Ordinal) ? value[5..] : value) : null;

        private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
        {
            Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
            Field = new EInvoiceFieldRef { Target = target, Name = name }
        };
    }
}
