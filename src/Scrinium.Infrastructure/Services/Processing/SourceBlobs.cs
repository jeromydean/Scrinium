using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>Reads a source file's stored original for a stage.</summary>
internal static class SourceBlobs
{
  /// <summary>
  /// Copies the file's blob into memory (at most the 50 MB upload limit), so the stage can read it
  /// several times without holding the storage connection.
  /// </summary>
  /// <exception cref="IngestionRejectedException">The blob is missing.</exception>
  public static async Task<MemoryStream> ReadAsync(IStorageService storage, SourceFile file, CancellationToken ct)
  {
    StoredBlob blob = await storage.OpenBlobAsync(file.BlobKey, ct)
      ?? throw new IngestionRejectedException("The uploaded file is missing from storage.");

    MemoryStream copy = new();
    try
    {
      using (Stream content = blob.Content)
      {
        await content.CopyToAsync(copy, ct);
      }

      copy.Position = 0;
      return copy;
    }
    catch
    {
      await copy.DisposeAsync();
      throw;
    }
  }
}