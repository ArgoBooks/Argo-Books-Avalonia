namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>One item of the declaración responsable: its letter, the Orden's descriptive text and Argo's answer.</summary>
public sealed record DeclarationItem(string Letter, string Text, string? Answer);

/// <summary>The declaración responsable Argo Books signs as producer for each version, in the order and wording of Orden HAC/1177/2024 article 15.1.</summary>
public static class VerifactuDeclaration
{
    public const string Title = "DECLARACIÓN RESPONSABLE DEL SISTEMA INFORMÁTICO DE FACTURACIÓN";

    public const string ProducerName = "Evan Di Placido";

    /// <summary>The country that issued the producer's identification, as IDOtro's CodigoPais takes it.</summary>
    public const string ProducerIdCountry = "CA";

    /// <summary>The kind of identification in the AEAT's list L7: 06 is another supporting document, here the CRA Business Number.</summary>
    public const string ProducerIdType = "06";

    // The owner types these four in here before setting SpainRelease.Ready, and SpainDeclarationTests fails while any is empty.

    /// <summary>The producer's Canada Revenue Agency Business Number (item 1.i), nine digits, which every record also carries.</summary>
    public static string? ProducerIdNumber { get; internal set; }

    /// <summary>The producer's full postal address (item 1.j).</summary>
    public static string? ProducerAddress { get; internal set; }

    /// <summary>The day the owner signs the declaration for this version (item 1.l).</summary>
    public static DateTime? SignedOn { get; internal set; }

    /// <summary>The town where the owner signs it (item 1.l).</summary>
    public static string? SignedPlace { get; internal set; }

    /// <summary>Whether the producer's details every record needs are filled in, without which no record can be made.</summary>
    public static bool HasProducerId => !string.IsNullOrWhiteSpace(ProducerIdNumber);

    /// <summary>Whether every detail the owner fills in is there, which switching Spain on needs.</summary>
    public static bool IsComplete => HasProducerId && !string.IsNullOrWhiteSpace(ProducerAddress) && SignedOn != null && !string.IsNullOrWhiteSpace(SignedPlace);

    /// <summary>The producer as the records' SistemaInformatico block names it: a Canadian Business Number, since the producer has no Spanish NIF.</summary>
    public static VerifactuParty Producer => new(ProducerName, null, ProducerIdCountry, ProducerIdType, ProducerIdNumber?.Trim());

    private static string? Identification => HasProducerId
        ? $"País de expedición: Canadá ({ProducerIdCountry}). Tipo de identificación: otro documento probatorio ({ProducerIdType}), número de empresa (Business Number) de la Agencia Tributaria de Canadá. Número: {ProducerIdNumber!.Trim()}."
        : null;

    private static string? SignedText => SignedOn is { } on && !string.IsNullOrWhiteSpace(SignedPlace)
        ? $"{on.ToString("d 'de' MMMM 'de' yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-ES"))}, {SignedPlace.Trim()}."
        : null;

    public static IReadOnlyList<DeclarationItem> Items(string version) =>
    [
        new("1.a)", "Nombre del sistema informático:", Verifactu.SystemName),
        new("1.b)", "Código identificador del sistema informático:", Verifactu.SystemId),
        new("1.c)", "Identificador completo de la versión del sistema informático:", version),
        new("1.d)", "Componentes, hardware y software, del sistema informático, junto con una breve descripción de lo que hace dicho sistema informático y de sus principales funcionalidades:",
            "Aplicación de escritorio para Windows, macOS y Linux, escrita en C# sobre .NET, que guarda los datos de cada empresa en un archivo en el equipo del usuario. "
            + "Emite facturas, facturas rectificativas y presupuestos, lleva los ingresos y gastos y prepara los modelos tributarios. "
            + "Por cada factura genera un registro de facturación encadenado al anterior y lo remite a la Agencia Tributaria por el servicio VERI*FACTU con el certificado electrónico del obligado tributario."),
        new("1.e)", "Indicación de si el sistema informático se ha producido de tal modo que, a los efectos de cumplir con el Reglamento, solo pueda funcionar exclusivamente como «VERI*FACTU»:", "Sí."),
        new("1.f)", "Indicación de si el sistema informático permite ser usado por varios obligados tributarios o por un mismo usuario para dar soporte a la facturación de varios obligados tributarios:",
            "Sí. Cada obligado tributario usa su propio archivo de empresa, con su propia cadena de registros."),
        new("1.g)", "Tipos de firma utilizados para firmar los registros de facturación y de evento en el caso de que el sistema informático no sea utilizado como «VERI*FACTU»:",
            "No aplica: el sistema solo funciona como «VERI*FACTU»."),
        new("1.h)", "Nombre y apellidos de la persona productora:", ProducerName),
        new("1.i)", "Identificación:", Identification),
        new("1.j)", "Dirección postal completa de contacto de la persona productora:", ProducerAddress),
        new("1.k)", "La persona productora del sistema informático, por medio de la presente declaración responsable, declara que el sistema informático indicado, en la versión indicada, cumple con lo dispuesto en el artículo 29.2.j) de la Ley 58/2003, de 17 de diciembre, General Tributaria, en el Reglamento que establece los requisitos que deben adoptar los sistemas y programas informáticos o electrónicos que soporten los procesos de facturación de empresarios y profesionales, y la estandarización de formatos de los registros de facturación, aprobado por el Real Decreto 1007/2023, de 5 de diciembre, en la Orden HAC/1177/2024, de 17 de octubre, y en la especificación técnica funcional y de formato publicada en la sede electrónica de la Agencia Estatal de Administración Tributaria.", null),
        new("1.l)", "Fecha y lugar de suscripción:", SignedText)
    ];
}
