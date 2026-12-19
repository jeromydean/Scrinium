using Microsoft.AspNetCore.Mvc;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

public static class DocumentEndpoints
{
  // Allow for multipart framing overhead on top of the file size limit.
  private const long MaxRequestBodyBytes = UploadValidator.MaxFileSizeBytes + (1024 * 1024);

  public static void MapDocumentEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/documents");

    group.MapPost("/upload", UploadAsync)
      .RequireAuthorization()
      .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes));
  }

  private static async Task<IResult> UploadAsync(HttpContext context, IDocumentIngestionService ingestionService)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
    string? subject = AccessTokens.FindSubject(context.User);
    if (tokens.Count == 0 || subject is null)
    {
      // Every new sheet records who uploaded it, so a token without a subject cannot upload.
      return Results.Problem("An authenticated user with at least one access token is required.", statusCode: StatusCodes.Status403Forbidden);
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
      string? error = UploadValidator.Validate(file.Length, file.ContentType, header.AsSpan(0, read));
      if (error is not null)
      {
        return Results.BadRequest(error);
      }

      stream.Position = 0;

      try
      {
        Identity resultBundleId = await ingestionService.IngestDocumentAsync(stream, file.FileName, file.ContentType, bundleId, tokens, subject, context.RequestAborted);
        return Results.Ok(new { BundleId = resultBundleId });
      }
      catch (KeyNotFoundException)
      {
        return Results.NotFound($"Bundle {bundleId} does not exist.");
      }
      catch (UnauthorizedAccessException)
      {
        return Results.Problem("No access to the requested bundle.", statusCode: StatusCodes.Status403Forbidden);
      }
      catch (ArgumentException ex) when (ex.ParamName == "bundleId")
      {
        // The id names a child sheet; only a bundle's root sheet can be appended to.
        return Results.BadRequest(ex.Message);
      }
    }
  }
}