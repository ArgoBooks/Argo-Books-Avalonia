using ArgoBooks.Core.Services.India;
using Xunit;
using static ArgoBooks.Tests.Services.India.Gstr1SampleBooks;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The files an earlier download of December's GSTR-1 left in the folder, which a new download writes over or leaves out of date.</summary>
public class Gstr1EarlierFilesTests
{
    private const string Stem = "GSTR1_27AKXPD4821M1ZM_122026";

    private static readonly string[] Folder =
    [
        $"{Stem}_1.json", $"{Stem}_2.json", $"{Stem}_3.json", $"{Stem}.json", $"{Stem}.xlsx",
        "GSTR1_27AKXPD4821M1ZM_112026_2.json", $"{Stem}_copy.json", "notes.txt"
    ];

    [Fact(DisplayName = "A download in two parts writes over part 2 and leaves part 3 and the one-file return out of date")]
    public void SplitDownload_ReplacesItsPartsAndListsTheRest()
    {
        Gstr1FilePart[] parts = [new($"{Stem}_1.json", ""), new($"{Stem}_2.json", "")];

        var earlier = Gstr1File.EarlierFiles(December1(), parts, $"{Stem}_1.json", Folder);

        Assert.Equal([$"{Stem}_2.json"], earlier.Replaced);
        Assert.Equal([$"{Stem}.json", $"{Stem}_3.json"], earlier.Stale);
        Assert.True(earlier.Any);
    }

    [Fact(DisplayName = "A download in one file leaves every part of an earlier split download out of date")]
    public void OneFileDownload_ListsTheEarlierParts()
    {
        Gstr1FilePart[] parts = [new($"{Stem}.json", "")];

        var earlier = Gstr1File.EarlierFiles(December1(), parts, $"{Stem}.json", Folder);

        Assert.Empty(earlier.Replaced);
        Assert.Equal([$"{Stem}_1.json", $"{Stem}_2.json", $"{Stem}_3.json"], earlier.Stale);
    }

    [Fact(DisplayName = "Names are matched whatever their case, and a folder with nothing earlier has nothing to ask about")]
    public void CaseAndEmptyFolder()
    {
        Gstr1FilePart[] parts = [new($"{Stem}_1.json", ""), new($"{Stem}_2.json", "")];

        Assert.Equal([$"{Stem}_2.JSON".ToLowerInvariant()],
            Gstr1File.EarlierFiles(December1(), parts, $"{Stem}_1.json", [$"{Stem}_2.JSON".ToLowerInvariant()]).Replaced);
        Assert.False(Gstr1File.EarlierFiles(December1(), parts, $"{Stem}_1.json", ["notes.txt"]).Any);
    }
}
