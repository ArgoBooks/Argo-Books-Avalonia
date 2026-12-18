using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

public class NYLocalBuilder : ILocalBuilder
{
    public string State => "NY";

    public bool IsImplemented => false;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census) =>
        throw new NotImplementedException("The New York local builder is not written yet.");
}
