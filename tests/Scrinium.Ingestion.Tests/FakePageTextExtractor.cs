using System.Globalization;
using System.Text;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// A page-text extractor for pipeline tests: every PDF has <see cref="PageCount"/> pages (by default as many as
/// <see cref="FakeDocumentSplitter"/> renders), each with <see cref="TextOf"/>. It records the bytes it was given.
/// </summary>
public sealed class FakePageTextExtractor : IPageTextExtractor
{
  /// <summary>How many page texts every call returns.</summary>
  public int PageCount { get; set; } = FakeDocumentSplitter.PageCount;

  /// <summary>The bytes of each file it was given, in order.</summary>
  public List<byte[]> Calls { get; } = new();

  /// <summary>The text of a page of a file with the given content.</summary>
  public static string TextOf(int sourceIndex, byte[] content) =>
    "Text of page " + (sourceIndex + 1).ToString(CultureInfo.InvariantCulture) + " of " + Encoding.UTF8.GetString(content);

  /// <inheritdoc />
  public Task<IReadOnlyList<string>?> ExtractPageTextsAsync(Stream pdf, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(pdf);
    byte[] content;
    using (MemoryStream copy = new())
    {
      pdf.CopyTo(copy);
      content = copy.ToArray();
    }

    Calls.Add(content);
    IReadOnlyList<string> texts = Enumerable.Range(0, PageCount).Select(index => TextOf(index, content)).ToList();
    return Task.FromResult<IReadOnlyList<string>?>(texts);
  }
}