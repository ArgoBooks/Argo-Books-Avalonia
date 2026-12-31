using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Core.EInvoicing.Transport;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.EInvoicing.Routes
{
    public static partial class EInvoiceModules
    {
        static partial void RegisterGermany(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers)
        {
            modules.Add(new GermanyModule());
            readers.Add(new ZugferdReader());
        }
    }
}

namespace ArgoBooks.Core.EInvoicing.German
{
    /// <summary>
    /// Germany: XRechnung 3.0 in UBL or CII and ZUGFeRD in the EN 16931 profile, made as files the business saves and sends
    /// itself (§ 14 UStG, BMF letters of 15 October 2024 and 15 October 2026), and supplier invoices read from a mailbox.
    /// </summary>
    /// <param name="connector">Opens mail connections; tests hand in a fake server.</param>
    public sealed class GermanyModule(EInvoiceMailboxConnector? connector = null) : IEInvoiceCountryModule, IEInvoiceCoreProfile, IEInvoiceAfterIssue
    {
        /// <summary>Says whether the plan unlocks the watched mailbox; the app sets it, and with nothing set the mailbox stays off.</summary>
        public static Func<bool>? MailboxUnlocked { get; set; }

        /// <summary>Raised when an invoice's e-invoice file has been made and saved, so the app can show it.</summary>
        public static event Action<CompanyData, Invoice, EInvoiceRecord>? FileMade;

        // The texts are constants because the details window translates them when it shows them.
        public const string SellerTaxIdText = "Your Steuernummer or USt-IdNr is missing, and German invoices have to show one.";
        public const string SellerTaxIdStep = "Add your VAT registration with its number in Sales tax settings, or your Steuernummer under e-invoicing.";

        public EInvoiceCountry Country => EInvoiceCountry.Germany;

        public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => ProfileFor(GermanFormats.For(data, document));

        /// <summary>The rule set a format is checked against: XRechnung's CIUS, EN 16931 for ZUGFeRD, none for a plain PDF.</summary>
        public static EInvoiceProfile? ProfileFor(GermanEInvoiceFormat format) => format switch
        {
            GermanEInvoiceFormat.XRechnungUbl or GermanEInvoiceFormat.XRechnungCii => EInvoiceProfile.XRechnung,
            GermanEInvoiceFormat.Zugferd => EInvoiceProfile.ZugferdEn16931,
            _ => null
        };

        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => GermanFormats.ToRecord(GermanFormats.For(data, document));

        public void Prepare(CompanyData data, EInvoiceDocument document)
        {
            // § 14 Abs. 4 Nr. 6 UStG asks for the date of supply; an invoice without one was supplied when it was issued, a correction when its invoice was.
            if (document.Delivery?.Date == null && document.InvoicePeriod == null)
            {
                document.Delivery ??= new EInvoiceDelivery();
                document.Delivery.Date = document.IsCorrection && document.PrecedingInvoices.FirstOrDefault()?.IssueDate is { } original
                    ? original
                    : document.IssueDate;
            }

            if (GermanFormats.IsXRechnung(GermanFormats.For(data, document)) && string.IsNullOrWhiteSpace(document.BuyerReference))
                document.BuyerReference = document.Country.Germany?.CustomerId;
        }

        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
        {
            // XRechnung's BR-DE-16 asks the same, so the problem is listed once.
            if (GermanFormats.For(data, document) != GermanEInvoiceFormat.Zugferd
                || !string.IsNullOrWhiteSpace(document.Seller.VatId) || !string.IsNullOrWhiteSpace(document.Seller.TaxRegistrationId))
                return [];
            return
            [
                new EInvoiceProblem
                {
                    Source = EInvoiceProblemSource.Check, Code = "ARGO-DE-TAX-ID", Meaning = SellerTaxIdText, WhatToDo = [SellerTaxIdStep],
                    Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = "SalesTaxRegistrations" }
                }
            ];
        }

        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record) =>
            GermanFormats.For(data, document) switch
            {
                GermanEInvoiceFormat.XRechnungUbl => new EInvoiceFile
                {
                    Content = UblWriter.Write(document, EInvoiceProfile.XRechnung),
                    FileName = GermanFiles.FileName(document, ".xml"),
                    Format = EInvoiceFormat.XRechnungUbl,
                    MediaType = "application/xml"
                },
                GermanEInvoiceFormat.XRechnungCii => new EInvoiceFile
                {
                    Content = CiiWriter.Write(document, EInvoiceProfile.XRechnung),
                    FileName = GermanFiles.FileName(document, ".xml"),
                    Format = EInvoiceFormat.XRechnungCii,
                    MediaType = "application/xml"
                },
                GermanEInvoiceFormat.Zugferd => new EInvoiceFile
                {
                    Content = ZugferdPdf.Create(document, CiiWriter.Write(document, EInvoiceProfile.ZugferdEn16931), LookFor(data, document)),
                    FileName = GermanFiles.FileName(document, ".pdf"),
                    Format = EInvoiceFormat.Zugferd,
                    MediaType = "application/pdf"
                },
                _ => throw new InvalidOperationException("A PDF-only invoice has no e-invoice file.")
            };

        public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
            context.Settings is GermanyEInvoiceSettings { WatchMailbox: true } && MailboxUnlocked?.Invoke() == true
                ? new GermanMailboxRoute(context, connector)
                : null;

        public void Issued(CompanyData data, Invoice invoice, CorrectionNote? note, EInvoiceRecord record)
        {
            if (record.Status != EInvoiceStatus.Accepted || record.File == null)
                return;
            var saved = GermanFiles.Save(data, record);
            record.Log(EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime, saved ? GermanFiles.SavedText : GermanFiles.NotSavedText,
                saved ? EInvoiceHistoryState.Done : EInvoiceHistoryState.Failed);
            if (note == null)
                FileMade?.Invoke(data, invoice, record);
        }

        /// <summary>The invoice template and logo the readable PDF is drawn with: the invoice's own, else the company's default.</summary>
        public static GermanInvoicePdf.Look LookFor(CompanyData data, EInvoiceDocument document)
        {
            var germany = document.Country.Germany;
            var template = (germany?.TemplateId is { } id ? data.InvoiceTemplates.FirstOrDefault(t => t.Id == id) : null)
                           ?? InvoiceTemplateFactory.TemplateOf(new Invoice(), data);
            return new GermanInvoicePdf.Look(template, LogoHistory.LogoFor(germany?.LogoId, data.Settings, template));
        }
    }
}
