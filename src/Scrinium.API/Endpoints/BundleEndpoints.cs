using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/bundles/{bundleId}/sheets</c> (a bundle's sheets in viewing order) and
/// <c>GET /api/sheets/{sheetId}/renditions/{kind}</c> (a sheet's page PDF, preview or thumbnail).
/// A bundle or sheet the caller may not see answers 404, like one that does not exist.
/// </summary>
public static class BundleEndpoints
{
  /// <summary>The <c>Cache-Control</c> of renditions: they rarely change, but access can be revoked.</summary>
  public const string RenditionCacheControl = "private, max-age=300";

  /// <summary>The 404 detail when a bundle doesn't exist or the caller may not see it.</summary>
  public const string BundleNotFoundDetail = "The bundle was not found.";

  /// <summary>The 404 detail when the id names a sheet inside a bundle the caller may see.</summary>
  public const string NotABundleDetail = "The id names a sheet inside a bundle, not a bundle. Use the bundle's (root sheet's) id.";

  /// <summary>The 404 detail when a sheet doesn't exist or the caller may not see it.</summary>
  public const string SheetNotFoundDetail = "The sheet was not found.";

  /// <summary>The 404 detail when the caller may see the sheet but its rendition is not stored.</summary>
  public const string RenditionMissingDetail = "The rendition is not available.";

  private const string NoAccessTokensDetail = "An authenticated user with at least one access token is required.";

  private static readonly string UnknownKindDetail = "kind must be one of: " + string.Join(", ", RenditionKeys.KindNames) + ".";

  /// <summary>Maps the bundle and rendition endpoints.</summary>
  public static void MapBundleEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/bundles/{bundleId:guid}/sheets", GetSheetsAsync)
      .RequireAuthorization();

    app.MapGet("/api/sheets/{sheetId:guid}/renditions/{kind}", GetRenditionAsync)
      .RequireAuthorization();
  }

  private static async Task<IResult> GetSheetsAsync(HttpContext context, IBundleReader reader, Guid bundleId)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
    if (tokens.Count == 0)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    BundleSheetsResult result = await reader.GetSheetsAsync(Identity.FromGuid(bundleId), tokens, context.RequestAborted);
    return result switch
    {
      BundleSheetsResult.Found found => Results.Ok(ToResponse(found.Bundle)),
      BundleSheetsResult.NotABundle => Results.Problem(NotABundleDetail, statusCode: StatusCodes.Status404NotFound),
      _ => Results.Problem(BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound),
    };
  }

  private static async Task<IResult> GetRenditionAsync(HttpContext context, IBundleReader reader, Guid sheetId, string kind)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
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
      default:
        return Results.Problem(SheetNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }
  }

  private static BundleSheetsResponse ToResponse(BundleSheets bundle)
  {
    List<BundleSheetResponse> sheets = bundle.Sheets
      .Select(s => new BundleSheetResponse(s.Id.Value, s.SequenceNumber))
      .ToList();
    return new BundleSheetsResponse(bundle.BundleId.Value, bundle.DocumentNumber, sheets);
  }
}