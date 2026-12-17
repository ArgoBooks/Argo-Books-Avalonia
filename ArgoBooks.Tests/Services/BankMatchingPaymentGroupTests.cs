using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class BankMatchingPaymentGroupTests
{
    private static readonly DateTime PaidOn = new(2026, 12, 10);

    private static CompanyData GroupedCompany()
    {
        var data = new CompanyData();
        data.Invoices.Add(new Invoice { Id = "INV-A", InvoiceNumber = "INV-019", Total = 1746.13m, CustomerId = "CUS-1" });
        data.Invoices.Add(new Invoice { Id = "INV-B", InvoiceNumber = "INV-021", Total = 3218.25m, CustomerId = "CUS-1" });
        data.Payments.Add(new Payment { Id = "PAY-001", GroupId = "PAY-001", InvoiceId = "INV-A", CustomerId = "CUS-1", Date = PaidOn, Amount = 1746.13m });
        data.Payments.Add(new Payment { Id = "PAY-002", GroupId = "PAY-001", InvoiceId = "INV-B", CustomerId = "CUS-1", Date = PaidOn, Amount = 3218.25m });
        return data;
    }

    private static BankStatementLine Deposit(decimal amount) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Date = new DateTime(2026, 12, 11),
        Amount = amount,
        Description = "DEPOSIT",
        MatchStatus = BankLineMatchStatus.Unmatched
    };

    private static BankMatchingOptions Options() => new() { Scope = [BookRecordType.Payment] };

    private static BankMatchingResult Run(BankStatementLine line, CompanyData data) =>
        new BankMatchingService().MatchDeterministic([line], data, Options());

    private static BankMatchCandidate Confirm(BankStatementLine line, CompanyData data, BankMatchingService service)
    {
        var best = service.FindCandidates(line, data, Options()).First();
        Assert.True(service.ConfirmMatch(line, best, data));
        return best;
    }

    [Fact]
    public void ADeposit_IsSuggestedTheWholeGroup()
    {
        var data = GroupedCompany();
        var line = Deposit(4964.38m);

        var result = Run(line, data);

        var best = result.CandidatesByLineId[line.Id].First();
        Assert.Equal(BookRecordType.Payment, best.RecordType);
        Assert.Equal("PAY-001", best.RecordId);
        Assert.Equal(4964.38m, best.RecordAmount);
    }

    [Fact]
    public void ConfirmingTheGroup_MatchesEveryPart_AndUnlinkingFreesThem()
    {
        var data = GroupedCompany();
        var line = Deposit(4964.38m);
        var service = new BankMatchingService();
        Run(line, data);

        Confirm(line, data, service);

        Assert.All(data.Payments, p =>
        {
            Assert.True(p.BankMatched);
            Assert.Equal(line.Id, p.BankMatchedLineId);
        });

        service.UnlinkMatch(line, data);

        Assert.All(data.Payments, p => Assert.False(p.BankMatched));
    }

    [Fact]
    public void AMatchedGroup_StaysMatchedOnTheNextRun()
    {
        var data = GroupedCompany();
        var line = Deposit(4964.38m);
        var service = new BankMatchingService();
        Run(line, data);
        Confirm(line, data, service);

        service.MatchDeterministic([line], data, Options());

        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal("PAY-001", line.MatchedRecordId);
        Assert.All(data.Payments, p => Assert.True(p.BankMatched));
    }

    [Fact]
    public void AGroupWhosePartsAreAllDeleted_FreesItsLine()
    {
        var data = GroupedCompany();
        var line = Deposit(4964.38m);
        var service = new BankMatchingService();
        Run(line, data);
        Confirm(line, data, service);

        data.Payments.Clear();
        service.MatchDeterministic([line], data, Options());

        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus);
    }

    [Fact]
    public void AGroupWithoutItsFirstPart_StillMatches()
    {
        var data = GroupedCompany();
        var line = Deposit(4964.38m);
        var service = new BankMatchingService();
        Run(line, data);
        Confirm(line, data, service);

        data.Payments.RemoveAll(p => p.Id == "PAY-001");
        service.MatchDeterministic([line], data, Options());

        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal("PAY-001", line.MatchedRecordId);
        Assert.True(data.Payments.Single(p => p.Id == "PAY-002").BankMatched);
    }

    [Fact]
    public void APaymentRecordedAlone_StillMatchesByItsOwnId()
    {
        var data = GroupedCompany();
        data.Payments.Add(new Payment { Id = "PAY-003", InvoiceId = "INV-A", CustomerId = "CUS-1", Date = PaidOn, Amount = 50m });
        var line = Deposit(50m);

        var result = Run(line, data);

        Assert.Equal("PAY-003", result.CandidatesByLineId.GetValueOrDefault(line.Id)?.First().RecordId ?? line.MatchedRecordId);
    }

    private static CompanyData DefaultScopeCompany()
    {
        var data = GroupedCompany();
        data.Revenues.Add(new Revenue { Id = "REV-A", InvoiceId = "INV-A", Total = 1746.13m, Date = PaidOn, Description = "INV-019" });
        data.Revenues.Add(new Revenue { Id = "REV-B", InvoiceId = "INV-B", Total = 3218.25m, Date = PaidOn, Description = "INV-021" });
        return data;
    }

    [Fact]
    public void DefaultScope_OffersTheGroupForTheDeposit()
    {
        var data = DefaultScopeCompany();
        var line = Deposit(4964.38m);

        var result = new BankMatchingService().MatchDeterministic([line], data, new BankMatchingOptions());

        var best = result.CandidatesByLineId[line.Id].First();
        Assert.Equal(BookRecordType.Payment, best.RecordType);
        Assert.Equal("PAY-001", best.RecordId);
        Assert.Equal(4964.38m, best.RecordAmount);
    }

    [Fact]
    public void DefaultScope_DoesNotOfferTheSalesOfAGroupsInvoices()
    {
        var data = DefaultScopeCompany();
        var line = Deposit(1746.13m);

        var result = new BankMatchingService().MatchDeterministic([line], data, new BankMatchingOptions());

        Assert.DoesNotContain(result.CandidatesByLineId.GetValueOrDefault(line.Id) ?? [], c => c.RecordType == BookRecordType.Revenue);
        Assert.NotEqual("REV-A", line.MatchedRecordId);
    }

    [Fact]
    public void DefaultScope_StillOffersTheSaleOfAnInvoiceWithNoGroupedPayment()
    {
        var data = DefaultScopeCompany();
        data.Invoices.Add(new Invoice { Id = "INV-C", InvoiceNumber = "INV-024", Total = 2665.64m, CustomerId = "CUS-1" });
        data.Revenues.Add(new Revenue { Id = "REV-C", InvoiceId = "INV-C", Total = 2665.64m, Date = PaidOn, Description = "INV-024" });
        data.Payments.Add(new Payment { Id = "PAY-004", InvoiceId = "INV-C", CustomerId = "CUS-1", Date = PaidOn, Amount = 2665.64m });
        var line = Deposit(2665.64m);

        var result = new BankMatchingService().MatchDeterministic([line], data, new BankMatchingOptions());

        var offered = result.CandidatesByLineId.GetValueOrDefault(line.Id) ?? [];
        Assert.True(offered.Any(c => c.RecordType == BookRecordType.Revenue && c.RecordId == "REV-C") ||
                    (line.MatchedRecordType == BookRecordType.Revenue && line.MatchedRecordId == "REV-C"));
    }

    [Fact]
    public void DefaultScope_OffersALaterPaymentOnAnInvoiceAGroupPartlyPaid()
    {
        var data = DefaultScopeCompany();
        data.Payments.Add(new Payment { Id = "PAY-003", InvoiceId = "INV-B", CustomerId = "CUS-1", Date = PaidOn.AddDays(10), Amount = 964.38m });
        var line = Deposit(964.38m);
        var service = new BankMatchingService();

        var offered = service.FindCandidates(line, data, new BankMatchingOptions());

        var candidate = Assert.Single(offered, c => c.RecordId == "PAY-003");
        Assert.Equal(BookRecordType.Payment, candidate.RecordType);
        Assert.Single(service.GetManualMatchOptions(line, data, new BankMatchingOptions()), o => o.RecordId == "PAY-003");

        Assert.True(service.ConfirmMatch(line, candidate, data));
        Assert.True(data.Payments.Single(p => p.Id == "PAY-003").BankMatched);
        Assert.False(data.Payments.First(p => p.Id == "PAY-001").BankMatched);
    }

    [Fact]
    public void BothScopes_OfferALaterPaymentOnce()
    {
        var data = DefaultScopeCompany();
        data.Payments.Add(new Payment { Id = "PAY-003", InvoiceId = "INV-B", CustomerId = "CUS-1", Date = PaidOn.AddDays(10), Amount = 964.38m });
        var options = new BankMatchingOptions { Scope = [BookRecordType.Revenue, BookRecordType.Payment] };

        var manual = new BankMatchingService().GetManualMatchOptions(Deposit(964.38m), data, options);

        Assert.Single(manual, o => o.RecordId == "PAY-003");
    }
}
