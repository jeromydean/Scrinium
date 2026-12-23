using Scrinium.API.Authentication;
using Scrinium.Core.Constants;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search;

namespace Scrinium.API.Endpoints;

/// <summary>
/// The search index's admin API (ADMIN-1): reads need <c>system.health</c>; rebuilds and settings need
/// <c>system.maintain</c> and each writes an outbox event with the caller as its actor.
/// </summary>
public static class AdminSearchIndexEndpoints
{
  /// <summary>The answer when OpenSearch can't be reached.</summary>
  public const string SearchDownDetail = "OpenSearch didn't answer. Check the search cluster on the System status page.";

  /// <summary>The answer when a rebuild is already active.</summary>
  public const string RebuildActiveDetail = "A rebuild is already running or waiting. Cancel it or wait for it to finish.";

  /// <summary>The answer when the rebuild has already ended.</summary>
  public const string RebuildEndedDetail = "This rebuild has already ended.";

  /// <summary>The answer when the rebuild doesn't exist.</summary>
  public const string RebuildNotFoundDetail = "There is no such rebuild.";

  /// <summary>The answer when the shards or replicas are out of range.</summary>
  public const string BadCountsDetail = "Shards must be at least 1 and replicas 0 or more.";

  /// <summary>The answer when the refresh interval isn't one OpenSearch takes.</summary>
  public const string BadRefreshDetail = "The refresh interval must be -1 or a whole number with ms, s or m, such as 1s.";

  /// <summary>The answer when there is no index yet.</summary>
  public const string NoIndexDetail = "There is no search index yet: start the Worker once to create it.";

  /// <summary>How many past rebuilds the page lists.</summary>
  public const int RecentRebuilds = 5;

  /// <summary>Maps the endpoints.</summary>
  public static void MapAdminSearchIndexEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/admin/search-index", GetIndexAsync).RequirePermission(Permissions.SystemHealth);
    app.MapGet("/api/admin/search-cluster", GetClusterAsync).RequirePermission(Permissions.SystemHealth);
    app.MapPost("/api/admin/search-index/rebuilds", RequestRebuildAsync).RequirePermission(Permissions.SystemMaintain);
    app.MapDelete("/api/admin/search-index/rebuilds/{id:guid}", CancelRebuildAsync).RequirePermission(Permissions.SystemMaintain);
    app.MapPut("/api/admin/search-index/settings", ChangeSettingsAsync).RequirePermission(Permissions.SystemMaintain);
  }

  /// <summary>The warning when <paramref name="replicas"/> can't all be placed on <paramref name="dataNodes"/>, or <c>null</c>.</summary>
  public static string? ReplicaWarning(int replicas, int dataNodes) =>
    dataNodes > 0 && replicas > dataNodes - 1
      ? $"The cluster has {dataNodes} data node{(dataNodes == 1 ? string.Empty : "s")}, so it can place at most {dataNodes - 1} replica{(dataNodes - 1 == 1 ? string.Empty : "s")} of each shard. The index will stay yellow until you add nodes."
      : null;

  private static async Task<IResult> GetIndexAsync(
    HttpContext context,
    ISearchIndexAdmin admin,
    ISearchClusterReader cluster,
    ISearchRebuildSource source,
    ISearchIndexRebuildRepository rebuilds,
    IHeartbeatRepository heartbeats,
    IPrincipalRepository principals,
    TimeProvider timeProvider)
  {
    CancellationToken ct = context.RequestAborted;
    DateTime now = timeProvider.GetUtcNow().UtcDateTime;
    CheckedDependency? mapping = IndexMappingReport.Latest(await heartbeats.ListAsync(ct));
    SearchIndexRebuild? active = await rebuilds.GetActiveAsync(ct);
    IReadOnlyList<SearchIndexRebuild> recent = await rebuilds.ListRecentAsync(RecentRebuilds, ct);
    long storedSheets = await source.CountSheetsAsync(ct);
    long storedBundles = await source.CountBundlesAsync(ct);
    Dictionary<Identity, string> names = await NamesAsync(principals, recent.Append(active).OfType<SearchIndexRebuild>(), ct);
    try
    {
      string? live = await admin.GetLiveIndexAsync(ct);
      SearchIndexSettings settings = live is null ? SearchIndexRebuildRequester.Fallback : await admin.GetSettingsAsync(live, ct) ?? SearchIndexRebuildRequester.Fallback;
      SearchIndexStats stats = live is null ? new SearchIndexStats(0, 0, 0) : await cluster.GetIndexStatsAsync(live, ct) ?? new SearchIndexStats(0, 0, 0);
      return Results.Ok(new SearchIndexResponse(
        admin.AliasName,
        live,
        settings.CreatedAt,
        stats.Sheets,
        stats.Bundles,
        storedSheets,
        storedBundles,
        stats.SizeBytes,
        settings.Shards,
        settings.Replicas,
        settings.RefreshInterval,
        HealthNames.OfMapping(mapping),
        mapping?.Status == CheckStatus.Healthy ? null : mapping?.Description,
        active is null ? null : SearchIndexRebuildResponse.From(active, now, names.GetValueOrDefault(active.RequestedBy)),
        recent.Select(r => SearchIndexRebuildResponse.From(r, now, names.GetValueOrDefault(r.RequestedBy))).ToList()));
    }
    catch (HttpRequestException)
    {
      return Results.Problem(SearchDownDetail, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
  }

  private static async Task<IResult> GetClusterAsync(HttpContext context, ISearchClusterReader cluster)
  {
    try
    {
      return Results.Ok(SearchClusterResponse.From(await cluster.GetClusterAsync(context.RequestAborted)));
    }
    catch (HttpRequestException)
    {
      return Results.Problem(SearchDownDetail, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
  }

  private static async Task<IResult> RequestRebuildAsync(
    HttpContext context,
    SearchIndexRebuildRequest? request,
    SearchIndexRebuildRequester requester,
    IPrincipalRepository principals,
    TimeProvider timeProvider)
  {
    int? shards = request?.Shards;
    int? replicas = request?.Replicas;
    if (shards < 1 || replicas < 0)
    {
      return Results.Problem(BadCountsDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    try
    {
      SearchIndexRebuild? rebuild = await requester.RequestAsync(shards, replicas, context.RequestAborted);
      return rebuild is null
        ? Results.Problem(RebuildActiveDetail, statusCode: StatusCodes.Status409Conflict)
        : Results.Accepted("/api/admin/search-index/rebuilds/" + rebuild.Id.Value.ToString("D"), SearchIndexRebuildResponse.From(rebuild, timeProvider.GetUtcNow().UtcDateTime, await NameAsync(principals, rebuild, context.RequestAborted)));
    }
    catch (HttpRequestException)
    {
      return Results.Problem(SearchDownDetail, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
  }

  private static async Task<IResult> CancelRebuildAsync(HttpContext context, Guid id, ISearchIndexRebuildRepository rebuilds, IPrincipalRepository principals, TimeProvider timeProvider)
  {
    Identity rebuildId = new(id);
    SearchIndexCancelResult result = await rebuilds.RequestCancelAsync(rebuildId, context.RequestAborted);
    if (result == SearchIndexCancelResult.NotFound)
    {
      return Results.Problem(RebuildNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    if (result == SearchIndexCancelResult.NotActive)
    {
      return Results.Problem(RebuildEndedDetail, statusCode: StatusCodes.Status409Conflict);
    }

    SearchIndexRebuild? rebuild = await rebuilds.GetAsync(rebuildId, context.RequestAborted);
    return rebuild is null
      ? Results.Problem(RebuildNotFoundDetail, statusCode: StatusCodes.Status404NotFound)
      : Results.Ok(SearchIndexRebuildResponse.From(rebuild, timeProvider.GetUtcNow().UtcDateTime, await NameAsync(principals, rebuild, context.RequestAborted)));
  }

  private static async Task<IResult> ChangeSettingsAsync(
    HttpContext context,
    SearchIndexSettingsRequest? request,
    ISearchIndexAdmin admin,
    ISearchClusterReader cluster,
    IAdminEventWriter events)
  {
    if (request is null || request.Replicas < 0)
    {
      return Results.Problem(BadCountsDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    if (!RefreshIntervals.IsValid(request.RefreshInterval))
    {
      return Results.Problem(BadRefreshDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    CancellationToken ct = context.RequestAborted;
    try
    {
      string? live = await admin.GetLiveIndexAsync(ct);
      SearchIndexSettings? old = live is null ? null : await admin.GetSettingsAsync(live, ct);
      if (live is null || old is null)
      {
        return Results.Problem(NoIndexDetail, statusCode: StatusCodes.Status409Conflict);
      }

      await admin.UpdateSettingsAsync(live, request.Replicas, request.RefreshInterval, ct);
      await events.WriteAsync(
        OutboxMessageTypes.SearchIndexSettingsChanged,
        OutboxPayload.For(new SearchIndexSettingsChange(live, old.Replicas, request.Replicas, old.RefreshInterval, request.RefreshInterval)),
        ct);
      int dataNodes = (await cluster.GetClusterAsync(ct)).DataNodes;
      return Results.Ok(new SearchIndexSettingsResponse(live, request.Replicas, request.RefreshInterval, ReplicaWarning(request.Replicas, dataNodes)));
    }
    catch (HttpRequestException)
    {
      return Results.Problem(SearchDownDetail, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
  }

  private static async Task<Dictionary<Identity, string>> NamesAsync(IPrincipalRepository principals, IEnumerable<SearchIndexRebuild> rebuilds, CancellationToken ct)
  {
    List<Identity> ids = rebuilds.Select(r => r.RequestedBy).Distinct().ToList();
    return ids.Count == 0
      ? []
      : (await principals.GetByIdsAsync(ids, ct)).ToDictionary(p => p.Id, p => p.DisplayName);
  }

  private static async Task<string?> NameAsync(IPrincipalRepository principals, SearchIndexRebuild rebuild, CancellationToken ct) =>
    (await NamesAsync(principals, [rebuild], ct)).GetValueOrDefault(rebuild.RequestedBy);
}