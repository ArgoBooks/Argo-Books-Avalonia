using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za.Rates;

namespace ArgoBooks.ZaPayrollRates;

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
        private string? _root = repoRoot;

        public int Run(string[] args)
        {
            return args switch
            {
                ["build", var year, ..] when IsYear(year) => Build(year, Option(args, "--website")),
                ["check", var year, ..] when IsYear(year) => Check(year),
                ["roll", var from, var to, ..] when IsYear(from) && IsYear(to) => Roll(from, to),
                _ => Usage(),
            };
        }

        private int Usage()
        {
            error.WriteLine("""
                Usage, where a year is the one the tax year ends in (2027 for March 2026 to February 2027):
                  build {year} [--website <website folder>]
                  check {year}
                  roll {from year} {to year}
                """);
            return 2;
        }

        private static bool IsYear(string text) =>
            text.Length == 4 && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int year) && year > 2000;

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

        private string EditionFolder(string year) => Path.Combine(RepoRoot(), "tools", "ArgoBooks.ZaPayrollRates", "Editions", year);

        private string RequireEdition(string year)
        {
            string folder = EditionFolder(year);
            if (!Directory.Exists(folder))
            {
                throw new IOException($"There is no edition folder for {year} at {folder}.");
            }

            return folder;
        }

        // The app files a downloaded edition under the name it was asked for, so the id inside must name the same tax year.
        private ZaPayrollRateTable? AssembleChecked(string year)
        {
            ZaPayrollRateTable table = ZaEditionAssembler.Assemble(RequireEdition(year));
            List<string> problems = ZaPayrollRateValidator.Problems(table);
            if (!string.Equals(table.EditionId, "ZA-" + year, StringComparison.Ordinal))
            {
                problems.Insert(0, $"The {year} folder holds edition {table.EditionId}; its edition.json must say ZA-{year}.");
            }

            if (problems.Count == 0)
            {
                return table;
            }

            error.WriteLine($"{year} failed validation:");
            foreach (string problem in problems)
            {
                error.WriteLine($"  {problem}");
            }

            return null;
        }

        private int Build(string year, string? website)
        {
            if (AssembleChecked(year) is not { } table)
            {
                return 1;
            }

            byte[] file = ZaRateFile.Write(table);
            string? websiteFile = website == null ? null : Path.Combine(website, "resources", "downloads", "payroll", "za", $"{year}.json.gz");

            // An app that already downloaded this revision never fetches it again, so changed figures need a higher revision.
            if (websiteFile != null && File.Exists(websiteFile) && Published(websiteFile) is { } published
                && published.Revision >= table.Revision && !published.Json.AsSpan().SequenceEqual(Unzip(file)))
            {
                error.WriteLine($"{websiteFile} is revision {published.Revision} with different figures. Raise the revision in edition.json above {published.Revision} and build again.");
                return 1;
            }

            string embedded = Path.Combine(RepoRoot(), "ArgoBooks.Core", "Resources", "Payroll", "Za", $"{year}.json.gz");
            Directory.CreateDirectory(Path.GetDirectoryName(embedded)!);
            File.WriteAllBytes(embedded, file);
            output.WriteLine($"Built {Summary(table)}, {file.Length} bytes.");
            output.WriteLine($"Wrote {embedded}");
            if (websiteFile != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(websiteFile)!);
                File.WriteAllBytes(websiteFile, file);
                output.WriteLine($"Wrote {websiteFile}");
            }

            return 0;
        }

        private int Check(string year)
        {
            if (AssembleChecked(year) is not { } table)
            {
                return 1;
            }

            output.WriteLine(Summary(table));
            output.WriteLine($"{table.IncomeTax.Brackets.Count} income tax brackets, {table.Eti.Tables.Count} ETI tables, {table.Holidays.Count} public holidays");
            output.WriteLine("validation: passed");
            return 0;
        }

        // The rolled edition keeps last year's figures so March pay runs work before the Budget; holidays and due dates move with the calendar, so they are left for hand editing.
        private int Roll(string from, string to)
        {
            string source = RequireEdition(from);
            string target = EditionFolder(to);
            if (Directory.Exists(target))
            {
                error.WriteLine($"{target} already exists; remove it first to roll {from} into {to}.");
                return 1;
            }

            int year = int.Parse(to, CultureInfo.InvariantCulture);
            Directory.CreateDirectory(target);
            foreach (string section in ZaEditionAssembler.SectionFiles)
            {
                File.Copy(Path.Combine(source, section), Path.Combine(target, section));
            }

            JsonObject edition = JsonNode.Parse(File.ReadAllText(Path.Combine(source, ZaEditionAssembler.EditionFile))) as JsonObject
                                 ?? throw new InvalidDataException($"{source}{Path.DirectorySeparatorChar}{ZaEditionAssembler.EditionFile} must hold one JSON object.");
            edition["editionId"] = "ZA-" + to;
            edition["revision"] = 0;
            edition["effectiveFrom"] = new DateTime(year - 1, 3, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            edition["effectiveTo"] = new DateTime(year, 3, 1).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            edition["carriedForward"] = true;
            File.WriteAllText(Path.Combine(target, ZaEditionAssembler.EditionFile), edition.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");

            output.WriteLine($"Rolled {from} into {to} as ZA-{to} revision 0, carried forward.");
            output.WriteLine($"Now edit holidays.json and due.json in {target} for the new tax year, then run check {to}.");
            return 0;
        }

        private static string Summary(ZaPayrollRateTable table) =>
            $"{table.EditionId} revision {table.Revision} ({table.EffectiveFrom:yyyy-MM-dd} to {table.EffectiveTo:yyyy-MM-dd}){(table.CarriedForward ? ", carried forward" : string.Empty)}";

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

        private static byte[] Unzip(byte[] gzip)
        {
            using var zip = new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress);
            using var json = new MemoryStream();
            zip.CopyTo(json);
            return json.ToArray();
        }
    }
}
