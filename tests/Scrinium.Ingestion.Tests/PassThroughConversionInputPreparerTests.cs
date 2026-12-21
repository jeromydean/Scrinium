using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Conversion;

namespace Scrinium.Ingestion.Tests;

public sealed class PassThroughConversionInputPreparerTests
{
  [Fact]
  public void Prepare_AnyOriginal_ReturnsTheSameBytes()
  {
    byte[] original = [1, 2, 3];

    ReadOnlyMemory<byte> prepared = new PassThroughConversionInputPreparer().Prepare(original, ContentTypes.Docx);

    Assert.Equal(original, prepared.ToArray());
  }

  [Fact]
  public void Prepare_NullContentType_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => new PassThroughConversionInputPreparer().Prepare(Array.Empty<byte>(), null!));
  }
}