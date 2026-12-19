using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>Turns one state's official local tax sources into that edition's local/{ST}.json.</summary>
public interface ILocalBuilder
{
    string State { get; }

    bool IsImplemented { get; }

    void Build(string sourcesFolder, string editionFolder, CensusFiles census);
}
