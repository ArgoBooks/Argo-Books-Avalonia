using System.IO.Compression;
using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;

namespace ArgoBooks.IePayrollRates;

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
                ["build", var year, ..] => Build(year, Option(args, "--website")),
                ["check", var year, ..] => Check(year),
                _ => Usage(),
            };
        }

        private int Usage()
        {
            error.WriteLine("""
                Usage:
                  build {year} [--website <folder>]
                  check {year}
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

        private string RequireEdition(string year)
        {
            string folder = Path.Combine(RepoRoot(), "tools", "ArgoBooks.IePayrollRates", "Editions", year);
            if (!Directory.Exists(folder))
            {
                throw new IOException($"There is no edition folder for {year} at {folder}.");
            }

            return folder;
        }

        private int Build(string year, string? website)
        {
            IePayrollRateTable table = IeEditionAssembler.Assemble(RequireEdition(year));

            // The app files a downloaded edition under the year it was asked for, so the id inside must name the same year.
            if (!string.Equals(table.EditionId, "IE-" + year, StringComparison.Ordinal))
            {
                error.WriteLine($"The {year} folder holds edition {table.EditionId}; its edition.json must say IE-{year}.");
                return 1;
            }

            List<string> problems = IePayrollRateValidator.Problems(table);
            if (problems.Count > 0)
            {
                error.WriteLine($"{year} failed validation:");
                foreach (string problem in problems)
                {
                    error.WriteLine($"  {problem}");
                }

                return 1;
            }

            byte[] file = IeRateFile.Write(table);
            string? websiteFile = website == null
                ? null
                : Path.Combine(website, "resources", "downloads", "payroll", "ie", $"{year}.json.gz");

            // An app that already downloaded this revision never fetches it again, so changed figures need a higher revision.
            if (websiteFile != null && File.Exists(websiteFile) && Published(websiteFile) is { } published
                && published.Revision >= table.Revision && !published.Json.AsSpan().SequenceEqual(Unzip(file)))
            {
                error.WriteLine($"{websiteFile} is revision {published.Revision} with different figures. Raise the revision in edition.json above {published.Revision} and build again.");
                return 1;
            }

            // A revision that leaves out a PRSI rate period or subclass the published one has would charge some pay at no rate, so the app refuses it.
            if (websiteFile != null && File.Exists(websiteFile) && IeRateFile.Read(new MemoryStream(File.ReadAllBytes(websiteFile))) is { } held
                && IePayrollRateValidator.Dropped(held, table) is { Count: > 0 } dropped)
            {
                error.WriteLine($"{year} leaves out what {websiteFile} has: {string.Join(", ", dropped)}.");
                return 1;
            }

            string embedded = Path.Combine(RepoRoot(), "ArgoBooks.Core", "Resources", "Payroll", "Ie", $"{year}.json.gz");
            Directory.CreateDirectory(Path.GetDirectoryName(embedded)!);
            File.WriteAllBytes(embedded, file);
            output.WriteLine($"Built {table.EditionId} revision {table.Revision}: {table.Prsi.RatePeriods.Count} PRSI rate periods, {table.Prsi.Frequencies.Count} frequencies, {table.Benefits.Car.Categories.Count} car categories, {table.Holidays.Count} holidays, {file.Length} bytes.");
            output.WriteLine($"Wrote {embedded}");
            if (websiteFile != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(websiteFile)!);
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

        private static byte[] Unzip(byte[] gzip)
        {
            using var zip = new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress);
            using var json = new MemoryStream();
            zip.CopyTo(json);
            return json.ToArray();
        }

        private int Check(string year)
        {
            IePayrollRateTable table = IeEditionAssembler.Assemble(RequireEdition(year));
            output.WriteLine($"{table.EditionId} revision {table.Revision}, {table.EffectiveFrom:yyyy-MM-dd} to {table.EffectiveTo:yyyy-MM-dd}");
            output.WriteLine($"income tax: {table.IncomeTax.StandardRatePercent}% and {table.IncomeTax.HigherRatePercent}%, single person cut-off {table.IncomeTax.SinglePersonCutOff}; usc bands: {table.Usc.Bands.Count}");
            output.WriteLine($"prsi rate periods: {string.Join(" ", table.Prsi.RatePeriods.Select(p => $"{p.Id} ({p.From:yyyy-MM-dd} to {p.To:yyyy-MM-dd})"))}");
            output.WriteLine($"prsi frequencies: {string.Join(" ", table.Prsi.Frequencies.Select(f => $"{f.Frequency} ({f.ClassA.Count + f.ClassJ.Count + f.ClassS.Count} subclasses)"))}");
            output.WriteLine($"car categories: {string.Join(" ", table.Benefits.Car.Categories.Select(c => c.Category))}; holidays: {table.Holidays.Count}");

            List<string> problems = IePayrollRateValidator.Problems(table);
            output.WriteLine(problems.Count == 0 ? "validation: passed" : $"validation: {problems.Count} problem(s)");
            foreach (string problem in problems)
            {
                output.WriteLine($"  {problem}");
            }

            return 0;
        }
    }
}
