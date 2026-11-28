using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Hookbase.Exceptions;
using Hookbase.Models.Sources;
using Xunit;

namespace Hookbase.Tests;

/// <summary>
/// Connected sources (api/src/routes/sources.ts, /api/sources/:id/connection*): routes, bodies and
/// models, the connection summary on sources and the recovery marker on events, error codes, and
/// the two guarantees every SDK gives: a connect (or a key update) is never retried after an
/// ambiguous failure, and the provider key never shows up in ToString() or an error message.
/// </summary>
public class SourceConnectionTests
{
    private const string Key = "rk_test_FAKE-qz7Xv-Wq4mJ-9dLr-T2c8";

    private const string Connection = """
        {"id":"0b9f6c1e-1111-4a8e-9a39-2f0e4f2b8c01","provider":"github","environment":"live","status":"active",
         "credentialHint":"github_pat_…a1b2","credentialExpiresAt":"2027-01-01T00:00:00.000Z","accountLabel":"acme/shop",
         "remoteId":"4711","events":["push","pull_request"],
         "priorSourceSettings":{"provider":null,"hadSigningSecret":false,"rejectInvalidSignatures":null,"dedupEnabled":false,
           "dedupStrategy":null,"dedupWindowHours":24,"dedupCustomHeader":null},
         "githubTarget":{"kind":"repo","owner":"acme","repo":"shop"},
         "reconcileEnabled":true,"running":false,"nextRunAt":"2026-11-27T10:15:00.000Z","lastRunAt":"2026-11-27T10:00:00.000Z",
         "lastRun":{"startedAt":"2026-11-27T09:59:58.000Z","finishedAt":"2026-11-27T10:00:00.000Z","found":4,"alreadyReceived":1,
           "recovered":2,"requested":3,"gaveUp":0,"behind":false,"stoppedReason":"caught_up"},
         "lastError":null,"consecutiveFailures":0,"recoveredTotal":12,
         "createdAt":"2026-11-20T00:00:00.000Z","updatedAt":"2026-11-27T10:00:00.000Z"}
        """;

    private static string Calls(TestTransport t) => string.Join("\n", t.Requests.Select(r => $"{r.Method} {r.Path}{r.Query}"));

    // ---- routes, bodies and models ---------------------------------------------------------------

    [Fact]
    public async Task Every_connection_method_hits_its_route_with_an_escaped_id()
    {
        var (client, t) = TestTransport.Create();
        t.Respond($$"""{"connection":{{Connection}}}""")
         .Respond($$"""{"connection":{{Connection}},"warnings":["Another webhook already delivers here."]}""", HttpStatusCode.Created)
         .Respond($$"""{"connection":{{Connection}}}""")
         .Respond("""{"success":true,"remoteRemoved":true,"retrying":false,"message":null}""")
         .Respond("""{"queued":true}""", HttpStatusCode.Accepted)
         .Respond("""{"items":[]}""")
         .Respond("""{"items":[]}""");

        await client.Sources.GetConnectionAsync("my src");
        await client.Sources.ConnectAsync("my src", new ConnectSourceRequest { Provider = ConnectionProvider.Stripe, Credential = Key });
        await client.Sources.UpdateConnectionAsync("my src", new UpdateSourceConnectionRequest { ReconcileEnabled = false });
        await client.Sources.DisconnectAsync("my src");
        var queued = await client.Sources.RunRecoveryAsync("my src");
        await client.Sources.ListRecoveryItemsAsync("my src");
        await client.Sources.ListRecoveryItemsAsync("my src", RecoveryItemStatus.GaveUp, limit: 100);

        Assert.Equal("""
            GET /api/sources/my%20src/connection
            PUT /api/sources/my%20src/connection
            PATCH /api/sources/my%20src/connection
            DELETE /api/sources/my%20src/connection
            POST /api/sources/my%20src/connection/reconcile
            GET /api/sources/my%20src/connection/items
            GET /api/sources/my%20src/connection/items?status=gave_up&limit=100
            """.ReplaceLineEndings("\n"), Calls(t));
        Assert.Equal($$"""{"provider":"stripe","credential":"{{Key}}"}""", t.Requests[1].Body);
        Assert.Equal("""{"reconcileEnabled":false}""", t.Requests[2].Body);
        Assert.Null(t.Requests[3].Body);
        Assert.Null(t.Requests[4].Body);
        Assert.True(queued);
    }

    [Fact]
    public async Task Get_reads_every_connection_field()
    {
        var (client, t) = TestTransport.Create();
        t.Respond($$"""{"connection":{{Connection}}}""");

        var c = await client.Sources.GetConnectionAsync("src_1");

        Assert.NotNull(c);
        Assert.Equal("0b9f6c1e-1111-4a8e-9a39-2f0e4f2b8c01", c.Id);
        Assert.Equal(ConnectionProvider.GitHub, c.Provider);
        Assert.Equal("live", c.Environment);
        Assert.Equal(ConnectionStatus.Active, c.Status);
        Assert.Equal("github_pat_…a1b2", c.CredentialHint);
        Assert.Equal("2027-01-01T00:00:00.000Z", c.CredentialExpiresAt);
        Assert.Equal("acme/shop", c.AccountLabel);
        Assert.Equal("4711", c.RemoteId);
        Assert.Equal(new[] { "push", "pull_request" }, c.Events);
        Assert.False(c.PriorSourceSettings!.HadSigningSecret);
        Assert.Null(c.PriorSourceSettings.Provider);
        Assert.Equal(24, c.PriorSourceSettings.DedupWindowHours);
        Assert.Equal(new GitHubTarget { Kind = "repo", Owner = "acme", Repo = "shop" }, c.GitHubTarget);
        Assert.True(c.ReconcileEnabled);
        Assert.False(c.Running);
        Assert.Equal("2026-11-27T10:15:00.000Z", c.NextRunAt);
        Assert.Equal("2026-11-27T10:00:00.000Z", c.LastRunAt);
        Assert.Equal(4, c.LastRun!.Found);
        Assert.Equal(1, c.LastRun.AlreadyReceived);
        Assert.Equal(2, c.LastRun.Recovered);
        Assert.Equal(3, c.LastRun.Requested);
        Assert.Equal(0, c.LastRun.GaveUp);
        Assert.False(c.LastRun.Behind);
        Assert.Equal("caught_up", c.LastRun.StoppedReason);
        Assert.Null(c.LastRun.DroppedBefore);
        Assert.Null(c.LastError);
        Assert.Equal(0, c.ConsecutiveFailures);
        Assert.Equal(12, c.RecoveredTotal);
        Assert.Equal("2026-11-20T00:00:00.000Z", c.CreatedAt);
        Assert.Equal("2026-11-27T10:00:00.000Z", c.UpdatedAt);
    }

    [Fact]
    public async Task An_unconnected_source_reads_as_null_and_a_pending_connect_reads_with_its_nulls()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"connection":null}""")
         .Respond("""
            {"connection":{"id":"c1","provider":"stripe","environment":"test","status":"pending","credentialHint":"rk_test_…9z9z",
             "credentialExpiresAt":null,"accountLabel":null,"remoteId":null,"events":[],"priorSourceSettings":null,"githubTarget":null,
             "reconcileEnabled":true,"running":false,"nextRunAt":null,"lastRunAt":null,"lastRun":null,"lastError":null,
             "consecutiveFailures":0,"recoveredTotal":0,"createdAt":"2026-11-27T00:00:00Z","updatedAt":"2026-11-27T00:00:00Z"}}
            """);

        Assert.Null(await client.Sources.GetConnectionAsync("src_1"));

        var pending = await client.Sources.GetConnectionAsync("src_1");
        Assert.Equal(ConnectionStatus.Pending, pending!.Status);
        Assert.Null(pending.AccountLabel);
        Assert.Null(pending.PriorSourceSettings);
        Assert.Null(pending.GitHubTarget);
        Assert.Null(pending.LastRun);
        Assert.Empty(pending.Events);
    }

    [Fact]
    public async Task Values_the_SDK_does_not_know_still_deserialize()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"connection":{"id":"c1","provider":"shopify","environment":"staging","status":"paused","reconcileEnabled":false,
             "lastRun":{"stoppedReason":"brand_new_reason","droppedBefore":"2026-10-01T00:00:00.000Z","futureCounter":7},
             "somethingNew":{"nested":true}}}
            """)
         .Respond("""{"items":[{"providerEventId":"evt_1","method":"carrier_pigeon","status":"lost","attempts":1}]}""");

        var c = await client.Sources.GetConnectionAsync("src_1");
        Assert.Equal("shopify", c!.Provider);
        Assert.Equal("staging", c.Environment);
        Assert.Equal("paused", c.Status);
        Assert.Equal("brand_new_reason", c.LastRun!.StoppedReason);
        Assert.Equal("2026-10-01T00:00:00.000Z", c.LastRun.DroppedBefore);

        var item = Assert.Single(await client.Sources.ListRecoveryItemsAsync("src_1"));
        Assert.Equal("carrier_pigeon", item.Method);
        Assert.Equal("lost", item.Status);
    }

    [Fact]
    public async Task Connect_sends_the_GitHub_fields_under_their_API_names_and_returns_the_warnings()
    {
        var (client, t) = TestTransport.Create();
        t.Respond($$"""{"connection":{{Connection}},"warnings":["Hook 12 already delivers to this source."]}""", HttpStatusCode.Created)
         .Respond($$"""{"connection":{{Connection}},"warnings":[]}""", HttpStatusCode.Created);

        var result = await client.Sources.ConnectAsync("src_1", new ConnectSourceRequest
        {
            Provider = ConnectionProvider.GitHub,
            Credential = "github_pat_abc",
            Events = new() { "push", "pull_request" },
            GitHubRepository = "acme/shop"
        });
        await client.Sources.ConnectAsync("src_2", new ConnectSourceRequest
        {
            Provider = ConnectionProvider.GitHub,
            Credential = "github_pat_abc",
            GitHubOrganization = "acme"
        });

        Assert.Equal(
            """{"provider":"github","credential":"github_pat_abc","events":["push","pull_request"],"githubRepository":"acme/shop"}""",
            t.Requests[0].Body);
        Assert.Equal("""{"provider":"github","credential":"github_pat_abc","githubOrganization":"acme"}""", t.Requests[1].Body);
        Assert.Equal("Hook 12 already delivers to this source.", Assert.Single(result.Warnings));
        Assert.Equal("4711", result.Connection.RemoteId);
    }

    [Fact]
    public async Task Update_sends_only_the_set_fields_and_returns_the_connection()
    {
        var (client, t) = TestTransport.Create();
        t.Respond($$"""{"connection":{{Connection}}}""")
         .Respond($$"""{"connection":{{Connection}}}""");

        var updated = await client.Sources.UpdateConnectionAsync("src_1", new UpdateSourceConnectionRequest { Credential = Key });
        await client.Sources.UpdateConnectionAsync("src_1", new UpdateSourceConnectionRequest { Credential = Key, ReconcileEnabled = true });

        Assert.Equal($$"""{"credential":"{{Key}}"}""", t.Requests[0].Body);
        Assert.Equal($$"""{"credential":"{{Key}}","reconcileEnabled":true}""", t.Requests[1].Body);
        Assert.Equal(12, updated.RecoveredTotal);
    }

    [Fact]
    public async Task Disconnect_reports_what_became_of_the_webhook()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"success":true,"remoteRemoved":false,"retrying":true,"message":"GitHub was unreachable; Hookbase keeps trying."}""");

        var result = await client.Sources.DisconnectAsync("src_1");

        Assert.Equal(new DisconnectSourceResult
        {
            Success = true,
            RemoteRemoved = false,
            Retrying = true,
            Message = "GitHub was unreachable; Hookbase keeps trying."
        }, result);
    }

    [Fact]
    public async Task Recovery_items_read_every_field()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"items":[
              {"providerEventId":"evt_1","method":"self_ingest","status":"recovered","attempts":1,"providerRef":null,
               "eventId":"7c1d1f8e-2222-4f63-8a5e-0b3c5d6e7f80","firstSeenAt":"2026-11-27T09:00:00.000Z",
               "lastAttemptAt":"2026-11-27T09:00:01.000Z","recoveredAt":"2026-11-27T09:00:02.000Z"},
              {"providerEventId":"a1b2","method":"redelivery","status":"pending","attempts":2,"providerRef":"98765",
               "eventId":null,"firstSeenAt":"2026-11-27T08:00:00.000Z","lastAttemptAt":null,"recoveredAt":null}]}
            """);

        var items = await client.Sources.ListRecoveryItemsAsync("src_1", RecoveryItemStatus.Pending, 5);

        Assert.Equal("?status=pending&limit=5", t.Last.Query);
        Assert.Equal(2, items.Count);
        Assert.Equal("evt_1", items[0].ProviderEventId);
        Assert.Equal("self_ingest", items[0].Method);
        Assert.Equal(RecoveryItemStatus.Recovered, items[0].Status);
        Assert.Equal(1, items[0].Attempts);
        Assert.Null(items[0].ProviderRef);
        Assert.Equal("7c1d1f8e-2222-4f63-8a5e-0b3c5d6e7f80", items[0].EventId);
        Assert.Equal("2026-11-27T09:00:00.000Z", items[0].FirstSeenAt);
        Assert.Equal("2026-11-27T09:00:01.000Z", items[0].LastAttemptAt);
        Assert.Equal("2026-11-27T09:00:02.000Z", items[0].RecoveredAt);
        Assert.Equal("98765", items[1].ProviderRef);
        Assert.Null(items[1].EventId);
        Assert.Null(items[1].RecoveredAt);
    }

    [Fact]
    public async Task Sources_carry_their_connection_summary()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"sources":[
              {"id":"s1","name":"Stripe","slug":"stripe","connection":{"provider":"stripe","status":"credential_invalid","environment":"live","reconcileEnabled":true}},
              {"id":"s2","name":"Plain","slug":"plain","connection":null},
              {"id":"s3","name":"Old","slug":"old"}],
             "pagination":{"total":3,"page":1,"pageSize":20}}
            """)
         .Respond("""{"source":{"id":"s1","name":"Stripe","slug":"stripe","connection":{"provider":"stripe","status":"active","environment":"test","reconcileEnabled":false}}}""");

        var page = await client.Sources.ListAsync();
        var source = await client.Sources.GetAsync("s1");

        Assert.Equal(new SourceConnectionSummary
        {
            Provider = ConnectionProvider.Stripe,
            Status = ConnectionStatus.CredentialInvalid,
            Environment = "live",
            ReconcileEnabled = true
        }, page.Data[0].Connection);
        Assert.Null(page.Data[1].Connection);
        Assert.Null(page.Data[2].Connection);
        Assert.Equal("test", source.Connection!.Environment);
        Assert.False(source.Connection.ReconcileEnabled);
    }

    [Fact]
    public async Task Events_and_the_debugger_carry_the_recovery_marker()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"event":{"id":"e1","sourceId":"s1","recovery":{"method":"self_ingest","recoveredAt":"2026-11-27T10:00:00.000Z"}},
             "payload":{},"transient":false,"deliveries":[]}
            """)
         .Respond("""{"event":{"id":"e2","sourceId":"s1","recovery":null},"payload":{},"transient":false,"deliveries":[]}""")
         .Respond("""{"event":{"id":"e1","recovery":{"method":"replay","recoveredAt":"2026-11-27T11:00:00.000Z"}},"request":{"headers":{}},"deliveries":[]}""");

        var recovered = await client.Events.GetAsync("e1");
        var plain = await client.Events.GetAsync("e2");
        var debug = await client.Events.DebugAsync("e1");

        Assert.Equal("self_ingest", recovered.Recovery!.Method);
        Assert.Equal("2026-11-27T10:00:00.000Z", recovered.Recovery.RecoveredAt);
        Assert.Null(plain.Recovery);
        Assert.Equal("replay", debug.Event!.Recovery!.Method);
    }

    // ---- errors ----------------------------------------------------------------------------------

    [Fact]
    public async Task A_refused_recovery_run_exposes_its_code_and_reason()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"error":"A recovery run is in progress.","code":"RECONCILE_REFUSED","reason":"running"}""", HttpStatusCode.Conflict);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => client.Sources.RunRecoveryAsync("src_1"));

        Assert.Equal("RECONCILE_REFUSED", ex.Code);
        Assert.Equal("running", ex.Details!["reason"]);
        Assert.Equal("A recovery run is in progress.", ex.Message);
    }

    [Theory]
    [InlineData(400, "INVALID_CREDENTIAL", typeof(ValidationException))]
    [InlineData(422, "PROVIDER_CREDENTIAL_INVALID", typeof(ValidationException))]
    [InlineData(422, "PROVIDER_PERMISSION_DENIED", typeof(ValidationException))]
    [InlineData(409, "CONNECTION_CONFLICT", typeof(ConflictException))]
    [InlineData(502, "PROVIDER_UNAVAILABLE", typeof(HookbaseApiException))]
    [InlineData(503, "CONNECT_OUTCOME_UNKNOWN", typeof(HookbaseApiException))]
    public async Task Connect_errors_carry_their_code_and_never_the_key(int status, string code, Type expected)
    {
        var (client, t) = TestTransport.Create();
        t.Respond($$"""{"error":"Refused.","code":"{{code}}"}""", (HttpStatusCode)status);

        var ex = await Assert.ThrowsAnyAsync<HookbaseApiException>(() =>
            client.Sources.ConnectAsync("src_1", new ConnectSourceRequest { Provider = ConnectionProvider.Stripe, Credential = Key }));

        Assert.IsType(expected, ex);
        Assert.Equal(status, ex.StatusCode);
        Assert.Equal(code, ex.Code);
        Assert.DoesNotContain(Key, ex.ToString());
    }

    [Fact]
    public async Task A_rate_limited_connect_carries_retryAfter_from_the_header_and_the_body()
    {
        var handler = new ScriptedHandler().Then(HttpStatusCode.TooManyRequests,
            """{"error":"Too many connect attempts.","code":"RATE_LIMITED","retryAfter":1800}""",
            r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1800)));
        using var client = Client(handler);

        var ex = await Assert.ThrowsAsync<RateLimitException>(() => Connect(client));

        Assert.Equal("RATE_LIMITED", ex.Code);
        Assert.Equal(1800, ex.RetryAfter);
        Assert.Equal("1800", ex.Details!["retryAfter"]);
        Assert.Single(handler.Requests); // over 60 s: thrown, not waited out
    }

    // ---- no retry after an ambiguous failure ----------------------------------------------------

    /// <summary>Answers each request with the next scripted step; counts the attempts.</summary>
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _steps = new();
        public List<string> Requests { get; } = new();

        public ScriptedHandler Then(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> step)
        {
            _steps.Enqueue(step);
            return this;
        }

        public ScriptedHandler Then(HttpStatusCode status, string body = "{}", Action<HttpResponseMessage>? configure = null) =>
            Then((_, _) =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                configure?.Invoke(response);
                return Task.FromResult(response);
            });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            if (_steps.Count == 0) throw new InvalidOperationException("No response scripted");
            return await _steps.Dequeue()(request, cancellationToken);
        }
    }

    private static HookbaseClient Client(ScriptedHandler handler, int timeout = 30) => new(new HookbaseClientOptions
    {
        ApiKey = "whr_test",
        BaseUrl = "https://api.test.invalid",
        MaxRetries = 3,
        Timeout = timeout,
        HttpClient = new HttpClient(handler)
    });

    private static Task<ConnectSourceResult> Connect(HookbaseClient client) =>
        client.Sources.ConnectAsync("src_1", new ConnectSourceRequest { Provider = ConnectionProvider.Stripe, Credential = Key });

    // Retry-After: 0 so that a retry, if one happened, would not wait out the backoff.
    private static void NoWait(HttpResponseMessage r) => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);

    private static string ConnectedBody => $$"""{"connection":{{Connection}},"warnings":[]}""";

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task Connect_is_sent_once_on_a_5xx(int status)
    {
        var handler = new ScriptedHandler()
            .Then((HttpStatusCode)status, """{"error":"Hookbase could not confirm the connect finished.","code":"CONNECT_OUTCOME_UNKNOWN"}""", NoWait)
            .Then(HttpStatusCode.Created, ConnectedBody);
        using var client = Client(handler);

        var ex = await Assert.ThrowsAsync<HookbaseApiException>(() => Connect(client));

        Assert.Equal(status, ex.StatusCode);
        Assert.Equal("CONNECT_OUTCOME_UNKNOWN", ex.Code);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Connect_is_sent_once_on_a_network_error()
    {
        var handler = new ScriptedHandler()
            .Then((_, _) => throw new HttpRequestException("Connection reset"))
            .Then(HttpStatusCode.Created, ConnectedBody);
        using var client = Client(handler);

        var ex = await Assert.ThrowsAsync<HookbaseNetworkException>(() => Connect(client));

        Assert.Single(handler.Requests);
        Assert.DoesNotContain(Key, ex.ToString());
    }

    [Fact]
    public async Task Connect_is_sent_once_on_a_timeout()
    {
        var handler = new ScriptedHandler()
            .Then(async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token); // until the SDK's 1 s timeout fires
                throw new InvalidOperationException("unreachable");
            })
            .Then(HttpStatusCode.Created, ConnectedBody);
        using var client = Client(handler, timeout: 1);

        var ex = await Assert.ThrowsAsync<HookbaseTimeoutException>(() => Connect(client));

        Assert.Single(handler.Requests);
        Assert.DoesNotContain(Key, ex.ToString());
    }

    [Fact]
    public async Task Connect_is_still_retried_on_a_429()
    {
        var handler = new ScriptedHandler()
            .Then(HttpStatusCode.TooManyRequests, """{"error":"Slow down.","code":"RATE_LIMITED","retryAfter":0}""", NoWait)
            .Then(HttpStatusCode.Created, ConnectedBody);
        using var client = Client(handler);

        var result = await Connect(client);

        Assert.Equal(new[] { "PUT /api/sources/src_1/connection", "PUT /api/sources/src_1/connection" }, handler.Requests);
        Assert.Equal("4711", result.Connection.RemoteId);
    }

    [Fact]
    public async Task A_key_update_is_sent_once_on_a_5xx_or_a_network_error()
    {
        var handler = new ScriptedHandler()
            .Then(HttpStatusCode.BadGateway, """{"error":"Stripe timed out.","code":"PROVIDER_UNAVAILABLE"}""", NoWait)
            .Then((_, _) => throw new HttpRequestException("Connection reset"))
            .Then(HttpStatusCode.OK, $$"""{"connection":{{Connection}}}""");
        using var client = Client(handler);

        await Assert.ThrowsAsync<HookbaseApiException>(() =>
            client.Sources.UpdateConnectionAsync("src_1", new UpdateSourceConnectionRequest { Credential = Key }));
        await Assert.ThrowsAsync<HookbaseNetworkException>(() =>
            client.Sources.UpdateConnectionAsync("src_1", new UpdateSourceConnectionRequest { Credential = Key, ReconcileEnabled = true }));

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task A_key_update_is_still_retried_on_a_429()
    {
        var handler = new ScriptedHandler()
            .Then(HttpStatusCode.TooManyRequests, """{"error":"Slow down.","code":"RATE_LIMITED"}""", NoWait)
            .Then(HttpStatusCode.OK, $$"""{"connection":{{Connection}}}""");
        using var client = Client(handler);

        await client.Sources.UpdateConnectionAsync("src_1", new UpdateSourceConnectionRequest { Credential = Key });

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task An_update_without_a_key_keeps_the_normal_retries()
    {
        var handler = new ScriptedHandler()
            .Then(HttpStatusCode.ServiceUnavailable, "{}", NoWait)
            .Then(HttpStatusCode.OK, $$"""{"connection":{{Connection}}}""");
        using var client = Client(handler);

        var updated = await client.Sources.UpdateConnectionAsync("src_1", new UpdateSourceConnectionRequest { ReconcileEnabled = false });

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(12, updated.RecoveredTotal);
    }

    [Fact]
    public async Task GetConnection_keeps_the_normal_retries()
    {
        var handler = new ScriptedHandler()
            .Then(HttpStatusCode.ServiceUnavailable, "{}", NoWait)
            .Then(HttpStatusCode.OK, $$"""{"connection":{{Connection}}}""");
        using var client = Client(handler);

        var connection = await client.Sources.GetConnectionAsync("src_1");

        Assert.Equal(2, handler.Requests.Count);
        Assert.NotNull(connection);
    }

    [Fact]
    public async Task Disconnect_keeps_the_normal_retries()
    {
        var handler = new ScriptedHandler()
            .Then(HttpStatusCode.ServiceUnavailable, "{}", NoWait)
            .Then(HttpStatusCode.OK, """{"success":true,"remoteRemoved":true,"retrying":false,"message":null}""");
        using var client = Client(handler);

        var result = await client.Sources.DisconnectAsync("src_1");

        Assert.Equal(2, handler.Requests.Count);
        Assert.True(result.RemoteRemoved);
    }
}
