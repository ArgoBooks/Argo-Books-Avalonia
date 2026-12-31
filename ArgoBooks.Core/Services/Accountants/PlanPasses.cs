using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Accountants;

/// <summary>Reads the plan pass a file or accountant's copy carries; the copy-file format supplies the real reader through <see cref="PlanPasses.Reader"/>.</summary>
public interface IPlanPassReader
{
    /// <summary>The plan string a pass in the company grants on <paramref name="nowUtc"/>, or null when it carries no pass that is signed and in date.</summary>
    string? ValidPlan(CompanyData data, DateTime nowUtc);
}

/// <summary>Where the app looks for plan passes. An app with the accountant licence honours them without going online; any other app ignores them.</summary>
public static class PlanPasses
{
    public static IPlanPassReader Reader { get; set; } = new NoPlanPasses();

    private sealed class NoPlanPasses : IPlanPassReader
    {
        public string? ValidPlan(CompanyData data, DateTime nowUtc) => null;
    }
}
