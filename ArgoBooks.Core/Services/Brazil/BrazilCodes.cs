namespace ArgoBooks.Core.Services.Brazil;

/// <summary>A Brazilian city by its IBGE code, as the DPS, the access key and Domínio's records name it.</summary>
public sealed record BrazilCity(string Code, string Name, string State)
{
    public string Label => $"{Name} ({State})";

    public string PrintName => $"{Name} - {State}";
}

/// <summary>The IBGE's 5,571 municipalities, which the DPS, the access key and Domínio's records name by code.</summary>
public static class BrazilCities
{
    public const string SaoPaulo = "3550308";
    public const string Campinas = "3509502";
    public const string Curitiba = "4106902";

    private static readonly Lazy<IReadOnlyList<BrazilCity>> List = new(() =>
        BrazilLists.Read("br-municipios.tsv.gz", p => new BrazilCity(p[0], p[1], p[2]))
            .OrderBy(c => c.Name, StringComparer.Create(new System.Globalization.CultureInfo("pt-BR"), ignoreCase: true)).ThenBy(c => c.State).ToList());

    private static readonly Lazy<Dictionary<string, BrazilCity>> ByCode = new(() => List.Value.ToDictionary(c => c.Code));

    /// <summary>Every city in alphabetical order, as the pickers list them.</summary>
    public static IReadOnlyList<BrazilCity> All => List.Value;

    public static BrazilCity? Find(string? code) => code != null && ByCode.Value.TryGetValue(code, out var city) ? city : null;

    public static string NameOf(string? code) => Find(code)?.PrintName ?? code ?? string.Empty;
}

/// <summary>Where LC 116/2003 art. 3 makes a service's ISS due.</summary>
public enum IssPlace
{
    /// <summary>Where the provider is established, the general rule.</summary>
    Provider,
    /// <summary>Where the service is carried out, such as a fair (art. 3, XXI, for 17.10), building work or transport.</summary>
    Event,
    /// <summary>Where the customer is established, such as imported services.</summary>
    Customer
}

/// <summary>A national service code (cTribNac) with its LC 116/2003 item, its usual NBS code and its ISS rules.</summary>
public sealed record BrazilService(string Code, string Item, string Description, string Nbs, IssPlace IssPlace, bool CompanyCustomerWithholds)
{
    /// <summary>The code as the DANFSe and the editor print it, such as 17.06.01.</summary>
    public string Dotted => $"{Code[..2]}.{Code[2..4]}.{Code[4..]}";

    public string Label => $"{Dotted} · {ShortName}";

    public string ShortName { get; init; } = Description;

    /// <summary>The NBS code as printed, such as 1.1406.11.00.</summary>
    public string DottedNbs => BrazilNbs.Dotted(Nbs);
}

/// <summary>An NBS code (Nomenclatura Brasileira de Serviços, version 2.0) from Anexo B of the NFS-e layout.</summary>
public sealed record BrazilNbsCode(string Code, string Description)
{
    public string Label => $"{BrazilNbs.Dotted(Code)} · {Description}";
}

public static class BrazilNbs
{
    private static readonly Lazy<IReadOnlyList<BrazilNbsCode>> List = new(() => BrazilLists.Read("br-nbs.tsv.gz", p => new BrazilNbsCode(p[0], p[1])));

    public static IReadOnlyList<BrazilNbsCode> All => List.Value;

    public static BrazilNbsCode? Find(string? code) => All.FirstOrDefault(n => n.Code == code);

    public static string Dotted(string? code) => code is { Length: 9 } ? $"{code[0]}.{code[1..5]}.{code[5..7]}.{code[7..]}" : code ?? string.Empty;
}

/// <summary>The national service list (Anexo B of the NFS-e layout, 338 codes) with the place of incidence from Anexo I.</summary>
public static class BrazilServices
{
    public const string Advertising = "170601";
    public const string Fairs = "171001";

    // The agency codes the design shows carry a short name and the NBS code their services usually take.
    private static readonly Dictionary<string, (string ShortName, string Nbs)> Known = new()
    {
        [Advertising] = ("Propaganda e publicidade", "114061100"),
        [Fairs] = ("Feiras, exposições e congressos", "118066300"),
        ["100801"] = ("Agenciamento de publicidade", "114062000"),
        ["172501"] = ("Inserção de publicidade", "114062000"),
        ["230101"] = ("Comunicação visual", "114099000"),
    };

    private static readonly Lazy<IReadOnlyList<BrazilService>> List = new(() => BrazilLists.Read("br-servicos.tsv.gz", p =>
    {
        var code = p[0];
        var place = p[1] switch { "P" => IssPlace.Event, "T" => IssPlace.Customer, _ => IssPlace.Provider };
        var item = $"{int.Parse(code[..2], System.Globalization.CultureInfo.InvariantCulture)}.{code[2..4]}";
        var known = Known.TryGetValue(code, out var k) ? k : (ShortName: Shorten(p[3]), Nbs: string.Empty);
        return new BrazilService(code, item, p[3], known.Nbs, place, p[2] == "W") { ShortName = known.ShortName };
    }));

    private static readonly Lazy<Dictionary<string, BrazilService>> ByCode = new(() => List.Value.ToDictionary(s => s.Code));

    public static IReadOnlyList<BrazilService> All => List.Value;

    public static BrazilService? Find(string? code) => code != null && ByCode.Value.TryGetValue(code, out var service) ? service : null;

    private static string Shorten(string text) => text.Length <= 90 ? text.TrimEnd('.') : text[..text.LastIndexOf(' ', 88)].TrimEnd(',', ';', ' ') + "…";
}

/// <summary>Reads one of the tab separated Brazilian lists built into Argo.</summary>
internal static class BrazilLists
{
    public static IReadOnlyList<T> Read<T>(string file, Func<string[], T> make)
    {
        var assembly = typeof(BrazilLists).Assembly;
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + file, StringComparison.Ordinal));
        if (name == null)
            return [];
        using var reader = new StreamReader(new System.IO.Compression.GZipStream(assembly.GetManifestResourceStream(name)!,
            System.IO.Compression.CompressionMode.Decompress), System.Text.Encoding.UTF8);
        var list = new List<T>();
        while (reader.ReadLine() is { } line)
            if (line.Length > 0)
                list.Add(make(line.Split('\t')));
        return list;
    }
}

/// <summary>A motive code the Sefin Nacional takes with a cancellation (e101101 cMotivo) or a substitution (subst cMotivo).</summary>
public sealed record NfseMotive(string Code, string Name);

public static class NfseMotives
{
    public const string Other = "99";

    public static IReadOnlyList<NfseMotive> Cancellation { get; } =
    [
        new("1", "Erro na emissão"),
        new("2", "Serviço não prestado"),
        new("9", "Outros"),
    ];

    public static IReadOnlyList<NfseMotive> Substitution { get; } =
    [
        new("01", "Desenquadramento de NFS-e do Simples Nacional"),
        new("02", "Enquadramento de NFS-e no Simples Nacional"),
        new("03", "Inclusão retroativa de imunidade ou isenção"),
        new("04", "Exclusão retroativa de imunidade ou isenção"),
        new("05", "Rejeição pelo tomador ou intermediário"),
        new(Other, "Outros"),
    ];
}
