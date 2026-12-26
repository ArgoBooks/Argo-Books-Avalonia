namespace ArgoBooks.UsPayrollRates.Local;

public static class LocalBuilders
{
    public static IReadOnlyList<ILocalBuilder> All { get; } =
    [
        new ALLocalBuilder(),
        new COLocalBuilder(),
        new DELocalBuilder(),
        new INLocalBuilder(),
        new KYLocalBuilder(),
        new MDLocalBuilder(),
        new MILocalBuilder(),
        new MOLocalBuilder(),
        new NYLocalBuilder(),
        new OHLocalBuilder(),
        new ORLocalBuilder(),
        new PALocalBuilder(),
        new WVLocalBuilder(),
    ];
}
