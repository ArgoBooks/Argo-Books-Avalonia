using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>The harness only ever runs against the test database, and says why when it can't.</summary>
public sealed class SyncServerGuardTests
{
    private const string Refusal = "{\"error\":\"sync harness refused to start: DB_NAME is not argo_books_test\"}";

    [Fact]
    public void TheRoutersRefusal_SkipsTheTestsWithTheReason()
    {
        var reason = SyncServerProbe.ReasonFor(500, Refusal);

        Assert.NotNull(reason);
        Assert.Contains("DB_NAME is not argo_books_test", reason);
        Assert.Contains("argo_books_test", reason);
    }

    [Theory]
    [InlineData(503, "{\"success\":false}")]
    [InlineData(200, "{\"success\":true}")]
    [InlineData(500, "<html>Fatal error</html>")]
    public void AnythingButAskingForCredentials_SkipsTheTests(int status, string body) =>
        Assert.NotNull(SyncServerProbe.ReasonFor(status, body));

    [Fact]
    public void AskingForCredentials_MeansTheServerIsReady() =>
        Assert.Null(SyncServerProbe.ReasonFor(401, "{\"success\":false,\"error\":\"Unauthorized\",\"errorCode\":\"UNAUTHORIZED\"}"));

    [SyncE2EFact]
    [Trait("Category", "E2E")]
    public async Task TheRealRouter_RefusesAnyDatabaseButTheTestOne()
    {
        var website = SyncServerProbe.Website!;
        var root = TestTempFolder.New("argo-e2e-guard-");
        var routerFolder = Path.Combine(root, "tests", "Integration", "Sync");
        Directory.CreateDirectory(routerFolder);
        Directory.CreateDirectory(Path.Combine(root, "vendor"));
        File.Copy(Path.Combine(website, SyncServerProbe.RouterPath), Path.Combine(routerFolder, "sync-router.php"));
        var autoload = Path.Combine(website, "vendor", "autoload.php").Replace('\\', '/');
        await File.WriteAllTextAsync(Path.Combine(root, "vendor", "autoload.php"), $"<?php\nrequire '{autoload}';\n");
        await File.WriteAllTextAsync(Path.Combine(root, ".env.testing"), "DB_NAME=\"argo_books\"\n");

        using var guarded = SyncServer.Start(root, SyncServerProbe.FindPhp()!);
        var (status, body) = await guarded.AskWithoutCredentialsAsync();

        Assert.Equal(500, status);
        Assert.Contains(SyncServerProbe.RefusalMarker, body);
        Assert.NotNull(SyncServerProbe.ReasonFor(status, body));
    }
}
