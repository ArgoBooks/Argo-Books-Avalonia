using ArgoBooks.Core.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

public class UsEditionAssemblerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "us-edition-" + Guid.NewGuid().ToString("N"));

    public UsEditionAssemblerTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "states"));
        Directory.CreateDirectory(Path.Combine(_folder, "local"));
        Write("edition.json", """{ "editionId": "US-2026-07", "revision": 3, "effectiveFrom": "2026-07-01", "effectiveTo": "2026-12-31" }""");
        Write("federal.json", """{ "year": 2026, "socialSecurity": { "rate": 0.062, "wageBase": 184500 } }""");
        Write("deductions.json", "{}");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string name, string json) => File.WriteAllText(Path.Combine(_folder, name), json);

    [Fact]
    public void Assemble_SkipsUnimplementedStatesAndMergesLocalFiles()
    {
        Write("states/AL.json", """{ "state": "AL", "name": "Alabama", "hasIncomeTax": true, "implemented": false }""");
        Write("states/TX.json", """{ "state": "TX", "name": "Texas", "hasIncomeTax": false }""");
        Write("local/OH.json", """
            { "areas": [ { "id": "OH-AKRON", "state": "OH", "collectorId": "c1" } ],
              "collectors": [ { "id": "c1", "name": "Akron" } ],
              "zips": { "44301": ["OH-AKRON"] }, "census": { "place:3901000": ["OH-AKRON"] } }
            """);
        Write("local/PA.json", """
            { "areas": [ { "id": "PA-PITT", "state": "PA", "collectorId": "c2" } ],
              "collectors": [ { "id": "c2", "name": "Pittsburgh" } ],
              "zips": { "44301": ["PA-PITT"], "15201": ["PA-PITT"] }, "census": {} }
            """);

        var table = UsEditionAssembler.Assemble(_folder);

        Assert.Equal("US-2026-07", table.EditionId);
        Assert.Equal(3, table.Revision);
        Assert.Equal(2026, table.Federal.Year);
        Assert.Equal(["TX"], table.States.Keys);
        Assert.Equal(2, table.LocalAreas.Count);
        Assert.Equal(2, table.Collectors.Count);
        Assert.Equal(["OH-AKRON", "PA-PITT"], table.Zips["44301"]);
        Assert.Equal(["OH-AKRON"], table.Census["place:3901000"]);
    }

    [Fact]
    public void Assemble_KeepsEveryDatedEntryOfAState()
    {
        Write("states/CA.json", """
            [ { "state": "CA", "name": "California", "hasIncomeTax": true, "effectiveFrom": "2026-07-01" },
              { "state": "CA", "name": "California", "hasIncomeTax": true, "effectiveFrom": "2026-10-01" } ]
            """);

        var table = UsEditionAssembler.Assemble(_folder);

        Assert.Equal(2, table.States["CA"].Count);
        Assert.Equal(new DateTime(2026, 10, 1), table.StateFor("CA", new DateTime(2026, 11, 1))!.EffectiveFrom);
        Assert.Equal(new DateTime(2026, 7, 1), table.StateFor("CA", new DateTime(2026, 8, 1))!.EffectiveFrom);
    }

    [Fact]
    public void RepoEdition_LoadsWithNoStatesYet()
    {
        var table = UsTestEditions.Load();

        Assert.Equal("US-2026-07", table.EditionId);
        Assert.Empty(table.States);
        Assert.Same(table, UsTestEditions.Load());
    }
}
