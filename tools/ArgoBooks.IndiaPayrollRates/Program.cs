using System.IO.Compression;
using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.IndiaPayrollRates;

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
                ["build", var fileId, ..] => Build(fileId, Option(args, "--website")),
                ["check", var fileId, ..] => Check(fileId),
                _ => Usage(),
            };
        }

        private int Usage()
        {
            error.WriteLine("""
                Usage:
                  build {fileId} [--website <folder>]
                  check {fileId}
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

        private string RequireEdition(string fileId)
        {
            string folder = Path.Combine(RepoRoot(), "tools", "ArgoBooks.IndiaPayrollRates", "Editions", fileId);
            if (!Directory.Exists(folder))
            {
                throw new IOException($"There is no edition folder for {fileId} at {folder}.");
            }

            return folder;
        }

        private int Build(string fileId, string? website)
        {
            IndiaPayrollRateTable table = IndiaEditionAssembler.Assemble(RequireEdition(fileId));

            // The app files a downloaded edition under the name it was asked for, so the id inside must name the same tax year.
            if (!string.Equals(table.EditionId, "IN-" + fileId, StringComparison.Ordinal))
            {
                error.WriteLine($"The {fileId} folder holds edition {table.EditionId}; its edition.json must say IN-{fileId}.");
                return 1;
            }

            List<string> problems = IndiaPayrollRateValidator.Validate(table);
            if (problems.Count > 0)
            {
                error.WriteLine($"{fileId} failed validation:");
                foreach (string problem in problems)
                {
                    error.WriteLine($"  {problem}");
                }

                return 1;
            }

            byte[] file = IndiaRateFile.Write(table);
            string? websiteFile = website == null ? null : Path.Combine(website, $"{fileId}.json.gz");

            // An app that already downloaded this revision never fetches it again, so changed figures need a higher revision.
            if (websiteFile != null && File.Exists(websiteFile) && Published(websiteFile) is { } published
                && published.Revision >= table.Revision && !published.Json.AsSpan().SequenceEqual(Unzip(file)))
            {
                error.WriteLine($"{websiteFile} is revision {published.Revision} with different figures. Raise the revision in edition.json above {published.Revision} and build again.");
                return 1;
            }

            string embedded = Path.Combine(RepoRoot(), "ArgoBooks.Core", "Resources", "Payroll", "India", $"{fileId}.json.gz");
            Directory.CreateDirectory(Path.GetDirectoryName(embedded)!);
            File.WriteAllBytes(embedded, file);
            output.WriteLine($"Built {table.EditionId} revision {table.Revision}: Professional Tax in {table.ProfessionalTax.Count} states, Labour Welfare Fund in {table.LabourWelfareFund.Count}, {file.Length} bytes.");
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

        private static byte[] Unzip(byte[] gzip)
        {
            using var zip = new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress);
            using var json = new MemoryStream();
            zip.CopyTo(json);
            return json.ToArray();
        }

        private static string States(IEnumerable<string> states) =>
            states.Any() ? string.Join(" ", states.Order(StringComparer.Ordinal)) : "none";

        private int Check(string fileId)
        {
            IndiaPayrollRateTable table = IndiaEditionAssembler.Assemble(RequireEdition(fileId));
            output.WriteLine($"{table.EditionId} revision {table.Revision}");
            output.WriteLine($"professional tax ({table.ProfessionalTax.Count}): {States(table.ProfessionalTax.Keys)}");
            output.WriteLine($"labour welfare fund ({table.LabourWelfareFund.Count}): {States(table.LabourWelfareFund.Keys)}");

            List<string> problems = IndiaPayrollRateValidator.Validate(table);
            output.WriteLine(problems.Count == 0 ? "validation: passed" : $"validation: {problems.Count} problem(s)");
            foreach (string problem in problems)
            {
                output.WriteLine($"  {problem}");
            }

            return 0;
        }
    }
}
