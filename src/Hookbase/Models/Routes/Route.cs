using Hookbase.Json;
using System.Text.Json.Serialization;

namespace Hookbase.Models.Routes;

public record FilterCondition
{
    public required string Field { get; init; }
    public string? Operator { get; init; }
    public required object Value { get; init; }
}

/// <summary>
/// Webhook routing rule.
/// </summary>
public record Route
{
    public string? Id { get; init; }
    public string? OrganizationId { get; init; }
    public string? Name { get; init; }
    public string? SourceId { get; init; }
    public string? DestinationId { get; init; }
    public string? FilterId { get; init; }

    /// <summary>Inline filter conditions. The list and get send them as JSON text; both forms are read.</summary>
    [JsonConverter(typeof(JsonTextOrValueConverter<List<FilterCondition>>))]
    public List<FilterCondition>? FilterConditions { get; init; }
    public string? FilterLogic { get; init; }
    public string? TransformId { get; init; }
    public string? SchemaId { get; init; }
    public int Priority { get; init; } = 100;

    [JsonConverter(typeof(BooleanConverter))]
    public bool IsActive { get; init; } = true;

    public string? CircuitState { get; init; }
    public string? CircuitOpenedAt { get; init; }
    public int? CircuitCooldownSeconds { get; init; }
    public int? CircuitFailureThreshold { get; init; }
    public int? CircuitProbeSuccessThreshold { get; init; }
    public int? CircuitProbeAttempts { get; init; }

    /// <summary>
    /// While the circuit is open, hold this route's deliveries (status <c>held</c>, spending no
    /// attempts) and release them once the destination recovers. On by default. Holds need a plan
    /// with the circuit breaker. When false, a delivery that comes up while the circuit is open is
    /// dead-lettered at once (reason <c>circuit_breaker_open</c>); it is not retried.
    /// </summary>
    [JsonConverter(typeof(BooleanConverter))]
    public bool HoldOnCircuitOpen { get; init; } = true;

    /// <summary>
    /// Deliveries currently held on this route, counted up to 10,000 (see
    /// <see cref="HeldCountCapped"/>). Set by <c>GetAsync</c> only; null on list.
    /// </summary>
    public int? HeldCount { get; init; }

    /// <summary>True when <see cref="HeldCount"/> stopped at its cap and there are more. Get only.</summary>
    public bool? HeldCountCapped { get; init; }

    [JsonConverter(typeof(BooleanConverter))]
    public bool NotifyOnFailure { get; init; }

    [JsonConverter(typeof(BooleanConverter))]
    public bool NotifyOnSuccess { get; init; }

    [JsonConverter(typeof(BooleanConverter))]
    public bool NotifyOnRecovery { get; init; }

    public string? NotifyEmails { get; init; }
    public int? FailureThreshold { get; init; }
    public int? ConsecutiveFailures { get; init; }
    public string? LastNotificationAt { get; init; }
    public List<string>? FailoverDestinationIds { get; init; }
    public int? FailoverAfterAttempts { get; init; }

    /// <summary>
    /// <c>live</c>, or <c>shadow</c> for a route to a shadow destination: it sends sampled, scrubbed
    /// copies instead of deliveries (see
    /// <see cref="Hookbase.Resources.RoutesResource.ListShadowDeliveriesAsync"/>). Read-only: a
    /// route's mode is its destination's purpose
    /// (<see cref="Hookbase.Models.Destinations.DestinationPurpose"/>). Returned by create, get and
    /// list; null from an API that predates shadow traffic. An open string.
    /// </summary>
    public string? Mode { get; init; }

    /// <summary>
    /// A shadow route's share of matching events copied, 0.0001 to 1 (1 when it was created without
    /// one); null on a live route.
    /// </summary>
    public double? SampleRate { get; init; }

    // Joined fields from list/get
    public string? SourceName { get; init; }
    public string? SourceSlug { get; init; }
    public string? DestinationName { get; init; }
    public string? DestinationUrl { get; init; }
    public string? TransformName { get; init; }
    public string? FilterName { get; init; }
    public string? SchemaName { get; init; }

    public int EventCount { get; init; }
    public int DeliveryCount { get; init; }
    public int SuccessCount { get; init; }
    public int FailureCount { get; init; }
    public string? LastEventAt { get; init; }
    public string? CreatedAt { get; init; }
    public string? UpdatedAt { get; init; }
}

/// <summary>
/// Input for creating a new route.
/// </summary>
public record CreateRouteRequest
{
    public required string Name { get; init; }
    public required string SourceId { get; init; }
    public required string DestinationId { get; init; }
    public string? FilterId { get; init; }
    public List<FilterCondition>? FilterConditions { get; init; }
    public string? FilterLogic { get; init; }
    public string? TransformId { get; init; }
    public string? SchemaId { get; init; }
    public int? Priority { get; init; }
    public int? CircuitCooldownSeconds { get; init; }
    public int? CircuitFailureThreshold { get; init; }
    public int? CircuitProbeSuccessThreshold { get; init; }
    public bool? NotifyOnFailure { get; init; }
    public bool? NotifyOnSuccess { get; init; }
    public bool? NotifyOnRecovery { get; init; }
    /// <summary>
    /// Hold deliveries while the circuit is open; false dead-letters them at once, without retries
    /// (see <see cref="Route.HoldOnCircuitOpen"/>). Null leaves it as is (true on create).
    /// </summary>
    public bool? HoldOnCircuitOpen { get; init; }

    /// <summary>
    /// For a route to a shadow destination only: the share of matching events copied, 0.0001 to 1
    /// (rounded to 0.0001). Null (not sent) copies every matching event. On a route to a live
    /// destination it is a 400 with <c>Code</c> <c>SAMPLE_RATE_NOT_ALLOWED</c>; out of range,
    /// <c>SAMPLE_RATE_INVALID</c>.
    /// </summary>
    public double? SampleRate { get; init; }
}

/// <summary>
/// Input for updating an existing route.
/// </summary>
public record UpdateRouteRequest
{
    public string? Name { get; init; }
    public string? DestinationId { get; init; }
    public string? FilterId { get; init; }
    public List<FilterCondition>? FilterConditions { get; init; }
    public string? FilterLogic { get; init; }
    public string? TransformId { get; init; }
    public string? SchemaId { get; init; }
    public int? Priority { get; init; }
    public bool? IsActive { get; init; }
    public int? CircuitCooldownSeconds { get; init; }
    public int? CircuitFailureThreshold { get; init; }
    public int? CircuitProbeSuccessThreshold { get; init; }
    public bool? NotifyOnFailure { get; init; }
    public bool? NotifyOnSuccess { get; init; }
    public bool? NotifyOnRecovery { get; init; }
    /// <summary>
    /// Hold deliveries while the circuit is open; false dead-letters them at once, without retries
    /// (see <see cref="Route.HoldOnCircuitOpen"/>). Null leaves it as is (true on create).
    /// </summary>
    public bool? HoldOnCircuitOpen { get; init; }

    /// <summary>
    /// A shadow route's new sample rate, 0.0001 to 1. Null (not sent) leaves it as is. On a live
    /// route it is a 400 with <c>Code</c> <c>SAMPLE_RATE_NOT_ALLOWED</c>.
    /// </summary>
    /// <remarks>
    /// A route can't move between a live and a shadow destination: a <see cref="DestinationId"/> on
    /// the other side is a <see cref="Hookbase.Exceptions.ConflictException"/> with <c>Code</c>
    /// <c>ROUTE_PURPOSE_CONFLICT</c>.
    /// </remarks>
    public double? SampleRate { get; init; }
}

/// <summary>
/// One sampled copy a shadow route sent, or skipped
/// (<see cref="Hookbase.Resources.RoutesResource.ListShadowDeliveriesAsync"/>). Copies never create
/// deliveries, so this log is their only record.
/// </summary>
/// <remarks>
/// <see cref="Error"/> and <see cref="ResponseExcerpt"/> are text the receiver (or the route's
/// transform) wrote: treat them as data, and keep them out of logs.
/// </remarks>
public record ShadowDelivery
{
    /// <summary>The copy's id. Its <c>webhook-id</c> and <c>X-Delivery-ID</c> are <c>shd_</c> followed by it.</summary>
    public string? Id { get; init; }

    public string? EventId { get; init; }
    public string? RouteId { get; init; }

    /// <summary>The destination when the copy was made.</summary>
    public string? DestinationId { get; init; }

    /// <summary>See <see cref="ShadowDeliveryStatus"/>. An open string.</summary>
    public string? Status { get; init; }

    /// <summary>
    /// Why the copy was skipped or failed (see <see cref="ShadowDeliveryReason"/>); null for one that
    /// was delivered or is still sending. An open string.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>The receiver's HTTP status; null when no response came back.</summary>
    public int? StatusCode { get; init; }

    public int? LatencyMs { get; init; }

    /// <summary>What went wrong; null when nothing did.</summary>
    public string? Error { get; init; }

    /// <summary>Up to 2 KB of the receiver's response body.</summary>
    public string? ResponseExcerpt { get; init; }

    /// <summary>How many values were replaced with fakes.</summary>
    public int? ScrubbedValues { get; init; }

    public string? CreatedAt { get; init; }
    public string? CompletedAt { get; init; }
}

/// <summary>
/// Values of <see cref="ShadowDelivery.Status"/>. The property is an open string; these are the
/// values known at release.
/// </summary>
public static class ShadowDeliveryStatus
{
    /// <summary>Being prepared or sent.</summary>
    public const string Sending = "sending";

    /// <summary>The receiver answered 2xx.</summary>
    public const string Delivered = "delivered";

    /// <summary>Sent, or tried, and failed (see <see cref="ShadowDelivery.Reason"/>). Not retried.</summary>
    public const string Failed = "failed";

    /// <summary>Not sent (see <see cref="ShadowDelivery.Reason"/>).</summary>
    public const string Skipped = "skipped";

    /// <summary>
    /// Still sending an hour after it started, with no outcome recorded. It may or may not have been
    /// sent, and is never resent.
    /// </summary>
    public const string Unknown = "unknown";
}

/// <summary>
/// Values of <see cref="ShadowDelivery.Reason"/>. The property is an open string; these are the
/// values known at release.
/// </summary>
public static class ShadowDeliveryReason
{
    // Skipped

    /// <summary>The event was over 15 minutes old by the copy's turn.</summary>
    public const string Expired = "expired";

    /// <summary>The route had a network error, a timeout or a 502-504 in the last 60 seconds.</summary>
    public const string Paused = "paused";

    public const string RouteUnavailable = "route_unavailable";
    public const string Inactive = "inactive";
    public const string SourceMismatch = "source_mismatch";
    public const string UrlRefused = "url_refused";
    public const string TunnelUnavailable = "tunnel_unavailable";
    public const string ScrubberUnavailable = "scrubber_unavailable";
    public const string PayloadUnavailable = "payload_unavailable";
    public const string Undecryptable = "undecryptable";

    /// <summary>The payload is over 256 KB.</summary>
    public const string TooLarge = "too_large";

    public const string RedactionFailed = "redaction_failed";

    /// <summary>Only JSON objects and arrays are copied.</summary>
    public const string NonJson = "non_json";

    public const string TransformUnavailable = "transform_unavailable";

    // Failed

    public const string TransformFailed = "transform_failed";
    public const string DestinationConfig = "destination_config";

    /// <summary>No response within 10 seconds.</summary>
    public const string Timeout = "timeout";

    public const string NetworkError = "network_error";

    /// <summary>
    /// The receiver answered outside 200-299 (see <see cref="ShadowDelivery.StatusCode"/>).
    /// Redirects are not followed.
    /// </summary>
    public const string HttpStatus = "http_status";
}

/// <summary>
/// Circuit breaker status for a route.
/// </summary>
public record CircuitBreakerStatus
{
    public string State { get; init; } = "closed";
    public string? OpenedAt { get; init; }
    public int FailureCount { get; init; }
    public int SuccessCount { get; init; }
}

/// <summary>
/// Bulk delete routes request.
/// </summary>
public record BulkDeleteRoutesRequest
{
    /// <summary>The route ids, sent as <c>ids</c> (the only name the API reads; <c>routeIds</c> was always a 400).</summary>
    [JsonPropertyName("ids")]
    public required List<string> RouteIds { get; init; }
}

/// <summary>
/// Bulk delete result.
/// </summary>
public record BulkDeleteResult
{
    public int Deleted { get; init; }
    public List<string>? Failed { get; init; }
}

/// <summary>
/// Bulk update routes request.
/// </summary>
public record BulkUpdateRoutesRequest
{
    /// <summary>The route ids, sent as <c>ids</c> (the only name the API reads; <c>routeIds</c> was always a 400).</summary>
    [JsonPropertyName("ids")]
    public required List<string> RouteIds { get; init; }
    public required bool IsActive { get; init; }
}

/// <summary>
/// Bulk update result.
/// </summary>
public record BulkUpdateResult
{
    public int Updated { get; init; }
    public List<string>? Failed { get; init; }
}

/// <summary>
/// Route export format.
/// </summary>
public record RouteExport
{
    public string? Version { get; init; }
    public string? ExportedAt { get; init; }
    public string? OrganizationSlug { get; init; }
    public List<ExportedRoute>? Routes { get; init; }
}

/// <summary>
/// Exported route.
/// </summary>
public record ExportedRoute
{
    public string? Name { get; init; }
    public string? SourceSlug { get; init; }
    public string? DestinationSlug { get; init; }
    public string? FilterSlug { get; init; }
    public string? TransformSlug { get; init; }
    public string? SchemaSlug { get; init; }
    public List<FilterCondition>? FilterConditions { get; init; }
    public string? FilterLogic { get; init; }
    public int Priority { get; init; }
    public bool IsActive { get; init; }
    public bool NotifyOnFailure { get; init; }
    public bool NotifyOnSuccess { get; init; }
    public bool NotifyOnRecovery { get; init; }
    public string? NotifyEmails { get; init; }
    public int FailureThreshold { get; init; }
    public List<string>? FailoverDestinationSlugs { get; init; }
    public int FailoverAfterAttempts { get; init; }
    public int CircuitCooldownSeconds { get; init; }
    public int CircuitFailureThreshold { get; init; }
    public int CircuitProbeSuccessThreshold { get; init; }

    /// <summary>
    /// <see cref="Route.HoldOnCircuitOpen"/>. Null in an export made before holds existed; importing
    /// such a route leaves the setting alone (true for a new route).
    /// </summary>
    public bool? HoldOnCircuitOpen { get; init; }

    /// <summary>
    /// A shadow route's <see cref="Route.SampleRate"/>; null for a live route, and in an export made
    /// before shadow traffic. Importing a null leaves an overwritten route's rate alone (1 for a new
    /// shadow route). Whether the route is a shadow one is its destination's purpose.
    /// </summary>
    public double? SampleRate { get; init; }

    /// <summary>Same as <see cref="FilterSlug"/>; a value set here is sent as <c>filterSlug</c>.</summary>
    [JsonIgnore]
    [Obsolete("The API field is filterSlug. Use FilterSlug.")]
    public string? FilterName { get => FilterSlug; init => FilterSlug = value; }

    /// <summary>Same as <see cref="TransformSlug"/>; a value set here is sent as <c>transformSlug</c>.</summary>
    [JsonIgnore]
    [Obsolete("The API field is transformSlug. Use TransformSlug.")]
    public string? TransformName { get => TransformSlug; init => TransformSlug = value; }

    /// <summary>Same as <see cref="SchemaSlug"/>; a value set here is sent as <c>schemaSlug</c>.</summary>
    [JsonIgnore]
    [Obsolete("The API field is schemaSlug. Use SchemaSlug.")]
    public string? SchemaName { get => SchemaSlug; init => SchemaSlug = value; }
}

/// <summary>
/// Import routes request.
/// </summary>
public record ImportRoutesRequest
{
    public required List<ExportedRoute> Routes { get; init; }
    public required string ConflictStrategy { get; init; } // "skip", "rename", "overwrite"
    public bool? ValidateOnly { get; init; }
}

/// <summary>
/// Import routes result.
/// </summary>
/// <remarks>
/// Applied: <c>Success</c>, <c>Summary</c> (<c>Total</c>, <c>Imported</c> = created, <c>Skipped</c>,
/// <c>Overwritten</c>, <c>Failed</c>) and <c>Details</c>, the same shape as a source or destination
/// import. The top-level <c>Imported</c> / <c>Skipped</c> / <c>Errors</c> lists are the older
/// routes-only shape; there <c>Imported</c> lists created and overwritten routes together.
/// With <c>ValidateOnly</c>: <c>Valid</c>, <c>ValidationResults</c> and <c>Summary</c>
/// (<c>Total</c>, <c>ToCreate</c>, <c>ToOverwrite</c>, <c>ToSkip</c>, <c>Errors</c>).
/// An API older than the unified shape sends no <c>Overwritten</c>, counting overwrites in
/// <c>Summary.Imported</c>.
/// </remarks>
public record ImportRoutesResult
{
    public bool Success { get; init; }
    public bool ValidateOnly { get; init; }

    /// <summary>Validate-only: whether no route has status <c>error</c>; null on an applied import.</summary>
    public bool? Valid { get; init; }

    public List<Hookbase.Models.Common.ImportValidationResult>? ValidationResults { get; init; }
    public List<string>? Imported { get; init; }
    public List<string>? Skipped { get; init; }
    public List<ImportError>? Errors { get; init; }
    public ImportSummary? Summary { get; init; }

    /// <summary>Applied: which routes landed where, by name.</summary>
    public Hookbase.Models.Destinations.ImportDetails? Details { get; init; }
}

public record ImportError
{
    public required string Name { get; init; }
    public required string Error { get; init; }
}

public record ImportSummary
{
    public int Total { get; init; }
    public int Imported { get; init; }
    public int Skipped { get; init; }
    public int Errors { get; init; }

    /// <summary>Applied: routes overwritten (not counted in <c>Imported</c>).</summary>
    public int? Overwritten { get; init; }

    /// <summary>Applied: routes that failed; same as <c>Errors</c>.</summary>
    public int? Failed { get; init; }

    /// <summary>Validate-only: routes that would be created.</summary>
    public int? ToCreate { get; init; }

    /// <summary>Validate-only: routes that would be overwritten.</summary>
    public int? ToOverwrite { get; init; }

    /// <summary>Validate-only: routes that would be skipped.</summary>
    public int? ToSkip { get; init; }

    /// <summary>Validate-only: routes that would be created or renamed. Older name; prefer <c>ToCreate</c>.</summary>
    public int? Valid { get; init; }

    /// <summary>Validate-only: routes that would be overwritten. Older name; prefer <c>ToOverwrite</c>.</summary>
    public int? Overwrite { get; init; }
}

/// <summary>
/// Circuit breaker status response.
/// </summary>
public record CircuitStatusResponse
{
    public string? CircuitState { get; init; }
    public string? CircuitOpenedAt { get; init; }
    public int CooldownSeconds { get; init; }
    public int ProbeAttempts { get; init; }
    public int ProbeSuccessThreshold { get; init; }
    public int FailureThreshold { get; init; }
    public int ConsecutiveFailures { get; init; }
    public int? TimeUntilProbeSeconds { get; init; }
}

/// <summary>
/// Circuit breaker reset result.
/// </summary>
public record CircuitResetResult
{
    public bool Success { get; init; }
    public string? CircuitState { get; init; }
    public string? PreviousState { get; init; }
}

/// <summary>
/// Update circuit config request.
/// </summary>
public record UpdateCircuitConfigRequest
{
    public int? CircuitCooldownSeconds { get; init; }
    public int? CircuitFailureThreshold { get; init; }
    public int? CircuitProbeSuccessThreshold { get; init; }
}
