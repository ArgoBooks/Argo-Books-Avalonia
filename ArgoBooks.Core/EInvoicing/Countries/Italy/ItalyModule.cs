using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Transport;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Routes
{
    public static partial class EInvoiceModules
    {
        static partial void RegisterItaly(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers)
        {
            modules.Add(new ItalyModule());
            readers.Add(new FatturaPaReader());
        }
    }
}

namespace ArgoBooks.Core.EInvoicing.Italian
{
    /// <summary>Italy: FatturaPA FPR12 files for SdI, saved to upload or sent from the business's own PEC mailbox.</summary>
    /// <param name="rules">The sales tax rules the Natura codes come from; the shared rules when null.</param>
    /// <param name="connector">Opens mail connections; tests hand in a fake server.</param>
    public sealed class ItalyModule(SalesTaxRulesService? rules = null, EInvoiceMailboxConnector? connector = null) : IEInvoiceCountryModule, IEInvoiceCoreProfile
    {
        public EInvoiceCountry Country => EInvoiceCountry.Italy;

        // SdI's own controls replace EN 16931's, whose rules for sales not subject to VAT refuse a forfettario's partita IVA.
        public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.FatturaPa;

        public void Prepare(CompanyData data, EInvoiceDocument document)
        {
            var italy = document.Country.Italy ??= new EInvoiceItalyData();
            if (italy.DocumentType is not ("TD17" or "TD18" or "TD19"))
            {
                italy.DocumentType = document.TypeCode switch
                {
                    EInvoiceTypeCodes.CreditNote => "TD04",
                    EInvoiceTypeCodes.DebitNote => "TD05",
                    _ => "TD01"
                };
                italy.RegimeFiscale = RegimeFor(data);
            }

            var date = document.IssueDate.ToDateTime(TimeOnly.MinValue);
            foreach (var line in document.Lines)
                line.VatCategoryName = NaturaFor(data, line.TaxCodeId, line.VatRate, line.VatCategory, ItalyStampDuty.IsStampLine(line.Name), date);
            foreach (var charge in document.AllowancesCharges)
                charge.VatCategoryName = NaturaFor(data, charge.TaxCodeId, charge.VatRate, charge.VatCategory ?? EInvoiceVatCategories.Standard, false, date);

            PrepareBuyer(document, italy);
            PrepareFund(document, italy);
            PrepareWithholding(document, italy);
            italy.StampDuty = ItalyStampDuty.IsDue(document) || document.Lines.Any(l => ItalyStampDuty.IsStampLine(l.Name))
                ? ItalyStampDuty.Amount
                : null;
        }

        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document) =>
            ItalyChecks.Run(document);

        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
        {
            var settings = Settings(data);
            settings.LastProgressive++;
            var italy = document.Country.Italy ??= new EInvoiceItalyData();
            italy.FileProgressive = ItalyFiles.Progressive(settings.LastProgressive);
            return new EInvoiceFile
            {
                Content = FatturaPaWriter.Write(document),
                FileName = ItalyFiles.FileName(document, italy.FileProgressive),
                Format = EInvoiceFormat.FatturaPa,
                MediaType = "application/xml"
            };
        }

        public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
            !EInvoicingRelease.ItalyPec || context.Settings.Route == EInvoiceRouteChoice.FileExport || context.Settings is not ItalyEInvoiceSettings
                ? null
                : new ItalyPecRoute(context, connector);

        internal static ItalyEInvoiceSettings Settings(CompanyData data) =>
            (ItalyEInvoiceSettings)(data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Italy);

        // A forfettario is RF19 even when the settings still hold the RF01 default, since the sales tax settings already say which regime applies.
        private static string RegimeFor(CompanyData data)
        {
            var chosen = data.Settings.EInvoicing?.Italy?.RegimeFiscale;
            if (!string.IsNullOrWhiteSpace(chosen) && chosen != "RF01")
                return chosen.Trim();
            var home = SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.IsHome && !r.IsOss);
            return home?.FilingMethodId == "forfettario" ? "RF19" : "RF01";
        }

        private string? NaturaFor(CompanyData data, string? taxCodeId, decimal? rate, string category, bool stamp, DateTime date)
        {
            if (stamp)
                return "N1";
            if (rate is > 0)
                return null;
            var natura = TaxCodeEInvoices.For(data, taxCodeId, date, rules)?.ItalyNatura;
            return string.IsNullOrWhiteSpace(natura) ? FallbackNatura(category) : natura.Trim();
        }

        /// <summary>The Natura a tax code without one most likely means, from its EN 16931 category.</summary>
        public static string FallbackNatura(string category) => category switch
        {
            EInvoiceVatCategories.Export => "N3.1",
            EInvoiceVatCategories.IntraCommunity => "N3.2",
            EInvoiceVatCategories.Exempt => "N4",
            EInvoiceVatCategories.ReverseCharge => "N6.9",
            EInvoiceVatCategories.Zero => "N3.6",
            _ => "N2.2"
        };

        private static void PrepareBuyer(EInvoiceDocument document, EInvoiceItalyData italy)
        {
            var buyer = document.Buyer;
            var country = string.IsNullOrWhiteSpace(buyer.Address.CountryCode) ? "IT" : buyer.Address.CountryCode.Trim().ToUpperInvariant();
            italy.BuyerCodiceFiscale ??= ItalyFiles.CodiceFiscale(buyer.TaxRegistrationId);

            // A private customer's tax number is their codice fiscale, which the builder took for a VAT number.
            if (buyer.IsConsumer && PersonalCode(buyer.VatId) is { } cf)
            {
                italy.BuyerCodiceFiscale ??= cf;
                buyer.VatId = null;
            }

            if (country != "IT")
                italy.CodiceDestinatario = "XXXXXXX";
            else if (string.IsNullOrWhiteSpace(italy.CodiceDestinatario))
                italy.CodiceDestinatario = "0000000";
            if (italy.CodiceDestinatario != "0000000")
                italy.PecDestinatario = null;
        }

        private static string? PersonalCode(string? vatId)
        {
            var raw = vatId?.Replace(" ", "").ToUpperInvariant();
            if (raw is { Length: 18 } && raw.StartsWith("IT", StringComparison.Ordinal))
                raw = raw[2..];
            return ItalyFiles.CodiceFiscale(raw) is { Length: 16 } cf ? cf : null;
        }

        private static void PrepareFund(EInvoiceDocument document, EInvoiceItalyData italy)
        {
            if (italy.PensionFund is not { } fund)
                return;

            var lines = document.Lines.Where(l => !ItalyStampDuty.IsStampLine(l.Name)).ToList();
            if (fund.Base == 0)
                fund.Base = EInvoiceCalculator.Round(lines.Sum(l => l.NetAmount)
                                                     + document.AllowancesCharges.Sum(a => a.IsCharge ? a.Amount : -a.Amount));
            if (fund.Rate != 0)
                fund.Amount = EInvoiceCalculator.Round(fund.Base * fund.Rate / 100m);
            if (fund.VatRate == 0 && string.IsNullOrWhiteSpace(fund.Natura) && lines.FirstOrDefault() is { } first)
            {
                fund.VatRate = first.VatRate ?? 0m;
                fund.Natura = fund.VatRate == 0 ? first.VatCategoryName : null;
            }
            if (fund.VatRate != 0)
                fund.Natura = null;
        }

        private static void PrepareWithholding(EInvoiceDocument document, EInvoiceItalyData italy)
        {
            if (italy.Withholding is not { Rate: not 0 } withholding)
                return;

            var rows = FatturaPaAmounts.Rows(document).Where(r => r.Withheld).Sum(r => r.Total);
            var fund = italy.PensionFund is { Type: "TC22" } inps ? inps.Amount : 0m;
            withholding.Amount = EInvoiceCalculator.Round((rows + fund) * withholding.Rate / 100m);
        }
    }
}
