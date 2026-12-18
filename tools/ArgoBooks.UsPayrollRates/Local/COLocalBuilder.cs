using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

public class COLocalBuilder : ILocalBuilder
{
    public string State => "CO";

    public bool IsImplemented => false;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census) =>
        throw new NotImplementedException("The Colorado local builder is not written yet.");
}
