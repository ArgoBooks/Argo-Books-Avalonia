namespace ArgoBooks.Core.Services.Brazil;

/// <summary>A Brazilian city by its IBGE code, as the DPS, the access key and Domínio's records name it.</summary>
public sealed record BrazilCity(string Code, string Name, string State)
{
    public string Label => $"{Name} ({State})";

    public string PrintName => $"{Name} - {State}";
}

/// <summary>The cities Argo knows by IBGE code. The build loads the IBGE's full list of 5,571; these are the ones the design shows.</summary>
public static class BrazilCities
{
    public const string SaoPaulo = "3550308";
    public const string Campinas = "3509502";
    public const string Curitiba = "4106902";

    public static IReadOnlyList<BrazilCity> All { get; } =
    [
        new(SaoPaulo, "São Paulo", "SP"),
        new(Campinas, "Campinas", "SP"),
        new("3518800", "Guarulhos", "SP"),
        new("3548708", "São Bernardo do Campo", "SP"),
        new("3547809", "Santo André", "SP"),
        new("3548500", "Santos", "SP"),
        new("3549904", "São José dos Campos", "SP"),
        new("3543402", "Ribeirão Preto", "SP"),
        new("3552205", "Sorocaba", "SP"),
        new("3304557", "Rio de Janeiro", "RJ"),
        new("3106200", "Belo Horizonte", "MG"),
        new(Curitiba, "Curitiba", "PR"),
        new("4205407", "Florianópolis", "SC"),
        new("4314902", "Porto Alegre", "RS"),
        new("5300108", "Brasília", "DF"),
        new("2927408", "Salvador", "BA"),
        new("2611606", "Recife", "PE"),
        new("2304400", "Fortaleza", "CE"),
    ];

    public static BrazilCity? Find(string? code) => All.FirstOrDefault(c => c.Code == code);

    public static string NameOf(string? code) => Find(code)?.PrintName ?? code ?? string.Empty;
}

/// <summary>Where LC 116/2003 art. 3 makes a service's ISS due.</summary>
public enum IssPlace
{
    /// <summary>Where the provider is established, the general rule.</summary>
    Provider,
    /// <summary>Where the fair, exhibition or congress takes place (art. 3, XXI, for 17.10).</summary>
    Event
}

/// <summary>A national service code (cTribNac) with its LC 116/2003 item, its default NBS code and its ISS rules.</summary>
public sealed record BrazilService(string Code, string Item, string Description, string Nbs, IssPlace IssPlace, bool CompanyCustomerWithholds)
{
    /// <summary>The code as the DANFSe and the editor print it, such as 17.06.01.</summary>
    public string Dotted => $"{Code[..2]}.{Code[2..4]}.{Code[4..]}";

    public string Label => $"{Dotted} · {ShortName}";

    public string ShortName { get; init; } = Description;

    /// <summary>The NBS code as printed, such as 1.1406.11.00.</summary>
    public string DottedNbs => Nbs.Length == 9 ? $"{Nbs[0]}.{Nbs[1..5]}.{Nbs[5..7]}.{Nbs[7..]}" : Nbs;
}

/// <summary>The national service codes an agency uses. The build loads the whole of Anexo B (cTribNac) and Anexo VIII (NBS correlation) of the NFS-e layout.</summary>
public static class BrazilServices
{
    public const string Advertising = "170601";
    public const string Fairs = "171001";

    public static IReadOnlyList<BrazilService> All { get; } =
    [
        new(Advertising, "17.06",
            "Propaganda e publicidade, inclusive promoção de vendas, planejamento de campanhas ou sistemas de publicidade, elaboração de desenhos, textos e demais materiais publicitários.",
            "114061100", IssPlace.Provider, CompanyCustomerWithholds: false) { ShortName = "Propaganda e publicidade" },
        new(Fairs, "17.10",
            "Planejamento, organização e administração de feiras, exposições, congressos e congêneres.",
            "118066300", IssPlace.Event, CompanyCustomerWithholds: true) { ShortName = "Feiras, exposições e congressos" },
        new("100801", "10.08",
            "Agenciamento de publicidade e propaganda, inclusive o agenciamento de veiculação por quaisquer meios.",
            "114062000", IssPlace.Provider, CompanyCustomerWithholds: false) { ShortName = "Agenciamento de publicidade" },
        new("172501", "17.25",
            "Inserção de textos, desenhos e outros materiais de propaganda e publicidade, em qualquer meio.",
            "114062000", IssPlace.Provider, CompanyCustomerWithholds: false) { ShortName = "Inserção de publicidade" },
        new("230101", "23.01",
            "Serviços de programação e comunicação visual, desenho industrial e congêneres.",
            "114099000", IssPlace.Provider, CompanyCustomerWithholds: false) { ShortName = "Comunicação visual" },
    ];

    public static BrazilService? Find(string? code) => All.FirstOrDefault(s => s.Code == code);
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
