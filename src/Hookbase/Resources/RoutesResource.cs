using Hookbase.Http;
using Hookbase.Models.Common;
using Hookbase.Models.Routes;
using Hookbase.Pagination;

namespace Hookbase.Resources;

/// <summary>
/// Resource client for managing webhook routes with circuit breaker support.
/// </summary>
public class RoutesResource : BaseResource
{
    public RoutesResource(IApiClient apiClient) : base(apiClient)
    {
    }

    /// <summary>
    /// List routes with offset-based pagination.
    /// </summary>
    public async Task<OffsetPage<Route>> ListAsync(
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["page"] = page.ToString(),
            ["pageSize"] = pageSize.ToString()
        };

        var response = await ApiClient.RequestAsync<ListRoutesResponse>(
            HttpMethod.Get,
            "/api/routes",
            queryParams: queryParams,
            cancellationToken: cancellationToken
        );

        return new OffsetPage<Route>
        {
            Data = response.Routes,
            Total = response.Pagination.Total,
            Page = response.Pagination.Page,
            PageSize = response.Pagination.PageSize
        };
    }

    /// <summary>
    /// Get a single route by ID.
    /// </summary>
    public async Task<Route> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await ApiClient.RequestAsync<GetRouteResponse>(
            HttpMethod.Get,
            $"/api/routes/{Uri.EscapeDataString(id)}",
            cancellationToken: cancellationToken
        );

        return response.Route;
    }

    /// <summary>
    /// Create a new route.
    /// </summary>
    public async Task<Route> CreateAsync(CreateRouteRequest request, CancellationToken cancellationToken = default)
    {
        var response = await ApiClient.RequestAsync<GetRouteResponse>(
            HttpMethod.Post,
            "/api/routes",
            body: request,
            cancellationToken: cancellationToken
        );

        return response.Route;
    }

    /// <summary>
    /// Update an existing route.
    /// </summary>
    public async Task UpdateAsync(string id, UpdateRouteRequest request, CancellationToken cancellationToken = default)
    {
        await ApiClient.RequestAsync<SuccessResponse>(
            HttpMethod.Patch,
            $"/api/routes/{Uri.EscapeDataString(id)}",
            body: request,
            cancellationToken: cancellationToken
        );
    }

    /// <summary>
    /// Delete a route.
    /// </summary>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await ApiClient.RequestAsync<SuccessResponse>(
            HttpMethod.Delete,
            $"/api/routes/{Uri.EscapeDataString(id)}",
            cancellationToken: cancellationToken
        );
    }

    /// <summary>
    /// Bulk delete multiple routes.
    /// </summary>
    public async Task<BulkDeleteResult> BulkDeleteAsync(BulkDeleteRoutesRequest request, CancellationToken cancellationToken = default)
    {
        return await ApiClient.RequestAsync<BulkDeleteResult>(
            HttpMethod.Delete,
            "/api/routes/bulk",
            body: request,
            cancellationToken: cancellationToken
        );
    }

    /// <summary>
    /// Bulk update routes (pause/resume).
    /// </summary>
    public async Task<BulkUpdateResult> BulkUpdateAsync(BulkUpdateRoutesRequest request, CancellationToken cancellationToken = default)
    {
        return await ApiClient.RequestAsync<BulkUpdateResult>(
            HttpMethod.Patch,
            "/api/routes/bulk",
            body: request,
            cancellationToken: cancellationToken
        );
    }

    /// <summary>
    /// Export routes as JSON.
    /// </summary>
    public async Task<RouteExport> ExportAsync(CancellationToken cancellationToken = default)
    {
        return await ApiClient.RequestAsync<RouteExport>(
            HttpMethod.Get,
            "/api/routes/export",
            cancellationToken: cancellationToken
        );
    }

    /// <summary>
    /// Import routes from JSON.
    /// </summary>
    public async Task<ImportRoutesResult> ImportAsync(ImportRoutesRequest request, CancellationToken cancellationToken = default)
    {
        return await ApiClient.RequestAsync<ImportRoutesResult>(
            HttpMethod.Post,
            "/api/routes/import",
            body: request,
            cancellationToken: cancellationToken
        );
    }

    /// <summary>
    /// Get circuit breaker status for a route.
    /// </summary>
    public async Task<CircuitStatusResponse> GetCircuitStatusAsync(string id, CancellationToken cancellationToken = default)
    {
        return await ApiClient.RequestAsync<CircuitStatusResponse>(
            HttpMethod.Get,
            $"/api/routes/{Uri.EscapeDataString(id)}/circuit-status",
            cancellationToken: cancellationToken
        );
    }

    /// <summary>
    /// Reset circuit breaker for a route.
    /// </summary>
    public async Task<CircuitResetResult> ResetCircuitAsync(string id, CancellationToken cancellationToken = default)
    {
        return await ApiClient.RequestAsync<CircuitResetResult>(
            HttpMethod.Post,
            $"/api/routes/{Uri.EscapeDataString(id)}/reset-circuit",
            cancellationToken: cancellationToken
        );
    }

    /// <summary>
    /// Update circuit breaker configuration for a route, and return the updated route.
    /// </summary>
    /// <remarks>
    /// The API answers the update with <c>{ success }</c> only, so the route is read back with a
    /// second request.
    /// </remarks>
    public async Task<Route> UpdateCircuitConfigAsync(string id, UpdateCircuitConfigRequest request, CancellationToken cancellationToken = default)
    {
        await ApiClient.RequestAsync<SuccessResponse>(
            HttpMethod.Patch,
            $"/api/routes/{Uri.EscapeDataString(id)}/circuit-config",
            body: request,
            cancellationToken: cancellationToken
        );

        return await GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// One page of a shadow route's copy log, newest first: each sampled event the route copied to
    /// its shadow destination, or skipped. Pass the returned <see cref="CursorPage{T}.NextCursor"/>
    /// back as <paramref name="cursor"/> for the next page; it is null on the last page. A live
    /// route's log is empty.
    /// </summary>
    /// <param name="routeId">The route's ID.</param>
    /// <param name="limit">1 to 100; the API's default is 50.</param>
    /// <param name="cursor">The <c>NextCursor</c> of the previous page.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>
    /// An unknown route throws <see cref="Hookbase.Exceptions.NotFoundException"/>; a cursor the API
    /// did not issue, a <see cref="Hookbase.Exceptions.ValidationException"/> with <c>Code</c>
    /// <c>INVALID_CURSOR</c>.
    /// </remarks>
    public async Task<CursorPage<ShadowDelivery>> ListShadowDeliveriesAsync(
        string routeId,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var queryParams = new Dictionary<string, string>();
        if (limit.HasValue) queryParams["limit"] = limit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(cursor)) queryParams["cursor"] = cursor;

        var response = await ApiClient.RequestAsync<ShadowDeliveriesResponse>(
            HttpMethod.Get,
            $"/api/routes/{Uri.EscapeDataString(routeId)}/shadow-deliveries",
            queryParams: queryParams,
            cancellationToken: cancellationToken
        );

        return new CursorPage<ShadowDelivery>
        {
            Data = response.ShadowDeliveries,
            HasMore = !string.IsNullOrEmpty(response.NextCursor),
            NextCursor = response.NextCursor
        };
    }

    /// <summary>
    /// Iterate through a shadow route's whole copy log, newest first, following the API's cursor
    /// (100 entries a request).
    /// </summary>
    public async IAsyncEnumerable<ShadowDelivery> ListAllShadowDeliveriesAsync(
        string routeId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string? cursor = null;

        while (true)
        {
            var page = await ListShadowDeliveriesAsync(routeId, 100, cursor, cancellationToken);
            foreach (var item in page.Data)
            {
                yield return item;
            }
            // The API sends a cursor whenever a page is full, so the last page can be empty.
            if (!page.HasMore || page.Data.Count == 0) yield break;
            cursor = page.NextCursor;
        }
    }

    // Internal response types
    private record ListRoutesResponse
    {
        public required List<Route> Routes { get; init; }
        public required PaginationInfo Pagination { get; init; }
    }

    private record GetRouteResponse
    {
        public required Route Route { get; init; }
    }

    private record SuccessResponse
    {
        public bool Success { get; init; }
    }

    private record ShadowDeliveriesResponse
    {
        public List<ShadowDelivery> ShadowDeliveries { get; init; } = new();
        public string? NextCursor { get; init; }
    }
}
