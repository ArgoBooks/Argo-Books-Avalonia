using System.Text.Json;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Tests.Services.SalesTax;

internal static class SalesTaxTestRules
{
    /// <summary>A fresh copy of a made-up rules file from Fixtures/SalesTax, so a test can change it freely.</summary>
    public static SalesTaxRules Fixture(string cc)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "SalesTax", $"{cc}.json");
        return JsonSerializer.Deserialize<SalesTaxRules>(File.ReadAllText(path), SalesTaxRulesFile.Options)
               ?? throw new InvalidOperationException($"Fixture {cc} is empty.");
    }

    public static byte[] Bytes(SalesTaxRules rules) => SalesTaxRulesFile.Write(rules);
}
