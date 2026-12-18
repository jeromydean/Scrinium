using System.Text;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests;

public class Crc32Tests
{
  [Theory]
  [InlineData("IEND", 0xAE426082u)]
  [InlineData("123456789", 0xCBF43926u)]
  [InlineData("", 0u)]
  public void Compute_KnownInput_ReturnsTheKnownCrc(string input, uint expected)
  {
    Assert.Equal(expected, Crc32.Compute(Encoding.ASCII.GetBytes(input)));
  }
}