namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>The DIAN code lists of Anexo Técnico 1.9 that Argo shows by name: fiscal responsibilities, payment means and the concepts of notes.</summary>
public static class DianCodes
{
    /// <summary>Table 13.2.6.1: the fiscal responsibilities from box 53 of the RUT.</summary>
    public static readonly IReadOnlyDictionary<string, string> Responsibilities = new Dictionary<string, string>
    {
        ["O-13"] = "Gran contribuyente",
        ["O-15"] = "Autorretenedor",
        ["O-23"] = "Agente de retención IVA",
        ["O-47"] = "Régimen simple de tributación",
        ["O-48"] = "Responsable de IVA",
        ["O-49"] = "No responsable de IVA",
        ["R-99-PN"] = "No aplica, otros",
    };

    /// <summary>Table 13.3.4.1: the forma de pago.</summary>
    public static readonly IReadOnlyDictionary<string, string> PaymentForms = new Dictionary<string, string>
    {
        ["1"] = "Contado",
        ["2"] = "Crédito",
    };

    /// <summary>Table 13.3.4.2: the medios de pago a small business uses.</summary>
    public static readonly IReadOnlyDictionary<string, string> PaymentMeans = new Dictionary<string, string>
    {
        ["10"] = "Efectivo",
        ["20"] = "Cheque",
        ["42"] = "Consignación bancaria",
        ["47"] = "Transferencia débito bancaria",
        ["48"] = "Tarjeta crédito",
        ["49"] = "Tarjeta débito",
        ["ZZZ"] = "Acuerdo mutuo",
    };

    /// <summary>Table 13.2.4: the concepts of a nota crédito.</summary>
    public static readonly IReadOnlyDictionary<string, string> CreditConcepts = new Dictionary<string, string>
    {
        ["1"] = "Devolución parcial de los bienes y/o no aceptación parcial del servicio",
        ["2"] = "Anulación de factura electrónica",
        ["3"] = "Rebaja o descuento parcial o total",
        ["4"] = "Ajuste de precio",
        ["5"] = "Descuento comercial por pronto pago",
        ["6"] = "Descuento comercial por volumen de ventas",
    };

    /// <summary>Table 13.2.5: the concepts of a nota débito.</summary>
    public static readonly IReadOnlyDictionary<string, string> DebitConcepts = new Dictionary<string, string>
    {
        ["1"] = "Intereses",
        ["2"] = "Gastos por cobrar",
        ["3"] = "Cambio del valor",
        ["4"] = "Otros",
    };

    /// <summary>The concepts of a nota de ajuste to a documento soporte (Resolución 000167 de 2021).</summary>
    public static readonly IReadOnlyDictionary<string, string> SupportAdjustmentConcepts = new Dictionary<string, string>
    {
        ["1"] = "Devolución parcial de los bienes y/o no aceptación parcial del servicio",
        ["2"] = "Anulación del documento soporte",
        ["3"] = "Rebaja o descuento parcial o total",
        ["4"] = "Ajuste de precio",
        ["5"] = "Otros",
    };

    /// <summary>Table 13.2.1: the identity documents people and companies are named by.</summary>
    public static readonly IReadOnlyDictionary<string, string> IdTypes = new Dictionary<string, string>
    {
        ["13"] = "Cédula de ciudadanía",
        ["22"] = "Cédula de extranjería",
        ["31"] = "NIT",
        ["41"] = "Pasaporte",
        ["42"] = "Documento de identificación extranjero",
        ["47"] = "PEP",
        ["48"] = "PPT",
    };

    public static string Named(IReadOnlyDictionary<string, string> list, string? code) =>
        code != null && list.TryGetValue(code, out string? name) ? $"{code} {name}" : code ?? string.Empty;
}
