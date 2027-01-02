using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Prints the certificate of service a leaver gets under section 42 of the Basic Conditions of Employment Act, ready to sign.</summary>
public static class ZaServiceCertificatePdfRenderer
{
    public const string Title = "Certificate of service";

    public const string WorkedFor = "{0} worked for {1}, {2}, in {3}, from {4} to {5} as {6}.";
    public const string WorkedForNoIndustry = "{0} worked for {1}, {2}, from {3} to {4} as {5}.";
    public const string WorkedForNoJob = "{0} worked for {1}, {2}, in {3}, from {4} to {5}.";
    public const string WorkedForNoIndustryOrJob = "{0} worked for {1}, {2}, from {3} to {4}.";

    public const string MonthlyPayHer = "Her pay when she left was R{0} a month.";
    public const string MonthlyPayHis = "His pay when he left was R{0} a month.";
    public const string MonthlyPayTheir = "Their pay when they left was R{0} a month.";
    public const string HourlyPayHer = "Her pay when she left was R{0} an hour.";
    public const string HourlyPayHis = "His pay when he left was R{0} an hour.";
    public const string HourlyPayTheir = "Their pay when they left was R{0} an hour.";

    #region Why the employee left, one sentence for each pronoun

    public const string ResignedHer = "She left because she resigned.";
    public const string ResignedHis = "He left because he resigned.";
    public const string ResignedTheir = "They left because they resigned.";
    public const string DismissedHer = "She left because she was dismissed.";
    public const string DismissedHis = "He left because he was dismissed.";
    public const string DismissedTheir = "They left because they were dismissed.";
    public const string ContractEndedHer = "She left because her contract ended.";
    public const string ContractEndedHis = "He left because his contract ended.";
    public const string ContractEndedTheir = "They left because their contract ended.";
    public const string RetrenchedHer = "She left because she was retrenched.";
    public const string RetrenchedHis = "He left because he was retrenched.";
    public const string RetrenchedTheir = "They left because they were retrenched.";
    public const string RetiredHer = "She left because she retired.";
    public const string RetiredHis = "He left because he retired.";
    public const string RetiredTheir = "They left because they retired.";
    public const string DiedHer = "Her employment ended when she died.";
    public const string DiedHis = "His employment ended when he died.";
    public const string DiedTheir = "Their employment ended when they died.";
    public const string ConstructiveDismissalHer = "She left because of constructive dismissal.";
    public const string ConstructiveDismissalHis = "He left because of constructive dismissal.";
    public const string ConstructiveDismissalTheir = "They left because of constructive dismissal.";
    public const string InsolventHer = "She left because the employer became insolvent.";
    public const string InsolventHis = "He left because the employer became insolvent.";
    public const string InsolventTheir = "They left because the employer became insolvent.";
    public const string BusinessClosedHer = "She left because the business closed.";
    public const string BusinessClosedHis = "He left because the business closed.";
    public const string BusinessClosedTheir = "They left because the business closed.";
    public const string SeveranceHer = "She left because she took a voluntary severance package.";
    public const string SeveranceHis = "He left because he took a voluntary severance package.";
    public const string SeveranceTheir = "They left because they took a voluntary severance package.";
    public const string AbscondedHer = "She left because she absconded.";
    public const string AbscondedHis = "He left because he absconded.";
    public const string AbscondedTheir = "They left because they absconded.";

    #endregion

    public const string SignedForFormat = "Signed for {0}";
    public const string SignatureLabel = "Signature";
    public const string NameLabel = "Name";
    public const string PositionLabel = "Position";
    public const string DateLabel = "Date";
    public const string Footer = "Certificate of service under section 42 of the Basic Conditions of Employment Act.";

    private static readonly Dictionary<string, (string Her, string His, string Their)> Reasons = new(StringComparer.Ordinal)
    {
        ["06"] = (ResignedHer, ResignedHis, ResignedTheir),
        ["04"] = (DismissedHer, DismissedHis, DismissedTheir),
        ["05"] = (ContractEndedHer, ContractEndedHis, ContractEndedTheir),
        ["11"] = (RetrenchedHer, RetrenchedHis, RetrenchedTheir),
        ["03"] = (RetiredHer, RetiredHis, RetiredTheir),
        ["02"] = (DiedHer, DiedHis, DiedTheir),
        ["07"] = (ConstructiveDismissalHer, ConstructiveDismissalHis, ConstructiveDismissalTheir),
        ["08"] = (InsolventHer, InsolventHis, InsolventTheir),
        ["14"] = (BusinessClosedHer, BusinessClosedHis, BusinessClosedTheir),
        ["16"] = (SeveranceHer, SeveranceHis, SeveranceTheir),
        ["13"] = (AbscondedHer, AbscondedHis, AbscondedTheir),
    };

    private sealed class Sheet
    {
        public List<string> Header { get; } = [];
        public string Title { get; set; } = "";
        public List<string> Paragraphs { get; } = [];
        public string SignedFor { get; set; } = "";
        public List<string> SignatureLines { get; } = [];
        public string Footer { get; set; } = "";
    }

    public static byte[] Render(ZaServiceCertificate certificate, ITranslationProvider t)
    {
        QuestPdfSetup.Apply();

        Sheet sheet = Build(certificate, t);
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page => Compose(page, sheet))).GeneratePdf(ms);
        return ms.ToArray();
    }

    /// <summary>The certificate's text as the page prints it, one string per row, for tests to read.</summary>
    public static IReadOnlyList<string> Lines(ZaServiceCertificate certificate, ITranslationProvider? t = null)
    {
        Sheet sheet = Build(certificate, t ?? DefaultTranslationProvider.Instance);
        return [.. sheet.Header, sheet.Title, .. sheet.Paragraphs, sheet.SignedFor, .. sheet.SignatureLines, sheet.Footer];
    }

    private static Sheet Build(ZaServiceCertificate c, ITranslationProvider t)
    {
        var sheet = new Sheet { Title = t.Translate(Title) };
        sheet.Header.Add(c.EmployerName);
        if (c.EmployerAddress.Length > 0)
        {
            sheet.Header.Add(c.EmployerAddress);
        }

        string start = c.StartDate is { } started ? ZaPayslips.Date(started) : "";
        string end = c.LastDay is { } last ? ZaPayslips.Date(last) : "";
        sheet.Paragraphs.Add((c.Industry, c.JobTitle) switch
        {
            ({ } industry, { } job) => string.Format(t.Translate(WorkedFor), c.EmployeeName, c.EmployerName, c.EmployerAddress, industry, start, end, job),
            (null, { } job) => string.Format(t.Translate(WorkedForNoIndustry), c.EmployeeName, c.EmployerName, c.EmployerAddress, start, end, job),
            ({ } industry, null) => string.Format(t.Translate(WorkedForNoJob), c.EmployeeName, c.EmployerName, c.EmployerAddress, industry, start, end),
            _ => string.Format(t.Translate(WorkedForNoIndustryOrJob), c.EmployeeName, c.EmployerName, c.EmployerAddress, start, end),
        });

        string pay = c.PaidByTheHour
            ? Pick(c.Pronoun, HourlyPayHer, HourlyPayHis, HourlyPayTheir)
            : Pick(c.Pronoun, MonthlyPayHer, MonthlyPayHis, MonthlyPayTheir);
        sheet.Paragraphs.Add(string.Format(t.Translate(pay), ZaPayslips.Money(c.Pay)));

        if (c.ReasonCode != null && Reasons.TryGetValue(c.ReasonCode, out var reason))
        {
            sheet.Paragraphs.Add(t.Translate(Pick(c.Pronoun, reason.Her, reason.His, reason.Their)));
        }

        sheet.SignedFor = string.Format(t.Translate(SignedForFormat), c.EmployerName);
        sheet.SignatureLines.AddRange([t.Translate(SignatureLabel), t.Translate(NameLabel), t.Translate(PositionLabel), t.Translate(DateLabel)]);
        sheet.Footer = t.Translate(Footer);
        return sheet;
    }

    private static string Pick(ZaPronoun pronoun, string her, string his, string their) => pronoun switch
    {
        ZaPronoun.Her => her,
        ZaPronoun.His => his,
        _ => their,
    };

    private static void Compose(PageDescriptor page, Sheet sheet)
    {
        page.Size(PageSizes.A4);
        page.Margin(50);
        page.DefaultTextStyle(t => t.FontSize(11).FontFamily("Helvetica"));

        page.Header().Column(col =>
        {
            col.Item().Text(sheet.Header[0]).FontSize(16).SemiBold();
            foreach (string text in sheet.Header.Skip(1))
            {
                col.Item().Text(text).FontColor(Colors.Grey.Darken2);
            }

            col.Item().PaddingVertical(12).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().Column(col =>
        {
            col.Spacing(12);
            col.Item().PaddingBottom(6).Text(sheet.Title).FontSize(18).SemiBold();
            foreach (string paragraph in sheet.Paragraphs)
            {
                col.Item().Text(paragraph);
            }

            col.Item().PaddingTop(30).Text(sheet.SignedFor).SemiBold();
            foreach (string label in sheet.SignatureLines)
            {
                col.Item().PaddingTop(8).Row(r =>
                {
                    r.ConstantItem(90).AlignBottom().Text(label).FontColor(Colors.Grey.Darken1);
                    r.RelativeItem().BorderBottom(1).BorderColor(Colors.Grey.Darken1).PaddingBottom(14);
                });
            }
        });

        page.Footer().AlignCenter().Text(sheet.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
    }
}
