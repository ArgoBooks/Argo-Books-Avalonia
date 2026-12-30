using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The busy book's GST returns worked out the way the GST Returns page does, sharing and keeping the work, against each return worked out on its own from nothing.</summary>
[Collection("ExchangeRateSingleton")]
public class GstBusyBooksTests(GstBusyBooksTests.Book book) : IClassFixture<GstBusyBooksTests.Book>
{
    /// <summary>One busy book for the class, as it takes seconds to make.</summary>
    public sealed class Book
    {
        public CompanyData Data { get; } = GstBusyBooks.Build();
    }

    private static readonly JsonSerializerOptions Json = new() { ReferenceHandler = ReferenceHandler.IgnoreCycles, Converters = { new JsonStringEnumConverter() } };

    private static DateTime Today => GstBusyBooks.Today;

    private static DateTime Year => IndiaFinancialYear.StartOf(Today);

    private CompanyData Data => book.Data;

    private static string Name(GstReturnEntry entry) => $"{entry.Return.Rule.Id} {entry.Return.PeriodStart:yyyy-MM-dd} to {entry.Return.PeriodEnd:yyyy-MM-dd}";

    private static string JsonOf(object value) => JsonSerializer.Serialize(value, Json);

    private static string Render(Gstr2bMatchResult match)
    {
        var text = new StringBuilder();
        text.AppendLine($"{match.Offered}|{match.DocumentTax}|{match.MatchedTax}|{match.ToCheck}|{match.ToCheckInGstr2b}|{match.ToCheckInBooks}|{match.ClaimTotal}|{match.Claim}|{match.ToReject.Count}");
        foreach (var i in match.Items)
        {
            text.AppendLine($"{i.Kind}|{i.Document?.Number}|{i.Document?.SupplierGstin}|{i.Document?.Section}|{i.Purchase?.Expense.Id}|{i.Settled}|{i.Choice}|{i.NumberDiffers}" +
                            $"|{i.Linked}|{i.Carried}|{i.AmendedIn?.Id}|{i.Claim}|{i.ClaimCess}|{i.Key}");
        }

        return text.ToString();
    }

    private List<GstReturnEntry> PageEntries()
    {
        var reg = GstBusyBooks.Reg(Data);
        var books = new GstReturnBooks().Remembering();
        return GstReturnList.For(Data, reg, Year, Today, GstBusyBooks.Rules, books)
            .Concat(GstReturnList.StillToFile(Data, reg, Today, GstBusyBooks.Rules, books))
            .Concat(GstReturnList.For(Data, reg, Year.AddYears(-1), Today, GstBusyBooks.Rules, books))
            .DistinctBy(e => (e.Return.Rule.Id, e.Return.PeriodStart, e.Return.PeriodEnd))
            .ToList();
    }

    [Fact(DisplayName = "Every return the page lists has the figures it has when worked out alone, with GSTR-2B paired again")]
    public void PageFigures_AreEachReturnWorkedOutAlone()
    {
        var entries = PageEntries();

        Assert.Equal(21, entries.Count(e => e.Return.Rule.Id == Gstr3b.ReturnId));
        Assert.Equal(21, entries.Count(e => e.Return.Rule.Id == Gstr1.ReturnId));
        Assert.Contains(entries, e => e.Return.Rule.Id == Gstr9.ReturnId);
        foreach (var entry in entries)
        {
            var query = new GstReturnQuery(Data, entry.Registration, entry.Return, GstBusyBooks.Rules) { Work = new GstReturnWork(keptMatching: false) };
            Assert.Equal((Name(entry), JsonOf(GstReturnBooks.Baseline(query))), (Name(entry), JsonOf(entry.Figures)));
            if (entry.Return.Rule.Id == Gstr1.ReturnId)
            {
                var whole = Gstr1.Build(Data, entry.Registration, entry.Return.PeriodStart, entry.Return.PeriodEnd, rules: GstBusyBooks.Rules);
                Assert.Equal((Name(entry), JsonOf(Gstr1.FiguresOf(whole))), (Name(entry), JsonOf(entry.Figures)));
            }
        }
    }

    [Fact(DisplayName = "The GSTR-9 window's one row is the row the page lists, and its return is the one built alone")]
    public void Gstr9Window_FindsThePageRow()
    {
        var reg = GstBusyBooks.Reg(Data);
        var listed = PageEntries().First(e => e.Return.Rule.Id == Gstr9.ReturnId);
        var books = new GstReturnBooks().Remembering();

        var found = GstReturnList.Find(Data, reg, listed.Return.PeriodStart, Today,
            r => r.Rule.Id == Gstr9.ReturnId && r.PeriodStart == listed.Return.PeriodStart, GstBusyBooks.Rules, books);

        Assert.NotNull(found);
        Assert.Equal((listed.Status, listed.DaysLate, JsonOf(listed.Figures)), (found.Status, found.DaysLate, JsonOf(found.Figures)));
        var alone = Gstr9.Build(new GstReturnQuery(Data, found.Registration, found.Return, GstBusyBooks.Rules) { Work = new GstReturnWork(keptMatching: false) });
        Assert.Equal(JsonOf(alone), JsonOf(Gstr9.Build(books.Sharing(new GstReturnQuery(Data, found.Registration, found.Return, GstBusyBooks.Rules)))));
    }

    [Fact(DisplayName = "Each GSTR-2B's kept matching is the pairing worked out again")]
    public void KeptMatching_IsTheFreshPairing()
    {
        var reg = GstBusyBooks.Reg(Data);
        var fresh = Gstr2bMatching.MatchesOf(Data, reg, kept: false);

        var statements = Gstr2bMatching.Of(Data, reg);
        Assert.Equal(19, statements.Count);
        foreach (var statement in statements)
            Assert.Equal((statement.Id, Render(fresh.Result(statement))), (statement.Id, Render(Gstr2bMatching.Match(Data, reg, statement))));
    }

    [Fact(DisplayName = "The kept matching follows a match decision, a purchase change and an import, and each undo and redo")]
    public void KeptMatching_FollowsChangesAndUndo()
    {
        var reg = GstBusyBooks.Reg(Data);
        var statement = Gstr2bMatching.Of(Data, reg)[5];
        string Kept() => Render(Gstr2bMatching.Match(Data, reg, statement));
        string Fresh() => Render(Gstr2bMatching.MatchesOf(Data, reg, kept: false).Result(statement));
        var before = Kept();
        var item = Gstr2bMatching.Match(Data, reg, statement).Items.First(i => i.Kind == Gstr2bMatchKind.PartlyMatched && i.Choice == null);
        var expense = item.Purchase!.Expense;
        var choices = statement.Choices;
        var gst = expense.Gst!;
        var imported = Data.Gstr2bStatements!;
        try
        {
            var chosen = Gstr2bMatching.WithChoice(statement, Gstr2bMatching.ChoiceOn(item, Gstr2bChoiceKind.KeepMine, Today));
            statement.Choices = chosen;
            var kept = Kept();
            Assert.NotEqual(before, kept);
            Assert.Equal(Fresh(), kept);
            statement.Choices = choices;
            Assert.Equal(before, Kept());
            statement.Choices = chosen;
            Assert.Equal(kept, Kept());
            statement.Choices = choices;

            expense.Gst = gst with { SupplierInvoiceNumber = "X" + gst.SupplierInvoiceNumber };
            Assert.NotEqual(before, Kept());
            Assert.Equal(Fresh(), Kept());
            expense.Gst = gst;
            Assert.Equal(before, Kept());

            Data.Gstr2bStatements = imported.Where(s => s != Gstr2bMatching.Of(Data, reg)[4]).ToList();
            Assert.Equal(Fresh(), Kept());
            Data.Gstr2bStatements = imported;
            Assert.Equal(before, Kept());
        }
        finally
        {
            statement.Choices = choices;
            expense.Gst = gst;
            Data.Gstr2bStatements = imported;
        }
    }

    [Fact(DisplayName = "The Due dates list works out GST returns only when GST dates are shown")]
    public void DueDates_SkipGstForOtherKinds()
    {
        int built = 0;
        var books = new GstReturnBooks();
        books.Register(Gstr3b.ReturnId, _ =>
        {
            built++;
            return null;
        });
        var service = new DueDatesService(new GstDueDates(GstBusyBooks.Rules, books));

        Assert.Empty(service.Between(Data, Today, Today.AddDays(60), DueDateKind.Payroll));
        Assert.Equal(0, built);

        var gst = service.Between(Data, Today, Today.AddDays(60), DueDateKind.Gst);
        Assert.True(built > 0);
        Assert.NotEmpty(gst);
        Assert.Equal(JsonOf(service.Between(Data, Today, Today.AddDays(60))), JsonOf(gst));
    }
}
