using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>Whether a code classifies goods (an HSN code) or services (a SAC code, which always starts 99).</summary>
public enum HsnKind
{
    Goods,
    Services
}

/// <summary>What is wrong with the HSN or SAC code on a product, if anything.</summary>
public enum HsnCodeCheck
{
    Ok,
    Missing,
    NotInList,
    WrongKind,
    TooFewDigits
}

/// <summary>An HSN code for goods or a SAC code for services, with the description the official list gives it.</summary>
/// <param name="Code">Four to eight digits, such as "9401" or "940161".</param>
/// <param name="Description">The official description.</param>
public sealed record HsnCode(string Code, string Description)
{
    /// <summary>Argo Books' own name for the code in 30 characters or fewer, such as "Seats", or null to cut the description down.</summary>
    public string? ShortName { get; init; }

    /// <summary>Everyday words people search for this code by, such as "chair" for 9401, in lower case.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];

    public HsnKind Kind => Code.StartsWith("99", StringComparison.Ordinal) ? HsnKind.Services : HsnKind.Goods;

    /// <summary>The description GSTR-1's HSN summary takes, which allows 30 characters.</summary>
    public string ReturnDescription => ShortName ?? HsnCatalog.CutForReturn(Description);

    public override string ToString() => Code;
}
