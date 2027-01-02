using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Efw2;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Efw2TestCompany;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>W-2 boxes 13, 14a and 18 to 20, on hand-made pay runs in the 2026 test company.</summary>
public class UsW2BoxesTests
{
    private static UsTaxLine Withheld(string code, decimal employee, decimal employer = 0m, decimal wages = 1_000m, string name = "") => new()
    {
        Code = code,
        Name = name,
        AgencyId = code,
        TaxableWages = wages,
        Employee = employee,
        Employer = employer,
    };

    private static CompanyData OneRun(params UsTaxLine[] extra)
    {
        var data = new CompanyData();
        Fill(data);
        data.PayRuns.Clear();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            Line("EMP-002", "Dana Smith Jr.", 1_000m,
                [Tax("federal", 1_000m, 80m), Tax("social-security", 1_000m, 62m, 62m), Tax("medicare", 1_000m, 14.50m, 14.50m), .. extra],
                [])));
        return data;
    }

    private static UsW2 W2Of(CompanyData data) => Assert.Single(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates));

    [Fact]
    public void Box14ShowsNewJerseysUnemploymentDisabilityAndFamilyLeaveApart()
    {
        // NJ-WT asks for UI/WF/SWF combined and DI and FLI each on their own; the employer-only TDI share stays off.
        var data = OneRun(
            Withheld("sui:NJ", 4.25m, 30m),
            Withheld("program:NJ:TDI", 1.90m),
            Withheld("program:NJ:TDIER", 0m, 5m),
            Withheld("program:NJ:FLI", 2.30m));

        var w2 = W2Of(data);

        Assert.Equal([("NJ DI", 1.90m), ("NJ FLI", 2.30m), ("NJ UI/WF/SWF", 4.25m)], w2.Box14);
        Assert.Contains(UsFormFigures.W2Lines([w2]), l => l.Line == "EMP-002|14a NJ FLI" && l.Amount == 2.30m);
    }

    [Fact]
    public void Box14UsesEachStatesOwnLabel()
    {
        // The Colorado FAMLI, Massachusetts PFML and Maine PFML employer pages each name the label; New York's PFL page asks for box 14.
        // California's DE 44 asks for "the abbreviation CASDI or SDI withheld".
        var data = OneRun(
            Withheld("program:CA:SDI", 13m),
            Withheld("program:CO:famli", 4.50m),
            Withheld("program:MA:PFML", 4.60m),
            Withheld("program:ME:PFML", 5m),
            Withheld("program:NY:PFL", 3.88m),
            Withheld("program:WA:WACARES", 5.80m),
            Withheld("sui:PA", 0.70m, 20m));

        Assert.Equal(
            [("CASDI", 13m), ("FAMLI", 4.50m), ("MAPFML", 4.60m), ("MEPFML", 5m), ("NY PFL", 3.88m), ("PA SUI", 0.70m), ("WA WACARES", 5.80m)],
            W2Of(data).Box14);
    }

    [Fact]
    public void RetirementPlanIsTickedWhenBox12HasADeferral()
    {
        var data = Create();
        data.Employees[0].Us!.RetirementPlan = false;

        var w2s = UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates);

        // Casey defers $100 to a 401(k), code D; Dana has no deferral and no plan.
        Assert.True(w2s.Single(w => w.Employee.Id == "EMP-001").RetirementPlan);
        Assert.False(w2s.Single(w => w.Employee.Id == "EMP-002").RetirementPlan);

        var rw = Records(Efw2Writer.Write(data, Year, Submitter, Efw2TestCompany.Rates), Efw2Writer.RecordLength)
            .First(r => r.StartsWith("RW", StringComparison.Ordinal));
        Assert.Equal("1", Field(rw, 488, 488));
    }

    [Fact]
    public void TwoAreasWithOneNameStayApartOnTheW2AndItsCorrection()
    {
        var data = OneRun(
            Withheld("local:PA-061701", 10m, name: "Douglass Twp"),
            Withheld("local:PA-460301", 12m, name: "Douglass Twp"));

        var w2 = W2Of(data);
        Assert.Equal(["PA-061701", "PA-460301"], w2.Locals.Select(l => l.AreaId));
        Assert.All(w2.Locals, l => Assert.Equal("Douglass Twp", l.Name));

        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, UsFormFigures.W2Lines([w2]));
        data.PayRuns[0].Lines[0].Us!.Taxes.Single(t => t.Code == "local:PA-460301").Employee = 15m;

        var correction = Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
        var changed = Assert.Single(W2cPdfRenderer.ChangedBoxes(correction));
        Assert.Equal(("19 PA-460301", 12m, 15m), (changed.Box, changed.Previous, changed.Correct));
        Assert.Equal(w2.Locals, correction.Previous.Locals);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(W2cPdfRenderer.Render(data, [correction]), 0, 4));
    }

    [Fact]
    public void AChangedBox14AmountIsCorrectedOnTheW2c()
    {
        var data = OneRun(Withheld("program:NJ:FLI", 2.30m));
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, UsFormFigures.W2Lines([W2Of(data)]));
        data.PayRuns[0].Lines[0].Us!.Taxes.Single(t => t.Code == "program:NJ:FLI").Employee = 2.50m;

        var correction = Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));

        Assert.Equal([("NJ FLI", 2.30m)], correction.Previous.Box14);
        Assert.Equal(("14a NJ FLI", 2.30m, 2.50m), W2cPdfRenderer.ChangedBoxes(correction).Select(b => (b.Box, b.Previous, b.Correct)).Single());
        Assert.False(Efw2cWriter.ChangesSsaFigures(correction));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(W2PdfRenderer.Render(data, [W2Of(data)]), 0, 4));
    }

    [Fact]
    public void ThePreviouslyReportedBox13IsWhatWasFiledAndTheSsaIsToldOfAChange()
    {
        var data = Create();
        var dana = data.Employees.Single(e => e.Id == "EMP-002");
        dana.Us!.StatutoryEmployee = true;
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates)));
        dana.Us.StatutoryEmployee = false;

        var correction = Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));

        // The General Instructions for Forms W-2 and W-3: box 13 under "Previously reported" is checked as it was on the original.
        Assert.True(correction.Previous.StatutoryEmployee);
        Assert.False(correction.Correct.StatutoryEmployee);
        Assert.Equal(("13 statutory", 1m, 0m), W2cPdfRenderer.ChangedBoxes(correction).Select(b => (b.Box, b.Previous, b.Correct)).Single());

        // EFW2C 2026 RCW positions 1003 and 1004 hold the statutory employee indicator as reported and as correct; 1005 and 1006 stay blank.
        Assert.True(Efw2cWriter.ChangesSsaFigures(correction));
        var rcw = Records(Efw2cWriter.Write(data, Year, Submitter, Efw2TestCompany.Rates), Efw2cWriter.RecordLength)
            .Single(r => r.StartsWith("RCW", StringComparison.Ordinal));
        Assert.Equal("10  ", Field(rcw, 1003, 1006));
    }

    [Fact]
    public void AW2FiledWithoutBox13KeptIsNotTakenAsChanged()
    {
        var data = Create();
        var lines = UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates));
        var filed = UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null,
            lines.Where(l => !UsFormFigures.BoxOf(l).StartsWith("13 ", StringComparison.Ordinal)).ToList());

        Assert.Empty(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
        Assert.Empty(UsFormFigures.ChangedSinceFiled(data, filed, lines, Efw2TestCompany.Rates));
    }

    [Fact]
    public void MarylandCountyTaxIsInBox17WithTheStateTaxAndHasNoLocalRow()
    {
        // Maryland's Employer Withholding Guide 2026 asks for state and local tax as one amount in box 17, with box 18 left blank.
        var data = OneRun(
            Withheld("state:MD", 40m),
            Withheld("local:MD-03", 32m, name: "Baltimore County"));

        var w2 = W2Of(data);

        var maryland = Assert.Single(w2.States);
        Assert.Equal(("MD", 1_000m, 72m), (maryland.State, maryland.Wages, maryland.Tax));
        Assert.Empty(w2.Locals);
        Assert.DoesNotContain(UsFormFigures.W2Lines([w2]), l => UsFormFigures.BoxOf(l) is ['1', '8' or '9', ' ', ..]);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(W2PdfRenderer.Render(data, [w2]), 0, 4));
    }

    [Fact]
    public void AnEmployerOnlyTaxHasNoLocalRowAndItsReturnShowsTheEmployersShare()
    {
        // TriMet's payroll tax falls on the employer alone (DOR 150-211-503), so the employee had nothing withheld for boxes 18 to 20.
        var trimet = Withheld("local:OR-TRIMET", 0m, 8.24m, name: "TriMet transit payroll tax");
        trimet.AgencyId = "local:OR-DOR-DISTRICT";
        var stLouis = Withheld("local:MO-STL", 10m, 5m, name: "St. Louis earnings tax");
        stLouis.AgencyId = "local:MO-STL-COLLECTOR";
        var data = OneRun(Withheld("state:OR", 60m), trimet, stLouis);

        Assert.Equal(["MO-STL"], W2Of(data).Locals.Select(l => l.AreaId));

        Assert.Equal(
            [("OR-TRIMET wages", 1_000m), ("OR-TRIMET employer", 8.24m)],
            UsFormFigures.LocalQuarter(data, "OR-DOR-DISTRICT", Year, 3, Efw2TestCompany.Rates).Select(l => (l.Line, l.Amount)));
        Assert.Equal(
            [("MO-STL wages", 1_000m), ("MO-STL tax", 10m), ("MO-STL employer", 5m)],
            UsFormFigures.LocalQuarter(data, "MO-STL-COLLECTOR", Year, 3, Efw2TestCompany.Rates).Select(l => (l.Line, l.Amount)));
    }

    [Fact]
    public void OregonsStatewideTransitTaxIsInBox14AsOrsttWh()
    {
        // OAR 150-316-0359 names box 14 and the label "ORSTT W/H"; the 2025 Form OR-STI instructions read it from box 14.
        var data = OneRun(
            Withheld("state:OR", 60m),
            Withheld("local:OR-STT", 1m, name: "Oregon Statewide Transit Tax"));

        var w2 = W2Of(data);

        Assert.Equal([("ORSTT W/H", 1m)], w2.Box14);
        Assert.Empty(w2.Locals);
        Assert.Equal(60m, Assert.Single(w2.States).Tax);
    }

    [Fact]
    public void IndianaCountyTaxStaysOnALocalRowUnderIndiana()
    {
        var data = OneRun(
            Withheld("state:IN", 30m),
            Withheld("local:IN-49", 20.20m, name: "Marion County"));

        var w2 = W2Of(data);

        Assert.Equal(30m, Assert.Single(w2.States).Tax);
        var county = Assert.Single(w2.Locals);
        Assert.Equal(("C49", 20.20m, "IN"), (county.Name, county.Tax, county.State));
    }

    [Fact]
    public void Box20UsesTheLabelEachStateAsksFor()
    {
        // Indiana's Information Bulletin #16 asks for C and the county code, New York's IT-2 for NYC or Yonkers, and Portland for METRO or MULT.
        var data = OneRun(
            Withheld("local:IN-49", 20.20m, name: "Marion County"),
            Withheld("local:NY-NYC", 38m, name: "New York City"),
            Withheld("local:NY-YONKERS", 5m, name: "Yonkers"),
            Withheld("local:OR-METRO", 1m, name: "Metro Supportive Housing Services tax"),
            Withheld("local:OR-MULT", 1.50m, name: "Multnomah County Preschool for All tax"),
            Withheld("local:PA-061701", 10m, name: "Douglass Twp"));

        var w2 = W2Of(data);

        Assert.Equal(
            [("IN-49", "C49"), ("NY-NYC", "NYC"), ("NY-YONKERS", "Yonkers"), ("OR-METRO", "METRO"), ("OR-MULT", "MULT"), ("PA-061701", "Douglass Twp")],
            w2.Locals.Select(l => (l.AreaId, l.Name)).OrderBy(l => l.AreaId, StringComparer.Ordinal));

        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, UsFormFigures.W2Lines([w2]));
        data.PayRuns[0].Lines[0].Us!.Taxes.RemoveAll(t => t.Code == "local:NY-NYC");

        var correction = Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
        Assert.Equal("NYC", correction.Previous.Locals.Single(l => l.AreaId == "NY-NYC").Name);
    }

    [Fact]
    public void ALocalityPrintsOnItsOwnStatesLine()
    {
        var data = OneRun(
            Withheld("state:NJ", 25m),
            Withheld("state:PA", 30.70m),
            Withheld("local:PA-061701", 10m, name: "Douglass Twp"));

        var rows = W2PdfRenderer.StateAndLocalRows(W2Of(data));

        Assert.Equal(2, rows.Count);
        Assert.Equal(("NJ", null), (rows[0].State?.State, rows[0].Local?.Name));
        Assert.Equal(("PA", "Douglass Twp"), (rows[1].State?.State, rows[1].Local?.Name));
    }

    [Fact]
    public void ALocalityWithNoStateRowPrintsItsOwnStateInBox15()
    {
        // A New Jersey resident working in Pennsylvania owes no Pennsylvania income tax under the two states' agreement, but does owe the local EIT.
        var data = OneRun(
            Withheld("state:NJ", 25m),
            Withheld("local:PA-061701", 10m, name: "Douglass Twp"));

        var w2 = W2Of(data);
        var rows = W2PdfRenderer.StateAndLocalRows(w2, new Dictionary<string, string> { ["PA"] = "1234-5678" });

        Assert.Equal(2, rows.Count);
        Assert.Equal(("NJ", null), (rows[0].State?.State, rows[0].Local?.Name));
        Assert.Equal(("PA", "1234-5678", "Douglass Twp", false),
            (rows[1].State?.State, rows[1].State?.EmployerStateId, rows[1].Local?.Name, rows[1].StateAmounts));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(W2PdfRenderer.Render(data, [w2]), 0, 4));
    }

    [Fact]
    public void AStateWithTwoLocalitiesTakesTwoLinesWithTheStateRepeated()
    {
        var data = OneRun(
            Withheld("state:OH", 35m),
            Withheld("state:PA", 30.70m),
            Withheld("local:OH-18000", 25m, name: "Columbus"),
            Withheld("local:OH-SD-2502", 15m, name: "Dublin City SD"));

        var rows = W2PdfRenderer.StateAndLocalRows(W2Of(data));

        Assert.Equal(
            [("OH", "Columbus", true), ("OH", "Dublin City SD", false), ("PA", null, true)],
            rows.Select(r => (r.State?.State, r.Local?.Name, r.StateAmounts)));
    }
}
