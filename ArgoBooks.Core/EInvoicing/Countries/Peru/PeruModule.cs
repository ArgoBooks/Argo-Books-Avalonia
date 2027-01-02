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
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;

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
        public const string HospitalityText = "This comprobante charges the reduced rate for small restaurants and hotels, which the business hasn't switched on.";
        public const string HospitalityStep = "Charge the standard IGV, or switch on the reduced rate in Settings, E-invoicing if the business qualifies under Ley 32219.";
        public const string MixedRatesText = "A comprobante carries one IGV rate, and these lines charge different rates.";
        public const string MixedRatesStep = "Put the lines at each rate on a comprobante of their own.";
        public const string OseText = "SUNAT takes comprobantes from Nubefact only once you have registered it as your OSE.";
        public const string OseStep = "Register Nubefact as your OSE in SUNAT Operaciones en Línea, then tick Nubefact is registered as my OSE with SUNAT in Settings, E-invoicing.";
        public const string ReasonText = "A nota de crédito or débito names SUNAT's reason for it.";
        public const string ReasonStep = "Choose the reason from SUNAT's list in the correction window.";
        public const string OriginalText = "The comprobante this note modifies hasn't reached SUNAT yet.";
        public const string OriginalStep = "Wait for SUNAT to accept the comprobante, then issue the note.";
        public const string CurrencyText = "A comprobante goes in soles or US dollars.";
        public const string CurrencyStep = "Change the invoice's currency to PEN or USD.";

        /// <summary>The Nubefact code for an operation Argo sends: venta interna.</summary>
        private const int SaleInPeru = 1;

        public EInvoiceCountry Country => EInvoiceCountry.Peru;

        // SUNAT's UBL 2.1 rules, which Nubefact applies when it writes the XML, replace EN 16931's.
        public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

        public void Prepare(CompanyData data, EInvoiceDocument document)
        {
            if (string.IsNullOrWhiteSpace(document.Currency))
                document.Currency = "PEN";
            // A comprobante in dollars carries the soles per dollar of its issue date, which Peru's own rules don't ask the builder for.
            if (document.Currency == "USD" && document.TaxCurrencyRate is not > 0
                && InvoiceParticulars.ConversionRate(new HomeCurrencyRate("USD", "PEN", document.IssueDate.ToDateTime(TimeOnly.MinValue), "PE")) is { } rate)
            {
                document.TaxCurrency = "PEN";
                document.TaxCurrencyRate = rate.Rate;
            }
        }

        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.SunatUbl21;

        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
        {
            var problems = new List<EInvoiceProblem>();
            var settings = Settings(data);
            var type = TypeOf(data, document);
            var note = PeruChileDocuments.NoteFor(data, document);
            var original = note != null ? PeruChileDocuments.InvoiceFor(data, document) : null;
            var modifies = original != null ? PeruChileNumbers.ModifiedType(original) : (PeruDocumentType?)null;

            if (document.Currency is not ("PEN" or "USD"))
                problems.Add(Problem("ARGO-PE-CURRENCY", CurrencyText, CurrencyStep, EInvoiceFieldTarget.Invoice, "OriginalCurrency"));
            else if (document.Currency == "USD" && document.TaxCurrencyRate is not > 0)
                problems.Add(EInvoiceChecks.Problem(EInvoiceRules.RateMissing, null));

            var buyerId = PeruIds.Plain(document.Buyer.VatId);
            if (type == PeruDocumentType.Factura && !PeruIds.IsRuc(buyerId))
                problems.Add(Problem("ARGO-PE-RUC", FacturaRucText, FacturaRucStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            if (type == PeruDocumentType.Boleta && document.Totals.Payable > PeruDocuments.BoletaIdLimit && buyerId == null)
                problems.Add(Problem("ARGO-PE-BOLETA-ID", BoletaIdText, BoletaIdStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            if (PeruChileDocuments.SerieOf(document.Number) is { Length: 4 } serie && serie[0] != PeruDocuments.SeriesLetter(type, modifies))
                problems.Add(Problem("ARGO-PE-SERIES", SeriesText, SeriesStep, EInvoiceFieldTarget.Settings, "Series"));
            if (type == PeruDocumentType.Factura && settings?.Regime == "NRUS")
                problems.Add(Problem("ARGO-PE-NRUS", NrusText, NrusStep, EInvoiceFieldTarget.Settings, "Regime"));

            var rates = document.Lines.Select(l => l.VatRate ?? 0m).Where(r => r > 0).Distinct().ToList();
            if (rates.Count > 1)
                problems.Add(Problem("ARGO-PE-RATES", MixedRatesText, MixedRatesStep, EInvoiceFieldTarget.Line, "TaxCode"));
            if (settings?.HospitalityRate != true && HospitalityRate(data, document.IssueDate) is { } reduced
                && StandardRate(data, document.IssueDate) != reduced && rates.Contains(reduced))
                problems.Add(Problem("ARGO-PE-MYPE", HospitalityText, HospitalityStep, EInvoiceFieldTarget.Settings, "PeruHospitalityRate"));

            if (note != null)
            {
                var reasons = type == PeruDocumentType.DebitNote ? PeruDocuments.DebitReasons : PeruDocuments.CreditReasons;
                if (reasons.All(r => r.SunatCode != note.NoteReasonCode))
                    problems.Add(Problem("ARGO-PE-REASON", ReasonText, ReasonStep, EInvoiceFieldTarget.Invoice, "NoteReason"));
                if (original?.EInvoice?.Peru is not { Hash: not null })
                    problems.Add(Problem("ARGO-PE-ORIGINAL", OriginalText, OriginalStep, EInvoiceFieldTarget.Invoice, "Original"));
            }

            if (string.IsNullOrWhiteSpace(settings?.Ruta) || string.IsNullOrWhiteSpace(data.Settings.EInvoicing?.Credentials.NubefactToken))
                problems.Add(Problem("ARGO-PE-NUBEFACT", NubefactText, NubefactStep, EInvoiceFieldTarget.Settings, "NubefactToken"));
            if (settings is { Environment: EInvoiceEnvironment.Production, OseRegistered: false })
                problems.Add(Problem("ARGO-PE-OSE", OseText, OseStep, EInvoiceFieldTarget.Settings, "PeruOseRegistered"));
            return problems;
        }

        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
        {
            var json = NubefactPayload.For(data, document, record.Peru).ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            return new EInvoiceFile
            {
                Content = System.Text.Encoding.UTF8.GetBytes(json),
                FileName = (record.Peru?.Number ?? document.Number) + ".json",
                Format = EInvoiceFormat.SunatUbl21,
                MediaType = "application/json"
            };
        }

        public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => new NubefactRoute(context);

        // The printed copy carries the QR code and hash, which only Nubefact's answer gives.
        public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => true;

        public static PeruEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Peru;

        public static PeruInvoiceChoices? ChoicesFor(CompanyData data, EInvoiceDocument document) =>
            document.IsCorrection ? null : data.Invoices.FirstOrDefault(i => i.InvoiceNumber == document.Number)?.EInvoiceDetails?.Peru;

        /// <summary>The comprobante a document is issued as: a note by its type code, an invoice by the choice made for it.</summary>
        public static PeruDocumentType TypeOf(CompanyData data, EInvoiceDocument document) => document.TypeCode switch
        {
            EInvoiceTypeCodes.CreditNote => PeruDocumentType.CreditNote,
            EInvoiceTypeCodes.DebitNote => PeruDocumentType.DebitNote,
            _ => ChoicesFor(data, document)?.Type ?? PeruDocumentType.Factura
        };

        /// <summary>The combined IGV and IPM of the reduced rate for small restaurants and hotels on a day, such as 15 in 2027.</summary>
        public static decimal? HospitalityRate(CompanyData data, DateOnly day) => RateOf(data, "PE:mype-hospitality", day);

        public static decimal? StandardRate(CompanyData data, DateOnly day) => RateOf(data, "PE:standard", day);

        private static decimal? RateOf(CompanyData data, string codeId, DateOnly day) =>
            new TaxCodeCatalog(data, SalesTaxRulesService.Shared).Resolve(codeId, day.ToDateTime(TimeOnly.MinValue)) is { Parts.Count: > 0 } code ? code.Percent : null;

        private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
        {
            Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
            Field = new EInvoiceFieldRef { Target = target, Name = name }
        };

        /// <summary>Nubefact's sunat_transaction for a sale in Peru.</summary>
        internal static int Operation => SaleInPeru;
    }

    /// <summary>The JSON Nubefact's generar_comprobante takes, from the manual "NUBEFACT DOC API JSON V1".</summary>
    public static class NubefactPayload
    {
        public static JsonObject For(CompanyData data, EInvoiceDocument document, PeruTrack? track)
        {
            var choices = PeruModule.ChoicesFor(data, document);
            var type = track?.Type ?? PeruModule.TypeOf(data, document);
            var settings = PeruModule.Settings(data);
            var customer = PeruChileDocuments.CustomerFor(data, document);
            var buyerId = PeruIds.Plain(document.Buyer.VatId);
            var identity = string.IsNullOrEmpty(buyerId) ? PeruDocuments.NoDocument
                : customer?.EInvoicing?.PeruIdentityType ?? (buyerId.Length == 11 ? PeruDocuments.Ruc : PeruDocuments.Dni);
            var rate = document.Lines.Select(l => l.VatRate ?? 0m).DefaultIfEmpty(0m).Max();
            var items = document.Lines.Select(Item).ToList();
            var isNote = type is PeruDocumentType.CreditNote or PeruDocumentType.DebitNote;
            var body = new JsonObject
            {
                ["operacion"] = "generar_comprobante",
                ["tipo_de_comprobante"] = (int)type,
                ["serie"] = track?.Serie ?? PeruChileDocuments.SerieOf(document.Number),
                ["numero"] = track?.Numero,
                ["sunat_transaction"] = PeruModule.Operation,
                ["cliente_tipo_de_documento"] = identity,
                ["cliente_numero_de_documento"] = string.IsNullOrEmpty(buyerId) ? "00000000" : buyerId,
                ["cliente_denominacion"] = string.IsNullOrEmpty(buyerId) ? "CLIENTES VARIOS" : document.Buyer.Name,
                ["cliente_direccion"] = document.Buyer.Address.Line1,
                ["cliente_email"] = document.Buyer.Contact?.Email,
                ["fecha_de_emision"] = Date(document.IssueDate),
                ["moneda"] = document.Currency == "USD" ? 2 : 1,
                ["porcentaje_de_igv"] = rate,
                ["total_gravada"] = document.VatBreakdown.Where(v => v.Rate > 0).Sum(v => v.TaxableAmount),
                ["total_exonerada"] = document.VatBreakdown.Where(v => v.Rate == 0 && v.Category == EInvoiceVatCategories.Exempt).Sum(v => v.TaxableAmount),
                ["total_inafecta"] = document.VatBreakdown.Where(v => v.Rate == 0 && v.Category != EInvoiceVatCategories.Exempt).Sum(v => v.TaxableAmount),
                ["total_igv"] = document.Totals.TaxTotal,
                ["total"] = document.Totals.Payable,
                ["enviar_automaticamente_a_la_sunat"] = true,
                ["enviar_automaticamente_al_cliente"] = settings?.EmailCustomer ?? true,
                ["codigo_unico"] = $"ARGO-{PeruDocuments.SunatCode(type)}-{track?.Number ?? document.Number}",
                ["formato_de_pdf"] = type == PeruDocumentType.Boleta && settings?.BoletaTicket == true ? "TICKET" : "A4",
                ["items"] = new JsonArray([.. items])
            };

            if (document.Currency == "USD" && document.TaxCurrencyRate is { } exchange)
                body["tipo_de_cambio"] = Math.Round(exchange, 3, MidpointRounding.AwayFromZero);

            if (isNote)
            {
                AddModified(data, document, type, body);
            }
            else
            {
                body["fecha_de_vencimiento"] = document.DueDate is { } due ? Date(due) : null;
                body["medio_de_pago"] = choices is { OnCredit: false } ? choices.PaidWith : null;
                body["condiciones_de_pago"] = choices is { OnCredit: true } ? "CRÉDITO" : "CONTADO";
                if (choices is { OnCredit: true, Instalments.Count: > 0 })
                {
                    body["venta_al_credito"] = new JsonArray([.. choices.Instalments.Select((c, i) => (JsonNode)new JsonObject
                    {
                        ["cuota"] = i + 1,
                        ["fecha_de_pago"] = c.DueDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                        ["importe"] = c.Amount
                    })]);
                }
            }
            if (document.Notes.FirstOrDefault()?.Text is { Length: > 0 } remark)
                body["observaciones"] = remark;
            return body;
        }

        // A note names the comprobante it modifies by its type, series and number, and SUNAT's reason by Nubefact's own number for it.
        private static void AddModified(CompanyData data, EInvoiceDocument document, PeruDocumentType type, JsonObject body)
        {
            var note = PeruChileDocuments.NoteFor(data, document);
            var original = PeruChileDocuments.InvoiceFor(data, document);
            var originalTrack = original?.EInvoice?.Peru;
            var modifiedNumber = originalTrack?.Number ?? document.PrecedingInvoices.FirstOrDefault()?.Number ?? string.Empty;
            body["documento_que_se_modifica_tipo"] = (int)(original != null ? PeruChileNumbers.ModifiedType(original) : PeruDocumentType.Factura);
            body["documento_que_se_modifica_serie"] = originalTrack?.Serie ?? PeruChileDocuments.SerieOf(modifiedNumber);
            body["documento_que_se_modifica_numero"] = originalTrack?.Numero
                ?? (int.TryParse(modifiedNumber[(modifiedNumber.LastIndexOf('-') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var numero) ? numero : null);
            var reasons = type == PeruDocumentType.DebitNote ? PeruDocuments.DebitReasons : PeruDocuments.CreditReasons;
            var reason = reasons.FirstOrDefault(r => r.SunatCode == note?.NoteReasonCode);
            body[type == PeruDocumentType.DebitNote ? "tipo_de_nota_de_debito" : "tipo_de_nota_de_credito"] = reason?.NubefactCode;
        }

        private static string Date(DateOnly day) => day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

        private static JsonNode Item(EInvoiceLine line)
        {
            var rate = line.VatRate ?? 0m;
            var igv = Math.Round(line.NetAmount * rate / 100m, 2, MidpointRounding.AwayFromZero);
            return new JsonObject
            {
                ["unidad_de_medida"] = Unit(line.UnitCode),
                ["codigo"] = line.SellerItemId,
                ["descripcion"] = string.IsNullOrWhiteSpace(line.Description) ? line.Name : $"{line.Name} {line.Description}".Trim(),
                ["cantidad"] = line.Quantity,
                ["valor_unitario"] = line.NetPrice,
                ["precio_unitario"] = Math.Round(line.NetPrice * (1 + rate / 100m), 2, MidpointRounding.AwayFromZero),
                ["subtotal"] = line.NetAmount,
                ["tipo_de_igv"] = IgvType(line),
                ["igv"] = igv,
                ["total"] = line.NetAmount + igv,
                ["anticipo_regularizacion"] = false
            };
        }

        /// <summary>SUNAT's Catálogo 03 unit, which follows UN/ECE Recommendation 20: NIU for a counted good, ZZ for a service.</summary>
        internal static string Unit(string? code) => code switch
        {
            null or "" or "C62" or "H87" or "NIU" => "NIU",
            "E48" or "ZZ" => "ZZ",
            _ => code
        };

        /// <summary>Nubefact's tipo_de_igv: 1 gravado, 8 exonerado, 9 inafecto, 16 exportación.</summary>
        internal static int IgvType(EInvoiceLine line) => line.VatCategory switch
        {
            _ when line.VatRate > 0 => 1,
            EInvoiceVatCategories.Exempt => 8,
            EInvoiceVatCategories.Export or EInvoiceVatCategories.Zero => 16,
            _ => 9
        };
    }
}
