using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class SalesTaxKindsTests
{
    [Theory]
    [InlineData("Meals", "meals")]
    [InlineData("Restaurants", "meals")]
    [InlineData("Food and Drink", "meals")]
    [InlineData("Client Entertainment", "entertainment")]
    [InlineData("Gas", "fuel")]
    [InlineData("Petrol", "fuel")]
    [InlineData("Business travel", "travel")]
    [InlineData("Gifts", "gifts")]
    [InlineData("Office supplies", null)]
    [InlineData("Gasket repairs", null)]
    public void GuessPurchaseKind(string category, string? expected) =>
        Assert.Equal(expected, SalesTaxKinds.GuessPurchaseKind(category));

    [Fact]
    public void TheVocabulariesAreFixed()
    {
        Assert.Equal(20, SalesTaxKinds.ProductKinds.Count);
        Assert.Contains("freshProduce", SalesTaxKinds.ProductKinds);
        Assert.Contains("clothing", SalesTaxKinds.ProductKinds);
        Assert.Contains("childrensClothing", SalesTaxKinds.ProductKinds);
        Assert.Equal(["general", "meals", "entertainment", "vehicles", "fuel", "travel", "gifts", "phone", "capital"], SalesTaxKinds.PurchaseKinds);
    }
}
