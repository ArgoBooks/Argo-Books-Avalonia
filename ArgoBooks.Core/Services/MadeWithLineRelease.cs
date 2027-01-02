namespace ArgoBooks.Core.Services;

/// <summary>Whether free-plan documents carry the "Made with Argo Books" line, which waits until the owner has checked every document; until then they keep the "Prepared in Argo Books" line.</summary>
public static class MadeWithLineRelease
{
    public static bool Ready { get; internal set; }
}
