using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// Finds the file an upload's pages come from: for an original that needs conversion
/// (<see cref="ContentTypes.NeedsConversion"/>), its PDF conversion; otherwise the original itself.
/// </summary>
internal static class PagesFile
{
  /// <summary>Returns the file the pages come from, or <c>null</c> when the original needs a conversion it does not have.</summary>
  public static async Task<SourceFile?> FindAsync(ISourceFileRepository sourceFiles, SourceFile original, CancellationToken ct) =>
    ContentTypes.NeedsConversion(original.ContentType)
      ? await sourceFiles.FindConversionAsync(original.Id, ct)
      : original;

  /// <summary>Returns the file the pages come from.</summary>
  /// <exception cref="InvalidOperationException">The original needs a conversion it does not have: the Convert stage did not run (a bug).</exception>
  public static async Task<SourceFile> GetAsync(ISourceFileRepository sourceFiles, SourceFile original, CancellationToken ct) =>
    await FindAsync(sourceFiles, original, ct)
      ?? throw new InvalidOperationException($"Source file {original.Id} ({original.ContentType}) has no conversion.");
}