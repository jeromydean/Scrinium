using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Conversion;

/// <summary>
/// Sends every original to the converter unchanged and checks nothing. Registered until the Office
/// file inspector replaces it (CONV-1c); until then the API accepts no format that is converted.
/// </summary>
public sealed class PassThroughConversionInputPreparer : IConversionInputPreparer
{
  /// <inheritdoc />
  public ReadOnlyMemory<byte> Prepare(ReadOnlyMemory<byte> original, string contentType)
  {
    ArgumentNullException.ThrowIfNull(contentType);
    return original;
  }
}