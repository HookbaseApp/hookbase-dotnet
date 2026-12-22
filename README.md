# Hookbase .NET SDK

Official .NET SDK for [Hookbase](https://hookbase.app) - webhook relay platform for receiving, transforming, and routing webhooks to multiple destinations.

[![NuGet](https://img.shields.io/nuget/v/Hookbase.svg)](https://www.nuget.org/packages/Hookbase)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

## Features

- **Async/await first** - All methods return `Task<T>` for async operations
- **Type-safe** - Full TypeScript-like type definitions using C# records
- **Automatic pagination** - Use `ListAllAsync()` to iterate through all resources
- **Dual pagination support** - Offset-based (inbound) and cursor-based (outbound)
- **Comprehensive error handling** - Typed exceptions for different HTTP status codes
- **Webhook verification** - Built-in Standard Webhooks verification: HMAC-SHA256 (`v1`) and Ed25519 (`v1a`)
- **Retry logic** - Exponential backoff with jitter for failed requests
- **Broad API coverage** - Inbound and outbound resources; see [API Coverage](#api-coverage)

## Installation

```bash
dotnet add package Hookbase
```

## Quick Start

### Initialize the client

```csharp
using Hookbase;

var client = new HookbaseClient("whr_your_api_key");
```

Or with custom options:

```csharp
var client = new HookbaseClient(new HookbaseClientOptions
{
    ApiKey = "whr_your_api_key",
    BaseUrl = "https://api.hookbase.app",
    Timeout = 60,
    MaxRetries = 5
});
```

### Working with Sources (Inbound Webhooks)

```csharp
// List sources with pagination
var sources = await client.Sources.ListAsync(page: 1, pageSize: 20);
Console.WriteLine($"Total sources: {sources.Total}");

foreach (var s in sources.Data)
{
    Console.WriteLine($"{s.Name} ({s.Slug})");
}

// Create a new source
var newSource = await client.Sources.CreateAsync(new CreateSourceRequest
{
    Name = "GitHub Webhooks",
    Slug = "github-prod",
    Provider = SourceProvider.GitHub,
    RejectInvalidSignatures = true
});

Console.WriteLine($"Created source: {newSource.Id}");
// Keep the signing secret in a secret store, not a log. It is null for providers with no secret
// to return (wise, asana, notion); see below.
if (newSource.SigningSecret is { } signingSecret)
    await secretStore.SaveAsync("github-prod/hookbase-signing-secret", signingSecret);

// Get a source
var source = await client.Sources.GetAsync("source_123");

// Update a source. UpdateAsync returns no body; re-fetch if you need the result.
await client.Sources.UpdateAsync("source_123", new UpdateSourceRequest
{
    Name = "GitHub Production",
    IsActive = true
});

// Rotate signing secret, and store the new one the same way
var rotatedSecret = await client.Sources.RotateSecretAsync("source_123");
await secretStore.SaveAsync("github-prod/hookbase-signing-secret", rotatedSecret);

// Clear a field: null members are omitted, so name it in Clear to send an explicit null
await client.Sources.UpdateAsync("source_123", new UpdateSourceRequest
{
    Clear = { SourceField.SigningSecret }
});

// Delete a source
await client.Sources.DeleteAsync("source_123");
```

What goes in `SigningSecret` depends on the provider. `Provider` is an open string
(`SourceProvider` lists the values known at release); the provider catalog says which kind of
secret each one takes:

```csharp
var provider = await client.Providers.GetAsync("stripe");
switch (provider.SignatureVerification?.SecretSource)
{
    case SecretSource.Provider:
    case SecretSource.PublicKey:
        // paste the vendor's value into SigningSecret
        break;
    case SecretSource.Operator:
        // omit it; CreateAsync returns the generated secret once
        break;
    case SecretSource.Either:
        // omit it (CreateAsync returns the generated secret once) or paste the vendor's
        break;
    case SecretSource.BuiltIn:
        // send none; Source.VerifiesWithoutSecret is true
        break;
}
```

WhatsApp sources also carry a Meta verify token (`CreateSourceRequest.VerifyToken`,
`GetVerifyTokenAsync`, `RotateVerifyTokenAsync`). Notion delivers its secret to the ingest URL
after registration: read it with `GetPendingVerificationAsync`, paste it into Notion's verify
form, then `AdoptPendingVerificationAsync`.

#### Connected sources (Stripe, GitHub, Paddle)

Connect a source with a least-privilege provider API key and Hookbase registers the webhook,
takes its signing secret, and (on Pro and Business plans) recovers events the provider failed to
deliver. The key is stored encrypted and never returned, and it never appears in the request
records' `ToString()`.

```csharp
var result = await client.Sources.ConnectAsync("stripe-prod", new ConnectSourceRequest
{
    Provider = ConnectionProvider.Stripe,
    Credential = stripeRestrictedKey, // rk_live_... with Webhook Endpoints: Write, Events: Read
    Events = new() { "checkout.session.completed", "invoice.paid" } // omit for every event
});
foreach (var warning in result.Warnings)
    Console.WriteLine(warning); // e.g. another webhook already delivers to this source

var connection = await client.Sources.GetConnectionAsync("stripe-prod"); // null when not connected
Console.WriteLine($"{connection?.Status} {connection?.CredentialHint} recovered={connection?.RecoveredTotal}");

// Replace the key, or turn recovery on or off
await client.Sources.UpdateConnectionAsync("stripe-prod", new UpdateSourceConnectionRequest { Credential = newKey });

// Recover now instead of at the next scheduled run, then read the ledger
await client.Sources.RunRecoveryAsync("stripe-prod");
var gaveUp = await client.Sources.ListRecoveryItemsAsync("stripe-prod", RecoveryItemStatus.GaveUp, limit: 20);

var disconnected = await client.Sources.DisconnectAsync("stripe-prod");
if (!disconnected.RemoteRemoved) Console.WriteLine(disconnected.Message);
```

GitHub takes `GitHubRepository = "owner/repo"` or `GitHubOrganization`. `Source.Connection`
(list and get) summarises the connection, and `EventDetail.Recovery` marks an event recovery got
to the source.

`ConnectAsync`, and `UpdateConnectionAsync` with a `Credential`, are not retried after a timeout,
a network error or a 5xx, whatever `MaxRetries` is: the connect may have gone through, and a
second attempt could register a second webhook. A 429 is still retried. After such a failure,
or a 503 with `Code` `CONNECT_OUTCOME_UNKNOWN`, call `GetConnectionAsync` before connecting again.
Errors carry the API's `Code` (`INVALID_CREDENTIAL`, `PROVIDER_CREDENTIAL_INVALID`,
`CONNECTION_CONFLICT`, `RATE_LIMITED` ...); a refused `RunRecoveryAsync` is a
`ConflictException` with `Code` `RECONCILE_REFUSED` and the reason in `Details["reason"]`.

#### Header auth (bearer, basic, custom header)

For a sender that can't sign its requests, a source can check a static credential in a header
instead of a signature. `VerificationMethod` is `signature` (the default), `bearer`, `basic` or
`header`; `SourceVerificationMethod` lists them, and the property is an open string. The
credential is the source's signing secret: omit `SigningSecret` and the API generates one,
returned once.

```csharp
var partner = await client.Sources.CreateAsync(new CreateSourceRequest
{
    Name = "Partner feed",
    Slug = "partner-feed",
    VerificationMethod = SourceVerificationMethod.Header,
    VerificationHeader = "X-Webhook-Token" // stored lowercase
});
await secretStore.SaveAsync("partner-feed/token", partner.SigningSecret!);

// Switch to Authorization: Bearer <token>. Leaving the header method clears VerificationHeader.
await client.Sources.UpdateAsync(partner.Id!, new UpdateSourceRequest
{
    VerificationMethod = SourceVerificationMethod.Bearer
});
```

For `basic`, set `SigningSecret` to `username:password` (or its base64). Only `bearer` and
`header` share a credential; any other switch (from the signature into header auth, to or from
`basic`, or back to the signature for most providers) takes the new secret in `SigningSecret` in
the same update. The API checks the values and answers a 400 for, among others, a header it
reserves, a weak typed credential, or a provider verified with a key it publishes (wise,
aws-sns). `VerificationHeader` is cleared with `Clear = { SourceField.VerificationHeader }`.
Both fields come back on list, get and export, and import takes them.

### Working with Destinations and Deliveries

A destination's `Type` is one of `Http` (the default), the queues `Sqs`, `EventBridge`,
`ServiceBus`, `PubSub` and `OciQueue`, the storage types `S3`, `R2`, `Gcs` and `AzureBlob`, or
`Bridge`. On the wire they are `http`, `sqs`, `eventbridge`, `servicebus`, `pubsub`, `oci_queue`,
`s3`, `r2`, `gcs`, `azure_blob` and `bridge`.

```csharp
// HTTP destinations sign their deliveries. The secret comes back once, on create.
var destination = await client.Destinations.CreateAsync(new CreateDestinationRequest
{
    Name = "Orders service",
    Url = "https://orders.example.com/webhooks"
});
// Keep the whsec_ secret where your receiver reads it (a secret store, not a log).
await secretStore.SaveAsync("orders-service/hookbase-signing-secret", destination.SigningSecret!);

var secret = await client.Destinations.RevealSecretAsync(destination.Id!);
// The previous secret keeps signing alongside the new one for the grace period (default 3600 s).
var rotated = await client.Destinations.RotateSecretAsync(destination.Id!, gracePeriodSeconds: 600);

// A bridge publishes each delivery as an outbound event, to the endpoints subscribed to its type.
var bridge = await client.Destinations.CreateAsync(new CreateDestinationRequest
{
    Name = "Stripe to customers",
    Type = DestinationType.Bridge,
    Config = BridgeConfig.FromField("type", eventTypePrefix: "stripe.")
});

// Testing a bridge is a dry run: it resolves the event type and counts subscribed endpoints.
var dryRun = await client.Destinations.TestAsync(bridge.Id!,
    JsonSerializer.SerializeToElement(new { type = "invoice.paid" }));
Console.WriteLine($"{dryRun.EventType}: {dryRun.MatchingEndpoints} endpoints");

// Replay a delivery with edits: a JSON Merge Patch of the stored payload, extra headers,
// another destination or a transform override.
var replay = await client.Deliveries.ReplayAsync("dlv_123", new ReplayDeliveryRequest
{
    PayloadPatch = JsonSerializer.SerializeToElement(new { customer = new { email = "fixed@example.com" } }),
    HeadersOverride = new() { ["X-Replay-Reason"] = "corrected email" }
});
Console.WriteLine($"Queued {replay.DeliveryId}");
```

#### Shadow traffic

A shadow destination receives sampled, scrubbed copies of real events, for trying a new receiver
on production traffic. Each copy is sent at most once and touches no deliveries, circuits, alerts
or usage; the route's shadow-delivery log is its only record. Pro and Business plans only (a
`ForbiddenException` otherwise).

```csharp
// Purpose is set on create and can't change. A shadow destination is HTTP, without a static IP,
// and points at an external host or one of your tunnels.
var laptop = await client.Destinations.CreateAsync(new CreateDestinationRequest
{
    Name = "Laptop (new handler)",
    Url = "https://my-tunnel.example.com/hook",
    Purpose = DestinationPurpose.Shadow
});

// A route to it is a shadow route: Mode reads "shadow", and SampleRate (0.0001 to 1) picks the
// share of matching events to copy. Live routes read a null SampleRate.
var route = await client.Routes.CreateAsync(new CreateRouteRequest
{
    Name = "Stripe to laptop",
    SourceId = "src_123",
    DestinationId = laptop.Id!,
    SampleRate = 0.05
});

// The copy log, newest first: one page, or all of it
var page = await client.Routes.ListShadowDeliveriesAsync(route.Id!, limit: 50);
await foreach (var copy in client.Routes.ListAllShadowDeliveriesAsync(route.Id!))
    Console.WriteLine($"{copy.CreatedAt} {copy.Status} {copy.Reason} {copy.StatusCode}");
```

`Purpose`, `Mode`, `ShadowDelivery.Status` and `ShadowDelivery.Reason` are open strings, with
`DestinationPurpose`, `ShadowDeliveryStatus` and `ShadowDeliveryReason` listing the values known
at release. `Error` and `ResponseExcerpt` are text the receiver wrote: keep them out of logs.
Errors carry the API's `Code`: `PURPOSE_IMMUTABLE` and `ROUTE_PURPOSE_CONFLICT` are
`ConflictException`s; `SHADOW_DESTINATION_HTTP_ONLY`, `SAMPLE_RATE_NOT_ALLOWED` (a sample rate on
a live route), `SAMPLE_RATE_INVALID`, `INVALID_CURSOR` and `SHADOW_DESTINATION_NOT_ALLOWED` (a
replay to a shadow destination) are `ValidationException`s. Shadow routes have no failover.
`EventDebugInfo.GetFilterEvaluations()` shows, per route, the mode, the sample rate and whether
the event is in the sample.

### Auto-pagination with IAsyncEnumerable

```csharp
// Iterate through ALL sources automatically
await foreach (var source in client.Sources.ListAllAsync())
{
    Console.WriteLine($"Processing: {source.Name}");
    // SDK automatically handles pagination
}
```

The `search` and `isActive` parameters of `Sources.ListAsync` and `ListAllAsync` are sent, but
the API does not filter on them yet, so filter the results yourself.

### Working with Applications (Outbound Webhooks)

```csharp
// List applications (cursor-based pagination)
var apps = await client.Applications.ListAsync(limit: 50);

foreach (var a in apps.Data)
{
    Console.WriteLine($"{a.Name} - {a.ExternalId}");
}

if (apps.HasMore)
{
    var nextPage = await client.Applications.ListAsync(cursor: apps.NextCursor);
}

// Create application
var app = await client.Applications.CreateAsync(new CreateApplicationRequest
{
    Name = "Customer Portal",
    ExternalId = "customer_12345",
    Metadata = new Dictionary<string, object>
    {
        ["plan"] = "pro",
        ["region"] = "us-east"
    }
});

// Get or create (idempotent)
var appOrCreate = await client.Applications.GetOrCreateAsync(new GetOrCreateApplicationRequest
{
    ExternalId = "customer_12345",
    Name = "Customer Portal",
    Metadata = new Dictionary<string, object> { ["created"] = "2024" }
});
```

### Sending Webhook Messages

```csharp
// Send a message to all subscribed endpoints in the API key's organization
var response = await client.Messages.SendAsync(new SendMessageRequest
{
    EventType = "payment.succeeded",
    Payload = new Dictionary<string, object>
    {
        ["amount"] = 4999,
        ["currency"] = "usd",
        ["customer_id"] = "cust_123"
    },
    IdempotencyKey = "payment_123_succeeded" // Optional; one is generated when unset
});

Console.WriteLine($"Event ID: {response.EventId}");
Console.WriteLine($"Queued for {response.MessagesQueued} endpoints");

// Send to specific endpoints, or to one application's endpoints, only
var targeted = await client.Messages.SendAsync(new SendMessageRequest
{
    EventType = "order.created",
    Payload = new Dictionary<string, object> { ["order_id"] = "ord_456" },
    EndpointIds = new List<string> { "ep_123", "ep_456" }
});

// Delivery attempts of one message, and the dead-letter queue
var attempts = await client.Messages.ListAttemptsAsync("msg_123");
var dead = await client.Dlq.ListAsync(new DlqListOptions { EndpointId = "ep_123" });
var retried = await client.Dlq.RetryBulkAsync(dead.Data.Select(m => m.Id!));
```

Every `Messages` method except `ListAttemptsAsync` also has an overload that takes an organization
ID first (`SendAsync("org_123", request)`), which calls the organization-scoped routes. Before
5.1.0 those were the only overloads.

### Managing Endpoints

```csharp
// Create endpoint
var endpoint = await client.Endpoints.CreateAsync(new CreateEndpointRequest
{
    ApplicationId = "app_123",
    Url = "https://customer.example.com/webhooks",
    Description = "Production webhook endpoint",
    Headers = new() { ("X-Api-Key", "customer-secret") },
    TimeoutSeconds = 30,
    RateLimitPerSecond = 100,
    SuccessStatusCodes = new() { 200, 201, "2xx" },
    BackoffType = BackoffType.Exponential,
    RetryDelays = new() { 1, 5, 30 },
    CircuitFailureThreshold = 5,
    CircuitSuccessThreshold = 2,
    CircuitCooldownSeconds = 60
});

Console.WriteLine($"Endpoint secret: {endpoint.Secret}");

// Update endpoint
var updated = await client.Endpoints.UpdateAsync("ep_123", new UpdateEndpointRequest
{
    IsDisabled = false,
    RateLimitPerSecond = 100
});

// An unset member is omitted from the body, so null cannot also mean "reset this
// setting". Name the field in Clear to send an explicit null for it:
await client.Endpoints.UpdateAsync("ep_123", new UpdateEndpointRequest
{
    Clear = { EndpointField.RetryDelays }
});

// Rotate secret (the old one keeps signing for an hour, or gracePeriodSeconds: 0..86400)
var newSecret = await client.Endpoints.RotateSecretAsync("ep_123");
var slowRotate = await client.Endpoints.RotateSecretAsync("ep_123", gracePeriodSeconds: 86400);

// Filtered list
var openCircuits = await client.Endpoints.ListAsync(new EndpointListOptions { CircuitState = "open" });

// Get statistics
var stats = await client.Endpoints.GetStatsAsync("ep_123");
Console.WriteLine($"Success rate: {stats.SuccessRate:P}");
```

`SuccessStatusCodes` entries are either an exact code (`200`) or a wildcard string (`"2xx"`);
both serialize correctly. `Headers` is always sent as `[{"name": ..., "value": ...}]`.

**Deprecated endpoint members.** These were never accepted by the API - it silently stripped
them, so the endpoint came back configured differently from what was asked for. They are still
present so existing code compiles, but they are never sent:

| Deprecated | Use instead |
|------------|-------------|
| `FilterTypes` | subscriptions (`client.Subscriptions`) |
| `RateLimit` | `RateLimitPerSecond` (a value set on `RateLimit` is still sent as `rateLimitPerSecond`) |
| `RateLimitPeriod` | nothing - endpoint rate limits are always per second |
| `Metadata` | nothing - endpoints have no metadata |

### Webhook Signature Verification

```csharp
using System.Text.Json;
using Hookbase.Webhooks;

// Initialize verifier with your signing secret
var verifier = new WebhookVerifier("whsec_your_secret_here");

// In your webhook endpoint
app.MapPost("/webhooks", async (HttpRequest request) =>
{
    var payload = await new StreamReader(request.Body).ReadToEndAsync();
    var headers = request.Headers.ToDictionary(
        h => h.Key,
        h => h.Value.ToString()
    );

    try
    {
        // Verify and deserialize in one step
        var webhook = verifier.Verify<JsonElement>(payload, headers);

        Console.WriteLine($"Event type: {webhook.GetProperty("type").GetString()}");
        // Process webhook...

        return Results.Ok();
    }
    catch (WebhookVerificationException ex)
    {
        Console.WriteLine($"Verification failed: {ex.Message}");
        return Results.Unauthorized();
    }
});

// To check only the signature, whatever the body (JSON or not), use
// verifier.VerifySignature(payload, headers), which returns a bool.
```

Verify the body exactly as received: a body that was parsed and re-serialized no longer matches
the signature.

#### Ed25519 (`v1a`) endpoints

An endpoint created with `SignatureScheme = "ed25519"` is signed with an Ed25519 private key that
Hookbase keeps; you get only its public key (`whpk_...`). Pass that to the same verifier, which then
checks the `v1a,` signatures instead of `v1,` ones, with the same timestamp tolerance:

```csharp
using System.Text.Json;

var endpoint = await client.Endpoints.CreateAsync(new CreateEndpointRequest
{
    ApplicationId = "app_123",
    Url = "https://customer.example.com/webhooks",
    SignatureScheme = "ed25519",
});

var verifier = new WebhookVerifier(endpoint.PublicKey!); // "whpk_..."
var webhook = verifier.Verify<JsonElement>(payload, headers);
```

`RotateSecretAsync` on an Ed25519 endpoint returns a new `PublicKey` (and the old one as
`PreviousPublicKey`) instead of a `Secret`. Until `PreviousSecretExpiresAt` every delivery carries
signatures from both keys, so a receiver holding either one keeps verifying.

#### Generating test headers

`GenerateTestHeaders` signs a payload the way Hookbase does, so you can test your webhook handler
without a real delivery. It returns `webhook-id`, `webhook-timestamp` and `webhook-signature`:

```csharp
using System.Text.Json;

var verifier = new WebhookVerifier("whsec_your_secret_here");
var payload = "{\"type\":\"order.created\"}";

Dictionary<string, string> headers = verifier.GenerateTestHeaders(payload);
// Optional: GenerateTestHeaders(payload, webhookId: "msg_test_1", timestamp: DateTimeOffset.UtcNow)

verifier.Verify<JsonElement>(payload, headers); // passes
```

Signing an Ed25519 (`v1a`) header needs the private key, which Hookbase never returns. For tests,
use a key pair you generate yourself and pass the secret key as `whsk_` + base64 of the 32-byte
seed followed by the 32-byte public key (the same layout the server and the Python and Java SDKs
use). A `whsk_` verifier verifies with the public half and can sign; the matching `whpk_` key
verifies the same headers. A verifier built from a `whpk_` public key cannot sign, so
`GenerateTestHeaders` throws `InvalidOperationException`.

```csharp
using System.Text.Json;

var signer = new WebhookVerifier("whsk_..."); // your own test key
var headers = signer.GenerateTestHeaders(payload); // "v1a,..." signature
new WebhookVerifier("whpk_...").Verify<JsonElement>(payload, headers);
```

### Error Handling

```csharp
using Hookbase.Exceptions;

try
{
    var source = await client.Sources.GetAsync("invalid_id");
}
catch (NotFoundException ex)
{
    Console.WriteLine($"Source not found: {ex.Message}");
    Console.WriteLine($"Request ID: {ex.RequestId}");
}
catch (ValidationException ex)
{
    Console.WriteLine("Validation failed:");
    if (ex.FieldErrors != null)
    {
        foreach (var (field, errors) in ex.FieldErrors)
        {
            Console.WriteLine($"  {field}: {string.Join(", ", errors)}");
        }
    }
}
catch (RateLimitException ex)
{
    Console.WriteLine($"Rate limited. Retry after: {ex.RetryAfter} seconds");
}
catch (HookbaseApiException ex)
{
    // Code is the API's machine-readable code (FEATURE_DISABLED, LIMIT_EXCEEDED ...), or null
    Console.WriteLine($"API error {ex.StatusCode} ({ex.Code}): {ex.Message}");
}
catch (HookbaseTimeoutException ex)
{
    Console.WriteLine($"Timed out: {ex.Message}");
}
catch (HookbaseNetworkException ex)
{
    Console.WriteLine($"Network failure: {ex.InnerException?.Message}");
}
catch (HookbaseException ex)
{
    Console.WriteLine($"SDK error: {ex.Message}");
}
```

## Exception Types

| Exception | Status Code | Description |
|-----------|-------------|-------------|
| `ValidationException` | 400, 422 | Request validation failed |
| `AuthenticationException` | 401 | Invalid or missing API key |
| `ForbiddenException` | 403 | Insufficient permissions |
| `NotFoundException` | 404 | Resource not found |
| `ConflictException` | 409 | Resource conflict (duplicate) |
| `RateLimitException` | 429 | Rate limit exceeded |
| `HookbaseApiException` | Any other non-2xx | 5xx, and any 4xx without its own type above. The base class of all the API exceptions above; carries `StatusCode`, `Code`, `RequestId` and `Details` |
| `HookbaseTimeoutException` | - | The request ran past `Timeout` (after any retries); `InnerException` is the `TaskCanceledException` |
| `HookbaseNetworkException` | - | DNS, connection or TLS failure (after any retries); `InnerException` is the `HttpRequestException` |
| `WebhookVerificationException` | - | Webhook signature verification failed |

All of these derive from `HookbaseException`.

## Pagination

### Offset-based (Inbound Resources)

Sources, Destinations, Routes, Transforms, Filters and cron jobs take `page`/`pageSize`.
Deliveries take `limit`/`offset`. Schemas return every schema in one page:

```csharp
var page1 = await client.Sources.ListAsync(page: 1, pageSize: 20);
Console.WriteLine($"Page {page1.Page} of {page1.TotalPages}");

if (page1.HasMore)
{
    var page2 = await client.Sources.ListAsync(page: 2, pageSize: 20);
}

// Or use auto-pagination
await foreach (var source in client.Sources.ListAllAsync())
{
    // Automatically fetches all pages
}
```

### Cursor-based (Outbound Resources)

Applications, Endpoints, EventTypes, Subscriptions, Messages and the DLQ (events use
`Events.ListPageAsync`, also cursor-based):

```csharp
var page1 = await client.Applications.ListAsync(limit: 50);

if (page1.HasMore && page1.NextCursor != null)
{
    var page2 = await client.Applications.ListAsync(cursor: page1.NextCursor);
}

// Or use auto-pagination
await foreach (var app in client.Applications.ListAllAsync())
{
    // Automatically follows cursors
}
```

## Advanced Usage

### Upgrading to 5.5

- **Fix: `CronJobExecution.LatencyMs` is an `int?`.** `CronJobs.ListExecutionsAsync` threw a
  `HookbaseException` ("Failed to deserialize response") when the job's history held a run with
  no latency: one still `running`, or a scheduled run the organization's monthly event limit
  refused, which the API now records as `skipped`. A skipped run was not sent: `ErrorMessage`
  says why, and `ResponseStatus`, `ResponseBody` and `LatencyMs` are null. Code that assigns
  `LatencyMs` to an `int` no longer compiles; use `LatencyMs ?? 0`, or check for null first. A
  comparison such as `LatencyMs > 1000` still compiles, and is false for null.
- **Rebuild against 5.5.** The property's type changed, so an assembly compiled against 5.4 that
  reads `LatencyMs` throws `MissingMethodException` with 5.5 until it is rebuilt.
- **`skipped` status.** `CronJobExecution.Status` is still an open string; its documentation
  lists `running`, `success`, `failed` and `skipped`.

### Upgrading to 5.4

5.4 adds members only; code written against 5.3 compiles unchanged.

- **Shadow traffic.** `Destination.Purpose` and `CreateDestinationRequest.Purpose`
  (`DestinationPurpose`), `Route.Mode` and `SampleRate` on `Route`, `CreateRouteRequest`,
  `UpdateRouteRequest` and `ExportedRoute`. `Routes.ListShadowDeliveriesAsync` (a `CursorPage`)
  and `ListAllShadowDeliveriesAsync` read a shadow route's copy log as `ShadowDelivery` records,
  with `ShadowDeliveryStatus` and `ShadowDeliveryReason` constants. `EventDebugInfo` gains
  `GetFilterEvaluations()` (`EventDebugFilterEvaluation`, `EventDebugShadowSample`). See
  [Shadow traffic](#shadow-traffic). `UpdateDestinationRequest.Purpose` exists only to assert the
  stored value; leave it null.
- **Header auth.** `VerificationMethod` and `VerificationHeader` on `Source`,
  `CreateSourceRequest` and `UpdateSourceRequest`, `SourceVerificationMethod` constants, and
  `SourceField.VerificationHeader` for `Clear`. See
  [Header auth](#header-auth-bearer-basic-custom-header).
- **Unset stays unsent.** None of the new request members is sent while it is null, so existing
  requests produce the same JSON.

### Upgrading to 5.3

5.3 adds members only; code written against 5.2 compiles unchanged.

- **Connected sources.** `Sources.GetConnectionAsync`, `ConnectAsync`, `UpdateConnectionAsync`,
  `DisconnectAsync`, `RunRecoveryAsync` and `ListRecoveryItemsAsync` manage a source's connection
  to Stripe, GitHub or Paddle and its event recovery (see
  [Connected sources](#connected-sources-stripe-github-paddle)). New models: `SourceConnection`,
  `RecoveryRun`, `RecoveryItem`, `ConnectSourceRequest`, `UpdateSourceConnectionRequest`,
  `ConnectSourceResult` and `DisconnectSourceResult`, with `ConnectionProvider`,
  `ConnectionStatus` and `RecoveryItemStatus` constants. `Source.Connection` is the connection
  summary on list and get; `EventDetail.Recovery` and `EventDebugData.Recovery` say how recovery
  got an event to its source.
- **No retry after an ambiguous failure for a connect.** `ConnectAsync`, and
  `UpdateConnectionAsync` with a `Credential`, send the request once on a timeout, a network
  error or a 5xx; 429 is retried as before. Every other call keeps the retry policy under
  [Retries](#retries).

### Upgrading to 5.2

5.2 adds members and overloads only; code written against 5.1 compiles unchanged.

- **Bridge destinations.** `DestinationType.Bridge` (`bridge`) was missing, so a bridge
  destination read with a null `Type` and could not be created. Configure one with `BridgeConfig`
  (`BridgeConfig.Fixed(eventType)` or `BridgeConfig.FromField(field, prefix)`) and read it back
  with `Destination.GetBridgeConfig()`. `TestAsync(id, payload)` dry-runs a bridge
  (`DryRun`, `EventType`, `EventTypeExists`, `MatchingEndpoints`), and `OutboundMessage.Bridge`
  says which inbound event and delivery published a message.
- **Destination signing secrets.** `Destination.HasSigningSecret`; `CreateAsync` returns
  `SigningSecret` once for an HTTP destination; `RevealSecretAsync` and
  `RotateSecretAsync(id, gracePeriodSeconds)` return a `DestinationSecret`.
- **Secrets stay out of `ToString()`.** Every model that carries a secret now prints a set one as
  `[redacted]`, so a logged record no longer leaks it: signing secrets and verify tokens
  (`Destination`, `DestinationSecret`, `Endpoint`, `EndpointWithSecret`, `RotateSecretResult`,
  `Source`, `SourceWithSecret`, `CreateSourceRequest`, `UpdateSourceRequest`), tokens
  (`Tunnel.AuthToken` and `WsUrl`, `PortalToken.Token`, `PendingVerification.Token`) and storage
  keys (`S3Config`, `GCSConfig`, `AzureBlobConfig`). Read the property itself to get the value.
- **Holds while a circuit is open.** Deliveries and outbound messages can wait as `held`, spending
  no attempts, until their target recovers. `DeliveryStatus` gains `AwaitingRetry` and `Held`, and
  `MessageStatus` lists all ten outbound statuses (`MessageStatus.AwaitingRetry.ToWireName()` is
  `awaiting_retry`, for the string `status` filters on messages). `Delivery` and `OutboundMessage`
  read `HoldExpiresAt`; send results read `MessagesHeld` and the stats summary `Held`. Routes and
  endpoints read `HoldOnCircuitOpen` (on by default) and, from `GetAsync`, `HeldCount` and
  `HeldCountCapped`. Set `HoldOnCircuitOpen = false` on their create and update requests to opt
  out: a delivery or message that meets an open circuit is then dead-lettered at once, not retried.
  `EventDebugInfo.GetDeliveries()` reads the debugger's deliveries as typed records.
- **Replay with edits.** `Deliveries.ReplayAsync(id, ReplayDeliveryRequest)` replaces or
  merge-patches the payload, overrides the destination, transform or headers, and returns the new
  delivery's ID. `ReplayAsync(id)` is unchanged.
- **Transform engines.** `Transforms.EnginesAsync()` lists the transform languages, whether each
  is available, and their starter code.
- **Sources.** `CatalogProvider` records the provider-catalog entry a source was made from (set it
  on create). The API now returns `IpAllowlist`, `IpDenylist`, `EncryptFields` and `MaskFields` as
  JSON arrays; it used to send JSON text, which failed to parse into these lists, and creating a
  source with any of them set failed.

### Upgrading to 5.1

- **Timeout with your own `HttpClient`.** The SDK no longer overwrites `HttpClient.Timeout`. The
  effective timeout is now the shorter of `HookbaseClientOptions.Timeout` (default 30 seconds) and
  your client's `Timeout` (100 seconds by default). Raise both for long requests.
- **`BaseUrl` path prefixes are honoured.** Paths are appended to `BaseUrl` instead of replacing
  its path, so a `BaseUrl` of `https://api.hookbase.app/api` must become `https://api.hookbase.app`.
- **A bad `BaseUrl` throws `ArgumentException`** when the client is created, unless it is an
  absolute `http` or `https` URL.
- **429 is retried for POSTs too**, including those without an idempotency key. A `Retry-After`
  over 60 seconds is no longer waited out: the `RateLimitException` is thrown at once with
  `RetryAfter` set.
- **`Endpoints.ListAsync(null)` and `Analytics.DashboardAsync(null)` no longer compile**: a lone
  `null` is ambiguous with the new `EndpointListOptions` / `DashboardOptions` overloads. Call
  `ListAsync()` / `DashboardAsync()`, or use named arguments.
- **Timeouts and network failures** throw `HookbaseTimeoutException` and
  `HookbaseNetworkException`. Both derive from `HookbaseException`, so existing catch blocks still
  work. API errors gain `Code`.
- **`Messages` no longer needs the organization ID.** New overloads without it resolve the
  organization from the API key; the old ones still work.
- **Destination types** are read and written under the API's names (`azure_blob`, `sqs`,
  `eventbridge`, `servicebus`, `pubsub`, `oci_queue`; `bridge` from 5.2). `AzureBlob` used to be
  sent as `azureBlob`, and lists holding a queue destination failed to parse. An unknown type reads
  as `null`.
- **Status filters** (`InboundEventStatus`, `DeliveryStatus`) gained the statuses the API uses
  (`Pending`, `Partial`, `Duplicate`, `NoRoutes`; `FailedOver`, `SchemaFailed`, `Throttled`) and
  are sent in snake_case. The members that matched nothing are marked `[Obsolete]`.
- **Source changes in models that never worked.** `ValidateSchemaResult.Errors` is now a list of
  `SchemaValidationError` (`Path`, `Message`); as `List<string>` it threw on any failed validation.
  The flat `DashboardData` properties (`EventsReceived` ...) are now read-only and computed from
  `Overview`; they were always 0 before.
- **Calls that failed against the API now work:** `Transforms.UpdateAsync` (reads the transform
  back after the update), `Schemas.ValidateAsync` (right route and body), route bulk delete and
  update (send `ids`), `Tunnels.CreateAsync` (returns `AuthToken`, `TunnelUrl`, `WsUrl`),
  `Filters.TestAsync` (`Matched`, `Results`, `Logic`), `Events.DebugAsync` (`CurlCommand`,
  request headers, payload).

### Custom HttpClient and IHttpClientFactory

You can pass your own `HttpClient`, for example to add a handler (logging, a proxy) or to use
`IHttpClientFactory`. The SDK never modifies it: `BaseAddress`, `Timeout` and
`DefaultRequestHeaders` stay as you set them, and the SDK never disposes it. Each request is sent
to an absolute URL built from `BaseUrl`, with its own `Authorization` and `User-Agent` headers, so
one `HttpClient` can be shared by several `HookbaseClient`s with different API keys.

The request timeout is `HookbaseClientOptions.Timeout` (seconds, default 30), applied per attempt.
The `HttpClient`'s own `Timeout` (100 seconds unless you change it) still applies too, and whichever
is shorter wins, so raise both for long requests:

```csharp
var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };

var client = new HookbaseClient(new HookbaseClientOptions
{
    ApiKey = "whr_key",
    Timeout = 120,          // the SDK's per-request timeout
    HttpClient = httpClient // not modified or disposed by the SDK
});
```

With `IHttpClientFactory` (ASP.NET Core):

```csharp
builder.Services.AddHttpClient("hookbase");
builder.Services.AddSingleton(sp => new HookbaseClient(new HookbaseClientOptions
{
    ApiKey = builder.Configuration["Hookbase:ApiKey"]!,
    HttpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("hookbase")
}));
```

A singleton `HookbaseClient` keeps the `HttpClient` it was created with, so the factory's handler
rotation does not reach it. If DNS changes matter, give the named client a primary handler that
recycles connections:

```csharp
builder.Services.AddHttpClient("hookbase")
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    });
```

Cancelling the `CancellationToken` you pass to a method throws `OperationCanceledException` (a
`TaskCanceledException`), and the request is not retried. A timeout throws
`HookbaseTimeoutException` ("Request failed: Request timed out after N seconds
(HookbaseClientOptions.Timeout)") once the retries are used up.

### Retries

Failed requests are retried up to `MaxRetries` times (default 3) on timeouts, network errors, 429
and 500/502/503/504, with exponential backoff and jitter (1, 2, 4 ... seconds, at most 10), or the
`Retry-After` delay (seconds or an HTTP date) when the API sends one. A 429 without `Retry-After`
backs off the same way, and a `Retry-After` over 60 seconds is thrown as a `RateLimitException`
at once instead of being waited out. Other 4xx responses are never retried.

A 429 is retried for every method, POST included, because the API rejects a rate-limited request
before doing any work. A 5xx, network error or timeout may come after the API has already acted, so
a POST is retried on those only when it carries an idempotency key; a POST without one is not.
`Messages.SendAsync` always sends a key (`IdempotencyKey`, else the deprecated `EventId`, else
one generated per call), so sends are retried safely.

`Sources.ConnectAsync`, and `Sources.UpdateConnectionAsync` with a `Credential`, are retried on
429 only, whatever their method: each registers or checks a webhook at the provider, so a repeat
after a 5xx, network error or timeout could register it twice. Read the connection back with
`GetConnectionAsync` instead.

### Idempotency Keys

```csharp
// A send with the same IdempotencyKey is not delivered twice. The key is IdempotencyKey, else the
// deprecated EventId, else one the SDK generates per call, so its own retries (on timeouts, 429
// and 5xx) cannot duplicate a send. Other POST requests carry no key: they are retried on 429
// only, because repeating them after a 5xx or timeout is not safe.
await client.Messages.SendAsync(new SendMessageRequest
{
    IdempotencyKey = "unique_event_id_123",
    EventType = "payment.succeeded",
    Payload = new Dictionary<string, object> { ["paymentId"] = "pay_123" }
});
```

## API Coverage

### Inbound (Webhook Relay)

| Resource | Methods |
|----------|---------|
| **Sources** | List (paged and `ListAllAsync`), get, create, update, delete, bulk delete, rotate and reveal secret, verify token get/rotate, pending verification get/adopt, provider connection get/connect/update/disconnect, run recovery, list recovery items, export, import |
| **Providers** | Public catalog: list, get, event types and sample payloads |
| **Destinations** | List (paged and `ListAllAsync`), get, create, update, delete, bulk delete, test (with a payload: bridge dry run), reveal and rotate signing secret, export, import |
| **Routes** | List, get, create, update, delete, bulk delete, bulk update, export, import, circuit breaker status/reset/config, shadow deliveries (`ListShadowDeliveriesAsync`, `ListAllShadowDeliveriesAsync`) |
| **Events** | List (`ListPageAsync`, `ListAllAsync`), get, debug (typed deliveries with `GetDeliveries()`, typed route entries with `GetFilterEvaluations()`) |
| **Deliveries** | List, get, replay (as is, or with payload, destination, transform or header edits) |
| **Transforms** | List, get, create, update, delete, test, engines |
| **Filters** | List, get, create, update, delete, test |
| **Schemas** | List, get, create, update, delete, validate |
| **Tunnels** | List, get, create (returns the one-time auth token), bulk delete |
| **CronJobs** | List, get, create, update, delete, trigger, list executions, list and create groups |
| **Analytics** | Dashboard (range, time zone, source or destination scope) |
| **ApiKeys** | List |

### Outbound (Customer Webhooks)

| Resource | Methods |
|----------|---------|
| **Applications** | List (cursor and `ListAllAsync`), get, create, update, delete, get-or-create |
| **Endpoints** | List (with filters), get, create, update, delete, rotate secret (with grace period), stats |
| **EventTypes** | List (with filters), get, create, update, delete |
| **Subscriptions** | List, get, create, update, delete, bulk subscribe |
| **Messages** | Send, list, get, list attempts, replay, stats summary, export |
| **PortalTokens** | Create, list, revoke |
| **DLQ** | List (with filters), stats, retry and delete one message or in bulk |

### Utilities

- **WebhookVerifier** - HMAC-SHA256 (`v1`) and Ed25519 (`v1a`) signature verification, and
  `GenerateTestHeaders` for tests (HMAC, or Ed25519 with a `whsk_` key)

## Requirements

- .NET 8.0 or later
- C# 12.0 language features

## Contributing

Contributions are welcome. When adding or changing an endpoint:
1. Follow the pattern in `SourcesResource.cs` and `ApplicationsResource.cs`
2. Update response wrapper types as needed
3. Add XML documentation and a contract test under `tests/Hookbase.Tests`
4. Run `dotnet build` and `dotnet test`

## License

MIT License - see [LICENSE](LICENSE) for details.

## Links

- [Hookbase Documentation](https://www.hookbase.app/docs)
- [API Reference](https://www.hookbase.app/docs/receive/api)
- [GitHub Repository](https://github.com/HookbaseApp/hookbase-dotnet)
- [NuGet Package](https://www.nuget.org/packages/Hookbase)
- [Report Issues](https://github.com/HookbaseApp/hookbase-dotnet/issues)

## Support

- Documentation: https://www.hookbase.app/docs
- Email: support@hookbase.app
- Twitter: [@hookbaseapp](https://twitter.com/hookbaseapp)
