namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Every withholding class, one for each of the 41 states and DC that tax wages.</summary>
public sealed class UsStateWithholdingRegistry : IUsStateWithholdingSource
{
    public static IReadOnlyList<IUsStateWithholding> All { get; } =
    [
        new AlWithholding(),
        new AzWithholding(),
        new ArWithholding(),
        new CaWithholding(),
        new CoWithholding(),
        new CtWithholding(),
        new DeWithholding(),
        new DcWithholding(),
        new GaWithholding(),
        new HiWithholding(),
        new IdWithholding(),
        new IlWithholding(),
        new InWithholding(),
        new IaWithholding(),
        new KsWithholding(),
        new KyWithholding(),
        new LaWithholding(),
        new MeWithholding(),
        new MdWithholding(),
        new MaWithholding(),
        new MiWithholding(),
        new MnWithholding(),
        new MsWithholding(),
        new MoWithholding(),
        new MtWithholding(),
        new NeWithholding(),
        new NjWithholding(),
        new NmWithholding(),
        new NyWithholding(),
        new NcWithholding(),
        new NdWithholding(),
        new OhWithholding(),
        new OkWithholding(),
        new OrWithholding(),
        new PaWithholding(),
        new RiWithholding(),
        new ScWithholding(),
        new UtWithholding(),
        new VtWithholding(),
        new VaWithholding(),
        new WvWithholding(),
        new WiWithholding(),
    ];

    public IUsStateWithholding? For(string state) =>
        All.FirstOrDefault(s => string.Equals(s.State, state?.Trim(), StringComparison.OrdinalIgnoreCase));
}
