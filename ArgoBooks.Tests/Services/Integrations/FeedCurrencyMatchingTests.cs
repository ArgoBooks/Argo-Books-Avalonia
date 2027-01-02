using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>A Wise or Qonto line names its currency, so Bank Matching pairs it only with records in that currency.</summary>
public class FeedCurrencyMatchingTests
{
    private static readonly DateTime Day = new(2027, 1, 4);

    private static CompanyData Studio()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "GBP";
        data.Expenses.Add(new Expense { Id = "EXP-1", Total = 120m, Date = Day, Description = "Typewerk Berlin", OriginalCurrency = "GBP" });
        return data;
    }

    private static BankStatementLine Line(string? currency) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Date = Day,
        Amount = -120m,
        Description = "Typewerk Berlin",
        Currency = currency,
        MatchStatus = BankLineMatchStatus.Unmatched
    };

    [Theory]
    [InlineData("EUR", BankLineMatchStatus.Unmatched)]
    [InlineData("GBP", BankLineMatchStatus.Matched)]
    [InlineData(null, BankLineMatchStatus.Matched)]
    public void Line_MatchesOnlyAnExpenseInItsOwnCurrency(string? currency, BankLineMatchStatus expected)
    {
        var data = Studio();
        var line = Line(currency);

        new BankMatchingService().MatchDeterministic([line], data, new BankMatchingOptions());

        Assert.Equal(expected, line.MatchStatus);
    }

    [Fact]
    public void EuroLine_IsNotOfferedThePoundExpense()
    {
        var candidates = new BankMatchingService().FindCandidates(Line("EUR"), Studio(), new BankMatchingOptions());

        Assert.Empty(candidates);
    }
}
