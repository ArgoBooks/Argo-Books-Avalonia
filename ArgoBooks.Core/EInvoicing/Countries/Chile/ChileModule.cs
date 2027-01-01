using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Routes
{
    public static partial class EInvoiceModules
    {
        static partial void RegisterChile(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new ChileModule());
    }
}

namespace ArgoBooks.Core.EInvoicing.Chilean
{
    /// <summary>Chile: every sale is a DTE, signed with the business's certificate and a folio from its own CAF, and sent to the SII through its SimpleAPI account.</summary>
    public sealed class ChileModule : IEInvoiceCountryModule, IEInvoiceCoreProfile, IEInvoiceAnswersBeforePrinting
    {
        // The texts are constants because the details window translates them when it shows them.
        public const string RutText = "The customer's RUT is missing or its check digit is wrong.";
        public const string RutStep = "Check the RUT with the customer. A boleta to someone without a RUT needs none.";
        public const string GiroText = "A factura names the customer's giro and comuna.";
        public const string GiroStep = "Add the customer's giro and comuna, as their own invoices give them.";
        public const string NoFoliosText = "There are no folios left for this type of document.";
        public const string NoFoliosStep = "Request folios on sii.cl under Timbraje electrónico and load the CAF file in Settings, E-invoicing, Folios.";
        public const string ExpiredText = "The folios for this type of document have expired. The SII rejects a DTE that uses them.";
        public const string ExpiredStep = "Void the unused folios on sii.cl, request new ones and load the new CAF file.";
        public const string CertificateText = "Argo has no certificado digital to sign with.";
        public const string CertificateStep = "In Settings, E-invoicing, choose the certificate file of the person who signs your DTEs.";

        public EInvoiceCountry Country => EInvoiceCountry.Chile;

        // The SII's Formato DTE, which SimpleAPI checks and the SII applies, replaces EN 16931's rules.
        public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

        public void Prepare(CompanyData data, EInvoiceDocument document) => document.Currency = "CLP";

        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.SiiDte;

        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
        {
            var problems = new List<EInvoiceProblem>();
            var settings = Settings(data);
            var type = ChoicesFor(data, document)?.DteType ?? DteTypes.Factura;
            var customer = data.Customers.FirstOrDefault(c => c.Name == document.Buyer.Name || c.CompanyName == document.Buyer.Name);
            if (!DteTypes.IsBoleta(type) && !ChileRut.IsValid(document.Buyer.VatId))
                problems.Add(Problem("ARGO-CL-RUT", RutText, RutStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            if (!DteTypes.IsBoleta(type) && (string.IsNullOrWhiteSpace(customer?.EInvoicing?.ChileGiro) || string.IsNullOrWhiteSpace(customer.EInvoicing.ChileComuna)))
                problems.Add(Problem("ARGO-CL-GIRO", GiroText, GiroStep, EInvoiceFieldTarget.Customer, "ChileGiro"));
            var today = DateTime.Today;
            var cafs = settings?.Cafs.Where(c => c.Type == type).ToList() ?? [];
            if (cafs.Count > 0 && cafs.All(c => c.IsExpired(today) || c.Left == 0) && cafs.Any(c => c.IsExpired(today) && c.Left > 0))
                problems.Add(Problem("ARGO-CL-CAF-EXPIRED", ExpiredText, ExpiredStep, EInvoiceFieldTarget.Settings, "Cafs"));
            else if (cafs.All(c => c.Left == 0 || c.IsExpired(today)))
                problems.Add(Problem("ARGO-CL-CAF", NoFoliosText, NoFoliosStep, EInvoiceFieldTarget.Settings, "Cafs"));
            if (data.Settings.EInvoicing?.Credentials.ChileCertificate == null)
                problems.Add(Problem("ARGO-CL-CERT", CertificateText, CertificateStep, EInvoiceFieldTarget.Settings, "ChileCertificate"));
            return problems;
        }

        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
        {
            var json = SimpleApiPayload.For(data, document, ChoicesFor(data, document), record.Chile).ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            return new EInvoiceFile
            {
                Content = System.Text.Encoding.UTF8.GetBytes(json),
                FileName = (record.Chile?.Number ?? document.Number) + ".json",
                Format = EInvoiceFormat.SiiDte,
                MediaType = "application/json"
            };
        }

        // The SimpleAPI client is built with the engine; until then DTEs are made and kept but not sent.
        public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => null;

        // The printed copy carries the timbre, which is signed with the folio the DTE takes.
        public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => true;

        public static ChileEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Chile;

        public static ChileInvoiceChoices? ChoicesFor(CompanyData data, EInvoiceDocument document) =>
            data.Invoices.FirstOrDefault(i => i.InvoiceNumber == document.Number)?.EInvoiceDetails?.Chile;

        /// <summary>The CAF the next document of a type takes its folio from: the oldest one still in date with folios left.</summary>
        public static ChileCaf? NextCaf(ChileEInvoiceSettings settings, int type, DateTime today) =>
            settings.Cafs.Where(c => c.Type == type && c.Left > 0 && !c.IsExpired(today)).OrderBy(c => c.From).FirstOrDefault();

        private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
        {
            Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
            Field = new EInvoiceFieldRef { Target = target, Name = name }
        };
    }

    /// <summary>The "input" JSON SimpleAPI's /api/v1/dte/generar takes with the certificate and the CAF.</summary>
    public static class SimpleApiPayload
    {
        public static JsonObject For(CompanyData data, EInvoiceDocument document, ChileInvoiceChoices? choices, ChileTrack? track)
        {
            var settings = ChileModule.Settings(data);
            var type = choices?.DteType ?? track?.DteType ?? DteTypes.Factura;
            var exempt = DteTypes.IsExempt(type);
            var customer = data.Customers.FirstOrDefault(c => c.Name == document.Buyer.Name || c.CompanyName == document.Buyer.Name);
            var boleta = DteTypes.IsBoleta(type);
            return new JsonObject
            {
                ["Documento"] = new JsonObject
                {
                    ["Encabezado"] = new JsonObject
                    {
                        ["IdentificacionDTE"] = new JsonObject
                        {
                            ["TipoDTE"] = type,
                            ["Folio"] = track?.Folio,
                            ["FechaEmision"] = document.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            ["FechaVencimiento"] = document.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            ["FormaPago"] = choices?.PaymentForm ?? 1
                        },
                        ["Emisor"] = new JsonObject
                        {
                            ["Rut"] = document.Seller.VatId,
                            [boleta ? "RazonSocialBoleta" : "RazonSocial"] = settings?.LegalName ?? document.Seller.Name,
                            [boleta ? "GiroBoleta" : "Giro"] = settings?.Giro,
                            ["ActividadEconomica"] = new JsonArray([.. (settings?.Actecos ?? []).Select(a => (JsonNode)int.Parse(a, CultureInfo.InvariantCulture))]),
                            ["DireccionOrigen"] = document.Seller.Address.Line1,
                            ["ComunaOrigen"] = settings?.Comuna
                        },
                        ["Receptor"] = new JsonObject
                        {
                            ["Rut"] = boleta && string.IsNullOrWhiteSpace(document.Buyer.VatId) ? "66666666-6" : document.Buyer.VatId,
                            ["RazonSocial"] = document.Buyer.Name,
                            ["Direccion"] = document.Buyer.Address.Line1,
                            ["Comuna"] = customer?.EInvoicing?.ChileComuna,
                            ["Giro"] = customer?.EInvoicing?.ChileGiro
                        },
                        ["Totales"] = exempt
                            ? new JsonObject { ["MontoExento"] = Pesos(document.Totals.Payable), ["MontoTotal"] = Pesos(document.Totals.Payable) }
                            : new JsonObject
                            {
                                ["MontoNeto"] = Pesos(document.Totals.TaxExclusive), ["TasaIVA"] = 19, ["IVA"] = Pesos(document.Totals.TaxTotal),
                                ["MontoTotal"] = Pesos(document.Totals.Payable)
                            }
                    },
                    ["Detalles"] = new JsonArray([.. document.Lines.Select(line => (JsonNode)new JsonObject
                    {
                        ["IndicadorExento"] = exempt ? 1 : 0,
                        ["Nombre"] = line.Name,
                        ["Descripcion"] = line.Description,
                        ["Cantidad"] = line.Quantity,
                        ["Precio"] = boleta ? Pesos(line.NetPrice * 1.19m) : Pesos(line.NetPrice),
                        ["MontoItem"] = boleta ? Pesos(line.NetAmount * 1.19m) : Pesos(line.NetAmount)
                    })]),
                    ["Referencias"] = new JsonArray([.. (choices?.References ?? []).Select(r => (JsonNode)new JsonObject
                    {
                        ["TipoDocumento"] = r.Type, ["FolioReferencia"] = r.Folio,
                        ["FechaDocumentoReferencia"] = r.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    })])
                },
                ["Certificado"] = new JsonObject { ["Rut"] = settings?.SignerRut }
            };
        }

        private static long Pesos(decimal amount) => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);
    }
}
