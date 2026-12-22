using System.Globalization;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// OCR for pipeline tests: each page reads as words whose text is <see cref="TextOf"/> of the page bytes it was given (the fake
/// splitter's page PDF is <c>[2, index]</c>). It records the bytes of every call, and can advance a fake clock
/// per page, so tests can make a long scan cross batch boundaries.
/// </summary>
public sealed class FakePageOcr : IPageOcr
{
  /// <summary>The bytes of each page it was given, in order, including calls that threw.</summary>
  public List<byte[]> Calls { get; } = new();

  /// <summary>Called with the call's 0-based number after it is recorded and before it answers; may throw or advance time.</summary>
  public Action<int>? BeforeEach { get; set; }

  /// <summary>The text read from a page with these bytes.</summary>
  public static string TextOf(byte[] page) =>
    "Recognized words on page " + string.Join('-', page.Select(b => b.ToString(CultureInfo.InvariantCulture)));

  /// <summary>The text read from the fake splitter's page PDF of the page at <paramref name="sourceIndex"/>.</summary>
  public static string TextOfPage(int sourceIndex) => TextOf([2, (byte)sourceIndex]);

  /// <inheritdoc />
  public Task<OcrPage?> RecognizeAsync(Stream page, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(page);
    byte[] content;
    using (MemoryStream copy = new())
    {
      page.CopyTo(copy);
      content = copy.ToArray();
    }

    Calls.Add(content);
    BeforeEach?.Invoke(Calls.Count - 1);
    return Task.FromResult<OcrPage?>(OcrPages.Of(TextOf(content)));
  }
}