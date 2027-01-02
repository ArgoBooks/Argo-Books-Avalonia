using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Nonprofit;
using Xunit;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>HMRC's Gift Aid rules: what a declaration covers, the benefit limit, the claim deadline and the claim schedule's cells.</summary>
public class GiftAidTests
{
    private static readonly DateTime Today = new(2027, 1, 15);

    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";

    private static NonprofitTestBooks Charity() => new("United Kingdom", "GBP");

    private static Customer Jane(NonprofitTestBooks books) =>
        books.Donor("Mrs Jane Smith-Jones", street: "152A High Street", city: "London", zip: "sw1a1aa", country: "United Kingdom");

    private static GiftAidDeclaration Declare(NonprofitTestBooks books, Customer donor, DateTime madeOn, bool oral = false, DateTime? confirmed = null,
        DateTime? cancelled = null, Revenue? onlyGift = null)
    {
        var declaration = new GiftAidDeclaration
        {
            DonorId = donor.Id, MadeOn = madeOn, IsOral = oral, ConfirmationSentOn = confirmed, CancelledOn = cancelled,
            CoversAll = onlyGift == null, RevenueId = onlyGift?.Id
        };
        books.Books.GiftAidDeclarations.Add(declaration);
        return declaration;
    }

    [Theory]
    [InlineData("100", "25")]
    [InlineData("10.01", "2.50")]
    [InlineData("10.02", "2.51")]
    public void Claim_ReclaimsTwentyFivePenceAPound(string donation, string tax) =>
        Assert.Equal(decimal.Parse(tax, CultureInfo.InvariantCulture), GiftAid.TaxOn(decimal.Parse(donation, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData(80, 20)]
    [InlineData(100, 25)]
    [InlineData(1_000, 70)]
    [InlineData(60_000, 2_500)]
    public void BenefitLimit_IsAQuarterOfTheFirst100AndFivePercentOfTheRest(decimal donation, decimal limit) =>
        Assert.Equal(limit, GiftAid.BenefitLimit(donation));

    [Fact]
    public void GiftWithABenefitOverTheLimit_DoesNotQualify()
    {
        var books = Charity();
        var jane = Jane(books);

        var ledger = new NonprofitLedger(books.Data);

        Assert.True(GiftAid.IsQualifying(books.Gift(new DateTime(2026, 6, 1), jane, 100m, advantage: 25m), ledger));
        Assert.False(GiftAid.IsQualifying(books.Gift(new DateTime(2026, 6, 1), jane, 100m, advantage: 25.01m), ledger));
        Assert.False(GiftAid.IsQualifying(books.Gift(new DateTime(2026, 6, 1), jane, 100m, nonCash: true), ledger));
    }

    [Theory]
    [InlineData("2026-04-05", "2025-04-06", "2030-04-05")]
    [InlineData("2026-04-06", "2026-04-06", "2031-04-05")]
    [InlineData("2027-01-15", "2026-04-06", "2031-04-05")]
    public void ClaimDeadline_IsFourYearsAfterTheTaxYearEnds(string gift, string taxYear, string deadline)
    {
        var day = DateTime.Parse(gift, CultureInfo.InvariantCulture);
        Assert.Equal(DateTime.Parse(taxYear, CultureInfo.InvariantCulture), GiftAid.TaxYearStart(day));
        Assert.Equal(DateTime.Parse(deadline, CultureInfo.InvariantCulture), GiftAid.ClaimDeadline(day));
    }

    [Fact]
    public void DeclarationForAllGifts_CoversFourYearsBack_UntilItIsCancelled()
    {
        var books = Charity();
        var jane = Jane(books);
        var declaration = Declare(books, jane, new DateTime(2026, 6, 1), cancelled: new DateTime(2026, 10, 1));

        Assert.True(GiftAid.Covers(declaration, books.Gift(new DateTime(2022, 6, 1), jane, 10m)));
        Assert.False(GiftAid.Covers(declaration, books.Gift(new DateTime(2022, 5, 31), jane, 10m)));
        Assert.True(GiftAid.Covers(declaration, books.Gift(new DateTime(2026, 9, 30), jane, 10m)));
        Assert.False(GiftAid.Covers(declaration, books.Gift(new DateTime(2026, 10, 1), jane, 10m)));
    }

    [Fact]
    public void OralDeclaration_CountsOnlyOnceConfirmed_AndCancellingInThirtyDaysUndoesIt()
    {
        var books = Charity();
        var jane = Jane(books);
        var gift = books.Gift(new DateTime(2026, 6, 1), jane, 50m);

        var unconfirmed = Declare(books, jane, new DateTime(2026, 6, 1), oral: true);
        Assert.False(GiftAid.Covers(unconfirmed, gift));
        Assert.Equal(GiftAidBlock.AwaitingConfirmation, GiftAid.BlockFor(books.Books, jane, Today));

        unconfirmed.ConfirmationSentOn = new DateTime(2026, 6, 2);
        Assert.True(GiftAid.Covers(unconfirmed, gift));

        unconfirmed.CancelledOn = new DateTime(2026, 7, 2);
        Assert.True(GiftAid.CancelledAsIfNeverMade(unconfirmed));
        Assert.False(GiftAid.Covers(unconfirmed, gift));

        unconfirmed.CancelledOn = new DateTime(2026, 7, 3);
        Assert.False(GiftAid.CancelledAsIfNeverMade(unconfirmed));
        Assert.True(GiftAid.Covers(unconfirmed, gift));
    }

    [Fact]
    public void DeclarationForOneGift_CoversOnlyThatGift()
    {
        var books = Charity();
        var jane = Jane(books);
        var first = books.Gift(new DateTime(2026, 6, 1), jane, 50m);
        var second = books.Gift(new DateTime(2026, 7, 1), jane, 50m);
        var declaration = Declare(books, jane, new DateTime(2026, 6, 1), onlyGift: first);

        Assert.True(GiftAid.Covers(declaration, first));
        Assert.False(GiftAid.Covers(declaration, second));
    }

    [Fact]
    public void GiftAidPage_SaysWhatStopsEachDonorsClaim()
    {
        var books = Charity();
        var jane = Jane(books);
        var noPostcode = books.Donor("Tom Harris", street: "4 Mill Lane", city: "York", zip: "", country: "United Kingdom");
        var undeclared = books.Donor("Priya Patel", street: "9 Elm Road", city: "Leeds", zip: "LS1 4AP", country: "United Kingdom");
        Declare(books, jane, new DateTime(2026, 5, 1));
        Declare(books, noPostcode, new DateTime(2026, 5, 1));
        books.Gift(new DateTime(2026, 6, 1), jane, 100m);
        books.Gift(new DateTime(2026, 6, 1), noPostcode, 40m);
        books.Gift(new DateTime(2026, 6, 1), undeclared, 60m);

        var rows = GiftAid.Donors(books.Data, Today);

        var ready = rows.Single(r => r.Donor == jane);
        Assert.Equal((GiftAidBlock.None, 100m, 25m), (ready.Block, ready.Donations, ready.Tax));
        Assert.Equal(GiftAidBlock.NeedsAddress, rows.Single(r => r.Donor == noPostcode).Block);
        var waiting = rows.Single(r => r.Donor == undeclared);
        Assert.Equal((GiftAidBlock.NoDeclaration, 60m), (waiting.Block, waiting.Donations));
    }

    [Fact]
    public void Claim_IncludesEachGiftOnce_AndLeavesOutGiftsPastTheDeadline()
    {
        var books = Charity();
        var jane = Jane(books);
        Declare(books, jane, new DateTime(2025, 1, 1));
        var tooOld = books.Gift(new DateTime(2022, 3, 1), jane, 30m);
        books.Gift(new DateTime(2026, 6, 1), jane, 100m);
        books.Gift(new DateTime(2026, 9, 1), jane, 20m);

        var first = GiftAid.Unclaimed(books.Data, Today, Today);

        Assert.DoesNotContain(first, d => d.Revenue == tooOld);
        Assert.Equal(120m, first.Sum(d => d.Amount));
        var claim = GiftAid.Record(books.Books, first, Today);
        Assert.Equal((120m, 2), (claim.Donations, claim.RevenueIds.Count));

        books.Gift(new DateTime(2027, 1, 10), jane, 10m);
        Assert.Equal(10m, Assert.Single(GiftAid.Unclaimed(books.Data, Today, Today)).Amount);
    }

    [Fact]
    public void ClaimTax_IsAQuarterOfTheSummedDonations()
    {
        var books = Charity();
        var jane = Jane(books);
        Declare(books, jane, new DateTime(2026, 5, 1));
        for (var month = 6; month <= 8; month++)
            books.Gift(new DateTime(2026, month, 1), jane, 10.01m);

        var donations = GiftAid.Unclaimed(books.Data, Today, Today);

        Assert.Equal((30.03m, 7.51m), (donations.Sum(d => d.Amount), GiftAid.TaxOn(donations)));
        Assert.Equal(7.51m, Assert.Single(GiftAid.Donors(books.Data, Today)).Tax);
    }

    [Fact]
    public void CancelledDeclaration_StillCoversTheGiftsMadeBeforeIt()
    {
        var books = Charity();
        var jane = Jane(books);
        Declare(books, jane, new DateTime(2026, 5, 1), cancelled: new DateTime(2026, 10, 1));
        var covered = books.Gift(new DateTime(2026, 6, 1), jane, 100m);
        books.Gift(new DateTime(2026, 11, 1), jane, 50m);

        var row = Assert.Single(GiftAid.Donors(books.Data, Today));

        Assert.Equal((GiftAidBlock.Cancelled, true, 100m), (row.Block, row.IsClaimable, row.Donations));
        Assert.Equal(covered, Assert.Single(GiftAid.Unclaimed(books.Data, Today, Today)).Revenue);
    }

    [Fact]
    public void UnpaidGift_IsNotClaimed()
    {
        var books = Charity();
        var jane = Jane(books);
        Declare(books, jane, new DateTime(2026, 5, 1));
        books.Gift(new DateTime(2026, 6, 1), jane, 100m).PaymentStatus = RevenuePaymentStatus.Unpaid;
        books.Gift(new DateTime(2026, 7, 1), jane, 40m).PaymentStatus = RevenuePaymentStatus.Overdue;

        Assert.Empty(GiftAid.Unclaimed(books.Data, Today, Today));
    }

    [Fact]
    public void Unclaimed_LeavesOutGiftsWhoseDeadlineHasPassedToday()
    {
        var books = Charity();
        var jane = Jane(books);
        Declare(books, jane, new DateTime(2022, 1, 1));
        books.Gift(new DateTime(2022, 3, 1), jane, 30m);

        Assert.Single(GiftAid.Unclaimed(books.Data, new DateTime(2022, 12, 31), new DateTime(2026, 4, 5)));
        Assert.Empty(GiftAid.Unclaimed(books.Data, new DateTime(2022, 12, 31), new DateTime(2026, 4, 6)));
    }

    [Fact]
    public void ScheduleRow_FollowsHmrcsFormats()
    {
        var books = Charity();
        var jane = Jane(books);
        var abroad = books.Donor("Dr. Marie-Claire Dubois", street: "5 Rue de la Paix", city: "Paris", zip: "75002", country: "France");
        var date = new DateTime(2026, 6, 1);

        var row = GiftAidSchedule.RowFor(new GiftAidDonation(books.Gift(date, jane, 100m), jane, 100m));
        var overseas = GiftAidSchedule.RowFor(new GiftAidDonation(books.Gift(date, abroad, 40m), abroad, 40m));

        Assert.Equal(new GiftAidScheduleRow("Mrs", "Jane", "Smith Jones", "152A", "SW1A 1AA", date, 100m), row);
        Assert.Equal(("Dr", "Marie-Claire", "Dubois", "5 Rue de la Paix, Paris, France", "X"),
            (overseas.Title, overseas.FirstName, overseas.LastName, overseas.House, overseas.Postcode));
        Assert.Equal("Rose Cottage", GiftAidSchedule.House("Rose Cottage, Church Lane"));
        Assert.Equal(string.Empty, GiftAidSchedule.Postcode("12"));
    }

    [Fact]
    public void Schedule_FillsHmrcsSpreadsheetFromRow25()
    {
        var books = Charity();
        var jane = Jane(books);
        Declare(books, jane, new DateTime(2026, 5, 1));
        books.Gift(new DateTime(2026, 9, 1), jane, 20m);
        books.Gift(new DateTime(2026, 6, 1), jane, 100m);

        var ods = GiftAidSchedule.Write(GiftAid.Unclaimed(books.Data, Today, Today));

        using var zip = new ZipArchive(new MemoryStream(ods));
        Assert.Equal("mimetype", zip.Entries[0].FullName);
        var sheet = Cells(XDocument.Load(zip.GetEntry("content.xml")!.Open()));
        Assert.Equal("2026-06-01", sheet[GiftAidSchedule.EarliestDateRow - 1][3]);
        var first = sheet[GiftAidSchedule.FirstDonationRow - 1];
        Assert.Equal(["Mrs", "Jane", "Smith Jones", "152A", "SW1A 1AA"], first.Skip(2).Take(5));
        Assert.Equal(("2026-06-01", "100"), (first[9], first[10]));
        Assert.Equal(("2026-09-01", "20"), (sheet[GiftAidSchedule.FirstDonationRow][9], sheet[GiftAidSchedule.FirstDonationRow][10]));
        Assert.Throws<ArgumentException>(() => GiftAidSchedule.Write([]));
    }

    /// <summary>The first 30 rows and 12 columns of the schedule sheet, each cell's stored value or its text.</summary>
    private static List<List<string>> Cells(XDocument content)
    {
        var sheet = content.Descendants(Table + "table").Single(t => (string?)t.Attribute(Table + "name") == GiftAidSchedule.SheetName);
        var rows = new List<List<string>>();
        foreach (var row in sheet.Descendants(Table + "table-row"))
        {
            var cells = new List<string>();
            foreach (var cell in row.Elements().Where(e => e.Name == Table + "table-cell" || e.Name == Table + "covered-table-cell"))
            {
                var value = (string?)cell.Attribute(Office + "date-value") ?? (string?)cell.Attribute(Office + "value")
                            ?? string.Concat(cell.Descendants().Where(d => d.Name.LocalName == "p").Select(p => p.Value));
                for (var i = 0; i < Math.Min((int?)cell.Attribute(Table + "number-columns-repeated") ?? 1, 12) && cells.Count < 12; i++)
                    cells.Add(value);
            }
            for (var i = 0; i < Math.Min((int?)row.Attribute(Table + "number-rows-repeated") ?? 1, 30) && rows.Count < 30; i++)
                rows.Add(cells);
            if (rows.Count >= 30)
                break;
        }
        return rows;
    }
}
