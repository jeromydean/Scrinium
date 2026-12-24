using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

/// <summary>A straightener for pipeline tests: it records the pages it was given and returns <see cref="Copy"/> for each.</summary>
public sealed class FakePageStraightener : IPageStraightener
{
  /// <summary>The bytes of each page it was given, in order.</summary>
  public List<byte[]> Calls { get; } = new();

  /// <summary>What it returns: by default <c>null</c>, as for a page without text lines.</summary>
  public StraightenedPage? Copy { get; set; }

  /// <inheritdoc />
  public async Task<StraightenedPage?> StraightenAsync(Stream page, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(page);
    using (MemoryStream copy = new())
    {
      await page.CopyToAsync(copy, ct);
      Calls.Add(copy.ToArray());
    }

    return Copy;
  }
}