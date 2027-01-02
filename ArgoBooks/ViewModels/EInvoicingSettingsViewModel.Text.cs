using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>The words on the tab: each country's introduction, status, first steps and where its secrets are kept.</summary>
public partial class EInvoicingSettingsViewModel
{
    /// <summary>The service Argo connects to, as the owner knows it.</summary>
    private string ServiceName => _country switch
    {
        EInvoiceCountry.Poland => "KSeF",
        EInvoiceCountry.Hungary => "NAV Online Számla",
        EInvoiceCountry.Italy => "SdI",
        EInvoiceCountry.Greece => "Invopop",
        EInvoiceCountry.Romania => "RO e-Factura",
        EInvoiceCountry.Croatia => "FINA",
        EInvoiceCountry.Slovakia => "B2Brouter",
        EInvoiceCountry.Mexico => "Facturapi",
        EInvoiceCountry.Colombia => "Dataico",
        EInvoiceCountry.France => FrenchPlatformName,
        EInvoiceCountry.Peru => "Nubefact",
        EInvoiceCountry.Chile => "SimpleAPI",
        EInvoiceCountry.Spain => "AEAT",
        EInvoiceCountry.Singapore => Draft<SingaporeEInvoiceSettings>()?.AccessPoint ?? "your access point",
        EInvoiceCountry.Brazil => "Sefin Nacional",
        EInvoiceCountry.Pakistan => "FBR",
        EInvoiceCountry.SaudiArabia => "ZATCA",
        EInvoiceCountry.UnitedArabEmirates => UaeProviderName,
        _ => SystemName
    };

    /// <summary>The access point's name, shown on Singapore's tab.</summary>
    public string ServiceNameText => ServiceName;

    /// <summary>One line on how the country's e-invoicing works.</summary>
    public string Intro => _country switch
    {
        EInvoiceCountry.Poland => "Every invoice you issue goes to KSeF, Poland's national e-invoicing system, the moment you issue it. KSeF gives it a number, and from then on it can only be changed with a corrective invoice.".Translate(),
        EInvoiceCountry.Hungary => "Hungary needs every invoice reported to NAV Online Számla as you issue it, consumers included. Argo reports each one by itself and shows NAV's answer on the invoice.".Translate(),
        EInvoiceCountry.Italy => HasRouteChoice
            ? "Italian invoices go to the Sistema di Interscambio (SdI), which checks each one and delivers it to your customer. Argo sends them from your own PEC mailbox, or saves the file for you to upload.".Translate()
            : "Italian invoices go to the Sistema di Interscambio (SdI), which checks each one and delivers it to your customer. Argo saves each invoice as the XML file SdI takes, for you to upload.".Translate(),
        EInvoiceCountry.Greece => "Greek invoices are issued through a licensed provider, which sends them to myDATA and gets their MARK. Argo uses Invopop, on an account you open yourself.".Translate(),
        EInvoiceCountry.Romania => "Romanian invoices go to ANAF's RO e-Factura within 5 working days, consumer invoices included. For a business customer, ANAF's signed copy is the legal invoice.".Translate(),
        EInvoiceCountry.Croatia => "Invoices to businesses go as eRačun through your FINA account, and Argo fiscalises every invoice with the Tax Administration. A consumer invoice gets its JIR before it prints.".Translate(),
        EInvoiceCountry.Slovakia => "From 1 January 2027, Slovak invoices to businesses go through a certified Peppol provider, which delivers them and reports them to the Financial Administration. Argo uses B2Brouter, on an account you open yourself.".Translate(),
        EInvoiceCountry.Germany => "Invoices to German businesses must be e-invoices: XRechnung, or ZUGFeRD, a PDF with the invoice data inside. Argo writes them in the format you choose and reads the ones you receive.".Translate(),
        EInvoiceCountry.Singapore => "InvoiceNow is Singapore's Peppol network, run by IMDA. Invoices to businesses on it go straight into their books, and IRAS gets your sales and purchase data from it for GST. Argo sends through an IMDA-accredited access point, on an account you open yourself.".Translate(),
        EInvoiceCountry.France => "From 1 September 2027, invoices to French businesses go through a registered platform (plateforme agréée), which delivers them and tells the tax administration. Sales to households and abroad are reported instead. Argo uses {0}, on an account you open yourself.".TranslateFormat(FrenchPlatformName),
        EInvoiceCountry.Mexico => "Every invoice in Mexico is a CFDI, stamped by a provider the SAT authorises before your customer gets it. Argo stamps yours through Facturapi, on an account you open and pay for yourself.".Translate(),
        EInvoiceCountry.Colombia => "Every sale in Colombia is a factura electrónica that DIAN validates before your customer gets it. Argo sends yours through Dataico, a proveedor tecnológico, on an account you open and pay for yourself. Dataico also carries your support documents and the monthly nómina electrónica.".Translate(),
        EInvoiceCountry.Peru => "Every sale in Peru needs a comprobante electrónico: a factura for a customer with a RUC, a boleta for anyone else. Argo sends each one to Nubefact, your OSE, which signs it and passes it to SUNAT, on an account you open and pay for yourself.".Translate(),
        EInvoiceCountry.Chile => "Every sale in Chile is a DTE: a factura, a boleta or a note, signed with your certificado digital and numbered with a folio the SII authorised. Argo sends them through SimpleAPI, on an account you open and pay for yourself.".Translate(),
        EInvoiceCountry.Spain => "Under VERI*FACTU, every invoice you issue leaves a record chained to the one before it, which Argo sends to the AEAT as you issue it. The printed invoice carries a QR code your customer can check on the AEAT's website.".Translate(),
        EInvoiceCountry.Brazil => "Each invoice you issue becomes an NFS-e of the national standard. Argo signs its DPS with your e-CNPJ certificate and sends it to the Sefin Nacional, which returns the NFS-e with its access key. The printed copy is the DANFSe.".Translate(),
        EInvoiceCountry.Pakistan => "Every sales tax invoice must reach FBR before your customer gets it. Argo posts each one through PRAL, FBR's own integrator, with the token IRIS gives your business. FBR returns the invoice number and QR code that print on it, and the invoice loads into your Annex-C.".Translate(),
        EInvoiceCountry.SaudiArabia => "Argo signs every Saudi invoice and sends it to ZATCA's Fatoora platform. A tax invoice to a business is cleared by ZATCA before your customer gets it. A simplified invoice to a consumer is given straight away and reported within 24 hours.".Translate(),
        EInvoiceCountry.UnitedArabEmirates => "From {0}, invoices to UAE businesses and the government go through an accredited service provider, which checks each one, delivers it over Peppol and reports it to the FTA. Argo uses {1}, on an account you open yourself.".TranslateFormat(
            DateFormatService.Format(UaeFacts.Dates(Uae?.Size ?? UaeBusinessSize.Under50Million).StartsOn), UaeProviderName),
        _ => string.Empty
    };

    public string StatusTitle => Status switch
    {
        EInvoicingStatus.NotConnected => "Not connected to {0}".TranslateFormat(ServiceName),
        EInvoicingStatus.FileRouteOff => "E-invoicing is off".Translate(),
        EInvoicingStatus.FileRoute => _country switch
        {
            EInvoiceCountry.Romania => "Saving invoices for you to upload in SPV".Translate(),
            EInvoiceCountry.Germany => "Issuing e-invoices".Translate(),
            _ => "Saving invoices for you to upload".Translate()
        },
        EInvoicingStatus.TestEnvironment => _country switch
        {
            EInvoiceCountry.Poland => "Connected to the KSeF test environment".Translate(),
            EInvoiceCountry.Hungary => "Connected to NAV's test system".Translate(),
            EInvoiceCountry.Croatia => "Connected to FINA's demo and the CIS test environment".Translate(),
            EInvoiceCountry.Greece => "Connected to Invopop's sandbox".Translate(),
            EInvoiceCountry.Slovakia => "Connected to B2Brouter's sandbox".Translate(),
            EInvoiceCountry.Mexico => "Connected to Facturapi in test mode".Translate(),
            EInvoiceCountry.Colombia => "Connected to Dataico in DIAN's test environment".Translate(),
            EInvoiceCountry.France => "Connected to {0}'s sandbox".TranslateFormat(FrenchPlatformName),
            EInvoiceCountry.Peru => "Connected to Nubefact in demo mode".Translate(),
            EInvoiceCountry.Chile => "Connected to the SII's certification environment".Translate(),
            EInvoiceCountry.Spain => "Connected to the AEAT's test environment".Translate(),
            EInvoiceCountry.Brazil => "Connected to the Sefin Nacional's test environment (produção restrita)".Translate(),
            EInvoiceCountry.Pakistan => "Connected to FBR's sandbox".Translate(),
            EInvoiceCountry.SaudiArabia => "Connected to ZATCA's simulation".Translate(),
            EInvoiceCountry.UnitedArabEmirates => "Connected to {0}'s sandbox".TranslateFormat(UaeProviderName),
            _ => "Connected to {0}'s test system".TranslateFormat(ServiceName)
        },
        _ => _country switch
        {
            EInvoiceCountry.Poland => "Connected to KSeF".Translate(),
            EInvoiceCountry.Hungary => "Reporting to NAV Online Számla".Translate(),
            EInvoiceCountry.Italy => "Sending to SdI from your PEC mailbox".Translate(),
            EInvoiceCountry.Romania => "Connected to RO e-Factura with your qualified certificate".Translate(),
            EInvoiceCountry.Croatia => "Connected to FINA and the Tax Administration".Translate(),
            EInvoiceCountry.Colombia => "Sending to DIAN through Dataico".Translate(),
            EInvoiceCountry.Spain => "Sending VERI*FACTU records to the AEAT".Translate(),
            EInvoiceCountry.Singapore => "Connected to InvoiceNow through {0}".TranslateFormat(ServiceName),
            EInvoiceCountry.Brazil => "Issuing NFS-e through the Sefin Nacional".Translate(),
            EInvoiceCountry.Pakistan => "Posting invoices to FBR through PRAL".Translate(),
            _ => "Connected to {0}".TranslateFormat(ServiceName)
        }
    };

    public string StatusDetail
    {
        get
        {
            var live = Live;
            switch (Status)
            {
                case EInvoicingStatus.NotConnected when IsSaudi:
                    return "Get a one-time code from the Fatoora portal, then press Connect with ZATCA.".Translate();
                case EInvoicingStatus.NotConnected:
                    return _draft?.Environment == EInvoiceEnvironment.Production && !IsItaly && !IsRomania && !IsSingapore
                        ? "Fill in the details you use for production, then press Test connection.".Translate()
                        : "Fill in the details below, then press Test connection.".Translate();
                case EInvoicingStatus.FileRouteOff:
                    return "Turn it on to issue invoices as {0} files from the start date.".TranslateFormat(SystemName);
                case EInvoicingStatus.FileRoute:
                    return _country switch
                    {
                        EInvoiceCountry.Italy => "Upload each XML in Fatture e Corrispettivi, then add SdI's receipt.".Translate(),
                        EInvoiceCountry.Romania => "Each file is checked with ANAF's validator first. Upload it within 5 working days.".Translate(),
                        _ => "Each invoice is written as {0}.".TranslateFormat(SelectedGermanFormat?.Label ?? string.Empty)
                    };
                case EInvoicingStatus.TestEnvironment:
                    return _country switch
                    {
                        EInvoiceCountry.Poland => (UsesKsefToken
                            ? "Signed in with a KSeF token for NIP {0}. Test invoices don't count for tax."
                            : "Signed in with your certificate for NIP {0}. Test invoices don't count for tax.").TranslateFormat(VatNumber ?? string.Empty),
                        EInvoiceCountry.Hungary => "Technical user for tax number {0}. Test invoices don't count for tax.".TranslateFormat(HungaryTaxNumber ?? VatNumber ?? string.Empty),
                        EInvoiceCountry.Croatia => "Signed with the DEMO certificate for OIB {0}.".TranslateFormat(VatNumber ?? string.Empty),
                        EInvoiceCountry.Greece => Join("Invoices go through ILYDA and get a test MARK.".Translate(), Plan),
                        EInvoiceCountry.Slovakia => Join("Sandbox invoices aren't delivered.".Translate(), Plan),
                        EInvoiceCountry.Mexico => Join(Organization, "Test invoices never reach the SAT and don't count for tax.".Translate()),
                        EInvoiceCountry.Colombia => "Documents go to DIAN's habilitación environment and don't count for tax.".Translate(),
                        EInvoiceCountry.France => "Sandbox invoices aren't delivered and never reach the tax administration.".Translate(),
                        EInvoiceCountry.Peru => "Demo comprobantes never reach SUNAT. When you move your Nubefact account to production, numbering starts again from 1.".Translate(),
                        EInvoiceCountry.Chile => "DTEs go to the SII's certification environment and don't count for tax. Switch to production once the SII registers you as an electronic issuer.".Translate(),
                        EInvoiceCountry.Spain => "Signed with your certificate for NIF {0}. Test records don't count for tax.".TranslateFormat(VatNumber ?? string.Empty),
                        EInvoiceCountry.Brazil => "Signed with your e-CNPJ for CNPJ {0}. Test NFS-e print \"sem validade jurídica\" and don't count for tax.".TranslateFormat(VatNumber ?? string.Empty),
                        EInvoiceCountry.Pakistan => "Sandbox token for NTN {0}. Sandbox invoices only prove your scenarios and don't count for sales tax.".TranslateFormat(VatNumber ?? string.Empty),
                        EInvoiceCountry.SaudiArabia => "Simulation invoices don't count for tax. Connect this unit to production when you are ready.".Translate(),
                        EInvoiceCountry.UnitedArabEmirates => "Sandbox invoices aren't delivered and never reach the FTA.".Translate(),
                        _ => "Test invoices don't count for tax.".Translate()
                    };
                default:
                    var accepted = live?.LastAcceptedAt is { } at ? When(at) : null;
                    return _country switch
                    {
                        EInvoiceCountry.Poland => "Signed in for NIP {0}. Invoices you issue now count for tax.".TranslateFormat(VatNumber ?? string.Empty),
                        EInvoiceCountry.Hungary => Join("Technical user for tax number {0}.".TranslateFormat(HungaryTaxNumber ?? VatNumber ?? string.Empty),
                            accepted != null ? "Last report accepted {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.Italy => Live is ItalyEInvoiceSettings { SdiAddress: { } sdi } italy
                            ? Join("SdI answers from {0}, which Argo now sends to.".TranslateFormat(sdi),
                                italy.LastReceiptAt is { } receipt ? "Last receipt: {0}.".TranslateFormat(When(receipt)) : null)
                            : "Argo sends your first invoice to {0}. SdI replies from the address to use from then on.".TranslateFormat(ItalyPecRoute.FirstSdiAddress),
                        EInvoiceCountry.Romania => Join(OperatingSystem.IsWindows()
                                ? "Windows asks for your token's PIN when Argo sends.".Translate()
                                : "Your computer asks for your token's PIN when Argo sends.".Translate(),
                            accepted != null ? "Last upload accepted {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.Croatia => "Signed with the certificate for OIB {0}.".TranslateFormat(VatNumber ?? string.Empty),
                        EInvoiceCountry.Greece => Join("Invoices go through ILYDA and get their MARK from myDATA.".Translate(), Plan),
                        EInvoiceCountry.Slovakia => Join("Invoices are delivered over Peppol and reported to the Financial Administration.".Translate(), Plan),
                        EInvoiceCountry.Singapore => Join("Your Peppol ID is {0}. Invoices to customers on InvoiceNow are delivered to them, and their data goes to IRAS.".TranslateFormat(SingaporePeppolId ?? string.Empty),
                            accepted != null ? "Last invoice delivered {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.France => Join("SIREN {0}. Invoices to French businesses go through {1}, and the rest go into your e-reporting.".TranslateFormat(FrenchIds.Spaced(Siren), FrenchPlatformName),
                            accepted != null ? "Last invoice déposée {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.Mexico => Join(Join(Organization, "Each invoice is stamped and sent to the SAT as you issue it.".Translate()),
                            accepted != null ? "Last invoice stamped {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.Colombia => Join("NIT {0}. Each document is validated by DIAN as you issue it and emailed to your customer with its XML.".TranslateFormat(DianIds.Format(VatNumber)),
                            accepted != null ? "Last one validated {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.Peru => Join(Join(Draft<PeruEInvoiceSettings>()?.LocalName is { Length: > 0 } local ? "Local {0}.".TranslateFormat(local) : string.Empty,
                                "Facturas go to SUNAT as you issue them; boletas go in the daily summary Nubefact sends.".Translate()),
                            accepted != null ? "Last comprobante accepted {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.Chile => Join(Join("Production environment. Each DTE is signed and sent to the SII as you issue it.".Translate(),
                                Draft<ChileEInvoiceSettings>()?.PlanName is { Length: > 0 } plan ? "Your plan: {0}.".TranslateFormat(plan) : null),
                            accepted != null ? "Last DTE accepted {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.Spain => Join("Signed with your certificate for NIF {0}.".TranslateFormat(VatNumber ?? string.Empty),
                            accepted != null ? "Last record accepted {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.Brazil => Join("Signed with your e-CNPJ for CNPJ {0}.".TranslateFormat(VatNumber ?? string.Empty),
                            accepted != null ? "Last NFS-e issued {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.Pakistan => Join("Production token for NTN {0}, from {1}.".TranslateFormat(VatNumber ?? string.Empty, PakistanWhitelistedIp ?? string.Empty),
                            accepted != null ? "Last invoice posted {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.SaudiArabia => Join("Unit {0}, VAT number {1}.".TranslateFormat(UnitName ?? string.Empty, VatNumber ?? string.Empty),
                            accepted != null ? "Last answer from ZATCA {0}.".TranslateFormat(accepted) : null),
                        EInvoiceCountry.UnitedArabEmirates => Join("TIN {0}. Invoices are delivered over Peppol and reported to the FTA.".TranslateFormat(UaeTin),
                            accepted != null ? "Last invoice delivered {0}.".TranslateFormat(accepted) : null),
                        _ => string.Empty
                    };
            }
        }
    }

    private string? Plan => (Draft<GreeceEInvoiceSettings>()?.PlanName ?? Draft<SlovakiaEInvoiceSettings>()?.PlanName) is { Length: > 0 } plan
        ? "Your plan: {0}.".TranslateFormat(plan)
        : null;

    private string Organization => Draft<MexicoEInvoiceSettings>()?.OrganizationName is { Length: > 0 } name
        ? "Organization {0}, RFC {1}.".TranslateFormat(name, VatNumber ?? string.Empty)
        : string.Empty;

    private static string Join(string first, string? second) => second == null ? first : first.Length == 0 ? second : $"{first} {second}";

    /// <summary>The numbered steps to take before the first connection, each with the site it happens on.</summary>
    public IReadOnlyList<EInvoicingStep> Steps
    {
        get
        {
            if (_draft == null)
                return [];
            return (_country, UsesLiveRoute) switch
            {
                (EInvoiceCountry.Poland, _) =>
                [
                    new(1, "Log in to Aplikacja Podatnika KSeF with your trusted profile or qualified signature.".Translate(), "ksef.podatki.gov.pl", "https://ksef.podatki.gov.pl"),
                    new(2, "Make a token with the InvoiceWrite and InvoiceRead permissions, and paste it above.".Translate())
                ],
                (EInvoiceCountry.Hungary, _) =>
                [
                    new(1, "Log in to Online Számla as the company's primary user and create a technical user.".Translate(), "onlineszamla.nav.gov.hu", "https://onlineszamla.nav.gov.hu"),
                    new(2, "Make its signing and exchange keys, and paste all four above.".Translate())
                ],
                (EInvoiceCountry.Italy, true) =>
                [
                    new(1, "Ask your PEC provider for the mailbox's SMTP and IMAP settings.".Translate()),
                    new(2, "Argo sends your first invoice to {0}. SdI replies from the address to use from then on.".TranslateFormat(ItalyPecRoute.FirstSdiAddress))
                ],
                (EInvoiceCountry.Italy, false) =>
                [
                    new(1, "Log in to Fatture e Corrispettivi with SPID, CIE or CNS.".Translate(), "ivaservizi.agenziaentrate.gov.it", "https://ivaservizi.agenziaentrate.gov.it"),
                    new(2, "Upload each invoice's XML there, then add SdI's receipt to the invoice in Argo.".Translate())
                ],
                (EInvoiceCountry.Greece, _) =>
                [
                    new(1, "In TAXISnet, authorise ILYDA as your provider and declare it in myDATA.".Translate(), "aade.gr", "https://www.aade.gr"),
                    new(2, "Sign ILYDA's agreement in Invopop, then make a myDATA REST API user in myAADE.".Translate())
                ],
                (EInvoiceCountry.Romania, true) =>
                [
                    new(1, "Register the company in SPV with its qualified certificate.".Translate(), "anaf.ro", "https://www.anaf.ro"),
                    new(2, "Plug in the token, choose its certificate above and press Test connection.".Translate())
                ],
                (EInvoiceCountry.Romania, false) =>
                [
                    new(1, "Register the company in SPV with its qualified certificate.".Translate(), "anaf.ro", "https://www.anaf.ro"),
                    new(2, "Upload each saved file in SPV within 5 working days, then add ANAF's answer to the invoice in Argo.".Translate())
                ],
                (EInvoiceCountry.Slovakia, _) =>
                [
                    new(1, "Open a B2Brouter account and make an API key.".Translate(), "b2brouter.net", "https://www.b2brouter.net"),
                    new(2, "In the Financial Administration's portal, choose B2Brouter as your e-invoicing provider.".Translate())
                ],
                (EInvoiceCountry.Singapore, _) =>
                [
                    new(1, "Open an account with an IMDA-accredited access point that gives you an API key, and make the key.".Translate(), "imda.gov.sg", "https://www.imda.gov.sg/how-we-can-help/nationwide-e-invoicing-framework/invoicenow"),
                    new(2, "Paste the API key above, enter your Corppass Admin's name and email, and press Test connection.".Translate()),
                    new(3, "Your Corppass Admin gets an email from the access point and authorises your Peppol ID, and the sending of your invoice data to IRAS.".Translate())
                ],
                (EInvoiceCountry.Mexico, _) =>
                [
                    new(1, "Open a Facturapi account and add your company to it as an organization.".Translate(), "facturapi.io", "https://www.facturapi.io"),
                    new(2, "There, upload your CSD certificate and sign the Carta Manifiesto with your e.firma.".Translate()),
                    new(3, "Paste the organization's test key above. When Facturapi says you are ready, paste the live key.".Translate())
                ],
                (EInvoiceCountry.Colombia, _) =>
                [
                    new(1, "In DIAN's Facturación Electrónica portal, register as a facturador electrónico and choose Dataico as your proveedor tecnológico.".Translate(), "dian.gov.co", "https://www.dian.gov.co"),
                    new(2, "Ask for a numbering resolution in MUISCA (Formato 1302) for invoices, and another for support documents.".Translate()),
                    new(3, "Open a Dataico account, pass DIAN's test set there, then paste your account id and token above.".Translate(), "dataico.com", "https://www.dataico.com")
                ],
                (EInvoiceCountry.France, _) =>
                [
                    new(1, "Open a {0} account and let it check your identity.".TranslateFormat(FrenchPlatformName), "superpdp.tech", FrenchPlatforms.For(FrenchPlatform.SuperPdp).SignUpUrl),
                    new(2, "There, under Applications, make one for Argo Books and paste its client ID and secret above.".Translate(), "superpdp.tech/documentation", FrenchPlatforms.For(FrenchPlatform.SuperPdp).DocsUrl),
                    new(3, "Press Test connection. Argo lists your SIREN in the national directory, so your suppliers' invoices come to {0}.".TranslateFormat(FrenchPlatformName))
                ],
                (EInvoiceCountry.Peru, _) =>
                [
                    new(1, "Open a Nubefact account for the company and add your series under Locales y series.".Translate(), "nubefact.com", "https://www.nubefact.com"),
                    new(2, "In SUNAT Operaciones en Línea, register Nubefact as your OSE. Until you do, SUNAT rejects every comprobante.".Translate(), "sunat.gob.pe", "https://www.sunat.gob.pe"),
                    new(3, "In Nubefact, under Configuración, API, copy the ruta and token and paste them above.".Translate())
                ],
                (EInvoiceCountry.Chile, _) =>
                [
                    new(1, "Buy a certificado digital for the person who signs, from a provider the SII accredits.".Translate(), "sii.cl", "https://www.sii.cl"),
                    new(2, "Apply to the SII's market invoicing system. Argo sends the SII's test sets through SimpleAPI, then you declare compliance on sii.cl.".Translate()),
                    new(3, "Open a SimpleAPI account and paste its API key above.".Translate(), "simpleapi.cl", "https://www.simpleapi.cl"),
                    new(4, "Download folios for each type on sii.cl, under Timbraje electrónico, and load them in Manage folios.".Translate())
                ],
                (EInvoiceCountry.Spain, _) =>
                [
                    new(1, "Get an electronic certificate for the business from the FNMT: a persona física one for an autónomo, a representante one for a company.".Translate(), "sede.fnmt.gob.es", "https://www.sede.fnmt.gob.es/certificados"),
                    new(2, "Export it with its private key as a .pfx file, choose it above and press Test connection.".Translate()),
                    new(3, "Nothing to register with the AEAT: the first record Argo sends tells it you use VERI*FACTU.".Translate(), "sede.agenciatributaria.gob.es", "https://sede.agenciatributaria.gob.es")
                ],
                (EInvoiceCountry.Pakistan, _) =>
                [
                    new(1, "Log in to IRIS and open Digital Invoicing. Choose PRAL as your integrator; PRAL charges nothing.".Translate(), "iris.fbr.gov.pk", "https://iris.fbr.gov.pk"),
                    new(2, "Add the fixed internet address of this office, which you get from your internet provider. The token works only from there.".Translate()),
                    new(3, "Copy the sandbox token into the box above and press Test connection. Argo posts one sandbox invoice for each scenario.".Translate()),
                    new(4, "When IRIS shows every scenario passed, copy the production token above. Invoices you issue from then on count for sales tax.".Translate())
                ],
                (EInvoiceCountry.Brazil, _) =>
                [
                    new(1, "Buy an e-CNPJ A1 certificate for the company from an ICP-Brasil certificate authority, and keep its .pfx file and password.".Translate()),
                    new(2, "Log in to the national NFS-e portal with the company's gov.br account and allow API access in the Painel do Contribuinte.".Translate(), "nfse.gov.br", "https://www.nfse.gov.br/EmissorNacional"),
                    new(3, "Choose the certificate above and press Test connection. Argo tries the test environment first, then switches to production.".Translate())
                ],
                (EInvoiceCountry.SaudiArabia, _) =>
                [
                    new(1, "Log in to the Fatoora portal with your ERAD account.".Translate(), "fatoora.zatca.gov.sa", ZatcaFacts.PortalUrl),
                    new(2, "Choose Onboard new solution unit or device, and ask for one code. It lasts an hour.".Translate()),
                    new(3, "Press Connect with ZATCA above and type the code. Argo runs ZATCA's checks and gets the unit its certificate.".Translate())
                ],
                (EInvoiceCountry.UnitedArabEmirates, _) =>
                [
                    new(1, "Open an account with {0} and make a sub-account for this company.".TranslateFormat(UaeProviderName), "ae.acubeapi.com", UaeFacts.Provider(Uae?.Provider ?? UaeProvider.ACube).SignUpUrl),
                    new(2, "Enter the sub-account above and press Test connection. Argo adds your TIN to {0}.".TranslateFormat(UaeProviderName)),
                    new(3, "In EmaraTax, choose {0} as your service provider by {1}.".TranslateFormat(UaeProviderName,
                        DateFormatService.Format(UaeFacts.Dates(Uae?.Size ?? UaeBusinessSize.Under50Million).AppointBy)), "eservices.tax.gov.ae", UaeFacts.EmaraTaxUrl)
                ],
                (EInvoiceCountry.Germany, _) =>
                [
                    new(1, "Ask your business customers which format they take. ZUGFeRD suits most, since it is also a PDF anyone can read.".Translate()),
                    new(2, "For a public body, choose XRechnung and add the buyer reference it gives you to the customer.".Translate())
                ],
                _ => []
            };
        }
    }

    public bool HasSteps => Steps.Count > 0;

    /// <summary>Where the country's secrets are kept and where they go.</summary>
    public string? LockText
    {
        get
        {
            if (_draft == null || !ShowsSecrets && !(IsRomania && UsesLiveRoute))
                return null;
            return _country switch
            {
                EInvoiceCountry.Poland => UsesKsefToken
                    ? "The token is kept in this company file, encrypted with its password, and is sent only to KSeF.".Translate()
                    : "The certificate is kept in this company file, encrypted with its password, and is used only to sign in to KSeF.".Translate(),
                EInvoiceCountry.Hungary => "The password and keys are kept in this company file, encrypted with its password, and are used only to sign requests to NAV.".Translate(),
                EInvoiceCountry.Italy => "The mailbox password is kept in this company file, encrypted with its password, and is used only to reach your PEC provider.".Translate(),
                EInvoiceCountry.Greece => "Keys are kept in this company file, encrypted with its password, and are sent only to Invopop and to AADE.".Translate(),
                EInvoiceCountry.Romania => "Argo stores only the certificate's thumbprint. Its private key stays on your token and is used only to reach ANAF.".Translate(),
                EInvoiceCountry.Croatia => "Certificates are kept in this company file, encrypted with its password. Argo sends only signed requests, to FINA and to the Tax Administration.".Translate(),
                EInvoiceCountry.Slovakia => "The API key is kept in this company file, encrypted with its password, and is sent only to B2Brouter.".Translate(),
                EInvoiceCountry.Mexico => "The key is kept in this company file, encrypted with its password, and is sent only to Facturapi.".Translate(),
                EInvoiceCountry.Colombia => "The token is kept in this company file, encrypted with its password, and is sent only to Dataico.".Translate(),
                EInvoiceCountry.France => "The client secret is kept in this company file, encrypted with its password, and is sent only to {0}.".TranslateFormat(FrenchPlatformName),
                EInvoiceCountry.Peru => "The token is kept in this company file, encrypted with its password, and is sent only to Nubefact.".Translate(),
                EInvoiceCountry.Chile => "The API key, the certificate and its password are kept in this company file, encrypted with its password, and are sent only to SimpleAPI, which keeps none of them.".Translate(),
                EInvoiceCountry.Spain => "The certificate is kept in this company file, encrypted with its password, and is used only to sign in to the AEAT.".Translate(),
                EInvoiceCountry.Singapore => "The API key is kept in this company file, encrypted with its password, and is sent only to {0}.".TranslateFormat(ServiceName),
                EInvoiceCountry.Brazil => "The certificate is kept in this company file, encrypted with its password, and is used only to sign your DPS and connect to the Sefin Nacional.".Translate(),
                EInvoiceCountry.Pakistan => "Both tokens are kept in this company file, encrypted with its password, and are sent only to FBR's gateway.".Translate(),
                EInvoiceCountry.SaudiArabia => "The unit's private key is kept in this company file, encrypted with its password, and never leaves it. Only signatures and the certificate's secret go to ZATCA.".Translate(),
                EInvoiceCountry.UnitedArabEmirates => "The password is kept in this company file, encrypted with its password, and is sent only to {0}.".TranslateFormat(UaeProviderName),
                EInvoiceCountry.Germany => "The mailbox password is kept in this company file, encrypted with its password, and is used only to read your mailbox.".Translate(),
                _ => null
            };
        }
    }

    #region Greek classifications

    // Codes from myDATA's SimpleTypes schema (v2.0.2); the labels are plain English for the owner.
    public IReadOnlyList<EInvoicingChoice<string>> IncomeCategoryChoices { get; } =
    [
        new("category1_1", "Sale of goods (category1_1)".Translate()),
        new("category1_2", "Sale of own products (category1_2)".Translate()),
        new("category1_3", "Services (category1_3)".Translate()),
        new("category1_4", "Sale of fixed assets (category1_4)".Translate()),
        new("category1_5", "Other income (category1_5)".Translate())
    ];

    public IReadOnlyList<EInvoicingChoice<string>> IncomeTypeChoices { get; } =
    [
        new("E3_561_001", "Wholesale to businesses (E3_561_001)".Translate()),
        new("E3_561_002", "Wholesale under article 39a (E3_561_002)".Translate()),
        new("E3_561_003", "Retail to consumers (E3_561_003)".Translate()),
        new("E3_561_004", "Retail under article 39a (E3_561_004)".Translate()),
        new("E3_561_005", "Sales to other EU countries (E3_561_005)".Translate()),
        new("E3_561_006", "Sales outside the EU (E3_561_006)".Translate()),
        new("E3_561_007", "Other sales (E3_561_007)".Translate()),
        new("E3_562", "Other ordinary income (E3_562)".Translate())
    ];

    public IReadOnlyList<EInvoicingChoice<string>> ExpenseCategoryChoices { get; } =
    [
        new("category2_1", "Purchases of goods (category2_1)".Translate()),
        new("category2_2", "Purchases of raw materials (category2_2)".Translate()),
        new("category2_3", "Services received (category2_3)".Translate()),
        new("category2_4", "General expenses with VAT deducted (category2_4)".Translate()),
        new("category2_5", "General expenses without VAT deducted (category2_5)".Translate()),
        new("category2_7", "Purchases of fixed assets (category2_7)".Translate())
    ];

    public IReadOnlyList<EInvoicingChoice<string>> ExpenseTypeChoices { get; } =
    [
        new("E3_102_001", "Goods bought wholesale (E3_102_001)".Translate()),
        new("E3_102_002", "Goods bought retail (E3_102_002)".Translate()),
        new("E3_102_004", "Goods bought from other EU countries (E3_102_004)".Translate()),
        new("E3_102_005", "Goods bought outside the EU (E3_102_005)".Translate()),
        new("E3_102_006", "Other goods bought (E3_102_006)".Translate()),
        new("E3_202_001", "Raw materials bought wholesale (E3_202_001)".Translate()),
        new("E3_585_009", "Other fees for services in Greece (E3_585_009)".Translate()),
        new("E3_585_010", "Other fees for services abroad (E3_585_010)".Translate()),
        new("E3_585_011", "Energy (E3_585_011)".Translate()),
        new("E3_585_012", "Water (E3_585_012)".Translate()),
        new("E3_585_013", "Telephone and internet (E3_585_013)".Translate()),
        new("E3_585_014", "Rent (E3_585_014)".Translate()),
        new("E3_585_015", "Advertising (E3_585_015)".Translate()),
        new("E3_585_016", "Other expenses (E3_585_016)".Translate())
    ];

    #endregion
}
