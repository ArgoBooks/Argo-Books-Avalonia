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
        public const string CodRefText = "A nota de crédito or débito says what it does to the DTE it cites: anula, corrige texto or corrige montos.";
        public const string CodRefStep = "Choose what the note does in the correction window.";
        public const string OriginalText = "The DTE this note cites hasn't reached the SII yet.";
        public const string OriginalStep = "Wait for the SII to receive the DTE, then issue the note.";
        public const string CurrencyText = "A DTE is issued in Chilean pesos.";
        public const string CurrencyStep = "Change the invoice's currency to CLP.";
        public const string PesosText = "Line {0}, {1}, comes to a fraction of a peso, and a DTE carries whole pesos.";
        public const string PesosStep = "Change the quantity or price of line {0} so it comes to whole pesos.";

        public EInvoiceCountry Country => EInvoiceCountry.Chile;

        // The SII's Formato DTE, which SimpleAPI checks and the SII applies, replaces EN 16931's rules.
        public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

        public void Prepare(CompanyData data, EInvoiceDocument document)
        {
            if (string.IsNullOrWhiteSpace(document.Currency))
                document.Currency = "CLP";
        }

        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.SiiDte;

        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
        {
            var problems = new List<EInvoiceProblem>();
            var settings = Settings(data);
            var type = TypeOf(data, document);
            var customer = PeruChileDocuments.CustomerFor(data, document);
            if (document.Currency != "CLP")
                problems.Add(Problem("ARGO-CL-CURRENCY", CurrencyText, CurrencyStep, EInvoiceFieldTarget.Invoice, "OriginalCurrency"));
            for (var i = 0; i < document.Lines.Count; i++)
            {
                var amount = SimpleApiPayload.LineAmount(document.Lines[i], type);
                if (Math.Abs(amount - Math.Round(amount, 0, MidpointRounding.AwayFromZero)) >= 0.01m)
                    problems.Add(new EInvoiceProblem
                    {
                        Source = EInvoiceProblemSource.Check, Code = "ARGO-CL-PESOS", Meaning = PesosText, WhatToDo = [PesosStep],
                        Values = [(i + 1).ToString(CultureInfo.InvariantCulture), document.Lines[i].Name],
                        Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Line, Name = "UnitPrice", LineIndex = i }
                    });
            }
            if (!DteTypes.IsBoleta(type) && !ChileRut.IsValid(document.Buyer.VatId))
                problems.Add(Problem("ARGO-CL-RUT", RutText, RutStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            if (!DteTypes.IsBoleta(type) && (string.IsNullOrWhiteSpace(customer?.EInvoicing?.ChileGiro) || string.IsNullOrWhiteSpace(customer.EInvoicing.ChileComuna)))
                problems.Add(Problem("ARGO-CL-GIRO", GiroText, GiroStep, EInvoiceFieldTarget.Customer, "ChileGiro"));
            // The folio was taken from a CAF in date; one sent again after a rejection may have outlived its CAF since.
            if (FolioOf(document.Number) is { } folio
                && settings?.Cafs.FirstOrDefault(c => c.Type == type && c.From <= folio && folio <= c.To) is { } caf && caf.IsExpired(Today(document)))
                problems.Add(Problem("ARGO-CL-CAF-EXPIRED", ExpiredText, ExpiredStep, EInvoiceFieldTarget.Settings, "Cafs"));
            if (PeruChileDocuments.NoteFor(data, document) is { } note)
            {
                if (ChileBuyerActions.ReferenceCodes.All(c => c.Code != note.NoteReasonCode))
                    problems.Add(Problem("ARGO-CL-CODREF", CodRefText, CodRefStep, EInvoiceFieldTarget.Invoice, "NoteReason"));
                if (PeruChileDocuments.InvoiceFor(data, document)?.EInvoice?.Chile is not { TrackId: not null })
                    problems.Add(Problem("ARGO-CL-ORIGINAL", OriginalText, OriginalStep, EInvoiceFieldTarget.Invoice, "Original"));
            }
            if (data.Settings.EInvoicing?.Credentials.ChileCertificate == null)
                problems.Add(Problem("ARGO-CL-CERT", CertificateText, CertificateStep, EInvoiceFieldTarget.Settings, "ChileCertificate"));
            return problems;
        }

        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
        {
            var json = SimpleApiPayload.For(data, document, record.Chile).ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            return new EInvoiceFile
            {
                Content = System.Text.Encoding.UTF8.GetBytes(json),
                FileName = (record.Chile?.Number ?? document.Number) + ".json",
                Format = EInvoiceFormat.SiiDte,
                MediaType = "application/json"
            };
        }

        public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => new SimpleApiRoute(context);

        // The printed copy carries the timbre, which is signed with the folio the DTE takes.
        public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => true;

        public static ChileEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Chile;

        public static ChileInvoiceChoices? ChoicesFor(CompanyData data, EInvoiceDocument document) =>
            document.IsCorrection ? null : data.Invoices.FirstOrDefault(i => i.InvoiceNumber == document.Number)?.EInvoiceDetails?.Chile;

        /// <summary>The DTE type a document is issued as: a note by its type code, an invoice by the choice made for it.</summary>
        public static int TypeOf(CompanyData data, EInvoiceDocument document) => document.TypeCode switch
        {
            EInvoiceTypeCodes.CreditNote => DteTypes.CreditNote,
            EInvoiceTypeCodes.DebitNote => DteTypes.DebitNote,
            _ => ChoicesFor(data, document)?.DteType ?? DteTypes.Factura
        };

        /// <summary>The folio in a number such as FE 1249.</summary>
        public static int? FolioOf(string number) =>
            int.TryParse(number[(number.LastIndexOf(' ') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var folio) ? folio : null;

        /// <summary>The CAF the next document of a type takes its folio from: the oldest one still in date with folios left.</summary>
        public static ChileCaf? NextCaf(ChileEInvoiceSettings settings, int type, DateTime today) =>
            settings.Cafs.Where(c => c.Type == type && c.Left > 0 && !c.IsExpired(today)).OrderBy(c => c.From).FirstOrDefault();

        private static DateTime Today(EInvoiceDocument document) => DateTime.Today > document.IssueDate.ToDateTime(TimeOnly.MinValue)
            ? DateTime.Today
            : document.IssueDate.ToDateTime(TimeOnly.MinValue);

        private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
        {
            Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
            Field = new EInvoiceFieldRef { Target = target, Name = name }
        };
    }

    /// <summary>The "input" JSON SimpleAPI's /api/v1/dte/generar takes with the certificate and the CAF, as SimpleAPI's published schema names its fields.</summary>
    public static class SimpleApiPayload
    {
        /// <summary>The IVA rate, 19% (DL 825 article 14).</summary>
        public const decimal Iva = 19m;

        public static JsonObject For(CompanyData data, EInvoiceDocument document, ChileTrack? track)
        {
            var settings = ChileModule.Settings(data);
            var choices = ChileModule.ChoicesFor(data, document);
            var type = track?.DteType ?? ChileModule.TypeOf(data, document);
            var customer = PeruChileDocuments.CustomerFor(data, document);
            var boleta = DteTypes.IsBoleta(type);
            var lines = document.Lines.Select((line, i) => Line(line, i + 1, type)).ToList();
            var identification = new JsonObject
            {
                ["TipoDTE"] = type,
                ["Folio"] = track?.Folio ?? ChileModule.FolioOf(document.Number),
                ["FechaEmision"] = document.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            };
            if (boleta)
            {
                // A boleta for sales and services, the indicator the SII's boleta format asks of every boleta that isn't for periodic services.
                identification["IndicadorServicio"] = 3;
            }
            else if (!document.IsCorrection)
            {
                identification["FormaPago"] = choices?.PaymentForm ?? 1;
                if (document.DueDate is { } due)
                    identification["FechaVencimiento"] = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            return new JsonObject
            {
                ["Documento"] = new JsonObject
                {
                    ["Encabezado"] = new JsonObject
                    {
                        ["IdentificacionDTE"] = identification,
                        ["Emisor"] = new JsonObject
                        {
                            ["Rut"] = SimpleApiRoute.Plain(document.Seller.VatId),
                            [boleta ? "RazonSocialBoleta" : "RazonSocial"] = settings?.LegalName ?? document.Seller.Name,
                            [boleta ? "GiroBoleta" : "Giro"] = settings?.Giro,
                            ["ActividadEconomica"] = new JsonArray([.. (settings?.Actecos ?? [])
                                .Where(a => int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                                .Select(a => (JsonNode)int.Parse(a, CultureInfo.InvariantCulture))]),
                            ["DireccionOrigen"] = document.Seller.Address.Line1,
                            ["ComunaOrigen"] = settings?.Comuna
                        },
                        ["Receptor"] = new JsonObject
                        {
                            ["Rut"] = boleta && string.IsNullOrWhiteSpace(document.Buyer.VatId) ? "66666666-6" : SimpleApiRoute.Plain(document.Buyer.VatId),
                            ["RazonSocial"] = document.Buyer.Name,
                            ["Giro"] = customer?.EInvoicing?.ChileGiro,
                            ["Direccion"] = document.Buyer.Address.Line1,
                            ["Comuna"] = customer?.EInvoicing?.ChileComuna,
                            ["Ciudad"] = document.Buyer.Address.City
                        },
                        ["Totales"] = Totals(lines, type)
                    },
                    ["Detalles"] = new JsonArray([.. lines.Select(l => (JsonNode)l.Json)]),
                    ["Referencias"] = new JsonArray([.. References(data, document, choices)])
                },
                ["Certificado"] = new JsonObject { ["Rut"] = SimpleApiRoute.Plain(settings?.SignerRut) }
            };
        }

        private sealed record DteLine(JsonObject Json, long Amount, bool Exempt);

        // A boleta's lines carry the price with IVA, as the customer pays it; every other DTE's the price before IVA.
        private static decimal Factor(EInvoiceLine line, int type) =>
            DteTypes.IsBoleta(type) && !IsExempt(line, type) ? 1 + Iva / 100m : 1m;

        private static bool IsExempt(EInvoiceLine line, int type) => DteTypes.IsExempt(type) || (line.VatRate ?? 0m) == 0m;

        /// <summary>A line's amount as the DTE carries it before rounding to whole pesos: with IVA on a boleta, before it on any other DTE.</summary>
        public static decimal LineAmount(EInvoiceLine line, int type) => line.NetAmount * Factor(line, type);

        private static DteLine Line(EInvoiceLine line, int number, int type)
        {
            var exempt = IsExempt(line, type);
            var factor = Factor(line, type);
            var amount = Pesos(LineAmount(line, type));
            var json = new JsonObject
            {
                ["NumeroLinea"] = number,
                ["Nombre"] = Cut(line.Name, 80),
                ["Cantidad"] = line.Quantity,
                ["Precio"] = Math.Round(line.NetPrice * factor, 2, MidpointRounding.AwayFromZero),
                ["MontoItem"] = amount
            };
            if (!string.IsNullOrWhiteSpace(line.Description) && line.Description != line.Name)
                json["Descripcion"] = Cut(line.Description, 1000);
            if (exempt)
                json["IndicadorExento"] = 1;
            return new DteLine(json, amount, exempt);
        }

        /// <summary>The totals from the lines' own whole-peso amounts, which the SII checks them against; a boleta works its net back from the total.</summary>
        private static JsonObject Totals(IReadOnlyList<DteLine> lines, int type)
        {
            var exempt = lines.Where(l => l.Exempt).Sum(l => l.Amount);
            var taxed = lines.Where(l => !l.Exempt).Sum(l => l.Amount);
            var totals = new JsonObject();
            if (taxed == 0)
            {
                totals["MontoExento"] = exempt;
                totals["MontoTotal"] = exempt;
                return totals;
            }
            var net = DteTypes.IsBoleta(type) ? Pesos(taxed / (1 + Iva / 100m)) : taxed;
            var iva = DteTypes.IsBoleta(type) ? taxed - net : Pesos(net * Iva / 100m);
            totals["MontoNeto"] = net;
            if (exempt > 0)
                totals["MontoExento"] = exempt;
            totals["TasaIVA"] = Iva;
            totals["IVA"] = iva;
            totals["MontoTotal"] = net + iva + exempt;
            return totals;
        }

        // A note cites the DTE it changes with what it does to it (CodRef); an invoice cites what the customer asked for, such as a purchase order.
        private static IEnumerable<JsonNode> References(CompanyData data, EInvoiceDocument document, ChileInvoiceChoices? choices)
        {
            var number = 1;
            if (PeruChileDocuments.NoteFor(data, document) is { } note && PeruChileDocuments.InvoiceFor(data, document) is { } original)
            {
                var cited = original.EInvoice?.Chile;
                yield return new JsonObject
                {
                    ["NumeroLinea"] = number++,
                    ["TipoDocumento"] = (cited?.DteType ?? original.EInvoiceDetails?.Chile?.DteType ?? DteTypes.Factura).ToString(CultureInfo.InvariantCulture),
                    ["FolioReferencia"] = (cited?.Folio ?? ChileModule.FolioOf(original.InvoiceNumber) ?? 0).ToString(CultureInfo.InvariantCulture),
                    ["FechaDocumentoReferencia"] = original.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["CodigoReferencia"] = note.NoteReasonCode,
                    ["RazonReferencia"] = Cut(note.ReasonText ?? ChileBuyerActions.ReferenceCodes.FirstOrDefault(c => c.Code == note.NoteReasonCode)?.Name, 90)
                };
            }
            foreach (var reference in choices?.References ?? [])
            {
                yield return new JsonObject
                {
                    ["NumeroLinea"] = number++,
                    ["TipoDocumento"] = reference.Type,
                    ["FolioReferencia"] = reference.Folio,
                    ["FechaDocumentoReferencia"] = reference.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                };
            }
        }

        private static string? Cut(string? text, int length) => text is { } t && t.Length > length ? t[..length] : text;

        private static long Pesos(decimal amount) => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);
    }
}
