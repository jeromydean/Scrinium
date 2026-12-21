using Microsoft.AspNetCore.Mvc;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>POST /api/documents/upload</c>, which accepts a file and answers <c>202 Accepted</c> before it
/// is processed, and <c>GET /api/documents/uploads/{jobId}</c>, which tells how processing is going.
/// </summary>
public static class DocumentEndpoints
{
  /// <summary>The route name of the upload status endpoint, used for the upload's <c>Location</c> header.</summary>
  public const string UploadStatusRouteName = "GetUploadStatus";

  /// <summary>The 404 detail when an upload doesn't exist or the caller may not see it.</summary>
  public const string UploadNotFoundDetail = "The upload was not found.";

  // Allow for multipart framing overhead on top of the file size limit.
  private const long MaxRequestBodyBytes = UploadValidator.MaxFileSizeBytes + (1024 * 1024);

  private const string NoAccessTokensDetail = "An authenticated user with at least one access token is required.";

  /// <summary>Maps the upload and upload status endpoints.</summary>
  public static void MapDocumentEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/documents");

    group.MapPost("/upload", UploadAsync)
      .RequireAuthorization()
      .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes));

    group.MapGet("/uploads/{jobId:guid}", GetUploadStatusAsync)
      .RequireAuthorization()
      .WithName(UploadStatusRouteName);
  }

  private static async Task<IResult> GetUploadStatusAsync(HttpContext context, IIngestionJobRepository jobs, IBundleRepository bundles, Guid jobId)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
    if (tokens.Count == 0)
    {
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    IngestionJob? job = await jobs.GetByIdAsync(Identity.FromGuid(jobId), context.RequestAborted);
    Bundle? bundle = job is null ? null : await bundles.GetByIdAsync(job.BundleId, context.RequestAborted);
    UploadStatus? status = job is null ? null : UploadStatus.From(job, bundle, tokens, AccessTokens.FindSubject(context.User));
    return status is null
      ? Results.Problem(UploadNotFoundDetail, statusCode: StatusCodes.Status404NotFound)
      : Results.Ok(UploadStatusResponse.From(status));
  }

  private static async Task<IResult> UploadAsync(HttpContext context, IDocumentIngestionService ingestionService)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
    string? subject = AccessTokens.FindSubject(context.User);
    if (tokens.Count == 0 || subject is null)
    {
      // Every new sheet records who uploaded it, so a token without a subject cannot upload.
      return Results.Problem(NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    if (!context.Request.HasFormContentType)
    {
      return Results.BadRequest("Expected a multipart/form-data request.");
    }

    IFormCollection formCollection = await context.Request.ReadFormAsync(context.RequestAborted);
    IFormFile? file = formCollection.Files.GetFile("file");
    if (file == null)
    {
      return Results.BadRequest("No file uploaded or file is empty.");
    }

    Identity? bundleId = null;
    string bundleIdText = formCollection["bundleId"].ToString();
    if (!string.IsNullOrWhiteSpace(bundleIdText))
    {
      if (!Identity.TryParse(bundleIdText, null, out Identity parsed))
      {
        return Results.BadRequest("Invalid BundleId format.");
      }

      bundleId = parsed;
    }

    using (Stream stream = file.OpenReadStream())
    {
      byte[] header = new byte[FileSignature.HeaderLength];
      int read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, context.RequestAborted);
      string? error = UploadValidator.Validate(file.Length, file.ContentType, file.FileName, header.AsSpan(0, read));
      if (error is not null)
      {
        return Results.BadRequest(error);
      }

      stream.Position = 0;

      try
      {
        IngestionAccepted accepted = await ingestionService.IngestDocumentAsync(stream, file.FileName, file.ContentType, bundleId, tokens, subject, context.RequestAborted);
        return Results.AcceptedAtRoute(
          UploadStatusRouteName,
          new { jobId = accepted.JobId.Value },
          new UploadAcceptedResponse(accepted.JobId.Value, accepted.BundleId.Value, accepted.DocumentNumber));
      }
      catch (KeyNotFoundException)
      {
        return Results.NotFound($"Bundle {bundleId} does not exist.");
      }
      catch (UnauthorizedAccessException)
      {
        return Results.Problem("No access to the requested bundle.", statusCode: StatusCodes.Status403Forbidden);
      }
    }
  }
}