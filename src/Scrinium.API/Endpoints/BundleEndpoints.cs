using System.Globalization;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/bundles/{bundleId}/sheets</c> (a bundle's sheets in viewing order),
/// <c>GET /api/sheets/{sheetId}/renditions/{kind}</c> (a sheet's page PDF, preview or thumbnail) and the
/// inspector's reads (UI-14): <c>GET /api/bundles/{bundleId}</c> (facts, files, text sources, access
/// counts), <c>GET /api/bundles/{bundleId}/metadata</c> and <c>GET /api/sheets/{sheetId}/text</c>.
/// A bundle or sheet the caller may not see answers 404, like one that does not exist. A rendition that
/// is not stored yet answers 503 with <c>Retry-After</c> while the processing worker renders it (RENDER-1).
/// </summary>
public static class BundleEndpoints
{
  /// <summary>The <c>Cache-Control</c> of renditions: they rarely change, but access can be revoked.</summary>
  public const string RenditionCacheControl = "private, max-age=300";

  /// <summary>The 404 detail when a bundle doesn't exist or the caller may not see it.</summary>
  public const string BundleNotFoundDetail = "The bundle was not found.";

  /// <summary>The 404 detail when a sheet doesn't exist or the caller may not see it.</summary>
  public const string SheetNotFoundDetail = "The sheet was not found.";

  /// <summary>The 404 detail when the caller may see the sheet but its rendition is not stored.</summary>
  public const string RenditionMissingDetail = "The rendition is not available.";

  /// <summary>The 503 detail when the rendition is not stored yet and has been queued for rendering (RENDER-1).</summary>
  public const string RenditionRenderingDetail = "The rendition is being rendered.";

  private const string NoAccessTokensDetail = DocumentEndpoints.NoAccessTokensDetail;

  private static readonly string UnknownKindDetail = "kind must be one of: " + string.Join(", ", RenditionKeys.KindNames) + ".";

  /// <summary>Maps the bundle and rendition endpoints.</summary>
  public static void MapBundleEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/bundles/{bundleId:guid}/sheets", GetSheetsAsync)
      .RequireAuthorization();

    app.MapGet("/api/sheets/{sheetId:guid}/renditions/{kind}", GetRenditionAsync)
      .RequireAuthorization();

    app.MapGet("/api/bundles/{bundleId:guid}", GetDetailsAsync)
      .RequireAuthorization();

    app.MapGet("/api/bundles/{bundleId:guid}/metadata", GetMetadataAsync)
      .RequireAuthorization();

    app.MapGet("/api/sheets/{sheetId:guid}/text", GetSheetTextAsync)
      .RequireAuthorization();
  }

  private static async Task<IResult> GetDetailsAsync(HttpContext context, ICurrentPrincipal caller, IBundleReader reader, ITagRepository tags, IAccessTagRepository accessTags, IDocumentTypeRepository documentTypes, IStatusRepository statuses, IPrincipalRepository principals, Guid bundleId)
  {
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    CancellationToken ct = context.RequestAborted;
    BundleDetails? details = await reader.GetDetailsAsync(Identity.FromGuid(bundleId), tokens, ct);
    if (details is null)
    {
      return Results.Problem(BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    BundleProperties? work = details.Properties;

    // The properties (POC-5): names resolved fresh, so the inspector sees renames and archiving at once.
    IReadOnlyList<Tag> bundleTags = await tags.GetManyAsync(details.TagIds ?? [], ct);
    IReadOnlyDictionary<Identity, AccessTagRule> rules = await accessTags.GetRulesAsync(bundleTags.Where(t => t.IsAccess).Select(t => t.Id).ToList(), ct);
    List<BundleTagResponse> tagResponses = bundleTags
      .OrderBy(t => t.NameKey, StringComparer.Ordinal)
      .Select(t => new BundleTagResponse(t.Id.Value, t.Name, TagRules.ColorName(t.Color), t.IsArchived, TagChangePolicy.Allows(t, rules.GetValueOrDefault(t.Id), TagChange.Remove, details.CallerLevel, tokens).Allowed, TagRules.KindName(t.Kind)))
      .ToList();
    BundleDocumentTypeResponse? type = await BundlePropertiesEndpoints.DocumentTypeAsync(details.DocumentTypeId, documentTypes, ct);
    string? changedBy = await BundlePropertiesEndpoints.ChangedByAsync(details.PropertiesChangedBy, caller.PrincipalId, principals, ct);
    IReadOnlyList<Principal> creator = await principals.GetByIdsAsync([details.CreatedBy], ct);
    context.Response.Headers.ETag = BundlePropertiesEndpoints.ETagOf(details.PropertiesVersion);
    return Results.Ok(ToResponse(details, caller.PrincipalId, caller.Permissions.Contains(Permissions.AccessManageAny)) with
    {
      Title = details.Title,
      DocumentType = type,
      Tags = tagResponses,
      PropertiesVersion = details.PropertiesVersion,
      PropertiesChangedAt = details.PropertiesChangedAt,
      PropertiesChangedBy = changedBy,
      CanEdit = AccessDecision.Allows(details.CallerLevel, AccessLevel.Write),
      CreatedById = details.CreatedBy.Value,
      CreatedByName = creator.Count == 0 ? null : creator[0].DisplayName,
      Status = work is null ? null : await BundleWorkResponses.StatusAsync(work, statuses, ct),
      AssignedTo = work is null ? null : await BundleWorkResponses.AssigneeAsync(work, caller.PrincipalId, AccessDecision.Allows(details.CallerLevel, AccessLevel.Write), principals, ct),
      DocumentDate = work?.DocumentDate,
      DueDate = work?.DueDate,
      ExpiresDate = work?.ExpiresDate,
    });
  }

  private static async Task<IResult> GetMetadataAsync(HttpContext context, ICurrentPrincipal caller, IBundleReader reader, Guid bundleId)
  {
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    IReadOnlyList<BundleFileMetadata>? files = await reader.GetMetadataAsync(Identity.FromGuid(bundleId), tokens, context.RequestAborted);
    if (files is null)
    {
      return Results.Problem(BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    List<FileMetadataResponse> body = files
      .Select(f => new FileMetadataResponse(f.SourceFileId.Value, f.FileName, f.Entries.Select(e => new MetadataEntryResponse(e.Key, e.Value)).ToList()))
      .ToList();
    return Results.Ok(new BundleMetadataResponse(bundleId, body));
  }

  private static async Task<IResult> GetSheetTextAsync(HttpContext context, ICurrentPrincipal caller, IBundleReader reader, Guid sheetId)
  {
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    SheetText? text = await reader.GetSheetTextAsync(Identity.FromGuid(sheetId), tokens, context.RequestAborted);
    return text is null
      ? Results.Problem(SheetNotFoundDetail, statusCode: StatusCodes.Status404NotFound)
      : Results.Ok(new SheetTextResponse(sheetId, text.Text, PageTextSources.For(text.Source), text.Barcodes.Select(SheetBarcodeResponse.From).ToList()));
  }

  private static BundleDetailsResponse ToResponse(BundleDetails details, Identity callerId, bool manageAny)
  {
    List<BundleFileResponse> files = details.Files
      .Select(f => new BundleFileResponse(f.SourceFileId.Value, f.FileName, f.ContentType, f.SizeBytes, f.PageCount))
      .ToList();
    return new BundleDetailsResponse(
      details.BundleId.Value,
      details.DocumentNumber,
      details.FileTitle,
      details.DisplayTitle,
      details.CreatedAt,
      PersonRelation.For(details.CreatedBy, callerId),
      details.PageCount,
      files,
      new PageTextCountsResponse(details.Text.TextLayer, details.Text.Ocr, details.Text.Pending),
      new AccessSummaryResponse(details.Access.People, details.Access.Groups, details.Access.Roles, details.Access.Other),
      details.CallerCanManage || manageAny);
  }

  private static async Task<IResult> GetSheetsAsync(HttpContext context, ICurrentPrincipal caller, IBundleReader reader, Guid bundleId)
  {
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    BundleSheetsResult result = await reader.GetSheetsAsync(Identity.FromGuid(bundleId), tokens, context.RequestAborted);
    return result switch
    {
      BundleSheetsResult.Found found => Results.Ok(ToResponse(found.Bundle)),
      _ => Results.Problem(BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound),
    };
  }

  private static async Task<IResult> GetRenditionAsync(HttpContext context, ICurrentPrincipal caller, IBundleReader reader, Guid sheetId, string kind)
  {
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    if (!RenditionKeys.TryParseKind(kind, out RenditionKind renditionKind))
    {
      return Results.Problem(UnknownKindDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    RenditionResult result = await reader.OpenRenditionAsync(Identity.FromGuid(sheetId), renditionKind, tokens, context.RequestAborted);
    switch (result)
    {
      case RenditionResult.Found found:
        StoredBlob blob = found.Blob;
        context.Response.Headers.CacheControl = RenditionCacheControl;
        if (blob.Length is long length)
        {
          context.Response.ContentLength = length;
        }

        // Results.Stream disposes the content, which releases the storage connection.
        return Results.Stream(blob.Content, blob.ContentType ?? "application/octet-stream");
      case RenditionResult.RenditionMissing:
        return Results.Problem(RenditionMissingDetail, statusCode: StatusCodes.Status404NotFound);
      case RenditionResult.Rendering:
        // RENDER-1: the processing worker renders it; the client asks again after Retry-After.
        context.Response.Headers.RetryAfter = ((int)RenditionResult.Rendering.RetryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Problem(RenditionRenderingDetail, statusCode: StatusCodes.Status503ServiceUnavailable);
      default:
        return Results.Problem(SheetNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }
  }

  private static BundleSheetsResponse ToResponse(BundleSheets bundle)
  {
    // The sheets come in position order; page numbers are dense, whatever gaps the positions have.
    List<BundleSheetResponse> sheets = bundle.SheetIds
      .Select((id, index) => new BundleSheetResponse(id.Value, index + 1))
      .ToList();
    return new BundleSheetsResponse(bundle.BundleId.Value, bundle.DocumentNumber, sheets);
  }
}