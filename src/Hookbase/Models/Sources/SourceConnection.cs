using Hookbase.Models.Common;
using System.Text;
using System.Text.Json.Serialization;

namespace Hookbase.Models.Sources;

/// <summary>
/// Providers a source can be connected to (<see cref="ConnectSourceRequest.Provider"/>).
/// </summary>
/// <remarks>
/// String constants, like <see cref="SourceProvider"/>: the provider is an open string on every
/// model, so one the API adds later reads and can be sent without an SDK release.
/// </remarks>
public static class ConnectionProvider
{
    public const string Stripe = "stripe";
    public const string GitHub = "github";
    public const string Paddle = "paddle";
}

/// <summary>
/// Values of <see cref="SourceConnection.Status"/> and <see cref="SourceConnectionSummary.Status"/>.
/// The property is an open string; these are the values known at release.
/// </summary>
public static class ConnectionStatus
{
    /// <summary>A connect is in progress.</summary>
    public const string Pending = "pending";

    /// <summary>Registered and in use.</summary>
    public const string Active = "active";

    /// <summary>The last recovery run failed (see <see cref="SourceConnection.LastError"/>).</summary>
    public const string Error = "error";

    /// <summary>
    /// The provider refused the stored key. Replace it with
    /// <c>SourcesResource.UpdateConnectionAsync</c>.
    /// </summary>
    public const string CredentialInvalid = "credential_invalid";
}

/// <summary>
/// Values of <see cref="RecoveryItem.Status"/>, and the <c>status</c> filter of
/// <c>SourcesResource.ListRecoveryItemsAsync</c>.
/// </summary>
public static class RecoveryItemStatus
{
    /// <summary>Requested or to be retried, not arrived yet.</summary>
    public const string Pending = "pending";

    /// <summary>It reached the source.</summary>
    public const string Recovered = "recovered";

    /// <summary>3 attempts failed, or the provider no longer has it.</summary>
    public const string GaveUp = "gave_up";
}

/// <summary>
/// What the source list and source detail show about a source's provider connection
/// (<see cref="Source.Connection"/>). Read the whole connection with
/// <c>SourcesResource.GetConnectionAsync</c>.
/// </summary>
public record SourceConnectionSummary
{
    /// <summary><c>stripe</c>, <c>github</c> or <c>paddle</c> (see <see cref="ConnectionProvider"/>).</summary>
    public string? Provider { get; init; }

    /// <summary>See <see cref="ConnectionStatus"/>.</summary>
    public string? Status { get; init; }

    /// <summary>
    /// From the key: <c>live</c> or <c>test</c> (Stripe), <c>live</c> (GitHub), <c>live</c> or
    /// <c>sandbox</c> (Paddle).
    /// </summary>
    public string? Environment { get; init; }

    /// <summary>Recovery is on.</summary>
    public bool ReconcileEnabled { get; init; }
}

/// <summary>
/// A source's connection to its provider (<c>GET /api/sources/{id}/connection</c>): the webhook
/// Hookbase registered with the stored API key, and the state of recovery. The key itself is never
/// returned; <see cref="CredentialHint"/> identifies it.
/// </summary>
public record SourceConnection
{
    public string? Id { get; init; }

    /// <summary><c>stripe</c>, <c>github</c> or <c>paddle</c> (see <see cref="ConnectionProvider"/>).</summary>
    public string? Provider { get; init; }

    /// <summary>
    /// From the key: <c>live</c> or <c>test</c> (Stripe), <c>live</c> (GitHub), <c>live</c> or
    /// <c>sandbox</c> (Paddle).
    /// </summary>
    public string? Environment { get; init; }

    /// <summary>See <see cref="ConnectionStatus"/>.</summary>
    public string? Status { get; init; }

    /// <summary>The key's prefix and its last 4 characters, e.g. <c>rk_live_…a1b2</c>.</summary>
    public string? CredentialHint { get; init; }

    /// <summary>When the key expires, where the provider says (GitHub fine-grained tokens); null otherwise.</summary>
    public string? CredentialExpiresAt { get; init; }

    /// <summary>
    /// The provider account: "Stripe (live mode)", the GitHub "owner/repo" or organization,
    /// "Paddle (sandbox)". Null while a connect is pending.
    /// </summary>
    public string? AccountLabel { get; init; }

    /// <summary>The provider's id for the webhook Hookbase created; null until it is registered.</summary>
    public string? RemoteId { get; init; }

    /// <summary>
    /// The event types the webhook was registered with; <c>["*"]</c> for every event. For Paddle,
    /// <c>*</c> is stored as the list of event names it stood for.
    /// </summary>
    public List<string> Events { get; init; } = new();

    /// <summary>
    /// The source's settings before connect changed them. Disconnecting does not restore them.
    /// Null while a connect is pending.
    /// </summary>
    public PriorSourceSettings? PriorSourceSettings { get; init; }

    /// <summary>GitHub only: where the webhook is. Null for other providers.</summary>
    [JsonPropertyName("githubTarget")]
    public GitHubTarget? GitHubTarget { get; init; }

    /// <summary>Recovery is on. On from connect; recovery runs only on Pro and Business plans.</summary>
    public bool ReconcileEnabled { get; init; }

    /// <summary>A recovery run (or a cleanup attempt) is in progress.</summary>
    public bool Running { get; init; }

    /// <summary>
    /// When recovery is next due; null when recovery is off or the status is <c>pending</c> or
    /// <c>credential_invalid</c>.
    /// </summary>
    public string? NextRunAt { get; init; }

    public string? LastRunAt { get; init; }

    /// <summary>The last recovery run's result; null before the first run.</summary>
    public RecoveryRun? LastRun { get; init; }

    /// <summary>Why the last run failed, while the status is <c>error</c> or <c>credential_invalid</c>.</summary>
    public string? LastError { get; init; }

    public int ConsecutiveFailures { get; init; }

    /// <summary>Events recovery has got to the source since connect.</summary>
    public int RecoveredTotal { get; init; }

    public string? CreatedAt { get; init; }
    public string? UpdatedAt { get; init; }
}

/// <summary>
/// The source settings connect replaced (<see cref="SourceConnection.PriorSourceSettings"/>).
/// </summary>
public record PriorSourceSettings
{
    public string? Provider { get; init; }
    public bool HadSigningSecret { get; init; }
    public bool? RejectInvalidSignatures { get; init; }
    public bool? DedupEnabled { get; init; }
    public string? DedupStrategy { get; init; }
    public int? DedupWindowHours { get; init; }
    public string? DedupCustomHeader { get; init; }
}

/// <summary>
/// Where a GitHub connection's webhook is (<see cref="SourceConnection.GitHubTarget"/>):
/// <see cref="Kind"/> <c>repo</c> has <see cref="Owner"/> and <see cref="Repo"/>, <c>org</c> has
/// <see cref="Org"/>.
/// </summary>
public record GitHubTarget
{
    /// <summary><c>repo</c> or <c>org</c>.</summary>
    public string? Kind { get; init; }

    public string? Owner { get; init; }
    public string? Repo { get; init; }
    public string? Org { get; init; }
}

/// <summary>
/// The result of one recovery run (<see cref="SourceConnection.LastRun"/>).
/// </summary>
public record RecoveryRun
{
    public string? StartedAt { get; init; }
    public string? FinishedAt { get; init; }

    /// <summary>Events the provider listed as not delivered.</summary>
    public int Found { get; init; }

    /// <summary>Events the source turned out to have received after all.</summary>
    public int AlreadyReceived { get; init; }

    /// <summary>
    /// Events that reached the source: Stripe events Hookbase ingested, and earlier redeliveries
    /// or replays that have since arrived.
    /// </summary>
    public int Recovered { get; init; }

    /// <summary>Redeliveries (GitHub) and replays (Paddle) requested.</summary>
    public int Requested { get; init; }

    /// <summary>Events given up on: 3 attempts failed, or the provider no longer has them.</summary>
    public int GaveUp { get; init; }

    /// <summary>There is more to scan; the next run is due within 2 minutes instead of 15.</summary>
    public bool Behind { get; init; }

    /// <summary>
    /// Why the run ended: <c>caught_up</c>, <c>behind</c>, <c>rate_limited</c>,
    /// <c>credential_invalid</c>, <c>provider_error</c>, <c>needs_action</c> (something on the
    /// provider or source has to change; <see cref="SourceConnection.LastError"/> says what),
    /// <c>source_unavailable</c> (the source is disabled), <c>ingest_error</c> or
    /// <c>internal_error</c>. An open string.
    /// </summary>
    public string? StoppedReason { get; init; }

    /// <summary>
    /// Stripe only, when set: the scan skipped events from before this time, which were past the
    /// lookback window.
    /// </summary>
    public string? DroppedBefore { get; init; }
}

/// <summary>
/// An event recovery found missing for a source (the recovery ledger,
/// <c>SourcesResource.ListRecoveryItemsAsync</c>).
/// </summary>
public record RecoveryItem
{
    /// <summary>
    /// The provider's event id: <c>evt_...</c> (Stripe), the delivery guid (GitHub), the event id
    /// (Paddle).
    /// </summary>
    public string? ProviderEventId { get; init; }

    /// <summary>
    /// <c>self_ingest</c> (Hookbase fetched the Stripe event and ingested it), <c>redelivery</c>
    /// (GitHub was asked to redeliver) or <c>replay</c> (Paddle was asked to replay the
    /// notification).
    /// </summary>
    public string? Method { get; init; }

    /// <summary>See <see cref="RecoveryItemStatus"/>.</summary>
    public string? Status { get; init; }

    public int Attempts { get; init; }

    /// <summary>
    /// The provider's id for the delivery (GitHub) or notification (Paddle) that was retried; null
    /// for Stripe.
    /// </summary>
    public string? ProviderRef { get; init; }

    /// <summary>The Hookbase event it arrived as, when known.</summary>
    public string? EventId { get; init; }

    public string? FirstSeenAt { get; init; }
    public string? LastAttemptAt { get; init; }
    public string? RecoveredAt { get; init; }
}

/// <summary>
/// Input for <c>SourcesResource.ConnectAsync</c>.
/// </summary>
/// <remarks>
/// <see cref="Credential"/> never appears in <c>ToString()</c>, so a logged request does not leak
/// it.
/// </remarks>
public record ConnectSourceRequest
{
    /// <summary>
    /// <c>stripe</c>, <c>github</c> or <c>paddle</c> (see <see cref="ConnectionProvider"/>). Must
    /// match the source's provider when it has one.
    /// </summary>
    public required string Provider { get; init; }

    /// <summary>
    /// The provider API key (1-300 characters). Stripe: a restricted key (<c>rk_live_</c> or
    /// <c>rk_test_</c>) with Webhook Endpoints: Write and Events: Read. GitHub: a fine-grained
    /// personal access token (<c>github_pat_</c>) limited to the repository or organization, with
    /// Webhooks: Read and write. Paddle: an API key (<c>pdl_live_apikey_</c> or
    /// <c>pdl_sdbx_apikey_</c>) with notification_setting.write and notification.write. The key's
    /// prefix sets the connection's environment. It is stored encrypted and never returned.
    /// </summary>
    public required string Credential { get; init; }

    /// <summary>
    /// Event types to subscribe the webhook to (1-300), in the provider's names:
    /// <c>invoice.paid</c> (Stripe), <c>pull_request</c> (GitHub), <c>transaction.completed</c>
    /// (Paddle). Null, or <c>["*"]</c> alone, subscribes to every event.
    /// </summary>
    public List<string>? Events { get; init; }

    /// <summary>
    /// GitHub only: <c>owner/repo</c>. Give this or <see cref="GitHubOrganization"/>, not both.
    /// </summary>
    [JsonPropertyName("githubRepository")]
    public string? GitHubRepository { get; init; }

    /// <summary>GitHub only: an organization name, for a webhook on all its repositories.</summary>
    [JsonPropertyName("githubOrganization")]
    public string? GitHubOrganization { get; init; }

    /// <summary>Prints the members as a record does, with <see cref="Credential"/> redacted.</summary>
    protected virtual bool PrintMembers(StringBuilder builder) =>
        SecretRedaction.PrintMembers(builder, this, typeof(ConnectSourceRequest), false, nameof(Credential));
}

/// <summary>
/// Input for <c>SourcesResource.UpdateConnectionAsync</c>. Set at least one member; a null one is
/// left alone.
/// </summary>
/// <remarks>
/// <see cref="Credential"/> never appears in <c>ToString()</c>, so a logged request does not leak
/// it.
/// </remarks>
public record UpdateSourceConnectionRequest
{
    /// <summary>
    /// A replacement API key for the same provider account and environment, with the same
    /// permissions connect needs. Saving one sets the status back to <c>active</c> and schedules a
    /// recovery run.
    /// </summary>
    public string? Credential { get; init; }

    /// <summary>Turn recovery on or off. <c>true</c> needs a Pro or Business plan.</summary>
    public bool? ReconcileEnabled { get; init; }

    /// <summary>Prints the members as a record does, with <see cref="Credential"/> redacted.</summary>
    protected virtual bool PrintMembers(StringBuilder builder) =>
        SecretRedaction.PrintMembers(builder, this, typeof(UpdateSourceConnectionRequest), false, nameof(Credential));
}

/// <summary>
/// The result of <c>SourcesResource.ConnectAsync</c>.
/// </summary>
public record ConnectSourceResult
{
    public required SourceConnection Connection { get; init; }

    /// <summary>
    /// Anything to fix at the provider or on the source: other webhooks that already deliver to
    /// this source (they sign with a different secret, so their deliveries now fail verification),
    /// or a Stripe source's IP allowlist, which would block recovered events. Empty when there is
    /// nothing.
    /// </summary>
    public List<string> Warnings { get; init; } = new();
}

/// <summary>
/// The result of <c>SourcesResource.DisconnectAsync</c>. A provider failure does not fail the
/// disconnect; <see cref="RemoteRemoved"/>, <see cref="Retrying"/> and <see cref="Message"/> say
/// what became of the provider's webhook.
/// </summary>
public record DisconnectSourceResult
{
    public bool Success { get; init; }

    /// <summary>The provider's webhook is gone (or was already).</summary>
    public bool RemoteRemoved { get; init; }

    /// <summary>
    /// The webhook could not be removed now (the provider was unreachable or rate-limited, or a
    /// stalled connect is being cleaned up); Hookbase keeps trying in the background.
    /// </summary>
    public bool Retrying { get; init; }

    /// <summary>
    /// What happened to the webhook when it was not removed, e.g. that it must be deleted at the
    /// provider. Null when it was removed.
    /// </summary>
    public string? Message { get; init; }
}
