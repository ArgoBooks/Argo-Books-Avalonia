using System.Text;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using Xunit;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>Issuing numbers receipts in one unbroken series, keeps the books as they were until recorded, and lets a cancelled receipt be replaced.</summary>
public class NonprofitIssuingTests
{
    private static readonly DateTime IssuedOn = new(2027, 1, 15);

    private static NonprofitTestBooks FoodBank()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        books.Setup.RegistrationNumber = "123456789 RR 0001";
        books.Setup.ReceiptPrefix = "2026-";
        books.Setup.NextReceiptNumber = 142;
        books.Setup.SignatoryName = "Elaine Whitford";
        books.Setup.ReceiptLocality = "Saskatoon, Saskatchewan";
        books.Gift(new DateTime(2026, 5, 1), books.Donor("Margaret A. Thompson"), 500m);
        books.Gift(new DateTime(2026, 6, 1), books.Donor("Robert Chen"), 250m);
        return books;
    }

    private static List<ReceiptRow> Ready(NonprofitTestBooks books) =>
        DonationReceipts.For(books.Data, 2026).Where(r => r.State == ReceiptState.Ready).ToList();

    private static bool IsPdf(byte[] bytes) => bytes.Length > 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "%PDF";

    [Fact]
    public void Prepare_NumbersFromTheNextNumber_AndChangesNothingUntilRecorded()
    {
        var books = FoodBank();

        var documents = NonprofitIssuing.Prepare(books.Data, Ready(books), 2026, IssuedOn, signature: null);

        Assert.Equal(new[] { "2026-0142", "2026-0143" }, documents.Select(d => d.Receipt.Number));
        Assert.All(documents, d => Assert.True(IsPdf(d.Pdf)));
        Assert.Empty(books.Books.Receipts);
        Assert.Equal(142, books.Setup.NextReceiptNumber);

        NonprofitIssuing.Record(books.Data, documents);

        Assert.Equal(2, books.Books.Receipts.Count);
        Assert.Equal(144, books.Setup.NextReceiptNumber);
        Assert.All(DonationReceipts.For(books.Data, 2026), r => Assert.Equal(ReceiptState.Issued, r.State));
    }

    [Fact]
    public void Prepare_SkipsANumberAlreadyUsed()
    {
        var books = FoodBank();
        books.Books.Receipts.Add(new DonationReceipt { Number = "2026-0143", DonorId = "CUS-999", GiftYear = 2025 });

        var documents = NonprofitIssuing.Prepare(books.Data, Ready(books), 2026, IssuedOn, signature: null);

        Assert.Equal(new[] { "2026-0142", "2026-0144" }, documents.Select(d => d.Receipt.Number));
        Assert.Equal(142, NonprofitIssuing.NextFree(books.Setup, books.Books));
        books.Setup.NextReceiptNumber = 143;
        Assert.Equal(144, NonprofitIssuing.NextFree(books.Setup, books.Books));
    }

    [Fact]
    public void CancelledReceipt_KeepsItsNumber_AndItsReplacementNamesIt()
    {
        var books = FoodBank();
        NonprofitIssuing.Record(books.Data, NonprofitIssuing.Prepare(books.Data, Ready(books), 2026, IssuedOn, signature: null));
        var first = books.Books.Receipts.Single(r => r.Number == "2026-0142");

        NonprofitIssuing.Cancel(first, new DateTime(2027, 2, 1));
        var rows = DonationReceipts.For(books.Data, 2026);

        Assert.Single(rows, r => r.State == ReceiptState.Cancelled && r.Receipt == first);
        var again = Assert.Single(rows, r => r.State == ReceiptState.Ready);
        Assert.Equal(first.RevenueIds, again.Gifts.Select(g => g.Id));

        var replacement = Assert.Single(NonprofitIssuing.Prepare(books.Data, [again], 2026, new DateTime(2027, 2, 1), signature: null));
        Assert.Equal(("2026-0144", "2026-0142"), (replacement.Receipt.Number, replacement.Receipt.ReplacesNumber));

        NonprofitIssuing.Record(books.Data, [replacement]);
        Assert.Null(NonprofitIssuing.Replaces(books.Books, again));
        Assert.Equal(3, books.Books.Receipts.Count);
    }

    [Fact]
    public void KeptCopyOfACancelledReceipt_AndThePrintBatch_ArePdfs()
    {
        var books = FoodBank();
        var documents = NonprofitIssuing.Prepare(books.Data, Ready(books), 2026, IssuedOn, signature: null);

        var stamped = NonprofitIssuing.MarkCancelled(documents[0].Pdf, "Cancelled");
        var batch = NonprofitIssuing.PrintBatch(documents.Select(d => d.Pdf).ToList());

        Assert.True(IsPdf(stamped));
        Assert.True(IsPdf(batch));
        Assert.True(batch.Length > documents.Max(d => d.Pdf.Length));
        Assert.Throws<ArgumentException>(() => NonprofitIssuing.PrintBatch([]));
    }

    [Fact]
    public void StoredCopy_IsNamedForItsNumber() =>
        Assert.Equal("2026-0142.pdf", NonprofitIssuing.StoredName("2026-0142"));
}
