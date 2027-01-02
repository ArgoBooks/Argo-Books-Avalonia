using System.IO.Compression;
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

    // Areas the employee window can only offer from the state's full list: the defaults the calculators pick themselves and the statewide taxes.
    private static readonly string[] KindsWithoutPlace = ["special", "default", "statewide"];

    public static int Main(string[] args) => Run(args, null, Console.Out, Console.Error);

    /// <summary>Runs one command against the repository at repoRoot, or the one around the current folder when null.</summary>
    public static int Run(string[] args, string? repoRoot, TextWriter output, TextWriter error)
    {
        try
        {
            return new Tool(repoRoot, output, error).Run(args);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or NotImplementedException)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private sealed class Tool(string? repoRoot, TextWriter output, TextWriter error)
    {
        private string? _root = repoRoot;

        public int Run(string[] args)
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

        private int Usage()
        {
            error.WriteLine("""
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

        private string RepoRoot()
        {
            if (_root != null)
            {
                return _root;
            }

            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln")))
                    {
                        _root = dir.FullName;
                        return _root;
                    }
                }
            }

            throw new IOException("Run this from inside the Argo Books repository.");
        }

        private string EditionFolder(string fileId) =>
            Path.Combine(RepoRoot(), "tools", "ArgoBooks.UsPayrollRates", "Editions", fileId);

        private string RequireEdition(string fileId)
        {
            string folder = EditionFolder(fileId);
            if (!Directory.Exists(folder))
            {
                throw new IOException($"There is no edition folder for {fileId} at {folder}.");
            }

            return folder;
        }

        private int Build(string fileId, string? website)
        {
            UsPayrollRateTable table = UsEditionAssembler.Assemble(RequireEdition(fileId));

            // The app files a downloaded edition under the name it was asked for, so the id inside must name the same half-year.
            if (!string.Equals(table.EditionId, "US-" + fileId, StringComparison.Ordinal))
            {
                error.WriteLine($"The {fileId} folder holds edition {table.EditionId}; its edition.json must say US-{fileId}.");
                return 1;
            }

            List<string> problems = UsPayrollRateValidator.Validate(table, strict: true);
            if (problems.Count > 0)
            {
                error.WriteLine($"{fileId} failed validation:");
                foreach (string problem in problems)
                {
                    error.WriteLine($"  {problem}");
                }

                return 1;
            }

            byte[] file = UsRateFile.Write(table);
            string? websiteFile = website == null ? null : Path.Combine(website, $"{fileId}.json.gz");

            // An app that already downloaded this revision never fetches it again, so changed figures need a higher revision.
            if (websiteFile != null && File.Exists(websiteFile) && Published(websiteFile) is { } published
                && published.Revision >= table.Revision && !SameContent(published.Json, file))
            {
                error.WriteLine($"{websiteFile} is revision {published.Revision} with different figures. Raise the revision in edition.json above {published.Revision} and build again.");
                return 1;
            }

            string embedded = Path.Combine(RepoRoot(), "ArgoBooks.Core", "Resources", "Payroll", "Us", $"{fileId}.json.gz");
            Directory.CreateDirectory(Path.GetDirectoryName(embedded)!);
            File.WriteAllBytes(embedded, file);
            output.WriteLine($"Built {table.EditionId} revision {table.Revision}: {table.States.Count} states, {table.LocalAreas.Count} local areas, {file.Length} bytes.");
            output.WriteLine($"Wrote {embedded}");
            if (websiteFile != null)
            {
                Directory.CreateDirectory(website!);
                File.WriteAllBytes(websiteFile, file);
                output.WriteLine($"Wrote {websiteFile}");
            }

            return 0;
        }

        // A file that can't be read gives null and one with no revision counts as -1, so a good build replaces either.
        private static (int Revision, byte[] Json)? Published(string path)
        {
            try
            {
                byte[] json = Unzip(File.ReadAllBytes(path));
                using JsonDocument document = JsonDocument.Parse(json);
                int revision = document.RootElement.TryGetProperty("revision", out JsonElement value) && value.TryGetInt32(out int number) ? number : -1;
                return (revision, json);
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException)
            {
                return null;
            }
        }

        private static bool SameContent(byte[] publishedJson, byte[] built) => publishedJson.AsSpan().SequenceEqual(Unzip(built));

        private static byte[] Unzip(byte[] gzip)
        {
            using var zip = new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress);
            using var json = new MemoryStream();
            zip.CopyTo(json);
            return json.ToArray();
        }

        private int Check(string fileId)
        {
            UsPayrollRateTable table = UsEditionAssembler.Assemble(RequireEdition(fileId));
            output.WriteLine($"{table.EditionId} revision {table.Revision}");
            output.WriteLine(table.Federal.Year > 0 && table.Federal.SocialSecurity.WageBase > 0
                ? "federal: filled"
                : "federal: not filled");

            string[] missing = AllJurisdictions.Where(j => !table.States.ContainsKey(j)).ToArray();
            output.WriteLine($"missing jurisdictions ({missing.Length} of {AllJurisdictions.Length}): {string.Join(" ", missing)}");

            string[] carried = table.States
                .Where(s => s.Value.FirstOrDefault()?.CarriedForward == true)
                .Select(s => s.Key)
                .Order(StringComparer.Ordinal)
                .ToArray();
            output.WriteLine($"carried forward: {List(carried)}");
            output.WriteLine($"carried forward local files: {List(table.LocalCarriedForward.Order(StringComparer.Ordinal))}");
            output.WriteLine($"local areas: {table.LocalAreas.Count}");

            var keyed = table.Zips.Values.Concat(table.Census.Values).SelectMany(ids => ids).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string[] listOnly = table.LocalAreas
                .Where(a => !a.Retired && !keyed.Contains(a.Id) && !KindsWithoutPlace.Contains(a.Kind))
                .Select(a => a.Id)
                .ToArray();
            output.WriteLine($"areas only the full list reaches ({listOnly.Length}): {List(listOnly)}");

            List<string> problems = UsPayrollRateValidator.Validate(table, strict: true);
            output.WriteLine(problems.Count == 0 ? "validation: passed" : $"validation: {problems.Count} problem(s)");
            foreach (string problem in problems)
            {
                output.WriteLine($"  {problem}");
            }

            return 0;
        }

        private static string List(IEnumerable<string> items)
        {
            string joined = string.Join(" ", items);
            return joined.Length == 0 ? "none" : joined;
        }

        private int Local(string state, string? sources, string? edition)
        {
            if (sources == null || edition == null)
            {
                return Usage();
            }

            ILocalBuilder? builder = LocalBuilders.All.FirstOrDefault(b => string.Equals(b.State, state, StringComparison.OrdinalIgnoreCase));
            if (builder == null)
            {
                error.WriteLine($"{state} has no local builder.");
                return 1;
            }

            if (!builder.IsImplemented)
            {
                error.WriteLine($"The {builder.State} local builder is not implemented yet.");
                return 1;
            }

            string folder = RequireEdition(edition);
            CensusFiles census = CensusFiles.Load(sources);
            builder.Build(sources, folder, census);
            ZipMajority.Add(Path.Combine(folder, "local", $"{builder.State}.json"), census);
            return 0;
        }

        private int Roll(string from, string to)
        {
            string source = RequireEdition(from);
            string target = EditionFolder(to);
            if (Directory.Exists(target))
            {
                error.WriteLine($"{to} already exists.");
                return 1;
            }

            if (to.Length != 7 || to[4] != '-' || !int.TryParse(to[..4], out int year) || to[5..] is not ("01" or "07"))
            {
                error.WriteLine("The new edition must look like 2027-01 or 2027-07.");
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

            // Every copied rate repeats the last half-year until someone checks it, so each file says so.
            foreach (string folder in new[] { "states", "local" })
            {
                string path = Path.Combine(target, folder);
                foreach (string file in Directory.Exists(path) ? Directory.GetFiles(path, "*.json") : [])
                {
                    File.WriteAllText(file, CarriedForward.Mark(File.ReadAllText(file)));
                }
            }

            output.WriteLine($"Rolled {from} to {to}.");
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
}
