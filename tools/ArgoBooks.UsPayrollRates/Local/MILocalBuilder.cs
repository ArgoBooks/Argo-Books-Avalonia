using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

public class MILocalBuilder : ILocalBuilder
{
    public string State => "MI";

    public bool IsImplemented => false;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census) =>
        throw new NotImplementedException("The Michigan local builder is not written yet.");
}
