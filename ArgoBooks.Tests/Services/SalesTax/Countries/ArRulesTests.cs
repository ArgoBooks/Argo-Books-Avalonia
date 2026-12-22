using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class ArRulesTests
{
    private static string Folder()
    {
        string dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "tools", "ArgoBooks.SalesTaxRules")))
            dir = Directory.GetParent(dir)!.FullName;
        return Path.Combine(dir, "tools", "ArgoBooks.SalesTaxRules", "Countries", "AR");
    }

    // ARCA's calendar for 2027 (https://seti.afip.gob.ar/av/seleccionVencimientos.do) could not be read, so Argentina is dropped.
    [Fact]
    public void Argentina_IsDropped_BecauseNoOfficial2027IvaDueDatesWereAvailable()
    {
        (string Country, string Name, string State, string? Reason) status = SalesTaxRulesAssembler.Status(Folder());

        Assert.Equal("AR", status.Country);
        Assert.Equal("dropped", status.State);
        Assert.False(string.IsNullOrWhiteSpace(status.Reason));
        Assert.Null(SalesTaxRulesAssembler.Assemble(Folder()));
    }
}
