using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Checks;

/// <summary>Checks an EN 16931 document against the business rules of the standard and of the profile it goes out under, before anything is sent.</summary>
public static class EInvoiceChecks
{
    /// <summary>Every rule the document breaks, the builder's own problems first. Rules the standards mark as warnings are left out.</summary>
    public static IReadOnlyList<EInvoiceProblem> Run(EInvoiceDocument document, EInvoiceProfile profile)
    {
        var context = new EInvoiceCheckContext(document, profile);
        En16931Rules.Run(context);
        CodeListRules.Run(context);
        switch (profile)
        {
            case EInvoiceProfile.PeppolBis:
                PeppolRules.Run(context);
                break;
            case EInvoiceProfile.XRechnung:
                XRechnungRules.Run(context);
                break;
            case EInvoiceProfile.CiusRo:
                CiusRoRules.Run(context);
                break;
            case EInvoiceProfile.HrCius:
                HrCiusRules.Run(context);
                break;
        }

        return [.. document.BuildProblems, .. context.Problems];
    }

    /// <summary>A problem for a rule, with the rule's official wording, what it means and the field that fixes it.</summary>
    public static EInvoiceProblem Problem(string code, EInvoiceFieldRef? field)
    {
        var meaning = EInvoiceRuleMeanings.For(code);
        return new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.Check,
            Code = code,
            SystemText = EInvoiceRuleTexts.For(code),
            Meaning = meaning.Meaning,
            WhatToDo = [.. meaning.Steps],
            Field = field ?? (meaning.Target is { } target ? new EInvoiceFieldRef { Target = target, Name = meaning.Name ?? string.Empty } : null)
        };
    }
}

/// <summary>The document being checked and the problems found so far, each rule reported once per line.</summary>
internal sealed class EInvoiceCheckContext(EInvoiceDocument document, EInvoiceProfile profile)
{
    private readonly HashSet<(string Code, int? Line, string? Field)> _seen = [];

    public EInvoiceDocument Document { get; } = document;
    public EInvoiceProfile Profile { get; } = profile;
    public List<EInvoiceProblem> Problems { get; } = [];

    public bool IsCreditNote => EInvoiceCodeLists.CreditNoteTypes.Contains(Document.TypeCode.Trim());

    public void Fail(string code, int? line = null, EInvoiceFieldRef? field = null)
    {
        if (!_seen.Add((code, line, field?.Name)))
            return;

        var problem = EInvoiceChecks.Problem(code, field);
        if (line != null)
            problem.Field = new EInvoiceFieldRef
            {
                Target = problem.Field?.Target ?? EInvoiceFieldTarget.Line,
                Name = problem.Field?.Name ?? string.Empty,
                LineIndex = line
            };
        Problems.Add(problem);
    }

    public void Check(bool ok, string code, int? line = null, EInvoiceFieldRef? field = null)
    {
        if (!ok)
            Fail(code, line, field);
    }

    public static bool Has(string? value) => !string.IsNullOrWhiteSpace(value);

    /// <summary>The VAT categories used anywhere on the document: lines, allowances and charges.</summary>
    public IEnumerable<string> UsedCategories() =>
        Document.Lines.Select(l => l.VatCategory).Concat(Document.AllowancesCharges.Select(a => a.VatCategory ?? string.Empty)).Distinct();

    public bool SellerAndBuyerIn(string country) =>
        Document.Seller.Address.CountryCode == country && Document.Buyer.Address.CountryCode == country;
}

/// <summary>Argo's own problem codes, for what the builder finds before any standard's rule runs.</summary>
public static class EInvoiceRules
{
    public const string CustomerMissing = "ARGO-CUSTOMER";
    public const string FlatTax = "ARGO-FLAT-TAX";
    public const string RateMissing = "ARGO-RATE";
}
