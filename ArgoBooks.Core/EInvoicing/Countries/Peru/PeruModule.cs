using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Routes
{
    public static partial class EInvoiceModules
    {
        static partial void RegisterPeru(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new PeruModule());
    }
}

namespace ArgoBooks.Core.EInvoicing.Peruvian
{
    /// <summary>Peru: every sale is a factura or a boleta electrónica, sent as JSON to the business's own Nubefact account, which signs it and passes it to SUNAT as an OSE.</summary>
    public sealed class PeruModule : IEInvoiceCountryModule, IEInvoiceCoreProfile, IEInvoiceAnswersBeforePrinting
    {
        // The texts are constants because the details window translates them when it shows them.
        public const string FacturaRucText = "A factura goes only to a customer with a RUC.";
        public const string FacturaRucStep = "Add the customer's 11-digit RUC, or issue a boleta instead.";
        public const string BoletaIdText = "A boleta over S/ 700 must name the customer's DNI or other identity document.";
        public const string BoletaIdStep = "Ask the customer for their DNI and add it to the boleta.";
        public const string SeriesText = "The series doesn't match the comprobante: facturas and their notes use a series starting with F, boletas and theirs with B.";
        public const string SeriesStep = "Choose one of your Nubefact series for this type in Settings, E-invoicing.";
        public const string NrusText = "Under the Nuevo RUS a business issues boletas only.";
        public const string NrusStep = "Issue a boleta, or change the regime in Settings, E-invoicing if you have left the Nuevo RUS.";
        public const string NubefactText = "Argo isn't connected to your Nubefact account yet.";
        public const string NubefactStep = "In Settings, E-invoicing, paste your Nubefact ruta and token and press Test connection.";

        public EInvoiceCountry Country => EInvoiceCountry.Peru;

        // SUNAT's UBL 2.1 rules, which Nubefact applies when it writes the XML, replace EN 16931's.
        public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

        public void Prepare(CompanyData data, EInvoiceDocument document) => document.Currency = "PEN";

        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.SunatUbl21;

        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
        {
            var problems = new List<EInvoiceProblem>();
            var settings = Settings(data);
            var choices = ChoicesFor(data, document);
            var type = choices?.Type ?? PeruDocumentType.Factura;
            if (type == PeruDocumentType.Factura && !PeruIds.IsRuc(document.Buyer.VatId))
                problems.Add(Problem("ARGO-PE-RUC", FacturaRucText, FacturaRucStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            if (type == PeruDocumentType.Boleta && document.Totals.Payable > PeruDocuments.BoletaIdLimit && string.IsNullOrWhiteSpace(document.Buyer.VatId))
                problems.Add(Problem("ARGO-PE-BOLETA-ID", BoletaIdText, BoletaIdStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            if (choices?.Serie is { Length: 4 } serie && serie[0] != PeruDocuments.SeriesLetter(type))
                problems.Add(Problem("ARGO-PE-SERIES", SeriesText, SeriesStep, EInvoiceFieldTarget.Settings, "Series"));
            if (type == PeruDocumentType.Factura && settings?.Regime == "NRUS")
                problems.Add(Problem("ARGO-PE-NRUS", NrusText, NrusStep, EInvoiceFieldTarget.Settings, "Regime"));
            if (string.IsNullOrWhiteSpace(settings?.Ruta) || string.IsNullOrWhiteSpace(data.Settings.EInvoicing?.Credentials.NubefactToken))
                problems.Add(Problem("ARGO-PE-NUBEFACT", NubefactText, NubefactStep, EInvoiceFieldTarget.Settings, "NubefactToken"));
            return problems;
        }

        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
        {
            var json = NubefactPayload.For(data, document, ChoicesFor(data, document), record.Peru).ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            return new EInvoiceFile
            {
                Content = System.Text.Encoding.UTF8.GetBytes(json),
                FileName = (record.Peru?.Number ?? document.Number) + ".json",
                Format = EInvoiceFormat.SunatUbl21,
                MediaType = "application/json"
            };
        }

        // The Nubefact client is built with the engine; until then comprobantes are made and kept but not sent.
        public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => null;

        // The printed copy carries the QR code and hash, which only Nubefact's answer gives.
        public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => true;

        public static PeruEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Peru;

        public static PeruInvoiceChoices? ChoicesFor(CompanyData data, EInvoiceDocument document) =>
            data.Invoices.FirstOrDefault(i => i.InvoiceNumber == document.Number)?.EInvoiceDetails?.Peru;

        private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
        {
            Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
            Field = new EInvoiceFieldRef { Target = target, Name = name }
        };
    }

    /// <summary>The JSON Nubefact's generar_comprobante takes, from the manual "NUBEFACT DOC API JSON V1".</summary>
    public static class NubefactPayload
    {
        public static JsonObject For(CompanyData data, EInvoiceDocument document, PeruInvoiceChoices? choices, PeruTrack? track)
        {
            var type = choices?.Type ?? track?.Type ?? PeruDocumentType.Factura;
            var buyerId = document.Buyer.VatId?.Trim();
            var identity = string.IsNullOrEmpty(buyerId) ? PeruDocuments.NoDocument
                : data.Customers.FirstOrDefault(c => c.TaxNumber == buyerId)?.EInvoicing?.PeruIdentityType
                  ?? (buyerId.Length == 11 ? PeruDocuments.Ruc : PeruDocuments.Dni);
            var rate = document.Lines.Select(l => l.VatRate ?? 0m).DefaultIfEmpty(0m).Max();
            var body = new JsonObject
            {
                ["operacion"] = "generar_comprobante",
                ["tipo_de_comprobante"] = (int)type,
                ["serie"] = track?.Serie ?? choices?.Serie,
                ["numero"] = track?.Numero,
                ["sunat_transaction"] = 1,
                ["cliente_tipo_de_documento"] = identity,
                ["cliente_numero_de_documento"] = string.IsNullOrEmpty(buyerId) ? "00000000" : buyerId,
                ["cliente_denominacion"] = string.IsNullOrEmpty(buyerId) ? "CLIENTES VARIOS" : document.Buyer.Name,
                ["cliente_direccion"] = document.Buyer.Address.Line1,
                ["cliente_email"] = document.Buyer.Contact?.Email,
                ["fecha_de_emision"] = document.IssueDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                ["fecha_de_vencimiento"] = document.DueDate?.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                ["moneda"] = document.Currency == "USD" ? 2 : 1,
                ["porcentaje_de_igv"] = rate,
                ["total_gravada"] = document.VatBreakdown.Where(v => v.Rate > 0).Sum(v => v.TaxableAmount),
                ["total_exonerada"] = document.VatBreakdown.Where(v => v.Rate == 0).Sum(v => v.TaxableAmount),
                ["total_igv"] = document.Totals.TaxTotal,
                ["total"] = document.Totals.Payable,
                ["enviar_automaticamente_a_la_sunat"] = true,
                ["enviar_automaticamente_al_cliente"] = PeruModule.Settings(data)?.EmailCustomer ?? true,
                ["codigo_unico"] = $"ARGO-{document.Number}",
                ["formato_de_pdf"] = type == PeruDocumentType.Boleta && PeruModule.Settings(data)?.BoletaTicket == true ? "TICKET" : "A4",
                ["medio_de_pago"] = choices is { OnCredit: false } ? choices.PaidWith : null,
                ["condiciones_de_pago"] = choices is { OnCredit: true } ? "CRÉDITO" : "CONTADO",
                ["items"] = new JsonArray([.. document.Lines.Select(Item)])
            };
            if (choices is { OnCredit: true, Instalments.Count: > 0 })
            {
                body["venta_al_credito"] = new JsonArray([.. choices.Instalments.Select((c, i) => (JsonNode)new JsonObject
                {
                    ["cuota"] = i + 1,
                    ["fecha_de_pago"] = c.DueDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                    ["importe"] = c.Amount
                })]);
            }
            return body;
        }

        private static JsonNode Item(EInvoiceLine line)
        {
            var rate = line.VatRate ?? 0m;
            var igv = Math.Round(line.NetAmount * rate / 100m, 2);
            return new JsonObject
            {
                ["unidad_de_medida"] = line.UnitCode == "C62" ? "NIU" : "ZZ",
                ["codigo"] = line.SellerItemId,
                ["descripcion"] = line.Name,
                ["cantidad"] = line.Quantity,
                ["valor_unitario"] = line.NetPrice,
                ["precio_unitario"] = Math.Round(line.NetPrice * (1 + rate / 100m), 2),
                ["subtotal"] = line.NetAmount,
                ["tipo_de_igv"] = rate > 0 ? 1 : 8,
                ["igv"] = igv,
                ["total"] = line.NetAmount + igv,
                ["anticipo_regularizacion"] = false
            };
        }
    }
}
