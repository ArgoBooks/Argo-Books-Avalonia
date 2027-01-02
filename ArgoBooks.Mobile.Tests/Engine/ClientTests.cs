using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ArgoBooks.Shared.Sync;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Engine;

public class ClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));
            cancellationToken.ThrowIfCancellationRequested();
            return await answer(request);
        }
    }

    private static (MobileSyncClientV2 Client, StubHandler Handler) Answering(HttpStatusCode status, string body,
        Action<HttpResponseMessage>? adjust = null)
    {
        var handler = new StubHandler(_ =>
        {
            var media = body.TrimStart().StartsWith('<') ? "text/html" : "application/json";
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, media) };
            adjust?.Invoke(response);
            return Task.FromResult(response);
        });
        return (new MobileSyncClientV2(new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan }, "https://sync.example/"), handler);
    }

    private static JsonElement BodyOf(StubHandler handler) => JsonDocument.Parse(handler.Requests.Single().Body).RootElement;

    [Fact]
    public async Task Books_come_back_with_their_times_and_the_request_names_the_device_and_the_copy_held()
    {
        var (client, handler) = Answering(HttpStatusCode.OK,
            """{"success":true,"unchanged":false,"ciphertext":"v2.abc","updated_at":"2026-12-01T09:00:01Z","server_now":"2026-12-01T09:00:00Z","queue_count":3}""");

        var answer = await client.GetSnapshotAsync("device-1", "2026-11-30T08:00:00Z", CancellationToken.None);

        Assert.Equal(SyncAnswerKind.Ok, answer.Kind);
        Assert.Equal("v2.abc", answer.Ciphertext);
        Assert.Equal("2026-12-01T09:00:01Z", answer.UpdatedAt);
        Assert.Equal(new DateTime(2026, 12, 1, 9, 0, 1, DateTimeKind.Utc), answer.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, answer.UpdatedAtUtc!.Value.Kind);
        Assert.Equal(new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc), answer.ServerNowUtc);
        Assert.Equal(3, answer.QueueCount);

        var (request, _) = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://sync.example/api/sync/snapshot/get", request.RequestUri!.ToString());
        Assert.Equal("device-1", request.Headers.GetValues(MobileSyncClientV2.DeviceTokenHeader).Single());
        Assert.Equal("2026-11-30T08:00:00Z", BodyOf(handler).GetProperty("known_updated_at").GetString());
    }

    [Fact]
    public async Task Unchanged_books_come_back_without_a_ciphertext()
    {
        var (client, _) = Answering(HttpStatusCode.OK,
            """{"success":true,"unchanged":true,"updated_at":"2026-12-01T09:00:01Z","server_now":"2026-12-01T09:00:00Z","queue_count":0}""");

        var answer = await client.GetSnapshotAsync("device-1", "2026-12-01T09:00:01Z", CancellationToken.None);

        Assert.True(answer.IsOk);
        Assert.True(answer.Unchanged);
        Assert.Null(answer.Ciphertext);
    }

    [Fact]
    public async Task No_books_on_the_server_yet_still_carries_the_server_time()
    {
        var (client, _) = Answering(HttpStatusCode.NotFound,
            """{"success":false,"errorCode":"NO_SNAPSHOT","message":"No snapshot yet.","updated_at":null,"server_now":"2026-12-01T09:00:00Z","queue_count":2}""");

        var answer = await client.GetSnapshotAsync("device-1", null, CancellationToken.None);

        Assert.False(answer.IsOk);
        Assert.True(answer.NoSnapshot);
        Assert.Equal(new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc), answer.ServerNowUtc);
        Assert.Equal(2, answer.QueueCount);
    }

    [Fact]
    public async Task A_404_is_never_success()
    {
        var (client, _) = Answering(HttpStatusCode.NotFound, "<html>Not found</html>");

        var answer = await client.PushAsync("device-1", "v2.abc", "op-1", CancellationToken.None);

        Assert.Equal(SyncAnswerKind.NotFound, answer.Kind);
        Assert.False(answer.IsOk);
    }

    [Theory]
    [InlineData("""{"success":false}""")]
    [InlineData("""{"ok":true}""")]
    [InlineData("<html><body>Sign in to the Wi-Fi</body></html>")]
    [InlineData("")]
    public async Task A_2xx_without_json_success_is_not_success(string body)
    {
        var (client, _) = Answering(HttpStatusCode.OK, body);

        var answer = await client.GetSnapshotAsync("device-1", null, CancellationToken.None);

        Assert.Equal(SyncAnswerKind.BadAnswer, answer.Kind);
        Assert.Null(answer.Ciphertext);
    }

    [Fact]
    public async Task Books_said_to_have_changed_but_missing_are_not_success()
    {
        var (client, _) = Answering(HttpStatusCode.OK, """{"success":true,"unchanged":false,"updated_at":"2026-12-01T09:00:01Z"}""");

        Assert.Equal(SyncAnswerKind.BadAnswer, (await client.GetSnapshotAsync("device-1", null, CancellationToken.None)).Kind);
    }

    [Fact]
    public async Task Only_device_revoked_counts_as_revoked()
    {
        var (revoked, _) = Answering(HttpStatusCode.Unauthorized, """{"success":false,"errorCode":"DEVICE_REVOKED","message":"Gone."}""");
        var (missingToken, _) = Answering(HttpStatusCode.Unauthorized, """{"success":false,"errorCode":"UNAUTHORIZED","message":"Missing device token."}""");

        Assert.Equal(SyncAnswerKind.Revoked, (await revoked.GetSnapshotAsync("device-1", null, CancellationToken.None)).Kind);
        Assert.Equal(SyncAnswerKind.Refused, (await missingToken.GetSnapshotAsync("device-1", null, CancellationToken.None)).Kind);
    }

    [Fact]
    public async Task Any_413_means_too_large_with_the_limit_when_the_server_gives_it()
    {
        var (fromSync, _) = Answering(HttpStatusCode.RequestEntityTooLarge,
            """{"success":false,"errorCode":"PAYLOAD_TOO_LARGE","message":"Too large.","limit_bytes":10485760}""");
        var (fromWebServer, _) = Answering(HttpStatusCode.RequestEntityTooLarge, "<html>413 Request Entity Too Large</html>");

        var withLimit = await fromSync.PushAsync("device-1", "v2.abc", "op-1", CancellationToken.None);
        var withoutLimit = await fromWebServer.PushAsync("device-1", "v2.abc", "op-1", CancellationToken.None);

        Assert.Equal(SyncAnswerKind.TooLarge, withLimit.Kind);
        Assert.Equal(10_485_760, withLimit.LimitBytes);
        Assert.Equal(SyncAnswerKind.TooLarge, withoutLimit.Kind);
        Assert.Null(withoutLimit.LimitBytes);
    }

    [Fact]
    public async Task Retry_after_is_read_from_a_busy_or_limited_server()
    {
        var (limited, _) = Answering((HttpStatusCode)429, """{"success":false,"errorCode":"RATE_LIMITED","message":"Too many."}""",
            r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(90)));
        var (busy, _) = Answering(HttpStatusCode.ServiceUnavailable, """{"success":false,"errorCode":"SERVICE_UNAVAILABLE","message":"Busy."}""",
            r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30)));

        var first = await limited.GetSnapshotAsync("device-1", null, CancellationToken.None);
        var second = await busy.PushAsync("device-1", "v2.abc", "op-1", CancellationToken.None);

        Assert.Equal(SyncAnswerKind.RateLimited, first.Kind);
        Assert.Equal(TimeSpan.FromSeconds(90), first.RetryAfter);
        Assert.Equal(SyncAnswerKind.ServerError, second.Kind);
        Assert.Equal(TimeSpan.FromSeconds(30), second.RetryAfter);
    }

    [Fact]
    public async Task A_push_counts_only_when_the_server_repeats_its_op_id()
    {
        var (echoes, handler) = Answering(HttpStatusCode.OK, """{"success":true,"op_id":"op-1"}""");
        var (other, _) = Answering(HttpStatusCode.OK, """{"success":true,"op_id":"op-2"}""");
        var (silent, _) = Answering(HttpStatusCode.OK, """{"success":true,"op_id":null}""");

        var pushed = await echoes.PushAsync("device-1", "v2.abc", "op-1", CancellationToken.None);

        Assert.True(pushed.IsOk);
        Assert.Equal("op-1", pushed.OpId);
        Assert.Equal("op-1", BodyOf(handler).GetProperty("op_id").GetString());
        Assert.Equal("v2.abc", BodyOf(handler).GetProperty("ciphertext").GetString());
        Assert.Equal(SyncAnswerKind.BadAnswer, (await other.PushAsync("device-1", "v2.abc", "op-1", CancellationToken.None)).Kind);
        Assert.Equal(SyncAnswerKind.BadAnswer, (await silent.PushAsync("device-1", "v2.abc", "op-1", CancellationToken.None)).Kind);
    }

    [Fact]
    public async Task No_connection_is_unreachable_and_the_callers_cancel_is_passed_on()
    {
        var offline = new MobileSyncClientV2(new HttpClient(new StubHandler(_ => throw new HttpRequestException("No route to host."))),
            "https://sync.example");
        Assert.Equal(SyncAnswerKind.Unreachable, (await offline.GetSnapshotAsync("device-1", null, CancellationToken.None)).Kind);

        var (client, _) = Answering(HttpStatusCode.OK, """{"success":true,"op_id":"op-1"}""");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.PushAsync("device-1", "v2.abc", "op-1", cancel.Token));
    }

    [Fact]
    public async Task Pairing_answers_carry_the_device_id_and_the_key_wait()
    {
        var (redeem, _) = Answering(HttpStatusCode.OK,
            """{"success":true,"device_token":"tok","device_id":17,"company_uid":"company-a","company_label":"Maple Bakery"}""");
        var (pending, _) = Answering(HttpStatusCode.OK, """{"success":true,"pending":true}""");
        var (key, _) = Answering(HttpStatusCode.OK, """{"success":true,"encrypted_sync_key":"abc"}""");

        var paired = await redeem.RedeemAsync("pairing-token", "Pixel", CancellationToken.None);
        var waiting = await pending.FetchPairingKeyAsync("tok", CancellationToken.None);
        var delivered = await key.FetchPairingKeyAsync("tok", CancellationToken.None);

        Assert.True(paired.IsOk);
        Assert.Equal("17", paired.DeviceId);
        Assert.Equal("company-a", paired.CompanyUid);
        Assert.True(waiting.Pending);
        Assert.Null(waiting.EncryptedSyncKey);
        Assert.False(delivered.Pending);
        Assert.Equal("abc", delivered.EncryptedSyncKey);
    }
}
