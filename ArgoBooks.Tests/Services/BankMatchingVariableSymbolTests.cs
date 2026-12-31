using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Money in whose Czech variable symbol is an invoice's number goes to that invoice's record before amounts and dates are compared.</summary>
public class BankMatchingVariableSymbolTests
{
    private static readonly DateTime PaidOn = new(2027, 11, 12);

    private static BankStatementLine Line(string id, decimal amount, string? variableSymbol, DateTime? date = null) => new()
    {
        Id = id, Date = date ?? PaidOn, Amount = amount, Description = "Taneční studio Rytmus z.s.", VariableSymbol = variableSymbol,
        MatchStatus = BankLineMatchStatus.Unmatched
    };

    /// <summary>Two invoices of the same amount issued the same day, each with its sale, so amount and date alone can't tell them apart.</summary>
    private static CompanyData Books()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Czechia";
        foreach (var (invoice, number, revenue) in new[] { ("INV-1", "FV-2027-039", "REV-1"), ("INV-2", "FV-2027-040", "REV-2") })
        {
            data.Invoices.Add(new Invoice
            {
                Id = invoice, InvoiceNumber = number, Total = 12_500m, IssueDate = new DateTime(2027, 11, 2), Status = InvoiceStatus.Sent
            });
            data.Revenues.Add(new Revenue { Id = revenue, InvoiceId = invoice, Total = 12_500m, Date = new DateTime(2027, 11, 2), Description = "Kurzy" });
        }
        return data;
    }

    private static BankMatchingResult Match(CompanyData data, params BankStatementLine[] lines) =>
        new BankMatchingService().MatchDeterministic(lines, data, new BankMatchingOptions());

    [Fact]
    public void TheSymbolPicksTheInvoicesSaleAmongEqualAmounts()
    {
        var data = Books();
        var line = Line("L1", 12_500m, "2027040");

        var result = Match(data, line);

        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal(BookRecordType.Revenue, line.MatchedRecordType);
        Assert.Equal("REV-2", line.MatchedRecordId);
        Assert.Equal(1.0, line.MatchConfidence);
        Assert.Equal(1, result.AutoMatchedCount);
        Assert.True(data.Revenues[1].BankMatched);
        Assert.False(data.Revenues[0].BankMatched);
    }

    [Fact]
    public void TheSymbolOutweighsADateFarFromTheInvoice()
    {
        var data = Books();
        data.Revenues[0].Date = PaidOn;
        var line = Line("L1", 12_500m, "2027040", PaidOn.AddDays(20));

        Match(data, line);

        Assert.Equal("REV-2", line.MatchedRecordId);
    }

    [Fact]
    public void ALineWithoutASymbol_DoesNotTakeTheSaleALaterLinesSymbolNames()
    {
        var data = Books();
        var plain = Line("L1", 12_500m, null);
        var named = Line("L2", 12_500m, "2027039");

        Match(data, plain, named);

        Assert.Equal("REV-1", named.MatchedRecordId);
        Assert.NotEqual("REV-1", plain.MatchedRecordId);
    }

    [Fact]
    public void APartPayment_IsOfferedForItsInvoiceFirst_ButNotMatchedWithoutTheUser()
    {
        var data = Books();
        var line = Line("L1", 5_000m, "2027039");

        var result = Match(data, line);

        Assert.Equal(BankLineMatchStatus.Suggested, line.MatchStatus);
        var first = result.CandidatesByLineId["L1"][0];
        Assert.Equal(("REV-1", MatchReason.VariableSymbol, 1.0), (first.RecordId, first.Reason, first.Confidence));
        Assert.False(first.IsAutoMatch);
        Assert.False(data.Revenues[0].BankMatched);
    }

    [Fact]
    public void APartPaymentRecordedInTheBooks_IsMatchedToThatPayment()
    {
        var data = Books();
        data.Payments.Add(new Payment { Id = "PAY-1", InvoiceId = "INV-1", Amount = 5_000m, Date = PaidOn });
        var options = new BankMatchingOptions();
        options.Scope.Add(BookRecordType.Payment);
        var line = Line("L1", 5_000m, "2027039");

        new BankMatchingService().MatchDeterministic([line], data, options);

        Assert.Equal((BookRecordType.Payment, "PAY-1"), (line.MatchedRecordType, line.MatchedRecordId));
    }

    [Fact]
    public void ASymbolThatFitsNoInvoice_IsLeftToTheUsualMatching()
    {
        var data = Books();
        data.Revenues.RemoveAt(1);
        var line = Line("L1", 12_500m, "99887766", new DateTime(2027, 11, 2));

        Match(data, line);

        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal("REV-1", line.MatchedRecordId);
    }

    [Fact]
    public void ASecondPaymentOfAnInvoiceAlreadyMatched_IsNotGivenToAnotherInvoiceOfTheSameAmount()
    {
        var data = Books();
        var first = Line("L1", 12_500m, "2027039", new DateTime(2027, 11, 2));
        var again = Line("L2", 12_500m, "2027039", new DateTime(2027, 11, 2));

        Match(data, first, again);

        Assert.Equal("REV-1", first.MatchedRecordId);
        Assert.NotEqual(BankLineMatchStatus.Matched, again.MatchStatus);
        Assert.False(data.Revenues[1].BankMatched);
    }

    [Fact]
    public void TwoInvoicesWhoseNumbersGiveTheSameSymbol_AreBothOffered()
    {
        var data = Books();
        data.Invoices[1].InvoiceNumber = "2027039";
        var line = Line("L1", 12_500m, "2027039");

        var result = Match(data, line);

        Assert.Equal(BankLineMatchStatus.Suggested, line.MatchStatus);
        Assert.Equal(["REV-1", "REV-2"], result.CandidatesByLineId["L1"].Take(2).Select(c => c.RecordId));
    }

    [Fact]
    public void MoneyOutAndDraftInvoices_AreNotMatchedBySymbol()
    {
        var data = Books();
        data.Invoices[1].Status = InvoiceStatus.Draft;
        var payout = Line("L1", -12_500m, "2027039");
        var draft = Line("L2", 12_500m, "2027040", PaidOn.AddDays(20));

        var result = Match(data, payout, draft);

        Assert.Equal(BankLineMatchStatus.Unmatched, payout.MatchStatus);
        Assert.NotEqual("REV-2", draft.MatchedRecordId);
        Assert.False(result.CandidatesByLineId.TryGetValue("L2", out var offered) && offered.Any(c => c.Reason == MatchReason.VariableSymbol));
    }
}
