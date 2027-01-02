using ArgoBooks.Mobile.UI.Features.Transactions;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.Transactions.TransactionsTestData;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Transactions;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class TransactionSheetsTests
{
    public TransactionSheetsTests()
    {
        ArgoBooks.Mobile.Tests.UI.HeadlessAvalonia.Ensure();
    }

    [Fact]
    public void TwoTapsPickARangeInEitherOrder()
    {
        var model = new RangeSheetModel(null, Today, _ => 4, weekStartsMonday: false);

        model.Pick(model.Days.First(d => d.Date == new DateOnly(2026, 12, 18)));
        Assert.True(model.PickingEnd);
        model.Pick(model.Days.First(d => d.Date == new DateOnly(2026, 12, 5)));

        Assert.Equal(new DayRange(new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 18)), model.Range);
        Assert.Equal("Show 4 transactions", model.ShowText);
        Assert.True(model.CanShow);
    }

    [Fact]
    public void ARangeWithNothingInItCannotBeShown()
    {
        var model = new RangeSheetModel(new DayRange(new DateOnly(2026, 12, 1), Today), Today, _ => 0, weekStartsMonday: false);

        Assert.False(model.CanShow);
    }

    [Fact]
    public void TheCalendarStartsOnTheRightWeekday()
    {
        var sunday = new RangeSheetModel(null, Today, _ => 0, weekStartsMonday: false);
        var monday = new RangeSheetModel(null, Today, _ => 0, weekStartsMonday: true);

        Assert.Equal(DayOfWeek.Sunday, sunday.Days[0].Date.DayOfWeek);
        Assert.Equal(DayOfWeek.Monday, monday.Days[0].Date.DayOfWeek);
        Assert.Equal("December 2026", sunday.MonthTitle);
        sunday.NextMonthCommand.Execute(null);
        Assert.Equal("January 2027", sunday.MonthTitle);
    }

    [Fact]
    public void TheFiltersSheetStagesChoicesAndCounts()
    {
        var model = new FiltersSheetModel(TransactionFilter.Default, Today,
            [("Meals", "Meals"), ("Services", "Services")], [("Cash", "Cash")],
            filter => filter.Category == "Services" ? 2 : 9, _ => Task.FromResult<DayRange?>(null));

        model.Category.Options.Single(o => o.Key == "Services").IsChecked = true;

        Assert.Equal("Services", model.Staged.Category);
        Assert.Equal("Show 2 transactions", model.ShowText);
        model.ClearAllCommand.Execute(null);
        Assert.Null(model.Staged.Category);
        Assert.False(model.CanClear);
    }

    [Fact]
    public void ViewerStartsWhereAskedAndCounts()
    {
        var model = new ViewerViewModel(["a.jpg", "b.png", "c.pdf"], start: 1, host: new RecordingHost());

        Assert.Equal("2 of 3", model.CountText);
        Assert.True(model.IsImage);
        model.NextCommand.Execute(null);
        Assert.Equal("c.pdf", model.Current);
        Assert.False(model.IsImage);
        Assert.False(model.NextCommand.CanExecute(null));
        Assert.Equal("application/pdf", ViewerViewModel.MimeType(model.Current!));
    }

    [Fact]
    public void ViewerClampsAStartPastTheEnd()
    {
        var model = new ViewerViewModel(["a.jpg"], start: 7, host: new RecordingHost());

        Assert.Equal("a.jpg", model.Current);
        Assert.Equal(string.Empty, model.CountText);
        Assert.False(model.HasMany);
    }

    [Fact]
    public void ViewerReadsItsRoute()
    {
        var request = ArgoBooks.Mobile.UI.Navigation.RouteRequest.Parse("viewer?start=1", new List<string> { "a.jpg", "b.jpg" });

        var model = ViewerViewModel.From(request);

        Assert.Equal("b.jpg", model.Current);
    }
}
