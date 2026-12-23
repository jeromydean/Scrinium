using Microsoft.AspNetCore.Mvc;
using Scrinium.API.Authentication;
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

  /// <summary>The 403 detail for a caller with no tokens (a service, which never appears on an ACL).</summary>
  public const string NoAccessTokensDetail = "A signed-in person is required: services can't read documents.";

  /// <summary>The 409 detail when a service uploads but neither it nor the system has a default group.</summary>
  public const string NoServiceDefaultDetail = "No default access is configured for this service.";

  /// <summary>The 403 detail when an Import service sends a document type or tags (IMPORT-1 adds per-service allowlists).</summary>
  public const string ServicePropertiesDetail = "Import services can't set a document type or tags at upload.";

  /// <summary>The 400 detail for a document type or tag field that isn't an id.</summary>
  public const string BadPropertyIdDetail = "documentTypeId and each tag must be an id.";

  /// <summary>The upload form's field for the new document's type (POC-5).</summary>
  public const string DocumentTypeIdField = "documentTypeId";

  /// <summary>The upload form's repeated field for the new document's tags (POC-5).</summary>
  public const string TagField = "tag";

  /// <summary>Maps the upload and upload status endpoints.</summary>
  public static void MapDocumentEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/documents");

    group.MapPost("/upload", UploadAsync)
      .RequirePermission(Permissions.DocumentsUpload, Permissions.UploadsService)
      .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes));

    group.MapGet("/uploads/{jobId:guid}", GetUploadStatusAsync)
      .RequireAuthorization()
      .WithName(UploadStatusRouteName);
  }

  private static async Task<IResult> GetUploadStatusAsync(HttpContext context, ICurrentPrincipal caller, IIngestionJobRepository jobs, IBundleRepository bundles, Guid jobId)
  {
    IngestionJob? job = await jobs.GetByIdAsync(Identity.FromGuid(jobId), context.RequestAborted);
    Bundle? bundle = job is null ? null : await bundles.GetByIdAsync(job.BundleId, context.RequestAborted);
    UploadStatus? status = job is null ? null : UploadStatus.From(job, bundle, caller.Tokens, caller.PrincipalId);
    return status is null
      ? Results.Problem(UploadNotFoundDetail, statusCode: StatusCodes.Status404NotFound)
      : Results.Ok(UploadStatusResponse.From(status));
  }

  private static async Task<IResult> UploadAsync(HttpContext context, ICurrentPrincipal caller, AccessDirectory access, IDocumentIngestionService ingestionService)
  {
    Uploader uploader;
    if (caller.Kind == PrincipalKind.Service)
    {
      // The Import service gets no ACL entry for itself: its default group (or the system's) reads what it uploads.
      Identity? group = access.DefaultGroupFor(caller.PrincipalId);
      if (group is null)
      {
        return Results.Problem(NoServiceDefaultDetail, statusCode: StatusCodes.Status409Conflict);
      }

      uploader = new Uploader(caller.PrincipalId, [], UploadDefaults.ForService(group));
    }
    else
    {
      uploader = new Uploader(caller.PrincipalId, caller.Tokens, UploadDefaults.For(caller.PrincipalId, access.DefaultGroupId));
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

    UploadProperties? properties = ReadProperties(formCollection);
    if (properties is null)
    {
      return Results.Problem(BadPropertyIdDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    if (!properties.IsEmpty && caller.Kind == PrincipalKind.Service)
    {
      return Results.Problem(ServicePropertiesDetail, statusCode: StatusCodes.Status403Forbidden);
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
        IngestionAccepted accepted = await ingestionService.IngestDocumentAsync(stream, file.FileName, file.ContentType, bundleId, uploader, properties, context.RequestAborted);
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
      catch (UploadPropertiesRejectedException ex)
      {
        return Results.Problem(ex.Message, statusCode: ex.Forbidden ? StatusCodes.Status403Forbidden : StatusCodes.Status400BadRequest);
      }
    }
  }

  // The new document's type and tags; null when a value isn't an id. Blank fields are ignored.
  private static UploadProperties? ReadProperties(IFormCollection form)
  {
    Identity? typeId = null;
    string typeText = form[DocumentTypeIdField].ToString();
    if (!string.IsNullOrWhiteSpace(typeText))
    {
      if (!Guid.TryParse(typeText, out Guid parsedType))
      {
        return null;
      }

      typeId = Identity.FromGuid(parsedType);
    }

    List<Identity> tagIds = [];
    foreach (string? value in form[TagField])
    {
      if (string.IsNullOrWhiteSpace(value))
      {
        continue;
      }

      if (!Guid.TryParse(value, out Guid parsedTag))
      {
        return null;
      }

      tagIds.Add(Identity.FromGuid(parsedTag));
    }

    return new UploadProperties(typeId, tagIds);
  }
}