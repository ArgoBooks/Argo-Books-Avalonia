using System.Globalization;
using System.Xml.Linq;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>An invoice as VERI*FACTU identifies it: the issuer's NIF, the series and number, and the date of issue.</summary>
public sealed record VerifactuInvoiceId(string Nif, string Number, DateTime IssueDate);

/// <summary>A recipient, or the system's producer: a Spanish NIF, or another country's identification (IDOtro).</summary>
public sealed record VerifactuParty(string Name, string? Nif, string? CountryCode = null, string? IdType = null, string? Id = null);

/// <summary>The invoicing system block (SistemaInformatico) every record carries.</summary>
public sealed record VerifactuSystem(VerifactuParty Producer, string Version, string InstallationNumber, bool MultipleTaxpayers);

/// <summary>One row of the tax breakdown (DetalleDesglose): a taxed rate, an exemption or an operation outside Spanish VAT.</summary>
public sealed record VerifactuLine(string Regime, string? Qualification, string? Exemption, decimal? Rate, decimal Base, decimal? Cuota);

/// <summary>Everything an invoice record (RegistroAlta) holds.</summary>
public sealed class VerifactuAlta
{
    public required VerifactuInvoiceId Id { get; init; }
    public required string IssuerName { get; init; }
    public required string InvoiceType { get; init; }

    /// <summary>I for a correction by differences, S for one by substitution; only on R1 to R5.</summary>
    public string? RectificationType { get; init; }

    public List<VerifactuInvoiceId> Rectified { get; init; } = [];

    /// <summary>The corrected invoice's base and VAT, which a rectificativa by substitution states (ImporteRectificacion).</summary>
    public (decimal Base, decimal Cuota)? Replaced { get; init; }
    public required string Description { get; init; }
    public List<VerifactuParty> Recipients { get; init; } = [];
    public required List<VerifactuLine> Lines { get; init; }
    public decimal CuotaTotal { get; init; }
    public decimal ImporteTotal { get; init; }

    /// <summary>The record before this one and its fingerprint, or null for the business's first record.</summary>
    public (VerifactuInvoiceId Id, string Huella)? Previous { get; init; }

    public required VerifactuSystem System { get; init; }
    public required string RecordTime { get; init; }
    public bool Subsanacion { get; init; }
    public string? RechazoPrevio { get; init; }
}

/// <summary>Everything a cancellation record (RegistroAnulacion) holds.</summary>
public sealed class VerifactuAnulacion
{
    public required VerifactuInvoiceId Id { get; init; }
    public (VerifactuInvoiceId Id, string Huella)? Previous { get; init; }
    public required VerifactuSystem System { get; init; }
    public required string RecordTime { get; init; }
    public bool SinRegistroPrevio { get; init; }
    public string? RechazoPrevio { get; init; }
}

/// <summary>What the AEAT said about one record in a batch.</summary>
public sealed record VerifactuLineAnswer(string Nif, string Number, string IssueDate, bool Cancellation, string State, string? Code, string? Text, string? DuplicateState, string Xml);

/// <summary>The AEAT's answer to a batch: its receipt code, the wait before the next send, and each record's state.</summary>
public sealed record VerifactuAnswer(string? Csv, int WaitSeconds, string SendState, IReadOnlyList<VerifactuLineAnswer> Lines);

/// <summary>A SOAP fault: Client when the message has to be fixed, Server when the AEAT had a problem and it can be sent again.</summary>
public sealed record VerifactuFault(bool ServerSide, string Text);

/// <summary>Writes VERI*FACTU records and messages in the AEAT's schemas (SuministroLR.xsd, SuministroInformacion.xsd, ConsultaLR.xsd) and reads its answers.</summary>
public static class VerifactuXml
{
    private const string Base = "https://www2.agenciatributaria.gob.es/static_files/common/internet/dep/aplicaciones/es/aeat/tike/cont/ws/";
    public static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    public static readonly XNamespace Lr = Base + "SuministroLR.xsd";
    public static readonly XNamespace Sf = Base + "SuministroInformacion.xsd";
    public static readonly XNamespace Consulta = Base + "ConsultaLR.xsd";

    /// <summary>The version of the record design the records follow (IDVersion).</summary>
    public const string RecordVersion = "1.0";

    /// <summary>How many records one message may carry.</summary>
    public const int MaxRecords = 1000;

    /// <summary>The fingerprint of an invoice record, from the same texts its XML carries.</summary>
    public static string Huella(VerifactuAlta a) => Verifactu.AltaHuella(a.Id.Nif, a.Id.Number, a.Id.IssueDate, a.InvoiceType, a.CuotaTotal, a.ImporteTotal,
        a.Previous?.Huella, a.RecordTime);

    public static string Huella(VerifactuAnulacion a) => Verifactu.AnulacionHuella(a.Id.Nif, a.Id.Number, a.Id.IssueDate, a.Previous?.Huella, a.RecordTime);

    public static XElement Alta(VerifactuAlta a, string huella)
    {
        var record = new XElement(Sf + "RegistroAlta",
            new XElement(Sf + "IDVersion", RecordVersion),
            new XElement(Sf + "IDFactura",
                new XElement(Sf + "IDEmisorFactura", a.Id.Nif),
                new XElement(Sf + "NumSerieFactura", a.Id.Number),
                new XElement(Sf + "FechaExpedicionFactura", Verifactu.Date(a.Id.IssueDate))),
            new XElement(Sf + "NombreRazonEmisor", Cut(a.IssuerName, 120)));
        if (a.Subsanacion)
            record.Add(new XElement(Sf + "Subsanacion", "S"));
        if (a.RechazoPrevio != null)
            record.Add(new XElement(Sf + "RechazoPrevio", a.RechazoPrevio));
        record.Add(new XElement(Sf + "TipoFactura", a.InvoiceType));
        if (a.RectificationType != null)
            record.Add(new XElement(Sf + "TipoRectificativa", a.RectificationType));
        if (a.Rectified.Count > 0)
            record.Add(new XElement(Sf + "FacturasRectificadas", a.Rectified.Select(r => new XElement(Sf + "IDFacturaRectificada",
                new XElement(Sf + "IDEmisorFactura", r.Nif),
                new XElement(Sf + "NumSerieFactura", r.Number),
                new XElement(Sf + "FechaExpedicionFactura", Verifactu.Date(r.IssueDate))))));
        if (a.RectificationType == "S" && a.Replaced is { } replaced)
            record.Add(new XElement(Sf + "ImporteRectificacion",
                new XElement(Sf + "BaseRectificada", Verifactu.Amount(replaced.Base)),
                new XElement(Sf + "CuotaRectificada", Verifactu.Amount(replaced.Cuota))));
        record.Add(new XElement(Sf + "DescripcionOperacion", Cut(a.Description, 500)));
        if (a.Recipients.Count > 0)
            record.Add(new XElement(Sf + "Destinatarios", a.Recipients.Select(r => Party(Sf + "IDDestinatario", r))));
        record.Add(new XElement(Sf + "Desglose", a.Lines.Select(Line)));
        record.Add(new XElement(Sf + "CuotaTotal", Verifactu.Amount(a.CuotaTotal)),
            new XElement(Sf + "ImporteTotal", Verifactu.Amount(a.ImporteTotal)),
            Chain(a.Previous),
            SystemBlock(a.System),
            new XElement(Sf + "FechaHoraHusoGenRegistro", a.RecordTime),
            new XElement(Sf + "TipoHuella", "01"),
            new XElement(Sf + "Huella", huella));
        return record;
    }

    public static XElement Anulacion(VerifactuAnulacion a, string huella)
    {
        var record = new XElement(Sf + "RegistroAnulacion",
            new XElement(Sf + "IDVersion", RecordVersion),
            new XElement(Sf + "IDFactura",
                new XElement(Sf + "IDEmisorFacturaAnulada", a.Id.Nif),
                new XElement(Sf + "NumSerieFacturaAnulada", a.Id.Number),
                new XElement(Sf + "FechaExpedicionFacturaAnulada", Verifactu.Date(a.Id.IssueDate))));
        if (a.SinRegistroPrevio)
            record.Add(new XElement(Sf + "SinRegistroPrevio", "S"));
        if (a.RechazoPrevio != null)
            record.Add(new XElement(Sf + "RechazoPrevio", a.RechazoPrevio));
        record.Add(Chain(a.Previous),
            SystemBlock(a.System),
            new XElement(Sf + "FechaHoraHusoGenRegistro", a.RecordTime),
            new XElement(Sf + "TipoHuella", "01"),
            new XElement(Sf + "Huella", huella));
        return record;
    }

    /// <summary>The message that sends records: the header naming the business, then each record in its own RegistroFactura.</summary>
    public static XDocument Envelope(string issuerName, string nif, bool incident, IEnumerable<XElement> records)
    {
        var cabecera = new XElement(Lr + "Cabecera",
            new XElement(Sf + "ObligadoEmision",
                new XElement(Sf + "NombreRazon", Cut(issuerName, 120)),
                new XElement(Sf + "NIF", nif)));
        // Records that wait because the AEAT or the connection was down go with Incidencia S (Orden HAC/1177/2024 article 16.4).
        if (incident)
            cabecera.Add(new XElement(Sf + "RemisionVoluntaria", new XElement(Sf + "Incidencia", "S")));
        return Wrap(new XElement(Lr + "RegFactuSistemaFacturacion", cabecera,
            records.Select(r => new XElement(Lr + "RegistroFactura", new XElement(r)))), Lr);
    }

    /// <summary>The query for the business's records of one month, which Test connection sends to check the certificate and the NIF.</summary>
    public static XDocument Query(string issuerName, string nif, int year, int month) =>
        Wrap(new XElement(Consulta + "ConsultaFactuSistemaFacturacion",
            new XElement(Consulta + "Cabecera",
                new XElement(Sf + "IDVersion", RecordVersion),
                new XElement(Sf + "ObligadoEmision",
                    new XElement(Sf + "NombreRazon", Cut(issuerName, 120)),
                    new XElement(Sf + "NIF", nif))),
            new XElement(Consulta + "FiltroConsulta",
                new XElement(Consulta + "PeriodoImputacion",
                    new XElement(Sf + "Ejercicio", year.ToString("0000", CultureInfo.InvariantCulture)),
                    new XElement(Sf + "Periodo", month.ToString("00", CultureInfo.InvariantCulture)))),
            new XElement(Consulta + "DatosAdicionalesRespuesta",
                new XElement(Consulta + "MostrarSistemaInformatico", "S"))), Consulta);

    /// <summary>The records a query answer lists: number, fingerprint and the code of the system that made each.</summary>
    public static IReadOnlyList<(string Number, string? Huella, string? SystemId)> QueryRecords(XDocument answer) =>
        answer.Descendants().Where(e => e.Name.LocalName == "RegistroRespuestaConsultaFactuSistemaFacturacion").Select(record =>
        {
            var data = record.Elements().FirstOrDefault(e => e.Name.LocalName == "DatosRegistroFacturacion");
            var system = data?.Elements().FirstOrDefault(e => e.Name.LocalName == "SistemaInformatico");
            return (Child(record.Elements().FirstOrDefault(e => e.Name.LocalName == "IDFactura"), "NumSerieFactura") ?? string.Empty,
                Child(data, "Huella"), Child(system, "IdSistemaInformatico"));
        }).ToList();

    /// <summary>The SOAP fault in an answer, or null when it holds none.</summary>
    public static VerifactuFault? Fault(XDocument answer)
    {
        if (answer.Descendants().FirstOrDefault(e => e.Name.LocalName == "Fault") is not { } fault)
            return null;
        var code = fault.Elements().FirstOrDefault(e => e.Name.LocalName == "faultcode")?.Value ?? string.Empty;
        var text = fault.Elements().FirstOrDefault(e => e.Name.LocalName == "faultstring")?.Value ?? string.Empty;
        return new VerifactuFault(code.EndsWith("Server", StringComparison.OrdinalIgnoreCase), text.Trim());
    }

    /// <summary>Reads RespuestaRegFactuSistemaFacturacion, or returns null when the document isn't one.</summary>
    public static VerifactuAnswer? Answer(XDocument answer)
    {
        if (answer.Descendants().FirstOrDefault(e => e.Name.LocalName == "RespuestaRegFactuSistemaFacturacion") is not { } root)
            return null;
        var wait = int.TryParse(Child(root, "TiempoEsperaEnvio"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) ? seconds : 60;
        var lines = root.Elements().Where(e => e.Name.LocalName == "RespuestaLinea").Select(line =>
        {
            var id = line.Elements().FirstOrDefault(e => e.Name.LocalName == "IDFactura");
            var operation = line.Elements().FirstOrDefault(e => e.Name.LocalName == "Operacion");
            var duplicate = line.Elements().FirstOrDefault(e => e.Name.LocalName == "RegistroDuplicado");
            return new VerifactuLineAnswer(
                Child(id, "IDEmisorFactura") ?? string.Empty,
                Child(id, "NumSerieFactura") ?? string.Empty,
                Child(id, "FechaExpedicionFactura") ?? string.Empty,
                Child(operation, "TipoOperacion") == "Anulacion",
                Child(line, "EstadoRegistro") ?? string.Empty,
                Child(line, "CodigoErrorRegistro"),
                Child(line, "DescripcionErrorRegistro"),
                Child(duplicate, "EstadoRegistroDuplicado"),
                line.ToString(SaveOptions.DisableFormatting));
        }).ToList();
        return new VerifactuAnswer(Child(root, "CSV"), seconds > 0 ? wait : 60, Child(root, "EstadoEnvio") ?? string.Empty, lines);
    }

    /// <summary>Whether a query answer came back, with or without records, which shows the AEAT took the certificate and the NIF.</summary>
    public static bool IsQueryAnswer(XDocument answer) =>
        answer.Descendants().Any(e => e.Name.LocalName == "RespuestaConsultaFactuSistemaFacturacion");

    private static XDocument Wrap(XElement body, XNamespace main) =>
        new(new XDeclaration("1.0", "UTF-8", null),
            new XElement(Soap + "Envelope",
                new XAttribute(XNamespace.Xmlns + "soapenv", Soap),
                new XAttribute(XNamespace.Xmlns + (main == Lr ? "sfLR" : "sfLRC"), main),
                new XAttribute(XNamespace.Xmlns + "sf", Sf),
                new XElement(Soap + "Header"),
                new XElement(Soap + "Body", body)));

    private static XElement Party(XName name, VerifactuParty party)
    {
        var element = new XElement(name, new XElement(Sf + "NombreRazon", Cut(party.Name, 120)));
        if (party.Nif != null)
        {
            element.Add(new XElement(Sf + "NIF", party.Nif));
            return element;
        }
        var other = new XElement(Sf + "IDOtro");
        if (party.CountryCode != null)
            other.Add(new XElement(Sf + "CodigoPais", party.CountryCode));
        other.Add(new XElement(Sf + "IDType", party.IdType ?? "06"), new XElement(Sf + "ID", Cut(party.Id ?? string.Empty, 20)));
        element.Add(other);
        return element;
    }

    private static XElement Line(VerifactuLine line)
    {
        var detail = new XElement(Sf + "DetalleDesglose",
            new XElement(Sf + "Impuesto", "01"),
            new XElement(Sf + "ClaveRegimen", line.Regime));
        if (line.Exemption != null)
            detail.Add(new XElement(Sf + "OperacionExenta", line.Exemption));
        else
            detail.Add(new XElement(Sf + "CalificacionOperacion", line.Qualification));
        if (line.Rate is { } rate)
            detail.Add(new XElement(Sf + "TipoImpositivo", Verifactu.Amount(rate)));
        detail.Add(new XElement(Sf + "BaseImponibleOimporteNoSujeto", Verifactu.Amount(line.Base)));
        if (line.Cuota is { } cuota)
            detail.Add(new XElement(Sf + "CuotaRepercutida", Verifactu.Amount(cuota)));
        return detail;
    }

    private static XElement Chain((VerifactuInvoiceId Id, string Huella)? previous) =>
        previous is not { } before
            ? new XElement(Sf + "Encadenamiento", new XElement(Sf + "PrimerRegistro", "S"))
            : new XElement(Sf + "Encadenamiento", new XElement(Sf + "RegistroAnterior",
                new XElement(Sf + "IDEmisorFactura", before.Id.Nif),
                new XElement(Sf + "NumSerieFactura", before.Id.Number),
                new XElement(Sf + "FechaExpedicionFactura", Verifactu.Date(before.Id.IssueDate)),
                new XElement(Sf + "Huella", before.Huella)));

    private static XElement SystemBlock(VerifactuSystem system)
    {
        var element = Party(Sf + "SistemaInformatico", system.Producer);
        element.Add(
            new XElement(Sf + "NombreSistemaInformatico", Verifactu.SystemName),
            new XElement(Sf + "IdSistemaInformatico", Verifactu.SystemId),
            new XElement(Sf + "Version", Cut(system.Version, 50)),
            new XElement(Sf + "NumeroInstalacion", Cut(system.InstallationNumber, 100)),
            new XElement(Sf + "TipoUsoPosibleSoloVerifactu", "S"),
            new XElement(Sf + "TipoUsoPosibleMultiOT", "S"),
            new XElement(Sf + "IndicadorMultiplesOT", system.MultipleTaxpayers ? "S" : "N"));
        return element;
    }

    private static string? Child(XElement? parent, string name) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

    private static string Cut(string text, int length)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= length ? trimmed : trimmed[..length].TrimEnd();
    }
}
