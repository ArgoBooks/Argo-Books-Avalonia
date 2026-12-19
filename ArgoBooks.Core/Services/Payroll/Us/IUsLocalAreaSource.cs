namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Looks up the local tax areas that apply to an address.</summary>
public interface IUsLocalAreaSource
{
    IReadOnlyList<UsLocalArea> ForZip(string zip);

    /// <summary>The areas the Census Bureau's geographies for an address fall in, keyed like "place:3918000" or "unsd:3904490".</summary>
    IReadOnlyList<UsLocalArea> ForCensus(IEnumerable<string> keys);

    UsLocalArea? Find(string id);

    /// <summary>Every current area in the state, by name, for the ones a ZIP code or address can't find.</summary>
    IReadOnlyList<UsLocalArea> ForState(string state);

    bool StateHasLocalTax(string state);
}
