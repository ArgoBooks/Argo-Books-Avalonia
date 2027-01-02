namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>One of ZATCA's exemption and zero-rating reasons, with the wording BR-KSA-83 requires beside it.</summary>
public sealed record ZatcaVatexCode(string Code, string Category, string English, string Arabic);

/// <summary>The VATEX-SA list of the XML implementation standard, section 11.2.4.</summary>
public static class ZatcaVatex
{
    public static IReadOnlyList<ZatcaVatexCode> All { get; } =
    [
        new("VATEX-SA-29", "E", "Financial services mentioned in Article 29 of the VAT Regulations", "الخدمات المالية"),
        new("VATEX-SA-29-7", "E", "Life insurance services mentioned in Article 29 of the VAT Regulations", "عقد تأمين على الحياة"),
        new("VATEX-SA-30", "E", "Real estate transactions mentioned in Article 30 of the VAT Regulations", "التوريدات العقارية المعفاة من الضريبة"),
        new("VATEX-SA-32", "Z", "Export of goods", "صادرات السلع من المملكة"),
        new("VATEX-SA-33", "Z", "Export of services", "صادرات الخدمات من المملكة"),
        new("VATEX-SA-34-1", "Z", "The international transport of Goods", "النقل الدولي للسلع"),
        new("VATEX-SA-34-2", "Z", "international transport of passengers", "النقل الدولي للركاب"),
        new("VATEX-SA-34-3", "Z", "services directly connected and incidental to a Supply of international passenger transport",
            "الخدمات المرتبطة مباشرة أو عرضياً بتوريد النقل الدولي للركاب"),
        new("VATEX-SA-34-4", "Z", "Supply of a qualifying means of transport", "توريد وسائل النقل المؤهلة"),
        new("VATEX-SA-34-5", "Z", "Any services relating to Goods or passenger transportation, as defined in article twenty five of these Regulations",
            "الخدمات ذات الصلة بنقل السلع أو الركاب، وفقاً للتعريف الوارد بالمادة الخامسة والعشرين من اللائحة التنفيذية لنظام ضريبة القيمة المضافة"),
        new("VATEX-SA-35", "Z", "Medicines and medical equipment", "الأدوية والمعدات الطبية"),
        new("VATEX-SA-36", "Z", "Qualifying metals", "المعادن المؤهلة"),
        new("VATEX-SA-EDU", "Z", "Private education to citizen", "الخدمات التعليمية الخاصة للمواطنين"),
        new("VATEX-SA-HEA", "Z", "Private healthcare to citizen", "الخدمات الصحية الخاصة للمواطنين"),
        new("VATEX-SA-MLTRY", "Z", "supply of qualified military goods", "توريد السلع العسكرية المؤهلة"),
        new("VATEX-SA-OOS", "O", "Reason is free text, to be provided by the taxpayer on case to case basis",
            "السبب يتم تزويده من قبل المكلف على أساس كل حالة على حدة")
    ];

    public static ZatcaVatexCode? Find(string? code) =>
        code == null ? null : All.FirstOrDefault(c => string.Equals(c.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The codes a tax code of the category may carry: E, Z or O.</summary>
    public static IReadOnlyList<string> For(string? category) => All.Where(c => c.Category == category).Select(c => c.Code).ToList();

    /// <summary>The category ZATCA takes for an EN 16931 category: exports are zero-rated, and anything else without VAT is out of scope.</summary>
    public static string CategoryFor(string category) => category switch
    {
        "S" or "Z" or "E" or "O" => category,
        "G" or "K" => "Z",
        _ => "O"
    };
}
