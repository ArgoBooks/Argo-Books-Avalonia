using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>A statement line that carries a UPI payment's 12-digit UTR goes to the payment recorded with that reference before amounts and dates are compared.</summary>
public class BankMatchingUpiReferenceTests
{
    private const string CafeUtr = "436812045781";
    private const string GoaUtr = "436812099902";
    private static readonly DateTime PaidOn = new(2027, 1, 4);

    private static CompanyData Company(string country = "India")
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        return data;
    }

    private static BankStatementLine Line(string id, decimal amount, string description) => new()
    {
        Id = id, Date = PaidOn, Amount = amount, Description = description, MatchStatus = BankLineMatchStatus.Unmatched
    };

    /// <summary>Two invoices of the same amount, each with its sale and a UPI payment, so amount and date alone can't tell them apart.</summary>
    private static CompanyData Books(string country = "India")
    {
        var data = Company(country);
        foreach (var (invoice, revenue, payment, utr) in new[]
                 {
                     ("INV/26-27/0438", "REV-1", "PAY-1", CafeUtr),
                     ("INV/26-27/0440", "REV-2", "PAY-2", GoaUtr)
                 })
        {
            data.Invoices.Add(new Invoice { Id = invoice, InvoiceNumber = invoice, Total = 42_480m, IssueDate = new DateTime(2026, 12, 21) });
            data.Revenues.Add(new Revenue { Id = revenue, InvoiceId = invoice, Total = 42_480m, Date = new DateTime(2026, 12, 21), Description = "Bar stools" });
            data.Payments.Add(new Payment
            {
                Id = payment, InvoiceId = invoice, Amount = 42_480m, Date = PaidOn, PaymentMethod = PaymentMethod.Upi, ReferenceNumber = utr
            });
        }
        return data;
    }

    [Fact]
    public void TheUtrPicksTheSaleItsPaymentPaidAmongEqualAmounts()
    {
        var data = Books();
        var line = Line("L1", 42_480m, $"UPI/{GoaUtr}/GOA COASTAL RESORTS/goacoastal@okicici/Payment");

        var result = new BankMatchingService().MatchDeterministic([line], data, new BankMatchingOptions());

        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Equal(BookRecordType.Revenue, line.MatchedRecordType);
        Assert.Equal("REV-2", line.MatchedRecordId);
        Assert.Equal(1, result.AutoMatchedCount);
        Assert.True(data.Revenues[1].BankMatched);
        Assert.False(data.Revenues[0].BankMatched);
    }

    [Fact]
    public void ALineWithoutAUtrDoesNotTakeTheSaleALaterLinesUtrNames()
    {
        var data = Books();
        var plain = Line("L1", 42_480m, "CASH DEPOSIT");
        var withUtr = Line("L2", 42_480m, $"UPI/{CafeUtr}/CAFE MOCHA HOSP/cafemocha@okhdfcbank/Payment");

        new BankMatchingService().MatchDeterministic([plain, withUtr], data, new BankMatchingOptions());

        Assert.Equal("REV-1", withUtr.MatchedRecordId);
        Assert.NotEqual("REV-1", plain.MatchedRecordId);
    }

    [Fact]
    public void AUtrWhoseSaleIsForADifferentAmountIsLeftToTheUsualMatching()
    {
        var data = Books();
        data.Payments[0].Amount = 20_000m;
        var line = Line("L1", 20_000m, $"UPI/{CafeUtr}/CAFE MOCHA HOSP/cafemocha@okhdfcbank/Part payment");

        new BankMatchingService().MatchDeterministic([line], data, new BankMatchingOptions());

        Assert.NotEqual(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.False(data.Revenues[0].BankMatched);
    }

    [Fact]
    public void AGroupedPaymentIsMatchedAsItsGroup()
    {
        var data = Books();
        data.Payments.Clear();
        data.Payments.Add(new Payment { Id = "PAY-1", GroupId = "PAY-1", InvoiceId = "INV/26-27/0438", Amount = 42_480m, Date = PaidOn, PaymentMethod = PaymentMethod.Upi, ReferenceNumber = CafeUtr });
        data.Payments.Add(new Payment { Id = "PAY-2", GroupId = "PAY-1", InvoiceId = "INV/26-27/0440", Amount = 42_480m, Date = PaidOn, PaymentMethod = PaymentMethod.Upi, ReferenceNumber = CafeUtr });
        var line = Line("L1", 84_960m, $"UPI/{CafeUtr}/CAFE MOCHA HOSP/cafemocha@okhdfcbank/Payment");

        new BankMatchingService().MatchDeterministic([line], data, new BankMatchingOptions());

        Assert.Equal(BookRecordType.Payment, line.MatchedRecordType);
        Assert.Equal("PAY-1", line.MatchedRecordId);
        Assert.All(data.Payments, p => Assert.True(p.BankMatched));
    }

    [Fact]
    public void AnExpensePaidByUpiIsFoundByItsReference()
    {
        var data = Company();
        data.Expenses.Add(new Expense { Id = "EXP-1", Total = 4_500m, Date = new DateTime(2026, 12, 2), Description = "Hinges", ReferenceNumber = "4368 1204 1111" });
        data.Expenses.Add(new Expense { Id = "EXP-2", Total = 4_500m, Date = PaidOn, Description = "Hinges" });
        var line = Line("L1", -4_500m, "UPI/436812041111/SHREE SAI HARDWARE/saihardware@ybl/Hinges");

        new BankMatchingService().MatchDeterministic([line], data, new BankMatchingOptions());

        Assert.Equal("EXP-1", line.MatchedRecordId);
    }

    [Fact]
    public void ACanadianCompanysTwelveDigitReferenceIsLeftToTheUsualMatching()
    {
        var data = Company("Canada");
        const string policy = "100200300400";
        data.Expenses.Add(new Expense { Id = "EXP-JAN", Total = 250m, Date = new DateTime(2026, 1, 5), Description = "Insurance", ReferenceNumber = policy });
        data.Expenses.Add(new Expense { Id = "EXP-DEC", Total = 250m, Date = new DateTime(2026, 12, 5), Description = "Insurance", ReferenceNumber = policy });
        var line = Line("L1", -250m, $"PREAUTH DEBIT INSURER POLICY {policy}");
        line.Date = new DateTime(2026, 12, 5);

        new BankMatchingService().MatchDeterministic([line], data, new BankMatchingOptions());

        Assert.NotEqual("EXP-JAN", line.MatchedRecordId);
    }
}
