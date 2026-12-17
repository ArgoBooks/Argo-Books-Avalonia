using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Enums;

/// <summary>What sort of payee a contractor is, which decides the tax number it carries and the slip it gets.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContractorKind
{
    Person,
    Business,
    Corporation
}
