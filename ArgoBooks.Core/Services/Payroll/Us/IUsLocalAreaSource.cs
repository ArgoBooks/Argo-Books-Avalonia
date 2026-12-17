namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Looks up the local tax areas that apply to an address.</summary>
public interface IUsLocalAreaSource
{
    IReadOnlyList<UsLocalArea> ForZip(string zip);

    UsLocalArea? Find(string id);

    bool StateHasLocalTax(string state);
}
