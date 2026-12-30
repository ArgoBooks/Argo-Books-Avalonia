using System.Reflection;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Platform;

namespace ArgoBooks.Core.Services.TaxReturn.India;

/// <summary>
/// Supplies India's income tax rules and form lines: the downloaded copy when it is newer than the one built into the app, otherwise the built-in one.
/// </summary>
public class IndiaIncomeTaxRulesService
{
    public const string FileName = "india.json";
    private const string ResourceName = "ArgoBooks.Core.Resources.IncomeTax.india.json";

    private static readonly Lazy<IndiaIncomeTaxRulesService> SharedInstance = new(() => new IndiaIncomeTaxRulesService());
    private static bool _updateChecked;

    private readonly string _cacheDirectory;
    private IndiaIncomeTaxRules? _current;

    public IndiaIncomeTaxRulesService(IPlatformService? platformService = null)
    {
        IPlatformService platform = platformService ?? PlatformServiceFactory.GetPlatformService();
        _cacheDirectory = Path.Combine(platform.GetCachePath(), "IncomeTax");
    }

    public static IndiaIncomeTaxRulesService Shared => SharedInstance.Value;

    /// <summary>The rules every screen reads.</summary>
    public static IndiaIncomeTaxRules? Rules => Shared.Current;

    public string CacheDirectory => _cacheDirectory;

    /// <summary>The rules to use, or null only if the built-in copy is unreadable and nothing was downloaded.</summary>
    public virtual IndiaIncomeTaxRules? Current => _current ??= Load();

    /// <summary>Drops the loaded copy so a newly downloaded one is picked up without a restart.</summary>
    public void Invalidate() => _current = null;

    /// <summary>Checks the website for newer rules once per run of the app, in the background.</summary>
    public static void CheckForUpdateOnce()
    {
        if (_updateChecked)
            return;
        _updateChecked = true;
        _ = new IndiaIncomeTaxRulesUpdateService(Shared).TryUpdateAsync();
    }

    private IndiaIncomeTaxRules? Load()
    {
        var embedded = BuiltIn();
        var cached = ReadCached();
        return cached != null && (embedded == null || cached.Revision > embedded.Revision) ? cached : embedded;
    }

    private IndiaIncomeTaxRules? ReadCached()
    {
        try
        {
            var path = Path.Combine(_cacheDirectory, FileName);
            return File.Exists(path) ? ParseValid(File.ReadAllText(path)) : null;
        }
        catch
        {
            // An unreadable download must not stop the built-in rules from loading.
            return null;
        }
    }

    /// <summary>The copy built into the app.</summary>
    public static IndiaIncomeTaxRules? BuiltIn()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream == null)
                return null;
            using var reader = new StreamReader(stream);
            return ParseValid(reader.ReadToEnd());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The file, or null when it does not parse or fails <see cref="IndiaIncomeTaxRulesValidator"/>.</summary>
    public static IndiaIncomeTaxRules? ParseValid(string json)
    {
        try
        {
            var rules = JsonSerializer.Deserialize<IndiaIncomeTaxRules>(json);
            return rules != null && IndiaIncomeTaxRulesValidator.Validate(rules).Count == 0 ? rules : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Checks India's income tax rules before the app uses them, the same check whether they were built in or downloaded.</summary>
public static class IndiaIncomeTaxRulesValidator
{
    private static readonly HashSet<string> Kinds = Enum.GetNames<TaxLineKind>().ToHashSet();

    private static readonly string[] Parts = ["trading", "profitAndLoss", "presumptive", "particulars"];

    /// <summary>Every line code the app works out an amount for, so a file that drops one is refused.</summary>
    private static readonly Dictionary<string, string[]> RequiredLines = new()
    {
        ["ITR-4"] = ["INbizDigital", "INbizCash", "INbizOther", "INbizAt6", "INbizAt8", "INbizIncome", "INproReceipts", "INproIncome",
                     "INcreditors", "INstock", "INdebtors", "INbank", "INcash"],
        ["ITR-3"] = ["INbizDigital", "INbizCash", "INbizOther", "INbizAt6", "INbizAt8", "INbizIncome", "INproReceipts", "INproIncome",
                     "INsales", "INopening", "INpurchases", "INclosing", "INgross", "INsalaries", "INpf", "INbadDebts", "INdepreciation", "INnet"],
    };

    public static List<string> Validate(IndiaIncomeTaxRules rules)
    {
        var problems = new List<string>();
        if (rules.Revision < 1)
            problems.Add("The revision must be 1 or more.");
        if (rules.Years.Count == 0)
            problems.Add("There are no tax years.");

        foreach (var year in rules.Years)
        {
            var name = year.TaxYear;
            if (year.From.Month != 4 || year.From.Day != 1 || year.To != year.From.AddYears(1).AddDays(-1))
                problems.Add($"{name} doesn't run from 1 April to 31 March.");
            foreach (var form in RequiredLines.Keys)
            {
                if (rules.FormLines(form, year.FormYear) == null)
                    problems.Add($"{name} names form year {year.FormYear}, which has no {form} lines.");
            }
            CheckRegime(problems, name, "new", year.NewRegime);
            CheckRegime(problems, name, "old", year.OldRegime);
            if (year.CessPercent is < 0 or > 20 || year.RoundTo is < 1 or > 100)
                problems.Add($"{name} has an unlikely cess or rounding.");
            var p = year.Presumptive;
            if (p.BusinessLimit <= 0 || p.BusinessLimitLowCash < p.BusinessLimit || p.ProfessionLimit <= 0 || p.ProfessionLimitLowCash < p.ProfessionLimit
                || p.DigitalPercent is <= 0 or > 100 || p.OtherPercent is <= 0 or > 100 || p.ProfessionPercent is <= 0 or > 100 || p.Itr4IncomeLimit <= 0)
                problems.Add($"{name} has unlikely presumptive limits or rates.");
            if (year.Audit.BusinessLimit <= 0 || year.Audit.BusinessLimitLowCash < year.Audit.BusinessLimit || year.Audit.ProfessionLimit <= 0)
                problems.Add($"{name} has unlikely audit limits.");
            var advance = year.AdvanceTax;
            if (advance.Instalments.Count == 0 || advance.Instalments[^1].Percent != 100m
                || advance.Instalments.Zip(advance.Instalments.Skip(1)).Any(pair => pair.Second.Percent <= pair.First.Percent)
                || advance.Instalments.Any(i => !IsMonthDay(i.Due)) || !IsMonthDay(advance.PresumptiveDue))
                problems.Add($"{name} has unlikely advance tax instalments.");
            if (year.ReturnDue is { } due && (!IsMonthDay(due.WithoutAudit) || !IsMonthDay(due.WithAudit)))
                problems.Add($"{name} has an unreadable return due date.");
        }

        foreach (var form in rules.Forms)
        {
            if (form.Lines.Select(l => l.Code).Distinct().Count() != form.Lines.Count)
                problems.Add($"{form.Form} {form.FormYear} repeats a line code.");
            foreach (var line in form.Lines)
            {
                if (string.IsNullOrWhiteSpace(line.Code) || string.IsNullOrWhiteSpace(line.Name) || !Kinds.Contains(line.Kind) || !Parts.Contains(line.Part))
                    problems.Add($"{form.Form} {form.FormYear} has an unreadable line {line.Code}.");
            }
            if (RequiredLines.TryGetValue(form.Form, out var required) && required.FirstOrDefault(c => form.Line(c) == null) is { } missing)
                problems.Add($"{form.Form} {form.FormYear} has no line {missing}.");
        }
        return problems;
    }

    private static void CheckRegime(List<string> problems, string year, string name, IndiaRegimeRates regime)
    {
        if (regime.Slabs.Count == 0 || regime.Slabs[^1].UpTo != null || regime.Slabs.Take(regime.Slabs.Count - 1).Any(s => s.UpTo == null)
            || regime.Slabs.Any(s => s.Percent is < 0 or > 50)
            || regime.Slabs.Take(regime.Slabs.Count - 1).Zip(regime.Slabs.Skip(1).Take(regime.Slabs.Count - 2)).Any(pair => pair.Second.UpTo <= pair.First.UpTo))
            problems.Add($"{year} has unlikely {name} regime slabs.");
        if (regime.Surcharge.Any(s => s.Percent is < 0 or > 50))
            problems.Add($"{year} has an unlikely {name} regime surcharge.");
    }

    private static bool IsMonthDay(string text) =>
        DateTime.TryParseExact("2000-" + text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);
}

/// <summary>Fetches India's income tax rules from the website, so a Budget change or new form numbers reach everyone as a file upload rather than an app release.</summary>
public class IndiaIncomeTaxRulesUpdateService
{
    private static readonly string Url = ApiConfig.BaseUrl + "/resources/downloads/income-tax/" + IndiaIncomeTaxRulesService.FileName;

    private readonly IndiaIncomeTaxRulesService _rules;
    private readonly HttpClient _http;

    /// <param name="handler">Given by tests so the refusals can be checked without a server, and left null in the app.</param>
    public IndiaIncomeTaxRulesUpdateService(IndiaIncomeTaxRulesService rules, HttpMessageHandler? handler = null)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _http = handler == null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    /// <returns>True only when this call replaced the rules in use.</returns>
    public async Task<bool> TryUpdateAsync(CancellationToken cancellationToken = default)
    {
        string json;
        try
        {
            using HttpResponseMessage response = await _http.GetAsync(Url, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return false;
            json = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception)
        {
            // Offline, a timeout or a cancelled check all leave the rules in use as they are.
            return false;
        }

        var downloaded = IndiaIncomeTaxRulesService.ParseValid(json);
        var inUse = _rules.Current;
        // A file that drops a tax year the app already knows would leave that year's summary with no rules.
        if (downloaded == null || downloaded.Revision <= (inUse?.Revision ?? 0)
            || (inUse != null && inUse.Years.Any(y => downloaded.Years.All(d => d.TaxYear != y.TaxYear))))
            return false;

        try
        {
            Directory.CreateDirectory(_rules.CacheDirectory);
            var destination = Path.Combine(_rules.CacheDirectory, IndiaIncomeTaxRulesService.FileName);
            var temporary = destination + ".tmp";

            // Written aside and moved into place, because a reader that found a half-written file would treat it as corrupt.
            File.WriteAllText(temporary, json);
            File.Move(temporary, destination, overwrite: true);

            _rules.Invalidate();
            return true;
        }
        catch (Exception)
        {
            // A read-only or full disk leaves the built-in rules working.
            return false;
        }
    }
}
