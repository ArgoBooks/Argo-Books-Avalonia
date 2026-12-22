using System.IO.Compression;
using System.Text.Json;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.SalesTaxRulesTool;

public static class Program
{
    public static int Main(string[] args) => Run(args, null, Console.Out, Console.Error);

    /// <summary>Runs one command against the repository at repoRoot, or the one around the current folder when null.</summary>
    public static int Run(string[] args, string? repoRoot, TextWriter output, TextWriter error)
    {
        try
        {
            return new Tool(repoRoot, output, error).Run(args);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private sealed class Tool(string? repoRoot, TextWriter output, TextWriter error)
    {
        private static readonly JsonSerializerOptions IndexOptions = new(SalesTaxRulesFile.Options) { WriteIndented = true };

        private string? _root = repoRoot;

        public int Run(string[] args)
        {
            if (args.Length < 2)
            {
                return Usage();
            }

            switch (args[0])
            {
                case "build":
                    return Build(args[1], Option(args, "--website"));
                case "check":
                    return Check(args[1]);
                default:
                    return Usage();
            }
        }

        private int Usage()
        {
            error.WriteLine("""
                Usage:
                  build {CC|all} [--website <folder>]
                  check {CC|all}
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

        private string CountriesFolder() => Path.Combine(RepoRoot(), "tools", "ArgoBooks.SalesTaxRules", "Countries");

        private List<string> Folders(string country)
        {
            if (country == "all")
            {
                string root = CountriesFolder();
                return Directory.Exists(root) ? Directory.GetDirectories(root).Order(StringComparer.Ordinal).ToList() : [];
            }

            string folder = Path.Combine(CountriesFolder(), country.ToUpperInvariant());
            if (!File.Exists(Path.Combine(folder, "rules.json")))
            {
                throw new IOException($"There is no rules.json for {country} at {folder}.");
            }

            return [folder];
        }

        private int Build(string country, string? website)
        {
            var built = new List<SalesTaxRules>();
            var dropped = new List<SalesTaxDropped>();
            bool failed = false;

            foreach (string folder in Folders(country))
            {
                var (code, name, state, reason) = SalesTaxRulesAssembler.Status(folder);
                if (Mismatch(folder, code) is { } mismatch)
                {
                    error.WriteLine(mismatch);
                    failed = true;
                    continue;
                }

                if (state == "dropped")
                {
                    dropped.Add(new SalesTaxDropped(code, name, reason ?? string.Empty));
                    output.WriteLine($"{code} dropped: {reason}, files removed");
                    RemoveBuilt(code, website);
                    continue;
                }

                if (state == "stub")
                {
                    output.WriteLine($"{code} stub, skipped");
                    continue;
                }

                SalesTaxRules rules = SalesTaxRulesAssembler.Assemble(folder)!;
                if (BuildOne(rules, website))
                {
                    built.Add(rules);
                }
                else
                {
                    failed = true;
                }
            }

            if (failed)
            {
                return 1;
            }

            if (country == "all" && website != null)
            {
                SalesTaxIndex index = SalesTaxIndexBuilder.Build(built, dropped, DateTime.Today);
                Directory.CreateDirectory(website);
                string path = Path.Combine(website, "index.json");
                File.WriteAllText(path, JsonSerializer.Serialize(index, IndexOptions));
                output.WriteLine($"Wrote {path}");
            }

            return 0;
        }

        // The folder name is what the check and the build find a country by, so the file must say the same code.
        private static string? Mismatch(string folder, string code) =>
            string.Equals(Path.GetFileName(folder), code, StringComparison.Ordinal)
                ? null
                : $"The folder {Path.GetFileName(folder)} holds rules for {code}; rename the folder or fix the country in rules.json.";

        // A dropped country must leave the app and the website as well as the index.
        private void RemoveBuilt(string code, string? website)
        {
            File.Delete(Path.Combine(RepoRoot(), "ArgoBooks.Core", "Resources", "SalesTax", $"{code}.json.gz"));
            if (website != null)
            {
                File.Delete(Path.Combine(website, $"{code}.json.gz"));
            }
        }

        private bool BuildOne(SalesTaxRules rules, string? website)
        {
            List<string> problems = SalesTaxRulesValidator.Validate(rules);
            if (problems.Count > 0)
            {
                error.WriteLine($"{rules.Country} failed validation:");
                foreach (string problem in problems)
                {
                    error.WriteLine($"  {problem}");
                }

                return false;
            }

            byte[] file = SalesTaxRulesFile.Write(rules);
            string? websiteFile = website == null ? null : Path.Combine(website, $"{rules.Country}.json.gz");

            // An app that already downloaded this revision never fetches it again, so changed rules need a higher revision.
            if (websiteFile != null && File.Exists(websiteFile) && Published(websiteFile) is { } published
                && published.Revision >= rules.Revision && !SameContent(published.Json, file))
            {
                error.WriteLine($"{websiteFile} is revision {published.Revision} with different rules. Raise the revision in {rules.Country}'s rules.json above {published.Revision} and build again.");
                return false;
            }

            string embedded = Path.Combine(RepoRoot(), "ArgoBooks.Core", "Resources", "SalesTax", $"{rules.Country}.json.gz");
            Directory.CreateDirectory(Path.GetDirectoryName(embedded)!);
            File.WriteAllBytes(embedded, file);
            output.WriteLine($"Built {rules.Country} revision {rules.Revision}, {file.Length} bytes.");
            foreach (string warning in SalesTaxRulesValidator.Warnings(rules))
            {
                output.WriteLine($"  warning: {warning}");
            }
            output.WriteLine($"Wrote {embedded}");
            if (websiteFile != null)
            {
                Directory.CreateDirectory(website!);
                File.WriteAllBytes(websiteFile, file);
                output.WriteLine($"Wrote {websiteFile}");
            }

            return true;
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

        private int Check(string country)
        {
            foreach (string folder in Folders(country))
            {
                var (code, _, state, reason) = SalesTaxRulesAssembler.Status(folder);
                if (Mismatch(folder, code) is { } mismatch)
                {
                    output.WriteLine(mismatch);
                }
                else if (state == "stub")
                {
                    output.WriteLine($"{code} stub");
                }
                else if (state == "dropped")
                {
                    output.WriteLine($"{code} dropped: {reason}");
                }
                else
                {
                    SalesTaxRules rules = SalesTaxRulesAssembler.Assemble(folder)!;
                    List<string> problems = SalesTaxRulesValidator.Validate(rules);
                    output.WriteLine($"{code} ready revision {rules.Revision} reviewBy {rules.ReviewBy:yyyy-MM-dd} validation: {(problems.Count == 0 ? "passed" : problems.Count + " problem(s)")}");
                    foreach (string problem in problems)
                    {
                        output.WriteLine($"  {problem}");
                    }

                    foreach (string warning in SalesTaxRulesValidator.Warnings(rules))
                    {
                        output.WriteLine($"  warning: {warning}");
                    }
                }
            }

            return 0;
        }
    }
}
