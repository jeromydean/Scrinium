using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps the Processing screen's endpoints (API-2): <c>GET /api/uploads</c> (the uploads the caller may see,
/// paged, with counts per filter), <c>GET /api/uploads/{jobId}</c> (one upload and its timeline) and
/// <c>POST /api/uploads/{jobId}/retry</c> (the uploader retries a failed upload).
/// </summary>
public static class UploadEndpoints
{
  /// <summary>The 400 detail for an unknown <c>filter</c>.</summary>
  public const string BadFilterDetail = "filter must be all, in_progress, failed or mine.";

  /// <summary>The 400 detail for a bad <c>limit</c>.</summary>
  public const string BadLimitDetail = "limit must be between 1 and 100.";

  /// <summary>The 400 detail for a bad <c>after</c>.</summary>
  public const string BadCursorDetail = "after is not a cursor this API gave out.";

  /// <summary>The 403 detail when someone other than the uploader retries.</summary>
  public const string NotUploaderDetail = "Only the person who uploaded the file can retry it.";

  /// <summary>The 409 detail when the upload hasn't failed.</summary>
  public const string NotFailedDetail = "Only a failed upload can be retried.";

  /// <summary>The 409 detail when the upload's bundle is gone.</summary>
  public const string BundleGoneDetail = "The document this upload was added to no longer exists.";

  private const string NoAccessTokensDetail = "An authenticated user with at least one access token is required.";

  /// <summary>Maps the endpoints.</summary>
  public static void MapUploadEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/uploads").RequireAuthorization();
    group.MapGet("", ListAsync);
    group.MapGet("/{jobId:guid}", GetAsync);
    group.MapPost("/{jobId:guid}/retry", RetryAsync);
  }

  /// <summary>Reads a <c>filter</c> value; <c>null</c> or empty means <see cref="UploadListFilter.All"/>.</summary>
  public static bool TryParseFilter(string? text, out UploadListFilter filter)
  {
    switch (text)
    {
      case null or "" or "all":
        filter = UploadListFilter.All;
        return true;
      case "in_progress":
        filter = UploadListFilter.InProgress;
        return true;
      case "failed":
        filter = UploadListFilter.Failed;
        return true;
      case "mine":
        filter = UploadListFilter.Mine;
        return true;
      default:
        filter = UploadListFilter.All;
        return false;
    }
  }

  private static async Task<IResult> ListAsync(HttpContext context, IIngestionJobRepository jobs, IIndexStatusService indexStatus, string? filter, string? after, int? limit)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
    if (tokens.Count == 0)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    if (!TryParseFilter(filter, out UploadListFilter parsedFilter))
    {
      return Results.Problem(BadFilterDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    int pageSize = limit ?? UploadListQuery.DefaultLimit;
    if (pageSize is < 1 or > UploadListQuery.MaxLimit)
    {
      return Results.Problem(BadLimitDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    UploadCursor? cursor = null;
    if (!string.IsNullOrEmpty(after) && !UploadCursor.TryDecode(after, out cursor))
    {
      return Results.Problem(BadCursorDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    string? subject = AccessTokens.FindSubject(context.User);
    CancellationToken ct = context.RequestAborted;
    UploadListPage page = await jobs.ListAsync(new UploadListQuery(tokens, subject, parsedFilter, cursor, pageSize), ct);
    UploadCounts counts = await jobs.CountAsync(tokens, subject, ct);
    IndexStatus status = await indexStatus.GetAsync(ct);
    return Results.Ok(new UploadListResponse(
      page.Items.Select(e => UploadItemResponse.From(e, status, subject)).ToList(),
      page.Next?.Encode(),
      new UploadCountsResponse(counts.All, counts.InProgress, counts.Failed, counts.Mine)));
  }

  private static async Task<IResult> GetAsync(HttpContext context, IIngestionJobRepository jobs, IIndexStatusService indexStatus, Guid jobId)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
    if (tokens.Count == 0)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    string? subject = AccessTokens.FindSubject(context.User);
    CancellationToken ct = context.RequestAborted;
    UploadListEntry? entry = await jobs.FindVisibleAsync(Identity.FromGuid(jobId), tokens, subject, ct);
    if (entry is null)
    {
      return Results.Problem(DocumentEndpoints.UploadNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    IReadOnlyList<IngestionJobEvent> events = await jobs.GetEventsAsync(entry.Job.Id, ct);
    IndexStatus status = await indexStatus.GetAsync(ct);
    return Results.Ok(new UploadDetailsResponse(
      UploadItemResponse.From(entry, status, subject),
      events.Select(ToResponse).ToList()));
  }

  private static async Task<IResult> RetryAsync(HttpContext context, IUploadRetryService retries, IIngestionJobRepository jobs, IIndexStatusService indexStatus, Guid jobId)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
    string? subject = AccessTokens.FindSubject(context.User);
    if (tokens.Count == 0 || subject is null)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    CancellationToken ct = context.RequestAborted;
    Identity id = Identity.FromGuid(jobId);
    UploadRetryOutcome outcome = await retries.RetryAsync(id, tokens, subject, ct);
    switch (outcome)
    {
      case UploadRetryOutcome.NotFound:
        return Results.Problem(DocumentEndpoints.UploadNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
      case UploadRetryOutcome.Forbidden:
        return Results.Problem(NotUploaderDetail, statusCode: StatusCodes.Status403Forbidden);
      case UploadRetryOutcome.NotFailed:
        return Results.Problem(NotFailedDetail, statusCode: StatusCodes.Status409Conflict);
      case UploadRetryOutcome.BundleGone:
        return Results.Problem(BundleGoneDetail, statusCode: StatusCodes.Status409Conflict);
    }

    UploadListEntry? entry = await jobs.FindVisibleAsync(id, tokens, subject, ct);
    if (entry is null)
    {
      return Results.Problem(DocumentEndpoints.UploadNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    IndexStatus status = await indexStatus.GetAsync(ct);
    return Results.Accepted(value: UploadItemResponse.From(entry, status, subject));
  }

  private static UploadEventResponse ToResponse(IngestionJobEvent jobEvent) => new(
    new DateTimeOffset(DateTime.SpecifyKind(jobEvent.At, DateTimeKind.Utc)),
    UploadItemResponse.EventKindName(jobEvent.Kind),
    jobEvent.Stage is { } stage && stage is not (IngestionStage.Done or IngestionStage.Failed) ? Core.Uploads.UploadStageChips.NameOf(stage) : null,
    jobEvent.Detail);
}