namespace Scrinium.Core.Models;

/// <summary>
/// The kinds of barcode Scrinium reads (ING-8). Stored as its name. Which kinds are read is a setting; see
/// <see cref="Ingestion.BarcodeTypes.Default"/>.
/// </summary>
public enum BarcodeType
{
  /// <summary>Code 128, including GS1-128.</summary>
  Code128,

  /// <summary>Code 39.</summary>
  Code39,

  /// <summary>Code 93.</summary>
  Code93,

  /// <summary>Codabar. The value includes its start and stop letters.</summary>
  Codabar,

  /// <summary>EAN-13: 13 digits.</summary>
  Ean13,

  /// <summary>EAN-8: 8 digits.</summary>
  Ean8,

  /// <summary>UPC-A: the 12 digits printed below the code.</summary>
  UpcA,

  /// <summary>UPC-E: the 8 digits printed below the code.</summary>
  UpcE,

  /// <summary>GS1 DataBar in all its forms.</summary>
  DataBar,

  /// <summary>ITF-14, the carton code: 14 digits with a valid check digit.</summary>
  Itf14,

  /// <summary>Interleaved 2 of 5 of any length. Off by default: part of a code can read as a whole, shorter one.</summary>
  Itf,

  /// <summary>QR code.</summary>
  Qr,

  /// <summary>Micro QR code.</summary>
  MicroQr,

  /// <summary>Rectangular Micro QR code (rMQR).</summary>
  RectangularMicroQr,

  /// <summary>Data Matrix.</summary>
  DataMatrix,

  /// <summary>PDF417.</summary>
  Pdf417,

  /// <summary>MicroPDF417.</summary>
  MicroPdf417,

  /// <summary>Aztec.</summary>
  Aztec,

  /// <summary>MaxiCode. Off by default: not tested on real codes.</summary>
  MaxiCode,
}