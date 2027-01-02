using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Romanian;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Routes
{
    public static partial class EInvoiceModules
    {
        static partial void RegisterRomania(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers)
        {
            modules.Add(new RomaniaModule());
            readers.Add(new AnafZipReader());
        }
    }
}

namespace ArgoBooks.Core.EInvoicing.Romanian
{
    /// <summary>
    /// Romania: CIUS-RO UBL files for RO e-Factura, checked by ANAF's validator, then either saved for the owner to upload
    /// in SPV or sent from Argo with the business's qualified certificate.
    /// </summary>
    /// <param name="certificates">Where the qualified certificate is found, which a test replaces so it never reads the computer's own store.</param>
    /// <param name="certificateClient">How a client that presents the certificate is made, which a test replaces with one over its stand-in for ANAF.</param>
    public sealed class RomaniaModule(IAnafCertificateStore? certificates = null, AnafCertificateClient? certificateClient = null)
        : IEInvoiceCountryModule, IEInvoiceCustomerLookup, IEInvoiceValidatesFiles
    {
        private readonly IAnafCertificateStore _certificates = certificates ?? AnafCertificates.System;
        private readonly AnafCertificateClient _certificateClient = certificateClient ?? AnafCertificates.ClientFor;

        public EInvoiceCountry Country => EInvoiceCountry.Romania;

        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.UblCiusRo;

        public bool ValidatesFiles(CompanyData data) => true;

        public void Prepare(CompanyData data, EInvoiceDocument document) => RomanianParties.Prepare(data, document);

        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document) => RomaniaChecks.Run(data, document);

        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record) => new()
        {
            Content = UblWriter.Write(document, EInvoiceProfile.CiusRo),
            FileName = FileName(document.Number),
            Format = EInvoiceFormat.UblCiusRo
        };

        public static string FileName(string number)
        {
            var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
            return $"{safe}.xml";
        }

        /// <summary>The live route when sending with the certificate is on and this computer can present it; the validator and SPV upload otherwise.</summary>
        public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
            SendsWithCertificate(context.Settings) && _certificates.IsSupported
                ? new AnafRoute(context, _certificates, _certificateClient)
                : new AnafFileRoute(context);

        public static bool SendsWithCertificate(EInvoiceCountrySettings settings) =>
            EInvoicingRelease.RomaniaCertificate && settings.Route == EInvoiceRouteChoice.Live;

        public Task<EInvoiceCustomerFound?> LookUpCustomerAsync(EInvoiceRouteContext context, string taxNumber, CancellationToken cancellationToken) =>
            AnafLookup.LookUpAsync(context, taxNumber, cancellationToken);
    }
}
