using System.Globalization;
using Scrinium.Core.Interfaces;

namespace Scrinium.Containers.Tests;

/// <summary>
/// A page-text extractor for the PostgreSQL pipeline tests, matching <see cref="TwoPageSplitter"/>: every file has
/// <see cref="TwoPageSplitter.PageCount"/> pages with <see cref="TextOf"/>. <c>TikaExtractionTests</c> runs the real one.
/// </summary>
internal sealed class TwoPageTextExtractor : IPageTextExtractor
{
  /// <summary>The text of every file's page.</summary>
  public static string TextOf(int sourceIndex) => "Synthetic page " + (sourceIndex + 1).ToString(CultureInfo.InvariantCulture);

  public Task<IReadOnlyList<string>?> ExtractPageTextsAsync(Stream pdf, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(pdf);
    IReadOnlyList<string> texts = Enumerable.Range(0, TwoPageSplitter.PageCount).Select(TextOf).ToList();
    return Task.FromResult<IReadOnlyList<string>?>(texts);
  }
}