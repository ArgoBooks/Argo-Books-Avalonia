using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using Xunit;
using static ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.Services.India;

/// <summary>A business that moves between the regular scheme and composition: regular returns before and after, CMP-08 and GSTR-4 while it is on composition.</summary>
[Collection("ExchangeRateSingleton")]
public class GstSchemeSwitchTests
{
    private static readonly DateTime Year = new(2026, 4, 1);

    private static IReadOnlyList<GstReturnEntry> List(CompanyData data, DateTime yearStart) =>
        GstReturnList.For(data, Reg(data), yearStart, Today, Rules, new GstReturnBooks());

    private static IReadOnlyList<(DateTime Start, DateTime End)> Periods(IEnumerable<GstReturnEntry> entries, string returnId) =>
        entries.Where(e => e.Return.Rule.Id == returnId).Select(e => (e.Return.PeriodStart, e.Return.PeriodEnd)).OrderBy(p => p.PeriodStart).ToList();

    /// <summary>A trader on composition until 31 August 2026, filing monthly since.</summary>
    private static CompanyData LeftOn31August()
    {
        var data = Shop();
        Reg(data).SchemeOption = "trader";
        Reg(data).India = new GstRegistrationDetails { CompositionUntil = new DateTime(2026, 8, 31) };
        Sale(data, new DateTime(2026, 4, 10), 1_00_000m, "IN:composition");
        Sale(data, new DateTime(2026, 8, 10), 1_00_000m, "IN:composition");
        Sale(data, new DateTime(2026, 9, 10), 1_00_000m);
        return data;
    }

    [Fact(DisplayName = "Leaving composition on 31 August: CMP-08 and GSTR-4 stop at 31 August, and GSTR-1 and GSTR-3B start in September")]
    public void LeavingComposition_RegularReturnsStartTheDayAfter()
    {
        var data = LeftOn31August();

        var entries = List(data, Year);

        Assert.Equal([(new DateTime(2026, 4, 1), new DateTime(2026, 6, 30)), (new DateTime(2026, 7, 1), new DateTime(2026, 8, 31))],
            Periods(entries, CompositionReturns.Cmp08));
        Assert.Equal([(new DateTime(2026, 4, 1), new DateTime(2026, 8, 31))], Periods(entries, CompositionReturns.Gstr4));
        Assert.Equal([new DateTime(2026, 9, 1), new DateTime(2026, 10, 1), new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)],
            Periods(entries, Gstr3b.ReturnId).Select(p => p.Start));
        Assert.Equal(new DateTime(2026, 9, 1), Periods(entries, Gstr1.ReturnId).Min(p => p.Start));
    }

    [Fact(DisplayName = "After leaving composition, September's GSTR-3B and GSTR-1 count its tax invoice, and the CMP-08 for July and August only August's sale")]
    public void LeavingComposition_EachReturnCountsItsOwnScheme()
    {
        var data = LeftOn31August();
        Purchase(data, new DateTime(2026, 7, 20), 50_000m, "IN:cgst-sgst-18");

        var entries = List(data, Year);
        var september = entries.Single(e => e.Return.Rule.Id == Gstr3b.ReturnId && e.Return.PeriodStart == new DateTime(2026, 9, 1));
        var cmp08 = entries.Single(e => e.Return.Rule.Id == CompositionReturns.Cmp08 && e.Return.PeriodStart == new DateTime(2026, 7, 1));
        var gstr1 = entries.Single(e => e.Return.Rule.Id == Gstr1.ReturnId && e.Return.PeriodStart == new DateTime(2026, 9, 1));

        var ret = Gstr3b.Build(new GstReturnQuery(data, september.Registration, september.Return, Rules));
        Assert.Equal(new GstHeads(0m, 9_000m, 9_000m), ret.Owed);
        Assert.True(ret.OtherCredit.IsEmpty);
        Assert.Equal(1_00_000m, CompositionReturns.Statement(data, cmp08.Registration, cmp08.Return, Rules).Outward.Value);
        Assert.Equal(1_000m, cmp08.Figures.Amount);
        Assert.False(gstr1.Figures.IsNil);
    }

    [Fact(DisplayName = "Joining composition on 1 April 2026: 2025-26 has GSTR-1 and GSTR-3B and no CMP-08, and 2026-27 has CMP-08 and no GSTR-3B")]
    public void JoiningComposition_RegularReturnsBefore()
    {
        var data = Shop(SalesTaxFrequency.Monthly, "composition");
        Reg(data).India = new GstRegistrationDetails { CompositionFrom = Year };
        Sale(data, new DateTime(2026, 2, 10), 1_00_000m);
        Sale(data, new DateTime(2026, 5, 10), 1_00_000m, "IN:composition");

        var lastYear = List(data, Year.AddYears(-1));
        var thisYear = List(data, Year);

        Assert.Contains(lastYear, e => e.Return.Rule.Id == Gstr3b.ReturnId && e.Return.PeriodStart == new DateTime(2026, 2, 1));
        Assert.Contains(lastYear, e => e.Return.Rule.Id == Gstr1.ReturnId && e.Return.PeriodStart == new DateTime(2026, 3, 1));
        Assert.DoesNotContain(lastYear, e => e.Return.Rule.Id is "cmp-08" or "gstr-4");
        Assert.Contains(thisYear, e => e.Return.Rule.Id == CompositionReturns.Cmp08 && e.Return.PeriodStart == Year);
        Assert.DoesNotContain(thisYear, e => e.Return.Rule.Id is "gstr-3b" or "gstr-1" or "pmt-06");
    }

    [Fact(DisplayName = "A registration saved with composition and no dates is on composition from its registration date, as before")]
    public void CompositionWithoutDates_FromTheRegistrationDate()
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        Reg(data).India = new GstRegistrationDetails { RegisteredFrom = new DateTime(2026, 6, 15) };
        Sale(data, new DateTime(2026, 6, 20), 1_00_000m, "IN:composition");

        var entries = List(data, Year);

        Assert.True(GstSchemes.CompositionOn(Reg(data), new DateTime(2026, 6, 15)));
        Assert.Equal([(new DateTime(2026, 4, 1), new DateTime(2026, 6, 30)), (new DateTime(2026, 7, 1), new DateTime(2026, 9, 30)),
            (new DateTime(2026, 10, 1), new DateTime(2026, 12, 31))], Periods(entries, CompositionReturns.Cmp08));
        Assert.DoesNotContain(entries, e => e.Return.Rule.Id == Gstr3b.ReturnId);
    }

    [Fact(DisplayName = "The due dates list asks for CMP-08 up to the switch and GSTR-3B after it")]
    public void DueDates_FollowTheScheme()
    {
        var data = LeftOn31August();

        var items = new GstDueDates(Rules, new GstReturnBooks()).DueDates(new DueDateQuery(data, new DateTime(2026, 10, 1), new DateTime(2026, 10, 31))).ToList();

        Assert.Contains(items, i => i.Id.StartsWith("gst:cmp08:", StringComparison.Ordinal) && i.Id.EndsWith("2026-07", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Id.StartsWith("gst:gstr3b:", StringComparison.Ordinal) && i.Id.EndsWith("2026-09", StringComparison.Ordinal));
        Assert.DoesNotContain(items, i => i.Id.StartsWith("gst:gstr3b:", StringComparison.Ordinal) && i.Id.EndsWith("2026-08", StringComparison.Ordinal));
    }
}
