using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;
using ArgoBooks.UsPayrollRates.Local;

namespace ArgoBooks.UsPayrollRates;

public static class Program
{
    private static readonly string[] AllJurisdictions =
    [
        "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "DC", "FL", "GA", "HI", "ID", "IL", "IN", "IA", "KS", "KY", "LA",
        "ME", "MD", "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ", "NM", "NY", "NC", "ND", "OH", "OK", "OR",
        "PA", "RI", "SC", "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY",
    ];

    public static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or NotImplementedException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0)
        {
            return Usage();
        }

        switch (args[0])
        {
            case "build" when args.Length >= 2:
                return Build(args[1], Option(args, "--website"));
            case "check" when args.Length >= 2:
                return Check(args[1]);
            case "local" when args.Length >= 2:
                return Local(args[1], Option(args, "--sources"), Option(args, "--edition"));
            case "roll" when args.Length >= 3:
                return Roll(args[1], args[2]);
            default:
                return Usage();
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("""
            Usage:
              build {fileId} [--website <folder>]
              check {fileId}
              local {ST} --sources <folder> --edition {fileId}
              roll {from} {to}
            """);
        return 2;
    }

    private static string? Option(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static string RepoRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln")))
                {
                    return dir.FullName;
                }
            }
        }

        throw new IOException("Run this from inside the Argo Books repository.");
    }

    private static string EditionFolder(string fileId) =>
        Path.Combine(RepoRoot(), "tools", "ArgoBooks.UsPayrollRates", "Editions", fileId);

    private static string RequireEdition(string fileId)
    {
        string folder = EditionFolder(fileId);
        if (!Directory.Exists(folder))
        {
            throw new IOException($"There is no edition folder for {fileId} at {folder}.");
        }

        return folder;
    }

    private static int Build(string fileId, string? website)
    {
        UsPayrollRateTable table = UsEditionAssembler.Assemble(RequireEdition(fileId));
        List<string> problems = UsPayrollRateValidator.Validate(table);
        if (problems.Count > 0)
        {
            Console.Error.WriteLine($"{fileId} failed validation:");
            foreach (string problem in problems)
            {
                Console.Error.WriteLine($"  {problem}");
            }

            return 1;
        }

        byte[] file = UsRateFile.Write(table);
        string embedded = Path.Combine(RepoRoot(), "ArgoBooks.Core", "Resources", "Payroll", "Us");
        Directory.CreateDirectory(embedded);
        File.WriteAllBytes(Path.Combine(embedded, $"{fileId}.json.gz"), file);
        if (website != null)
        {
            Directory.CreateDirectory(website);
            File.WriteAllBytes(Path.Combine(website, $"{fileId}.json.gz"), file);
        }

        Console.WriteLine($"Built {table.EditionId} revision {table.Revision}: {table.States.Count} states, {table.LocalAreas.Count} local areas, {file.Length} bytes.");
        return 0;
    }

    private static int Check(string fileId)
    {
        UsPayrollRateTable table = UsEditionAssembler.Assemble(RequireEdition(fileId));
        Console.WriteLine($"{table.EditionId} revision {table.Revision}");
        Console.WriteLine(table.Federal.Year > 0 && table.Federal.SocialSecurity.WageBase > 0
            ? "federal: filled"
            : "federal: not filled");

        string[] missing = AllJurisdictions.Where(j => !table.States.ContainsKey(j)).ToArray();
        Console.WriteLine($"missing jurisdictions ({missing.Length} of {AllJurisdictions.Length}): {string.Join(" ", missing)}");

        string[] carried = table.States
            .Where(s => s.Value.FirstOrDefault()?.CarriedForward == true)
            .Select(s => s.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Console.WriteLine($"carried forward: {(carried.Length == 0 ? "none" : string.Join(" ", carried))}");
        Console.WriteLine($"local areas: {table.LocalAreas.Count}");

        List<string> problems = UsPayrollRateValidator.Validate(table);
        Console.WriteLine(problems.Count == 0 ? "validation: passed" : $"validation: {problems.Count} problem(s)");
        foreach (string problem in problems)
        {
            Console.WriteLine($"  {problem}");
        }

        return 0;
    }

    private static int Local(string state, string? sources, string? edition)
    {
        if (sources == null || edition == null)
        {
            return Usage();
        }

        ILocalBuilder? builder = LocalBuilders.All.FirstOrDefault(b => string.Equals(b.State, state, StringComparison.OrdinalIgnoreCase));
        if (builder == null)
        {
            Console.Error.WriteLine($"{state} has no local builder.");
            return 1;
        }

        if (!builder.IsImplemented)
        {
            Console.Error.WriteLine($"The {builder.State} local builder is not implemented yet.");
            return 1;
        }

        builder.Build(sources, RequireEdition(edition), CensusFiles.Load(sources));
        return 0;
    }

    private static int Roll(string from, string to)
    {
        string source = RequireEdition(from);
        string target = EditionFolder(to);
        if (Directory.Exists(target))
        {
            Console.Error.WriteLine($"{to} already exists.");
            return 1;
        }

        if (to.Length != 7 || to[4] != '-' || !int.TryParse(to[..4], out int year) || to[5..] is not ("01" or "07"))
        {
            Console.Error.WriteLine("The new edition must look like 2027-01 or 2027-07.");
            return 1;
        }

        CopyFolder(source, target);
        bool first = to.EndsWith("01");
        var edition = new
        {
            editionId = $"US-{to}",
            revision = 0,
            effectiveFrom = new DateTime(year, first ? 1 : 7, 1).ToString("yyyy-MM-dd"),
            effectiveTo = new DateTime(year, first ? 6 : 12, first ? 30 : 31).ToString("yyyy-MM-dd"),
        };
        File.WriteAllText(Path.Combine(target, "edition.json"),
            JsonSerializer.Serialize(edition, new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
        Console.WriteLine($"Rolled {from} to {to}.");
        return 0;
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        foreach (string dir in Directory.GetDirectories(source))
        {
            CopyFolder(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }
}
