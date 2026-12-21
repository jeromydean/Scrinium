using BitMiracle.LibTiff.Classic;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Keeps LibTiff from writing its warnings and errors to the console. A failure still shows as a
/// failed call (<c>null</c> or <c>false</c>), which <see cref="TiffPageRenderer"/> turns into a rejection.
/// </summary>
public sealed class QuietTiffErrorHandler : TiffErrorHandler
{
  /// <summary>The handler <see cref="TiffPageRenderer"/> installs.</summary>
  public static QuietTiffErrorHandler Instance { get; } = new();

  /// <inheritdoc />
  public override void ErrorHandler(Tiff tif, string method, string format, params object[] args)
  {
  }

  /// <inheritdoc />
  public override void ErrorHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args)
  {
  }

  /// <inheritdoc />
  public override void WarningHandler(Tiff tif, string method, string format, params object[] args)
  {
  }

  /// <inheritdoc />
  public override void WarningHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args)
  {
  }
}