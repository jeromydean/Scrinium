using Scrinium.SearchBenchmark.Data;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class StableHashTests
{
  [Fact]
  public void Uuid7_SetsVersionAndVariantAndKeepsTheTime()
  {
    long ms = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    Guid id = StableHash.Uuid7(7, StableHash.Purpose.Bundle, 3, 0, ms);
    string text = id.ToString("N");

    Assert.Equal('7', text[12]);
    Assert.Contains(text[16], "89ab");
    Assert.Equal(ms, Convert.ToInt64(text[..12], 16));
  }

  [Fact]
  public void Of_DiffersByPurposeAndIndex()
  {
    Assert.NotEqual(StableHash.Of(7, StableHash.Purpose.Bundle, 1), StableHash.Of(7, StableHash.Purpose.Sheet, 1));
    Assert.NotEqual(StableHash.Of(7, StableHash.Purpose.Bundle, 1), StableHash.Of(7, StableHash.Purpose.Bundle, 2));
    Assert.Equal(StableHash.Of(7, StableHash.Purpose.Bundle, 1), StableHash.Of(7, StableHash.Purpose.Bundle, 1));
  }
}