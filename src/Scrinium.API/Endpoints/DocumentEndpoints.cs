using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;
using System.Linq;

namespace Scrinium.API.Endpoints;

public static class DocumentEndpoints
{
  public static void MapDocumentEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/documents");

    group.MapPost("/upload", async (HttpContext context, IDocumentIngestionService ingestionService) =>
    {
      IFormCollection formCollection = await context.Request.ReadFormAsync();
      IFormFile? file = formCollection.Files.GetFile("file");

      if (file == null || file.Length == 0)
      {
        return Results.BadRequest("No file uploaded or file is empty.");
      }

      // Validate file size (50MB as per INGESTION.md)
      const long maxFileSize = 50 * 1024 * 1024;
      if (file.Length > maxFileSize)
      {
        return Results.BadRequest("File size exceeds the limit of 50MB.");
      }

      // Check MIME type (simplified for now)
      string[] allowedTypes = ["application/pdf", "image/jpeg", "image/png", "image/tiff"];
      if (!allowedTypes.Contains(file.ContentType.ToLowerInvariant()))
      {
        return Results.BadRequest($"Invalid file type: {file.ContentType}. Allowed types are: {string.Join(", ", allowedTypes)}");
      }

      string bundleIdStr = formCollection["bundleId"].ToString();
      Identity bundleId;
      if (string.IsNullOrWhiteSpace(bundleIdStr))
      {
        // If no bundleId is provided, we create a new one for the document.
        // However, our service expects a bundleId to work with. 
        // We'll generate a new identity here.
        bundleId = Identity.New();
      }
      else
      {
        if (!Guid.TryParse(bundleIdStr, out Guid guid))
        {
          return Results.BadRequest("Invalid BundleId format.");
        }
        bundleId = new Identity(guid);
      }

      using (Stream stream = file.OpenReadStream())
      {
        var tokens = context.User.Claims.Select(c => c.Value).ToList();
        await ingestionService.IngestDocumentAsync(stream, file.FileName, bundleId, tokens);
      }

      return Results.Ok(new { BundleId = bundleId });
    });
  }
}
