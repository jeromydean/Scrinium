using System.Globalization;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// OCR for pipeline tests: each page reads as words whose text is <see cref="TextOf"/> of the page bytes it was given (the fake
/// splitter's page PDF is <c>[2, index]</c>). It records the bytes of every call, and can advance a fake clock
/// per page, so tests can make a long scan cross batch boundaries. With <see cref="Held"/> it holds every page until the
/// test releases it. Safe for concurrent use.
/// </summary>
public sealed class FakePageOcr : IPageOcr
{
  private readonly Lock _gate = new();

  /// <summary>The bytes of each page it was given, in order, including calls that threw.</summary>
  public List<byte[]> Calls { get; } = new();

  /// <summary>Called with the call's 0-based number after it is recorded and before it answers; may throw or advance time.</summary>
  public Action<int>? BeforeEach { get; set; }

  /// <summary>When set, each page waits here under its index (the second byte of the fake page PDF) before it is read.</summary>
  public HeldCalls<int>? Held { get; set; }

  /// <summary>The text read from a page with these bytes.</summary>
  public static string TextOf(byte[] page) =>
    "Recognized words on page " + string.Join('-', page.Select(b => b.ToString(CultureInfo.InvariantCulture)));

  /// <summary>The text read from the fake splitter's page PDF of the page at <paramref name="sourceIndex"/>.</summary>
  public static string TextOfPage(int sourceIndex) => TextOf([2, (byte)sourceIndex]);

  /// <inheritdoc />
  public async Task<OcrPage?> RecognizeAsync(Stream page, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(page);
    byte[] content;
    using (MemoryStream copy = new())
    {
      page.CopyTo(copy);
      content = copy.ToArray();
    }

    int call;
    lock (_gate)
    {
      Calls.Add(content);
      call = Calls.Count - 1;
    }

    BeforeEach?.Invoke(call);
    if (Held is not null)
    {
      await Held.EnterAsync(content[1], ct);
    }

    return OcrPages.Of(TextOf(content));
  }
}