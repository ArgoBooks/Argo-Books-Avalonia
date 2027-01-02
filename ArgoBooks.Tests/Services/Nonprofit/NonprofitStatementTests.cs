using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using Xunit;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>Transfers between funds, the UK's Statement of Financial Activities and the US analysis of expenses by function.</summary>
public class NonprofitStatementTests
{
    private static readonly DateTime From = new(2026, 1, 1);
    private static readonly DateTime To = new(2026, 12, 31);

    private static decimal[] Line(NonprofitStatementTable table, string label) => table.Rows.Single(r => r.Label == label).Values;

    private static void MoveToGeneral(NonprofitTestBooks books, decimal amount) =>
        books.Books.Transfers.Add(new()
        {
            Date = new DateTime(2026, 11, 30), FromFundId = books.Restricted.Id, ToFundId = books.General.Id, Amount = amount, Reason = "Purpose met"
        });

    [Fact]
    public void Transfer_MovesTheBalanceBetweenFunds_WithNoMoneyMoving()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        var donations = books.Category(CategoryType.Revenue, "Donations");
        var programs = books.Category(CategoryType.Expense, "Programs");
        books.Income(new DateTime(2026, 3, 1), 10_000m, donations);
        books.Income(new DateTime(2026, 3, 1), 6_000m, donations, books.Restricted);
        books.Cost(new DateTime(2026, 6, 1), 4_000m, programs);
        books.Cost(new DateTime(2026, 6, 1), 1_000m, programs, books.Restricted);
        MoveToGeneral(books, 2_000m);
        var ledger = new NonprofitLedger(books.Data);

        var restricted = ledger.Activity(books.Restricted, From, To);
        Assert.Equal((6_000m, 1_000m, 0m, 2_000m, 3_000m),
            (restricted.Income, restricted.Spent, restricted.TransfersIn, restricted.TransfersOut, restricted.Closing));
        Assert.Equal(8_000m, ledger.Activity(books.General, From, To).Closing);
        Assert.Equal(5_000m, ledger.BalanceOn(books.Restricted, new DateTime(2026, 11, 29)));

        var statement = NonprofitStatement.Build(books.Data, From, To);
        Assert.Equal([2_000m, -2_000m, 0m, 0m], Line(statement, "Interfund transfers"));
        Assert.Equal([8_000m, 3_000m, 0m, 11_000m], statement.Rows[^1].Values);
    }

    [Fact]
    public void CharitySetUpInJanuary2027_ViewingLastYear_EndsAtTheOpeningBalance()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        var donations = books.Category(CategoryType.Revenue, "Donations");
        var programs = books.Category(CategoryType.Expense, "Programs");
        var building = books.AddFund("FND-004", "Building fund", FundKind.Restricted, opening: 5_000m);
        building.OpeningDate = new DateTime(2027, 1, 1);
        books.Income(new DateTime(2026, 12, 15), 1_000m, donations, building);
        books.Cost(new DateTime(2027, 1, 20), 400m, programs, building);
        var ledger = new NonprofitLedger(books.Data);

        var lastYear = ledger.Activity(building, From, To);
        var thisYear = ledger.Activity(building, new DateTime(2027, 1, 1), new DateTime(2027, 12, 31));

        Assert.Equal((4_000m, 1_000m, 5_000m), (lastYear.Opening, lastYear.Income, lastYear.Closing));
        Assert.Equal((5_000m, 0m, 400m, 4_600m), (thisYear.Opening, thisYear.Income, thisYear.Spent, thisYear.Closing));
        Assert.Equal(5_000m, ledger.BalanceOn(building, new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void UkStatementOfFinancialActivities_FollowsTheSorpActivityBasis()
    {
        var books = new NonprofitTestBooks("United Kingdom", "GBP");
        var gifts = books.Category(CategoryType.Revenue, "Gifts");
        var grants = books.Category(CategoryType.Revenue, "Grants");
        var shop = books.Category(CategoryType.Revenue, "Shop sales");
        var programme = books.Category(CategoryType.Expense, "Programme costs");
        var office = books.Category(CategoryType.Expense, "Office costs");
        var fundraising = books.Category(CategoryType.Expense, "Fundraising events");
        books.Split(office, management: 100, fundraising: 0);
        books.Split(fundraising, management: 0, fundraising: 100);
        books.Gift(new DateTime(2026, 4, 1), books.Donor("Jane Smith"), 10_000m, gifts);
        books.Income(new DateTime(2026, 5, 1), 5_000m, grants, books.Restricted, grantId: "GRT-001");
        books.Income(new DateTime(2026, 7, 1), 2_000m, shop);
        books.Cost(new DateTime(2026, 8, 1), 6_000m, programme);
        books.Cost(new DateTime(2026, 8, 1), 1_000m, office);
        books.Cost(new DateTime(2026, 9, 1), 2_000m, fundraising);
        books.Cost(new DateTime(2026, 9, 1), 3_000m, programme, books.Restricted);
        MoveToGeneral(books, 1_000m);

        var sofa = NonprofitStatement.Build(books.Data, From, To);

        Assert.Equal("Statement of Financial Activities", sofa.Title);
        Assert.Equal(["Unrestricted funds", "Restricted income funds", "Endowment funds", "Total funds"], sofa.Columns);
        Assert.Equal([10_000m, 5_000m, 0m, 15_000m], Line(sofa, "Donations and legacies"));
        Assert.Equal([2_000m, 0m, 0m, 2_000m], Line(sofa, "Shop sales"));
        Assert.Equal([12_000m, 5_000m, 0m, 17_000m], Line(sofa, "Total income"));
        // The office's 1,000 of support costs is shared by direct costs: 2,000 of 8,000 is raising funds, so 250 goes there.
        Assert.Equal([2_250m, 0m, 0m, 2_250m], Line(sofa, "Raising funds"));
        Assert.Equal([6_750m, 3_000m, 0m, 9_750m], Line(sofa, "Charitable activities"));
        Assert.Equal([3_000m, 2_000m, 0m, 5_000m], Line(sofa, "Net income/(expenditure)"));
        Assert.Equal([1_000m, -1_000m, 0m, 0m], Line(sofa, "Transfers between funds"));
        Assert.Equal([4_000m, 1_000m, 0m, 5_000m], Line(sofa, "Net movement in funds"));
        Assert.Equal([4_000m, 1_000m, 0m, 5_000m], Line(sofa, "Total funds carried forward"));
        Assert.Equal("For the year ended 31 December 2026", sofa.Period);
    }

    [Fact]
    public void UsFunctionalExpenses_SplitEachCategory_AndShowEventCostsApart()
    {
        var books = new NonprofitTestBooks("United States");
        var supplies = books.Category(CategoryType.Expense, "Program supplies");
        var salaries = books.Category(CategoryType.Expense, "Salaries");
        var banquet = books.Category(CategoryType.Expense, "Banquet costs");
        books.Split(salaries, management: 20, fundraising: 10);
        books.Split(banquet, management: 0, fundraising: 0, eventCost: true);
        books.Cost(new DateTime(2026, 2, 1), 10_000m, supplies);
        books.Cost(new DateTime(2026, 2, 1), 20_000m, salaries);
        books.Cost(new DateTime(2026, 3, 14), 6_200m, banquet);

        var table = NonprofitStatement.ExpensesByFunction(books.Data, From, To);

        Assert.Equal(["Program services", "Management and general", "Fundraising", "Total expenses"], table.Columns);
        Assert.Equal([10_000m, 0m, 0m, 10_000m], Line(table, "Program supplies"));
        Assert.Equal([14_000m, 4_000m, 2_000m, 20_000m], Line(table, "Salaries"));
        Assert.Equal([24_000m, 4_000m, 2_000m, 30_000m], Line(table, "Total expenses"));
        Assert.Equal([0m, 0m, 0m, 6_200m], Line(table, "Cost of direct benefits to donors"));
        Assert.Equal([24_000m, 4_000m, 2_000m, 36_200m], table.Rows[^1].Values);
    }

    [Fact]
    public void UsStatementOfActivities_ReleasesATransferFromRestriction()
    {
        var books = new NonprofitTestBooks("United States");
        var grants = books.Category(CategoryType.Revenue, "Grants");
        var supplies = books.Category(CategoryType.Expense, "Program supplies");
        books.Income(new DateTime(2026, 2, 1), 5_000m, grants, books.Restricted);
        books.Cost(new DateTime(2026, 4, 1), 3_000m, supplies, books.Restricted);
        MoveToGeneral(books, 1_000m);

        var statement = NonprofitStatement.Build(books.Data, From, To);

        Assert.Equal([4_000m, -4_000m, 0m], Line(statement, "Net assets released from restrictions"));
        var end = Line(statement, "Net assets, end of year");
        Assert.Equal(new NonprofitLedger(books.Data).Activity(books.Restricted, From, To).Closing, end[1]);
        Assert.Equal([1_000m, 1_000m, 2_000m], end);
    }
}
