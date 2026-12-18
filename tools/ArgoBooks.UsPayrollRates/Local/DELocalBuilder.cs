using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

public class DELocalBuilder : ILocalBuilder
{
    public string State => "DE";

    public bool IsImplemented => false;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census) =>
        throw new NotImplementedException("The Delaware local builder is not written yet.");
}
