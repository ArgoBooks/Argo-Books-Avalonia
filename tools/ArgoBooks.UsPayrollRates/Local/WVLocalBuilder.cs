using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

public class WVLocalBuilder : ILocalBuilder
{
    public string State => "WV";

    public bool IsImplemented => false;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census) =>
        throw new NotImplementedException("The West Virginia local builder is not written yet.");
}
