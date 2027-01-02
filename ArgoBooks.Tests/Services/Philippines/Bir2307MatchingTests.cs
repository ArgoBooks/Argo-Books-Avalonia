using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.Philippines;
using Xunit;

namespace ArgoBooks.Tests.Services.Philippines;

/// <summary>Each BIR Form 2307 a customer sends is matched to the tax withheld on that customer's collections in the quarter, with the design's figures.</summary>
[Collection(BirVoidsReleaseCollection.Name)]
public class Bir2307MatchingTests
{
    private static void Certificate(Core.Data.CompanyData data, string customerId, int quarter, decimal month1, decimal month2, decimal month3, decimal withheld) =>
        data.Settings.Company.Philippines!.Certificates2307.Add(new Bir2307
        {
            Id = $"{customerId}-Q{quarter}", CustomerId = customerId, Year = 2026, Quarter = quarter, Atc = "WC160",
            Month1 = month1, Month2 = month2, Month3 = month3, TaxWithheld = withheld
        });

    [Fact]
    public void TheBooksShowTheDesignsWithholding_30460On12Collections()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Books();

        var matches = Bir2307Matching.For(data, 2026);
        var receipts = new BirBooks(data, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31)).Receipts;

        Assert.Equal(30460.00m, matches.Sum(m => m.Withheld));
        Assert.Equal(12, matches.Sum(m => m.Collections));
        Assert.Equal(receipts.Sum(r => r.Withheld), matches.Sum(m => m.Withheld));
        Assert.Equal(12860.00m, matches.Where(m => m.Quarter == 3).Sum(m => m.Withheld));
        Assert.Equal(17600.00m, matches.Where(m => m.Quarter == 4).Sum(m => m.Withheld));
        Assert.DoesNotContain(matches, m => m.CustomerId == "CUS-004");
    }

    [Fact]
    public void EachQuarterShowsTheIncomePaymentsByMonth_AsTheCertificateListsThem()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Books();

        var matches = Bir2307Matching.For(data, 2026);

        var bantayanQ3 = matches.Single(m => m.CustomerId == "CUS-001" && m.Quarter == 3);
        Assert.Equal(7200.00m, bantayanQ3.Withheld);
        Assert.Equal([0m, 180000.00m, 180000.00m], bantayanQ3.MonthlyIncome);
        var bantayanQ4 = matches.Single(m => m.CustomerId == "CUS-001" && m.Quarter == 4);
        Assert.Equal(10240.00m, bantayanQ4.Withheld);
        Assert.Equal([180000.00m, 152000.00m, 180000.00m], bantayanQ4.MonthlyIncome);
        Assert.Equal(2760.00m, matches.Single(m => m.CustomerId == "CUS-002" && m.Quarter == 3).Withheld);
        Assert.Equal(2900.00m, matches.Single(m => m.CustomerId == "CUS-003" && m.Quarter == 3).Withheld);
        Assert.Equal(["Bantayan Land Corporation", "Luzon Digital Bank, Inc.", "Pasig River Foods, Inc."], matches.Where(m => m.Quarter == 3).Select(m => m.Customer));
    }

    [Fact]
    public void CertificatesMatch_OrAreMissing_OrDifferByHowMuch()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Books();
        Certificate(data, "CUS-001", 3, 0m, 180000m, 180000m, 7200m);
        // The bank withheld on the VAT-inclusive amount, ₱162,400.00, so its certificate shows ₱348.00 more than the books.
        Certificate(data, "CUS-003", 3, 0m, 0m, 162400m, 3248m);

        var matches = Bir2307Matching.For(data, 2026);

        Assert.Equal(Bir2307Status.Matched, matches.Single(m => m.CustomerId == "CUS-001" && m.Quarter == 3).Status);
        var bank = matches.Single(m => m.CustomerId == "CUS-003" && m.Quarter == 3);
        Assert.Equal(Bir2307Status.Different, bank.Status);
        Assert.Equal(348.00m, bank.Difference);
        Assert.Equal(Bir2307Status.Missing, matches.Single(m => m.CustomerId == "CUS-002" && m.Quarter == 4).Status);
    }

    [Fact]
    public void ACertificateWithNoCollectionInTheBooks_IsShownAsDifferent()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Books();
        Certificate(data, "CUS-004", 4, 14500m, 0m, 0m, 290m);

        var cafe = Bir2307Matching.For(data, 2026).Single(m => m.CustomerId == "CUS-004");

        Assert.Equal(0m, cafe.Withheld);
        Assert.Equal(Bir2307Status.Different, cafe.Status);
        Assert.Equal(290m, cafe.Difference);
    }

    [Fact]
    public void AtcTable_HasWC160At2Percent_AndOffersCodesForTheBusinessType()
    {
        var wc160 = BirAtcCodes.Find("wc160");
        Assert.NotNull(wc160);
        Assert.Equal(2m, wc160.Percent);
        Assert.Equal(1m, BirAtcCodes.Find("WC158")!.Percent);
        Assert.Equal(BirAtcCodes.All.Count, BirAtcCodes.All.Select(a => a.Code).Distinct().Count());
        Assert.All(BirAtcCodes.All, a => Assert.Matches("^W[IC][0-9]{3}$", a.Code));

        var data = BirVoidsStudio.Company();
        Assert.All(BirAtcCodes.For(data), a => Assert.StartsWith("WC", a.Code));
        data.Settings.Company.BusinessType = CompanyInfo.SoleProprietorship;
        Assert.All(BirAtcCodes.For(data), a => Assert.StartsWith("WI", a.Code));
        Assert.Contains(BirAtcCodes.For(data), a => a.Code == "WI160");
    }
}
