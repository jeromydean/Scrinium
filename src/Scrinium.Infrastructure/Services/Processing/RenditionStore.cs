using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>Stores rendered pages under their <see cref="RenditionKeys"/>, for the Split stage and for renditions rendered on request.</summary>
internal static class RenditionStore
{
  /// <summary>
  /// Stores each page's renditions of the given kinds; a kind the splitter did not render is skipped.
  /// A rendition already stored under the same key is overwritten, so a retry is harmless.
  /// </summary>
  public static async Task PutAsync(IStorageService storage, Identity sourceFileId, IEnumerable<PageRenditions> pages, IEnumerable<RenditionKind> kinds, CancellationToken ct)
  {
    List<RenditionKind> wanted = kinds.ToList();
    foreach (PageRenditions page in pages)
    {
      foreach (RenditionKind kind in wanted)
      {
        await PutAsync(storage, sourceFileId, page, kind, ct);
      }
    }
  }

  /// <summary>Stores one rendition of a page, unless the splitter did not render that kind.</summary>
  /// <returns><c>true</c> when it was stored.</returns>
  public static async Task<bool> PutAsync(IStorageService storage, Identity sourceFileId, PageRenditions page, RenditionKind kind, CancellationToken ct)
  {
    Func<CancellationToken, Task<Stream>>? open = page.OpenerFor(kind);
    if (open is null)
    {
      return false;
    }

    using (Stream stream = await open(ct))
    {
      await storage.PutBlobAsync(RenditionKeys.For(sourceFileId, page.SourceIndex, kind), stream, page.ContentTypeOf(kind), ct);
    }

    return true;
  }
}