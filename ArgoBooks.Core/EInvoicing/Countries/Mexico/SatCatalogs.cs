namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>A code from one of the SAT's CFDI 4.0 catalogues, with its official Spanish name.</summary>
public sealed record SatCode(string Code, string Name);

/// <summary>A régimen from c_RegimenFiscal, with whether a person, a company or both can be under it.</summary>
public sealed record SatRegimen(string Code, string Name, bool ForPersons, bool ForCompanies, DateOnly? EndsOn = null);

/// <summary>A use from c_UsoCFDI, with the receiver régimenes the SAT allows it for.</summary>
public sealed record SatUse(string Code, string Name, IReadOnlySet<string> Regimenes);

/// <summary>The SAT catalogues the CFDI screens offer, as catCFDI_V_4_20261231.xls publishes them.</summary>
public static class SatCatalogs
{
    /// <summary>The RFC the SAT gives sales to the general public, which goes with régimen 616 and use S01.</summary>
    public const string GeneralPublicRfc = "XAXX010101000";

    public const string PaidInOne = "PUE";
    public const string PaidLater = "PPD";

    /// <summary>The forma de pago a PPD invoice carries while it is unpaid.</summary>
    public const string NotYetKnown = "99";

    public static IReadOnlyList<SatRegimen> Regimenes { get; } =
    [
        new("601", "General de Ley Personas Morales", false, true),
        new("603", "Personas Morales con Fines no Lucrativos", false, true),
        new("605", "Sueldos y Salarios e Ingresos Asimilados a Salarios", true, false),
        new("606", "Arrendamiento", true, false),
        new("607", "Régimen de Enajenación o Adquisición de Bienes", true, false),
        new("608", "Demás ingresos", true, false),
        new("610", "Residentes en el Extranjero sin Establecimiento Permanente en México", true, true),
        new("611", "Ingresos por Dividendos (socios y accionistas)", true, false),
        new("612", "Personas Físicas con Actividades Empresariales y Profesionales", true, false),
        new("614", "Ingresos por intereses", true, false),
        new("615", "Régimen de los ingresos por obtención de premios", true, false),
        new("616", "Sin obligaciones fiscales", true, false),
        new("620", "Sociedades Cooperativas de Producción que optan por diferir sus ingresos", false, true),
        new("621", "Incorporación Fiscal", true, false),
        new("622", "Actividades Agrícolas, Ganaderas, Silvícolas y Pesqueras", false, true),
        new("623", "Opcional para Grupos de Sociedades", false, true, new DateOnly(2027, 1, 1)),
        new("624", "Coordinados", false, true),
        new("625", "Régimen de las Actividades Empresariales con ingresos a través de Plataformas Tecnológicas", true, false),
        new("626", "Régimen Simplificado de Confianza", true, true)
    ];

    private static readonly HashSet<string> Business = ["601", "603", "606", "612", "620", "621", "622", "623", "624", "625", "626"];
    private static readonly HashSet<string> Personal = ["605", "606", "608", "611", "612", "614", "607", "615", "625"];
    private static readonly HashSet<string> Everyone = [.. Regimenes.Select(r => r.Code)];

    public static IReadOnlyList<SatUse> Uses { get; } =
    [
        new("G01", "Adquisición de mercancías", Business),
        new("G02", "Devoluciones, descuentos o bonificaciones", new HashSet<string>(Business) { "616" }),
        new("G03", "Gastos en general", Business),
        new("I01", "Construcciones", Business),
        new("I02", "Mobiliario y equipo de oficina por inversiones", Business),
        new("I03", "Equipo de transporte", Business),
        new("I04", "Equipo de computo y accesorios", Business),
        new("I05", "Dados, troqueles, moldes, matrices y herramental", Business),
        new("I06", "Comunicaciones telefónicas", Business),
        new("I07", "Comunicaciones satelitales", Business),
        new("I08", "Otra maquinaria y equipo", Business),
        new("D01", "Honorarios médicos, dentales y gastos hospitalarios", Personal),
        new("D02", "Gastos médicos por incapacidad o discapacidad", Personal),
        new("D03", "Gastos funerales", Personal),
        new("D04", "Donativos", Personal),
        new("D05", "Intereses reales efectivamente pagados por créditos hipotecarios (casa habitación)", Personal),
        new("D06", "Aportaciones voluntarias al SAR", Personal),
        new("D07", "Primas por seguros de gastos médicos", Personal),
        new("D08", "Gastos de transportación escolar obligatoria", Personal),
        new("D09", "Depósitos en cuentas para el ahorro, primas que tengan como base planes de pensiones", Personal),
        new("D10", "Pagos por servicios educativos (colegiaturas)", Personal),
        new("S01", "Sin efectos fiscales", Everyone)
    ];

    public static IReadOnlyList<SatCode> PaymentForms { get; } =
    [
        new("01", "Efectivo"),
        new("02", "Cheque nominativo"),
        new("03", "Transferencia electrónica de fondos"),
        new("04", "Tarjeta de crédito"),
        new("05", "Monedero electrónico"),
        new("06", "Dinero electrónico"),
        new("08", "Vales de despensa"),
        new("12", "Dación en pago"),
        new("13", "Pago por subrogación"),
        new("14", "Pago por consignación"),
        new("15", "Condonación"),
        new("17", "Compensación"),
        new("23", "Novación"),
        new("24", "Confusión"),
        new("25", "Remisión de deuda"),
        new("26", "Prescripción o caducidad"),
        new("27", "A satisfacción del acreedor"),
        new("28", "Tarjeta de débito"),
        new("29", "Tarjeta de servicios"),
        new("30", "Aplicación de anticipos"),
        new("31", "Intermediario pagos"),
        new(NotYetKnown, "Por definir")
    ];

    public static IReadOnlyList<SatCode> PaymentMethods { get; } =
    [
        new(PaidInOne, "Pago en una sola exhibición"),
        new(PaidLater, "Pago en parcialidades o diferido")
    ];

    /// <summary>The cancellation motives of Anexo 20's cancellation standard; 01 needs the replacing CFDI's UUID.</summary>
    public static IReadOnlyList<SatCode> CancellationMotives { get; } =
    [
        new("01", "Comprobante emitido con errores con relación"),
        new("02", "Comprobante emitido con errores sin relación"),
        new("03", "No se llevó a cabo la operación"),
        new("04", "Operación nominativa relacionada en una factura global")
    ];

    /// <summary>The product and service keys from c_ClaveProdServ that the product window offers.</summary>
    public static IReadOnlyList<SatCode> ProductKeys { get; } =
    [
        new("01010101", "No existe en el catálogo"),
        new("43211503", "Computadores notebook"),
        new("43211507", "Computadores de escritorio"),
        new("43211509", "Computadores de tableta"),
        new("50181900", "Pan, galletas y pastelitos dulces"),
        new("80101500", "Servicios de consultoría de negocios y administración corporativa"),
        new("80101507", "Servicios de asesoramiento sobre tecnologías de la información"),
        new("80141600", "Actividades de ventas y promoción de negocios"),
        new("81111500", "Ingeniería de software o hardware"),
        new("81112100", "Servicios de internet"),
        new("81112501", "Servicio de licencias del software del computador"),
        new("84111500", "Servicios contables"),
        new("84111506", "Servicios de facturación"),
        new("90101500", "Establecimientos para comer y beber"),
        new("90101600", "Servicios de banquetes y catering")
    ];

    /// <summary>A company's RFC has 12 characters and a person's 13.</summary>
    public static bool IsCompanyRfc(string? rfc) => rfc?.Trim().Length == 12;

    /// <summary>The régimenes an RFC can be under: a company's or a person's, or every one while the RFC is incomplete.</summary>
    public static IEnumerable<SatRegimen> RegimenesFor(string? rfc, DateOnly on)
    {
        var length = rfc?.Trim().Length ?? 0;
        return Regimenes.Where(r => (r.EndsOn == null || on < r.EndsOn)
            && (length == 12 ? r.ForCompanies : length == 13 ? r.ForPersons : true));
    }

    /// <summary>The uses the SAT allows a receiver under this régimen, or every use when none is set.</summary>
    public static IEnumerable<SatUse> UsesFor(string? regimen) =>
        string.IsNullOrWhiteSpace(regimen) ? Uses : Uses.Where(u => u.Regimenes.Contains(regimen));

    public static string? RegimenName(string? code) => Regimenes.FirstOrDefault(r => r.Code == code)?.Name;
    public static string? UseName(string? code) => Uses.FirstOrDefault(u => u.Code == code)?.Name;
    public static string? PaymentFormName(string? code) => PaymentForms.FirstOrDefault(f => f.Code == code)?.Name;
    public static string? PaymentMethodName(string? code) => PaymentMethods.FirstOrDefault(m => m.Code == code)?.Name;

    /// <summary>The last day to stamp the payment complement for a payment, the fifth calendar day of the next month (RMF 2027 rule 2.7.1.31).</summary>
    public static DateTime PaymentComplementDue(DateTime paidOn) => new DateTime(paidOn.Year, paidOn.Month, 5).AddMonths(1);

    /// <summary>True when cancelling needs the customer's yes: anything over MX$1,000 that isn't cancelled by the next business day (RMF 2027 rule 2.7.1.34).</summary>
    public static bool CancellationNeedsAcceptance(decimal total, DateTime issuedOn, DateTime today) =>
        total > 1000m && today.Date > NextBusinessDay(issuedOn.Date);

    /// <summary>The last day a CFDI can be cancelled: the end of the month the annual return for its year is due, March for a company and April for a person (CFF article 29-A).</summary>
    public static DateTime CancelBy(DateTime issuedOn, bool company) => new DateTime(issuedOn.Year + 1, company ? 3 : 4, 1).AddMonths(1).AddDays(-1);

    private static DateTime NextBusinessDay(DateTime day)
    {
        var next = day.AddDays(1);
        while (next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            next = next.AddDays(1);
        return next;
    }
}
