using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Screens;

/// <summary>Finds the shared sample books, or makes a small company when the fixture is not there yet.</summary>
public static class SampleSnapshot
{
    public const string FixtureName = "sample-snapshot.json";

    /// <summary>Looks for .superpowers/mobile/fixtures/sample-snapshot.json in this folder, its parents, and a sibling Argo-Books-Avalonia checkout.</summary>
    public static string? FindFixture(string startDirectory)
    {
        var dir = new DirectoryInfo(startDirectory);
        while (dir is not null)
        {
            foreach (var candidate in new[]
            {
                Path.Combine(dir.FullName, ".superpowers", "mobile", "fixtures", FixtureName),
                Path.Combine(dir.FullName, "Argo-Books-Avalonia", ".superpowers", "mobile", "fixtures", FixtureName)
            })
            {
                if (File.Exists(candidate))
                    return candidate;
            }
            dir = dir.Parent;
        }
        return null;
    }

    public static PhoneSnapshot Load(string path) => SyncJson.Deserialize<PhoneSnapshot>(File.ReadAllBytes(path));

    public static PhoneSnapshot Minimal() => new()
    {
        DesktopVersion = "2.0.28",
        GeneratedAt = new DateTime(2026, 12, 21, 14, 30, 0, DateTimeKind.Utc),
        LineageId = "sample",
        Revision = 1,
        Today = new DateOnly(2026, 12, 21),
        HistoryFrom = new DateOnly(2025, 12, 1),
        Company = new SnapCompany
        {
            Uid = "sample-company",
            Name = "Maple Leaf Studio",
            Currency = new SnapCurrency { Code = "CAD", Symbol = "$", DecimalPlaces = 2 },
            DateFormat = "DD/MM/YYYY",
            Country = "Canada",
            Region = "ON"
        }
    };
}
