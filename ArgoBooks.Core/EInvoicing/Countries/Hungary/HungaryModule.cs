using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Routes
{
    public static partial class EInvoiceModules
    {
        static partial void RegisterHungary(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers)
        {
            modules.Add(new HungaryModule());
            readers.Add(new NavInvoiceDataReader());
        }
    }
}

namespace ArgoBooks.Core.EInvoicing.Nav
{
    /// <summary>Hungary: every invoice is reported to NAV's Online Számla as invoiceData 3.0, and changes go as MODIFY or STORNO.</summary>
    public sealed partial class HungaryModule : IEInvoiceCountryModule, IEInvoiceCoreProfile
    {
        public EInvoiceCountry Country => EInvoiceCountry.Hungary;

        // NAV checks its own schema and rules, not EN 16931's, so Argo runs only NAV's here.
        public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.NavInvoiceData;

        public void Prepare(CompanyData data, EInvoiceDocument document)
        {
            var hu = document.Country.Hungary ??= new EInvoiceHungaryData();
            hu.CustomerVatStatus = VatStatus(document);
            if (document.PrecedingInvoices.Count == 0)
            {
                hu.Operation = "CREATE";
                hu.ModificationIndex = null;
                return;
            }

            var originalNumber = document.PrecedingInvoices[0].Number;
            var original = data.Invoices.FirstOrDefault(i => EInvoiceBuilder.CleanNumber(i.InvoiceNumber) == originalNumber);
            if (original == null)
            {
                hu.Operation = hu.Operation == "CREATE" ? "MODIFY" : hu.Operation;
                hu.ModifyWithoutMaster = true;
                hu.ModificationIndex ??= 1;
                return;
            }

            var note = CorrectionNotes.For(data, original.Id).FirstOrDefault(n => EInvoiceBuilder.CleanNumber(n.Number) == document.Number);
            var kind = note?.Correction ?? (note?.Kind == DocumentKind.DebitNote ? CorrectionKind.ChargeMore : CorrectionKind.CreditPart);
            hu.Operation = CorrectionDocuments.For(EInvoiceCountry.Hungary, kind).CountryType;
            hu.ModifyWithoutMaster = original.EInvoice is not { Country: EInvoiceCountry.Hungary, File: not null }
                                     || original.EInvoice.Status is EInvoiceStatus.NotNeeded;
            hu.ModificationIndex = note?.EInvoice?.Ids.NavModificationIndex ?? NextIndex(data, original, note);
            hu.LineNumberBase = LineNumberBase(data, original, note, hu.ModificationIndex.Value);
            if (note?.After != null)
                UseDifference(data, original, note, document);
        }

        /// <summary>NAV wants a change's numbers as the signed difference it makes against the invoice as it stood, so the lines are rebuilt as after minus before.</summary>
        private static void UseDifference(CompanyData data, Invoice original, CorrectionNote note, EInvoiceDocument document)
        {
            var difference = EInvoiceBuilder.FromCorrection(data, original, note.After!, EInvoiceTypeCodes.DebitNote, note.Number, note.Date, note.ReasonText, null,
                linesBefore: note.Before);
            document.Lines = difference.Lines;
            document.AllowancesCharges = difference.AllowancesCharges;
            document.VatBreakdown = difference.VatBreakdown;
            document.Totals = difference.Totals;
            document.TaxCurrency = difference.TaxCurrency;
            document.TaxCurrencyRate = difference.TaxCurrencyRate;
        }

        private static int NextIndex(CompanyData data, Invoice original, CorrectionNote? note)
        {
            var others = CorrectionNotes.For(data, original.Id).Where(n => n.Id != note?.Id && n.EInvoice is { Country: EInvoiceCountry.Hungary }).ToList();
            return Math.Max(others.Count, others.Max(n => n.EInvoice!.Ids.NavModificationIndex) ?? 0) + 1;
        }

        /// <summary>The line numbers the original's report and its earlier modifications already used.</summary>
        private static int LineNumberBase(CompanyData data, Invoice original, CorrectionNote? note, int index)
        {
            var used = original.EInvoice?.File is { } file ? ReportedLines(file) : NavInvoiceDataWriter.LineCount(EInvoiceBuilder.FromInvoice(data, original));
            foreach (var earlier in CorrectionNotes.For(data, original.Id))
            {
                if (earlier.Id != note?.Id && earlier.EInvoice is { Country: EInvoiceCountry.Hungary, File: { } earlierFile } record
                                           && record.Ids.NavModificationIndex < index)
                    used += ReportedLines(earlierFile);
            }
            return used;
        }

        private static int ReportedLines(byte[] file)
        {
            try
            {
                return Syntax.EInvoiceXml.Load(file).Descendants(NavXml.DataNs + "line").Count();
            }
            catch (System.Xml.XmlException)
            {
                return 0;
            }
        }

        /// <summary>DOMESTIC for a Hungarian business, PRIVATE_PERSON for a consumer, OTHER for a business abroad.</summary>
        public static string VatStatus(EInvoiceDocument document)
        {
            if (document.Buyer.IsConsumer)
                return "PRIVATE_PERSON";
            var country = document.Buyer.Address.CountryCode?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(country))
                country = document.Buyer.VatId is { Length: >= 2 } vat && char.IsAsciiLetter(vat[0]) ? vat[..2].ToUpperInvariant() : "HU";
            return country == "HU" ? "DOMESTIC" : "OTHER";
        }

        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document) => HungaryChecks.Run(data, document);

        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
        {
            if (document.Country.Hungary?.ModificationIndex is { } index && document.PrecedingInvoices.Count > 0)
                record.Ids.NavModificationIndex = index;
            return new EInvoiceFile
            {
                Content = NavInvoiceDataWriter.Write(data, document),
                FileName = FileName(document.Number),
                Format = EInvoiceFormat.NavInvoiceData
            };
        }

        public static string FileName(string number)
        {
            var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
            return $"NAV_{safe}.xml";
        }

        public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => new NavRoute(context);

        /// <summary>The technical user from the settings and the credential store, with the 8-digit taxpayer ID of the business.</summary>
        public static NavCredentials Credentials(CompanyData data, EInvoiceCountrySettings settings, EInvoiceCredentials secrets)
        {
            var taxNumber = NavTaxNumber.Parse(data.Settings.Company.EInvoicing?.NationalTaxId)
                            ?? NavTaxNumber.Parse(SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.IsHome && !r.IsOss)?.Number);
            return new NavCredentials((settings as HungaryEInvoiceSettings)?.Login?.Trim() ?? string.Empty, secrets.NavPassword ?? string.Empty,
                secrets.NavSigningKey?.Trim() ?? string.Empty, secrets.NavExchangeKey?.Trim() ?? string.Empty, taxNumber?.TaxpayerId ?? string.Empty);
        }

        /// <summary>The line numbers in a report, so a test or the details window can read what was sent.</summary>
        internal static IEnumerable<int> LineReferences(byte[] file) =>
            Syntax.EInvoiceXml.Load(file).Descendants(NavXml.DataNs + "lineNumberReference").Select(e => int.Parse(e.Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>NAV's own rules that Argo can check before sending, from the interface specification's validation list.</summary>
    public static class HungaryChecks
    {
        // Each text is a constant because the details window translates it when it shows it.
        public const string SellerNumberMeaning = "NAV needs your business's full Hungarian tax number.";
        public const string SellerNumberStep = "Open Settings, then Company, and enter the tax number (adószám) in the form 12345678-1-12.";
        public const string SellerAddressMeaning = "NAV needs your business's address with its town and street.";
        public const string SellerAddressStep = "Open Settings, then Company, and fill in the address.";
        public const string BuyerNumberMeaning = "NAV needs a Hungarian business customer's tax number.";
        public const string BuyerNumberStep = "Open the customer and enter its tax number (adószám), or mark it as a private person.";
        public const string ReverseChargeMeaning = "Domestic reverse charge needs a Hungarian business customer with its full tax number.";
        public const string ReverseChargeStep = "Check the customer's tax number, or choose another tax code for the line.";
        public const string EuServiceMeaning = "This tax code is only for a customer outside Hungary.";
        public const string EuServiceStep = "Check the customer's country, or choose another tax code for the line.";
        public const string RateMeaning = "NAV needs the exchange rate to forints for an invoice in another currency.";
        public const string RateStep = "Check the exchange rate source in Settings, then try again when the rate for the invoice date is available.";
        public const string NumberUsedMeaning = "Another invoice already has this number, and NAV takes each number once.";
        public const string NumberUsedStep = "Give this invoice the next number in the series.";
        public const string NumberLengthMeaning = "NAV takes invoice numbers of up to 50 characters.";
        public const string NumberLengthStep = "Shorten the invoice series' prefix in Settings.";

        public static IReadOnlyList<EInvoiceProblem> Run(CompanyData data, EInvoiceDocument d)
        {
            var problems = new List<EInvoiceProblem>(d.BuildProblems);
            var hu = d.Country.Hungary ?? new EInvoiceHungaryData();

            if (NavTaxNumber.Parse(d.Seller.TaxRegistrationId) is not { IsFull: true })
                problems.Add(Problem("HU-SELLER-TAX-NUMBER", SellerNumberMeaning, SellerNumberStep, EInvoiceFieldTarget.Company, "NationalTaxId"));
            if (string.IsNullOrWhiteSpace(d.Seller.Address.City) || string.IsNullOrWhiteSpace(d.Seller.Address.Line1))
                problems.Add(Problem("HU-SELLER-ADDRESS", SellerAddressMeaning, SellerAddressStep, EInvoiceFieldTarget.Company, "Address"));

            var buyerNumber = NavTaxNumber.Parse(d.Buyer.TaxRegistrationId) ?? NavTaxNumber.Parse(d.Buyer.VatId);
            if (hu.CustomerVatStatus == "DOMESTIC" && buyerNumber == null)
                problems.Add(Problem("HU-BUYER-TAX-NUMBER", BuyerNumberMeaning, BuyerNumberStep, EInvoiceFieldTarget.Customer, "TaxNumber"));

            var rates = d.Lines.Select(l => NavVatRate.For(data, d.IssueDate, l.TaxCodeId, l.VatCategory, l.VatRate, null, hu.CustomerVatStatus == "DOMESTIC")).ToList();
            if (rates.Any(r => r.Kind == NavVatRate.DomesticReverseCharge) && (hu.CustomerVatStatus != "DOMESTIC" || buyerNumber is not { IsFull: true }))
                problems.Add(Problem("HU-REVERSE-CHARGE", ReverseChargeMeaning, ReverseChargeStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            if (rates.Any(r => r.Case is "EUFAD37" or "EUFADE") && hu.CustomerVatStatus != "OTHER")
                problems.Add(Problem("HU-EU-SERVICE", EuServiceMeaning, EuServiceStep, EInvoiceFieldTarget.Customer, "Country"));

            var foreign = !string.Equals(d.Currency, "HUF", StringComparison.OrdinalIgnoreCase);
            if (foreign && d.TaxCurrencyRate is not > 0 && d.Totals.TaxTotalInTaxCurrency == null
                && !d.BuildProblems.Any(p => p.Code == EInvoiceRules.RateMissing))
                problems.Add(Problem("HU-EXCHANGE-RATE", RateMeaning, RateStep, EInvoiceFieldTarget.Settings, "ExchangeRates"));

            if (d.Number.Length > 50)
                problems.Add(Problem("HU-NUMBER-LENGTH", NumberLengthMeaning, NumberLengthStep, EInvoiceFieldTarget.Invoice, "InvoiceNumber"));
            if (d.PrecedingInvoices.Count == 0 && data.Invoices.Count(i => EInvoiceBuilder.CleanNumber(i.InvoiceNumber) == d.Number) > 1)
                problems.Add(Problem("HU-NUMBER-UNIQUE", NumberUsedMeaning, NumberUsedStep, EInvoiceFieldTarget.Invoice, "InvoiceNumber"));

            return problems;
        }

        private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string field) => new()
        {
            Source = EInvoiceProblemSource.Check,
            Code = code,
            Meaning = meaning,
            WhatToDo = [step],
            Field = new EInvoiceFieldRef { Target = target, Name = field }
        };
    }
}
