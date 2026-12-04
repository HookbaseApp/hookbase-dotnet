using System.Net;
using System.Text.Json;
using Hookbase.Exceptions;
using Hookbase.Json;
using Hookbase.Models.Deliveries;
using Hookbase.Models.Destinations;
using Hookbase.Models.Events;
using Hookbase.Models.Routes;
using Xunit;

namespace Hookbase.Tests;

/// <summary>
/// Shadow traffic (api/src/utils/shadowApi.ts, routes/destinations.ts, routes/routes.ts,
/// routes/events.ts): a destination's purpose, a route's mode and sampleRate, the shadow-deliveries
/// log and its iterator, the event debugger's route entries, and the error codes. Purpose, mode,
/// status and reason are open strings: a value this SDK does not know reads, and writes back, as is.
/// </summary>
public class ShadowTrafficTests
{
    private const string ShadowCopy = """
        {"id":"7e0c9a52-3c1f-8d2e-9b4a-0f1e2d3c4b5a","eventId":"evt_1","routeId":"rt_1","destinationId":"dst_s",
         "status":"failed","reason":"http_status","statusCode":503,"latencyMs":812,"error":"Receiver answered 503",
         "responseExcerpt":"upstream unavailable","scrubbedValues":4,
         "createdAt":"2026-12-04T10:00:00.123456Z","completedAt":"2026-12-04T10:00:01.000Z"}
        """;

    private static string Calls(TestTransport t) => string.Join("\n", t.Requests.Select(r => $"{r.Method} {r.Path}{r.Query}"));

    // ---- destinations: purpose -------------------------------------------------------------------

    [Fact]
    public async Task Destinations_read_their_purpose_on_create_get_and_list()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"destination":{"id":"dst_s","name":"Laptop","slug":"laptop","type":"http","url":"https://shadow.example/hook","purpose":"shadow","hasSigningSecret":true,"signingSecret":"whsec_x"}}""", HttpStatusCode.Created)
         .Respond("""{"destination":{"id":"dst_s","purpose":"shadow"}}""")
         .Respond("""
            {"destinations":[{"id":"d1","purpose":"live"},{"id":"d2","purpose":"shadow"},{"id":"d3","purpose":"canary"},{"id":"d4"}],
             "pagination":{"total":4,"page":1,"pageSize":20}}
            """);

        var created = await client.Destinations.CreateAsync(new CreateDestinationRequest
        {
            Name = "Laptop",
            Url = "https://shadow.example/hook",
            Purpose = DestinationPurpose.Shadow
        });
        var got = await client.Destinations.GetAsync("dst_s");
        var page = await client.Destinations.ListAsync();

        Assert.Equal(DestinationPurpose.Shadow, created.Purpose);
        Assert.Equal(DestinationPurpose.Shadow, got.Purpose);
        Assert.Equal(new[] { "live", "shadow", "canary", null }, page.Data.Select(d => d.Purpose));
        Assert.Equal("""{"name":"Laptop","slug":"laptop","url":"https://shadow.example/hook","purpose":"shadow"}""", t.Requests[0].Body);
    }

    [Fact]
    public void An_unknown_purpose_round_trips()
    {
        var read = JsonSerializer.Deserialize<Destination>("""{"id":"d1","purpose":"canary"}""", HookbaseJson.Options)!;
        var written = JsonSerializer.SerializeToElement(read, HookbaseJson.Options);

        Assert.Equal("canary", read.Purpose);
        Assert.Equal("canary", written.GetProperty("purpose").GetString());
    }

    [Fact]
    public void Create_omits_purpose_unless_it_is_set()
    {
        var live = JsonSerializer.SerializeToElement(new CreateDestinationRequest { Name = "Orders", Url = "https://a.example/h" }, HookbaseJson.Options);
        var explicitLive = JsonSerializer.Serialize(new CreateDestinationRequest { Name = "Orders", Purpose = DestinationPurpose.Live }, HookbaseJson.Options);

        Assert.False(live.TryGetProperty("purpose", out _));
        Assert.Contains("\"purpose\":\"live\"", explicitLive);
    }

    [Fact]
    public async Task Update_sends_purpose_only_when_the_caller_sets_it()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"success":true}""").Respond("""{"success":true}""");

        await client.Destinations.UpdateAsync("dst_s", new UpdateDestinationRequest { Name = "Laptop 2" });
        await client.Destinations.UpdateAsync("dst_s", new UpdateDestinationRequest { Name = "Laptop 2", Purpose = DestinationPurpose.Shadow });

        Assert.Equal("""{"name":"Laptop 2"}""", t.Requests[0].Body);
        Assert.Equal("""{"name":"Laptop 2","purpose":"shadow"}""", t.Requests[1].Body);
    }

    [Fact]
    public async Task Export_reads_purpose_and_import_sends_it()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"version":"1.0","destinations":[{"name":"Laptop","slug":"laptop","type":"http","url":"https://shadow.example/hook","purpose":"shadow"}]}""")
         .Respond("""{"success":true,"summary":{"imported":1}}""");

        var export = await client.Destinations.ExportAsync();
        await client.Destinations.ImportAsync(new ImportDestinationsRequest
        {
            Destinations = new()
            {
                new CreateDestinationRequest { Name = "Laptop", Slug = "laptop", Url = "https://shadow.example/hook", Purpose = DestinationPurpose.Shadow },
                new CreateDestinationRequest { Name = "Orders", Slug = "orders", Url = "https://orders.example/h" }
            }
        });

        Assert.Equal(DestinationPurpose.Shadow, Assert.Single(export.Destinations!).Purpose);
        var sent = t.Last.Json.GetProperty("destinations");
        Assert.Equal("shadow", sent[0].GetProperty("purpose").GetString());
        Assert.False(sent[1].TryGetProperty("purpose", out _));
    }

    [Theory]
    [InlineData(409, "PURPOSE_IMMUTABLE", typeof(ConflictException))]
    [InlineData(400, "SHADOW_DESTINATION_HTTP_ONLY", typeof(ValidationException))]
    [InlineData(400, "SHADOW_STATIC_IP_UNSUPPORTED", typeof(ValidationException))]
    [InlineData(400, "SHADOW_URL_REFUSED", typeof(ValidationException))]
    [InlineData(400, "SHADOW_TUNNEL_NOT_FOUND", typeof(ValidationException))]
    [InlineData(403, "FEATURE_DISABLED", typeof(ForbiddenException))]
    [InlineData(403, "PLAN_REQUIRED", typeof(ForbiddenException))]
    public async Task Destination_errors_keep_the_API_code(int status, string code, Type expected)
    {
        var (client, t) = TestTransport.Create();
        t.Respond($$"""{"error":"Refused.","code":"{{code}}"}""", (HttpStatusCode)status);

        var ex = await Assert.ThrowsAnyAsync<HookbaseApiException>(() => client.Destinations.CreateAsync(new CreateDestinationRequest
        {
            Name = "Laptop",
            Type = DestinationType.Sqs,
            Purpose = DestinationPurpose.Shadow
        }));

        Assert.IsType(expected, ex);
        Assert.Equal(code, ex.Code);
        Assert.Equal("Refused.", ex.Message);
    }

    // ---- routes: mode and sampleRate -------------------------------------------------------------

    [Fact]
    public async Task Routes_read_mode_and_sampleRate_and_a_live_route_reads_a_null_rate()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"routes":[
              {"id":"rt_s","name":"Shadow","mode":"shadow","sampleRate":0.25},
              {"id":"rt_l","name":"Live","mode":"live","sampleRate":null},
              {"id":"rt_x","name":"Future","mode":"mirror","sampleRate":0.5},
              {"id":"rt_o","name":"Old"}],
             "pagination":{"total":4,"page":1,"pageSize":20}}
            """)
         .Respond("""{"route":{"id":"rt_s","mode":"shadow","sampleRate":1}}""");

        var page = await client.Routes.ListAsync();
        var got = await client.Routes.GetAsync("rt_s");

        Assert.Equal(DestinationPurpose.Shadow, page.Data[0].Mode);
        Assert.Equal(0.25, page.Data[0].SampleRate);
        Assert.Equal(DestinationPurpose.Live, page.Data[1].Mode);
        Assert.Null(page.Data[1].SampleRate);
        Assert.Equal("mirror", page.Data[2].Mode);
        Assert.Null(page.Data[3].Mode);
        Assert.Null(page.Data[3].SampleRate);
        Assert.Equal(1.0, got.SampleRate);
    }

    [Fact]
    public void An_unknown_mode_round_trips_and_a_null_rate_is_not_written()
    {
        var read = JsonSerializer.Deserialize<Route>("""{"id":"rt_x","mode":"mirror","sampleRate":null}""", HookbaseJson.Options)!;
        var written = JsonSerializer.SerializeToElement(read, HookbaseJson.Options);

        Assert.Equal("mirror", written.GetProperty("mode").GetString());
        Assert.False(written.TryGetProperty("sampleRate", out _));
    }

    [Fact]
    public async Task Create_sends_sampleRate_only_when_set_and_reads_back_the_mode()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"route":{"id":"rt_s","name":"Shadow","sourceId":"src_1","destinationId":"dst_s","mode":"shadow","sampleRate":0.25}}""", HttpStatusCode.Created)
         .Respond("""{"route":{"id":"rt_l","name":"Live","sourceId":"src_1","destinationId":"dst_l","mode":"live","sampleRate":null}}""", HttpStatusCode.Created);

        var shadow = await client.Routes.CreateAsync(new CreateRouteRequest
        {
            Name = "Shadow",
            SourceId = "src_1",
            DestinationId = "dst_s",
            SampleRate = 0.25
        });
        var live = await client.Routes.CreateAsync(new CreateRouteRequest { Name = "Live", SourceId = "src_1", DestinationId = "dst_l" });

        Assert.Equal("""{"name":"Shadow","sourceId":"src_1","destinationId":"dst_s","sampleRate":0.25}""", t.Requests[0].Body);
        Assert.Equal("""{"name":"Live","sourceId":"src_1","destinationId":"dst_l"}""", t.Requests[1].Body);
        Assert.Equal((DestinationPurpose.Shadow, 0.25), (shadow.Mode, shadow.SampleRate));
        Assert.Equal(DestinationPurpose.Live, live.Mode);
        Assert.Null(live.SampleRate);
    }

    [Fact]
    public async Task Update_sends_sampleRate_only_when_set()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"success":true}""").Respond("""{"success":true}""").Respond("""{"success":true}""");

        await client.Routes.UpdateAsync("rt_s", new UpdateRouteRequest { SampleRate = 0.05 });
        await client.Routes.UpdateAsync("rt_s", new UpdateRouteRequest { Name = "Renamed" });
        await client.Routes.UpdateAsync("rt_s", new UpdateRouteRequest { SampleRate = 1 });

        Assert.Equal("""{"sampleRate":0.05}""", t.Requests[0].Body);
        Assert.Equal("""{"name":"Renamed"}""", t.Requests[1].Body);
        Assert.Equal("""{"sampleRate":1}""", t.Requests[2].Body);
    }

    [Fact]
    public async Task Export_reads_sampleRate_and_import_sends_it_only_when_set()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"version":"1.0","routes":[
              {"name":"Shadow","sourceSlug":"stripe","destinationSlug":"laptop","sampleRate":0.05},
              {"name":"Live","sourceSlug":"stripe","destinationSlug":"orders","sampleRate":null},
              {"name":"Old","sourceSlug":"stripe","destinationSlug":"orders"}]}
            """)
         .Respond("""{"success":true,"summary":{"total":3,"imported":3}}""");

        var export = await client.Routes.ExportAsync();
        await client.Routes.ImportAsync(new ImportRoutesRequest { Routes = export.Routes!, ConflictStrategy = "overwrite" });

        Assert.Equal(new double?[] { 0.05, null, null }, export.Routes!.Select(r => r.SampleRate));
        var sent = t.Last.Json.GetProperty("routes");
        Assert.Equal(0.05, sent[0].GetProperty("sampleRate").GetDouble());
        Assert.False(sent[1].TryGetProperty("sampleRate", out _));
        Assert.False(sent[2].TryGetProperty("sampleRate", out _));
    }

    [Theory]
    [InlineData(400, "SAMPLE_RATE_NOT_ALLOWED", typeof(ValidationException))]
    [InlineData(400, "SAMPLE_RATE_INVALID", typeof(ValidationException))]
    [InlineData(400, "SHADOW_ROUTE_FAILOVER", typeof(ValidationException))]
    [InlineData(400, "SHADOW_FAILOVER_NOT_ALLOWED", typeof(ValidationException))]
    [InlineData(409, "ROUTE_PURPOSE_CONFLICT", typeof(ConflictException))]
    public async Task Route_errors_keep_the_API_code(int status, string code, Type expected)
    {
        var (client, t) = TestTransport.Create();
        t.Respond($$"""{"error":"Refused.","code":"{{code}}"}""", (HttpStatusCode)status);

        var ex = await Assert.ThrowsAnyAsync<HookbaseApiException>(() =>
            client.Routes.UpdateAsync("rt_1", new UpdateRouteRequest { DestinationId = "dst_s", SampleRate = 2 }));

        Assert.IsType(expected, ex);
        Assert.Equal(code, ex.Code);
    }

    [Fact]
    public async Task A_replay_to_a_shadow_destination_surfaces_the_API_code()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"error":"Replays can't target a shadow destination","code":"SHADOW_DESTINATION_NOT_ALLOWED"}""", HttpStatusCode.BadRequest);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            client.Deliveries.ReplayAsync("dlv_1", new ReplayDeliveryRequest { DestinationOverride = "laptop" }));

        Assert.Equal("SHADOW_DESTINATION_NOT_ALLOWED", ex.Code);
        Assert.Equal("""{"destinationOverride":"laptop"}""", t.Last.Body);
    }

    // ---- the shadow-deliveries log ---------------------------------------------------------------

    [Fact]
    public async Task ListShadowDeliveries_hits_the_route_with_only_the_params_given()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"shadowDeliveries":[],"nextCursor":null}""")
         .Respond("""{"shadowDeliveries":[],"nextCursor":null}""")
         .Respond("""{"shadowDeliveries":[],"nextCursor":null}""");

        await client.Routes.ListShadowDeliveriesAsync("rt 1");
        await client.Routes.ListShadowDeliveriesAsync("rt_1", limit: 100);
        await client.Routes.ListShadowDeliveriesAsync("rt_1", 10, "eyJ0cyI6IjIwMjYifQ+/=");

        Assert.Equal("""
            GET /api/routes/rt%201/shadow-deliveries
            GET /api/routes/rt_1/shadow-deliveries?limit=100
            GET /api/routes/rt_1/shadow-deliveries?limit=10&cursor=eyJ0cyI6IjIwMjYifQ+/=
            """.ReplaceLineEndings("\n"), Calls(t));
        Assert.All(t.Requests, r => Assert.Null(r.Body));
    }

    [Fact]
    public async Task ListShadowDeliveries_reads_every_field_and_the_cursor()
    {
        var (client, t) = TestTransport.Create();
        t.Respond($$"""{"shadowDeliveries":[{{ShadowCopy}}],"nextCursor":"c_next"}""");

        var page = await client.Routes.ListShadowDeliveriesAsync("rt_1", limit: 1);

        Assert.True(page.HasMore);
        Assert.Equal("c_next", page.NextCursor);
        Assert.Equal(new ShadowDelivery
        {
            Id = "7e0c9a52-3c1f-8d2e-9b4a-0f1e2d3c4b5a",
            EventId = "evt_1",
            RouteId = "rt_1",
            DestinationId = "dst_s",
            Status = ShadowDeliveryStatus.Failed,
            Reason = ShadowDeliveryReason.HttpStatus,
            StatusCode = 503,
            LatencyMs = 812,
            Error = "Receiver answered 503",
            ResponseExcerpt = "upstream unavailable",
            ScrubbedValues = 4,
            CreatedAt = "2026-12-04T10:00:00.123456Z",
            CompletedAt = "2026-12-04T10:00:01.000Z"
        }, Assert.Single(page.Data));
    }

    [Fact]
    public async Task ListShadowDeliveries_reads_nulls_and_values_the_SDK_does_not_know()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"shadowDeliveries":[
              {"id":"s1","eventId":"e1","routeId":"rt_1","destinationId":"d1","status":"sending","reason":null,"statusCode":null,
               "latencyMs":null,"error":null,"responseExcerpt":null,"scrubbedValues":null,"createdAt":"2026-12-04T10:00:00Z","completedAt":null},
              {"id":"s2","eventId":"e2","routeId":"rt_1","destinationId":"d1","status":"quarantined","reason":"brand_new_reason",
               "createdAt":"2026-12-04T09:00:00Z","somethingNew":{"nested":true}}],
             "nextCursor":null}
            """);

        var page = await client.Routes.ListShadowDeliveriesAsync("rt_1");

        Assert.False(page.HasMore);
        Assert.Null(page.NextCursor);
        var sending = page.Data[0];
        Assert.Equal(ShadowDeliveryStatus.Sending, sending.Status);
        Assert.Null(sending.Reason);
        Assert.Null(sending.StatusCode);
        Assert.Null(sending.LatencyMs);
        Assert.Null(sending.ScrubbedValues);
        Assert.Null(sending.CompletedAt);
        Assert.Equal("quarantined", page.Data[1].Status);
        Assert.Equal("brand_new_reason", page.Data[1].Reason);

        var written = JsonSerializer.SerializeToElement(page.Data[1], HookbaseJson.Options);
        Assert.Equal("quarantined", written.GetProperty("status").GetString());
        Assert.Equal("brand_new_reason", written.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task An_empty_page_reads_as_the_last_one()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"shadowDeliveries":[],"nextCursor":null}""");

        var page = await client.Routes.ListShadowDeliveriesAsync("rt_live");

        Assert.Empty(page.Data);
        Assert.False(page.HasMore);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task ListAllShadowDeliveries_follows_the_cursor_until_it_is_null()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"shadowDeliveries":[{"id":"s1"},{"id":"s2"}],"nextCursor":"c1"}""")
         .Respond("""{"shadowDeliveries":[{"id":"s3"}],"nextCursor":null}""");

        var ids = new List<string?>();
        await foreach (var copy in client.Routes.ListAllShadowDeliveriesAsync("rt_1"))
            ids.Add(copy.Id);

        Assert.Equal(new[] { "s1", "s2", "s3" }, ids);
        Assert.Equal("""
            GET /api/routes/rt_1/shadow-deliveries?limit=100
            GET /api/routes/rt_1/shadow-deliveries?limit=100&cursor=c1
            """.ReplaceLineEndings("\n"), Calls(t));
    }

    [Fact]
    public async Task ListAllShadowDeliveries_stops_on_an_empty_page_even_with_a_cursor()
    {
        // The API sends a cursor whenever a page is full, so the page after an exact multiple is empty.
        var (client, t) = TestTransport.Create();
        t.Respond("""{"shadowDeliveries":[{"id":"s1"}],"nextCursor":"c1"}""")
         .Respond("""{"shadowDeliveries":[],"nextCursor":"c2"}""");

        var count = 0;
        await foreach (var _ in client.Routes.ListAllShadowDeliveriesAsync("rt_1"))
            count++;

        Assert.Equal(1, count);
        Assert.Equal(2, t.Requests.Count);
    }

    [Fact]
    public async Task ListAllShadowDeliveries_on_an_empty_log_makes_one_request()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"shadowDeliveries":[],"nextCursor":null}""");

        await foreach (var _ in client.Routes.ListAllShadowDeliveriesAsync("rt_1"))
            Assert.Fail("Expected no copies");

        Assert.Single(t.Requests);
    }

    [Fact]
    public async Task ListShadowDeliveries_errors_keep_the_API_code()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"error":"Invalid cursor","code":"INVALID_CURSOR"}""", HttpStatusCode.BadRequest)
         .Respond("""{"error":"Route not found"}""", HttpStatusCode.NotFound);

        var invalid = await Assert.ThrowsAsync<ValidationException>(() => client.Routes.ListShadowDeliveriesAsync("rt_1", cursor: "forged"));
        await Assert.ThrowsAsync<NotFoundException>(() => client.Routes.ListShadowDeliveriesAsync("rt_missing"));

        Assert.Equal("INVALID_CURSOR", invalid.Code);
    }

    // ---- event debugger --------------------------------------------------------------------------

    [Fact]
    public async Task The_event_debugger_types_each_route_entry_with_its_mode_and_sample()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"event":{"id":"e1"},"deliveries":[],
             "filterEvaluations":[
               {"routeId":"rt_l","routeName":"Orders","hasFilter":false,"evaluation":null,"mode":"live","sampleRate":null},
               {"routeId":"rt_s","routeName":"Laptop","hasFilter":true,"evaluation":{"passed":true,"logic":"AND","conditions":[]},
                "mode":"shadow","sampleRate":0.05,"shadow":{"inSample":true,"note":"Shadow route, 5% sampled."}},
               {"routeId":"rt_b","routeName":"Broken","hasFilter":true,"evaluation":null,"parseError":"Unexpected token","mode":"mirror","sampleRate":null}]}
            """)
         .Respond("""{"event":{"id":"e2"},"deliveries":[]}""");

        var debug = await client.Events.DebugAsync("e1");
        var none = await client.Events.DebugAsync("e2");

        var entries = debug.GetFilterEvaluations();
        Assert.Equal(3, entries.Count);
        Assert.Equal(DestinationPurpose.Live, entries[0].Mode);
        Assert.Null(entries[0].SampleRate);
        Assert.Null(entries[0].Shadow);
        Assert.False(entries[0].HasFilter);
        Assert.Equal("rt_s", entries[1].RouteId);
        Assert.Equal(DestinationPurpose.Shadow, entries[1].Mode);
        Assert.Equal(0.05, entries[1].SampleRate);
        Assert.Equal(new EventDebugShadowSample { InSample = true, Note = "Shadow route, 5% sampled." }, entries[1].Shadow);
        Assert.True(entries[1].Evaluation!.Value.GetProperty("passed").GetBoolean());
        Assert.Equal("mirror", entries[2].Mode);
        Assert.Equal("Unexpected token", entries[2].ParseError);
        Assert.Empty(none.GetFilterEvaluations());
    }
}
