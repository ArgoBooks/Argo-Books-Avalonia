using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class IdRulesTests
{
    private static string Folder()
    {
        string dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "tools", "ArgoBooks.SalesTaxRules")))
            dir = Directory.GetParent(dir)!.FullName;
        return Path.Combine(dir, "tools", "ArgoBooks.SalesTaxRules", "Countries", "ID");
    }

    // UU 28/2007 is the only due date source saved and it is the 2007 amending law, so Indonesia is dropped.
    [Fact]
    public void Indonesia_IsDropped_BecauseNoCurrentVatDueDateSourceWasAvailable()
    {
        (string Country, string Name, string State, string? Reason) status = SalesTaxRulesAssembler.Status(Folder());

        Assert.Equal("ID", status.Country);
        Assert.Equal("dropped", status.State);
        Assert.False(string.IsNullOrWhiteSpace(status.Reason));
        Assert.Null(SalesTaxRulesAssembler.Assemble(Folder()));
    }
}
