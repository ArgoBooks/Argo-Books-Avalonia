namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>One item of the declaración responsable: its letter, the Orden's descriptive text and Argo's answer.</summary>
public sealed record DeclarationItem(string Letter, string Text, string? Answer);

/// <summary>The declaración responsable Argo Books signs as producer for each version, in the order and wording of Orden HAC/1177/2024 article 15.1.</summary>
public static class VerifactuDeclaration
{
    public const string Title = "DECLARACIÓN RESPONSABLE DEL SISTEMA INFORMÁTICO DE FACTURACIÓN";

    public const string ProducerName = "Evan Di Placido";

    /// <summary>The producer's identification number with its type and issuing country (item 1.i), which the owner supplies before release.</summary>
    public const string? ProducerId = null;

    /// <summary>The producer's full postal address (item 1.j), which the owner supplies before release.</summary>
    public const string? ProducerAddress = null;

    public static IReadOnlyList<DeclarationItem> Items(string version, DateTime signedOn, string? place) =>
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
        new("1.i)", "Identificación:", ProducerId),
        new("1.j)", "Dirección postal completa de contacto de la persona productora:", ProducerAddress),
        new("1.k)", "La persona productora del sistema informático, por medio de la presente declaración responsable, declara que el sistema informático indicado, en la versión indicada, cumple con lo dispuesto en el artículo 29.2.j) de la Ley 58/2003, de 17 de diciembre, General Tributaria, en el Reglamento que establece los requisitos que deben adoptar los sistemas y programas informáticos o electrónicos que soporten los procesos de facturación de empresarios y profesionales, y la estandarización de formatos de los registros de facturación, aprobado por el Real Decreto 1007/2023, de 5 de diciembre, en la Orden HAC/1177/2024, de 17 de octubre, y en la especificación técnica funcional y de formato publicada en la sede electrónica de la Agencia Estatal de Administración Tributaria.", null),
        new("1.l)", "Fecha y lugar de suscripción:", place == null ? null : $"{signedOn.ToString("d 'de' MMMM 'de' yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-ES"))}, {place}.")
    ];
}
