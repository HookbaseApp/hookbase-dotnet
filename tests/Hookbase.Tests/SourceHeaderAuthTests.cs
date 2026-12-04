using System.Net;
using System.Text.Json;
using Hookbase.Exceptions;
using Hookbase.Json;
using Hookbase.Models.Sources;
using Xunit;

namespace Hookbase.Tests;

/// <summary>
/// Header auth on sources (api/src/routes/sources.ts, resolveVerification): verificationMethod and
/// verificationHeader on create, get, list, update, export and import. The method is an open string;
/// the credential is the existing signing secret, which stays redacted in ToString().
/// </summary>
public class SourceHeaderAuthTests
{
    [Fact]
    public async Task Create_sends_the_method_and_header_and_reads_them_back()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"source":{"id":"src_1","name":"Partner","slug":"partner","provider":"generic","verificationMethod":"header",
             "verificationHeader":"x-webhook-token","signingSecret":"tok_generated_once"}}
            """, HttpStatusCode.Created);

        var created = await client.Sources.CreateAsync(new CreateSourceRequest
        {
            Name = "Partner",
            Slug = "partner",
            Provider = "generic",
            VerificationMethod = SourceVerificationMethod.Header,
            VerificationHeader = "X-Webhook-Token"
        });

        var sent = t.Last.Json;
        Assert.Equal("header", sent.GetProperty("verificationMethod").GetString());
        Assert.Equal("X-Webhook-Token", sent.GetProperty("verificationHeader").GetString());
        Assert.False(sent.TryGetProperty("signingSecret", out _));
        Assert.Equal(SourceVerificationMethod.Header, created.VerificationMethod);
        Assert.Equal("x-webhook-token", created.VerificationHeader);
        Assert.Equal("tok_generated_once", created.SigningSecret);
    }

    [Fact]
    public void Create_omits_both_fields_when_they_are_unset()
    {
        var body = JsonSerializer.SerializeToElement(new CreateSourceRequest { Name = "Stripe", Slug = "stripe", Provider = "stripe" }, HookbaseJson.Options);

        Assert.False(body.TryGetProperty("verificationMethod", out _));
        Assert.False(body.TryGetProperty("verificationHeader", out _));
    }

    [Fact]
    public async Task Get_and_list_read_every_method_and_keep_an_unknown_one()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"sources":[
              {"id":"s1","verificationMethod":"signature","verificationHeader":null},
              {"id":"s2","verificationMethod":"bearer","verificationHeader":null},
              {"id":"s3","verificationMethod":"basic"},
              {"id":"s4","verificationMethod":"header","verificationHeader":"x-api-token"},
              {"id":"s5","verificationMethod":"mtls","verificationHeader":null},
              {"id":"s6"}],
             "pagination":{"total":6,"page":1,"pageSize":20}}
            """)
         .Respond("""{"source":{"id":"s4","verificationMethod":"header","verificationHeader":"x-api-token"}}""");

        var page = await client.Sources.ListAsync();
        var got = await client.Sources.GetAsync("s4");

        Assert.Equal(new[] { "signature", "bearer", "basic", "header", "mtls", null }, page.Data.Select(s => s.VerificationMethod));
        Assert.Equal(new[] { null, null, null, "x-api-token", null, null }, page.Data.Select(s => s.VerificationHeader));
        Assert.Equal((SourceVerificationMethod.Header, "x-api-token"), (got.VerificationMethod, got.VerificationHeader));
    }

    [Fact]
    public void An_unknown_method_round_trips()
    {
        var read = JsonSerializer.Deserialize<Source>("""{"id":"s5","verificationMethod":"mtls"}""", HookbaseJson.Options)!;
        var written = JsonSerializer.SerializeToElement(read, HookbaseJson.Options);
        var resent = JsonSerializer.SerializeToElement(new UpdateSourceRequest { VerificationMethod = read.VerificationMethod }, HookbaseJson.Options);

        Assert.Equal("mtls", written.GetProperty("verificationMethod").GetString());
        Assert.Equal("""{"verificationMethod":"mtls"}""", resent.GetRawText());
    }

    [Fact]
    public async Task Update_sends_only_what_is_set()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"success":true}""").Respond("""{"success":true}""").Respond("""{"success":true}""");

        await client.Sources.UpdateAsync("src_1", new UpdateSourceRequest { VerificationMethod = SourceVerificationMethod.Bearer });
        await client.Sources.UpdateAsync("src_1", new UpdateSourceRequest
        {
            VerificationMethod = SourceVerificationMethod.Header,
            VerificationHeader = "X-Partner-Key"
        });
        await client.Sources.UpdateAsync("src_1", new UpdateSourceRequest { Name = "Renamed" });

        Assert.Equal("""{"verificationMethod":"bearer"}""", t.Requests[0].Body);
        Assert.Equal("""{"verificationMethod":"header","verificationHeader":"X-Partner-Key"}""", t.Requests[1].Body);
        Assert.Equal("""{"name":"Renamed"}""", t.Requests[2].Body);
    }

    [Fact]
    public async Task Clearing_the_header_sends_an_explicit_null()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"success":true}""");

        await client.Sources.UpdateAsync("src_1", new UpdateSourceRequest
        {
            VerificationMethod = SourceVerificationMethod.Basic,
            Clear = { SourceField.VerificationHeader }
        });

        Assert.Equal("""{"verificationMethod":"basic","verificationHeader":null}""", t.Last.Body);
    }

    [Fact]
    public void Setting_and_clearing_the_header_at_once_is_refused_before_sending()
    {
        var request = new UpdateSourceRequest { VerificationHeader = "X-Token", Clear = { SourceField.VerificationHeader } };

        Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(request, HookbaseJson.Options));
    }

    [Fact]
    public void An_update_request_round_trips_through_the_converter()
    {
        var request = new UpdateSourceRequest { VerificationMethod = "header", VerificationHeader = "X-Token" };

        var back = JsonSerializer.Deserialize<UpdateSourceRequest>(JsonSerializer.Serialize(request, HookbaseJson.Options), HookbaseJson.Options)!;

        Assert.Equal(("header", "X-Token"), (back.VerificationMethod, back.VerificationHeader));
    }

    [Fact]
    public async Task Export_reads_both_fields_and_import_sends_them()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""
            {"version":"1.0","sources":[
              {"name":"Partner","slug":"partner","provider":"generic","verificationMethod":"header","verificationHeader":"x-webhook-token"},
              {"name":"Stripe","slug":"stripe","provider":"stripe","verificationMethod":"signature","verificationHeader":null}]}
            """)
         .Respond("""{"success":true,"summary":{"imported":2}}""");

        var export = await client.Sources.ExportAsync();
        await client.Sources.ImportAsync(new List<CreateSourceRequest>
        {
            new() { Name = "Partner", Slug = "partner", Provider = "generic", VerificationMethod = "header", VerificationHeader = "x-webhook-token" },
            new() { Name = "Stripe", Slug = "stripe", Provider = "stripe" }
        });

        Assert.Equal(new[] { "header", "signature" }, export.Sources!.Select(s => s.VerificationMethod));
        Assert.Equal("x-webhook-token", export.Sources![0].VerificationHeader);
        var sent = t.Last.Json.GetProperty("sources");
        Assert.Equal("header", sent[0].GetProperty("verificationMethod").GetString());
        Assert.Equal("x-webhook-token", sent[0].GetProperty("verificationHeader").GetString());
        Assert.False(sent[1].TryGetProperty("verificationMethod", out _));
        Assert.False(sent[1].TryGetProperty("verificationHeader", out _));
    }

    [Fact]
    public async Task A_provider_that_cannot_use_header_auth_surfaces_the_400()
    {
        var (client, t) = TestTransport.Create();
        t.Respond("""{"error":"wise sources verify with the provider's key; header auth is not available","code":"VALIDATION_ERROR"}""", HttpStatusCode.BadRequest);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => client.Sources.CreateAsync(new CreateSourceRequest
        {
            Name = "Wise",
            Slug = "wise",
            Provider = "wise",
            VerificationMethod = SourceVerificationMethod.Bearer
        }));

        Assert.Equal("VALIDATION_ERROR", ex.Code);
        Assert.Equal("""{"name":"Wise","slug":"wise","provider":"wise","verificationMethod":"bearer"}""", t.Last.Body);
    }

    [Fact]
    public void ToString_prints_the_method_and_header_and_still_hides_the_credential()
    {
        var source = JsonSerializer.Deserialize<SourceWithSecret>(
            """{"id":"src_1","verificationMethod":"bearer","verificationHeader":null,"signingSecret":"tok_bearer_secret"}""",
            HookbaseJson.Options)!;
        var request = new CreateSourceRequest
        {
            Name = "Partner",
            Slug = "partner",
            VerificationMethod = "header",
            VerificationHeader = "X-Webhook-Token",
            SigningSecret = "tok_supplied_secret"
        };

        var sourceText = source.ToString();
        var requestText = request.ToString();

        Assert.DoesNotContain("tok_bearer_secret", sourceText);
        Assert.Contains("VerificationMethod = bearer", sourceText);
        Assert.Contains("SigningSecret = [redacted]", sourceText);
        Assert.DoesNotContain("tok_supplied_secret", requestText);
        Assert.Contains("VerificationHeader = X-Webhook-Token", requestText);
        Assert.Contains("SigningSecret = [redacted]", requestText);
    }
}
