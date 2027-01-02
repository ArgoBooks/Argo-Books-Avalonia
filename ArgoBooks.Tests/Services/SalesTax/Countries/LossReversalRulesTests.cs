using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

/// <summary>Which countries take back the purchase tax claimed on goods later lost, and for which of the app's loss reasons (docs/Calculations.md §17).</summary>
public class LossReversalRulesTests
{
    private const LostDamagedReason Lost = LostDamagedReason.Lost;
    private const LostDamagedReason Stolen = LostDamagedReason.Stolen;
    private const LostDamagedReason Damaged = LostDamagedReason.Damaged;
    private const LostDamagedReason Expired = LostDamagedReason.Expired;
    private const LostDamagedReason Other = LostDamagedReason.Other;

    private static LossReversalRule Rule(string cc) =>
        SalesTaxTestRules.Load(cc).Agencies.Select(a => a.LossReversal).OfType<LossReversalRule>().Single();

    [Theory(DisplayName = "The reasons each country takes the claim back for")]
    // CGST Act 2017 s.17(5)(h): goods lost, stolen, destroyed or written off, whatever the cause.
    [InlineData("IN", "2017-07-01", new[] { Damaged, Lost, Stolen, Expired, Other })]
    // VAT Law Art. 22(3), Implementing Regulations Art. 19: theft, loss, and mildew or spoiling through poor management; not natural disasters.
    [InlineData("CN", "2026-01-01", new[] { Lost, Stolen, Expired })]
    // KDV Law 3065 Art. 30(c) and GUT 2.4: any goods lost, spoiled or unusable, except to earthquake, flood or fire disasters.
    [InlineData("TR", "1985-01-01", new[] { Damaged, Lost, Stolen, Expired, Other })]
    // TUO Ley del IGV Art. 22: disappearance or loss, except force majeure, crimes against the business and proven shrinkage or spoilage.
    [InlineData("PE", "1999-01-01", new[] { Lost, Other })]
    // Estatuto Tributario Art. 486 paragraph: losses, theft or write-off of stock, even through force majeure.
    [InlineData("CO", "2012-12-26", new[] { Damaged, Lost, Stolen, Expired, Other })]
    // Tax Code Art. 198.5: stock stolen, or written off as lost or spoiled beyond the natural loss norms.
    [InlineData("UA", "2015-07-01", new[] { Damaged, Lost, Stolen, Expired, Other })]
    // Act 222/2004 §53(5): goods unlawfully taken by another person.
    [InlineData("SK", "2023-01-01", new[] { Stolen })]
    // ZDDS Art. 79(3) and 80(2): goods found short or destroyed, except force majeure, blameless accidents and expiry; theft included per Case C-550/11 PIGI.
    [InlineData("BG", "2007-01-01", new[] { Lost, Stolen, Other })]
    public void Reverses(string cc, string from, LostDamagedReason[] reasons)
    {
        LossReversalRule rule = Rule(cc);

        Assert.Equal(DateTime.Parse(from), rule.From);
        Assert.Equal(reasons.Order(), rule.Reasons.Order());
    }

    [Theory(DisplayName = "Countries that keep the claim on lost goods, or whose law taxes missing stock as a sale instead")]
    [InlineData("CA")]
    [InlineData("GB")]
    [InlineData("AU")]
    [InlineData("NZ")]
    [InlineData("DE")]
    [InlineData("FR")]
    [InlineData("JP")]
    [InlineData("TH")]
    [InlineData("ZA")]
    [InlineData("US")]
    public void Keeps(string cc) =>
        Assert.All(SalesTaxTestRules.Load(cc).Agencies, a => Assert.Null(a.LossReversal));

    [Fact]
    public void China_KeepsTheClaim_OnALossFoundBeforeItsRule()
    {
        LossReversalRule rule = Rule("CN");

        Assert.False(rule.Applies(Stolen, new DateTime(2025, 12, 31)));
        Assert.True(rule.Applies(Stolen, new DateTime(2026, 1, 1)));
        Assert.False(rule.Applies(Damaged, new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void AReasonTwice_OrNone_FailsValidation()
    {
        SalesTaxRules india = SalesTaxTestRules.Copy("IN");
        india.Agencies[0].LossReversal = new LossReversalRule { From = new DateTime(2017, 7, 1), Reasons = [Lost, Lost] };
        Assert.Contains(SalesTaxRulesValidator.Validate(india), p => p.Contains("loss reversal", StringComparison.OrdinalIgnoreCase));

        india.Agencies[0].LossReversal = new LossReversalRule { From = new DateTime(2017, 7, 1), Reasons = [] };
        Assert.Contains(SalesTaxRulesValidator.Validate(india), p => p.Contains("loss reversal", StringComparison.OrdinalIgnoreCase));
    }
}
