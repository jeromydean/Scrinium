using System.Runtime.InteropServices;

namespace Scrinium.Ingestion.Rendering;

/// <summary>An open PDFium document (<c>FPDF_DOCUMENT</c>), closed when it is disposed.</summary>
internal sealed class PdfiumDocumentHandle : SafeHandle
{
  /// <summary>Makes an empty handle, which the marshaller fills in.</summary>
  public PdfiumDocumentHandle()
    : base(0, ownsHandle: true)
  {
  }

  /// <inheritdoc />
  public override bool IsInvalid => handle == 0;

  /// <inheritdoc />
  protected override bool ReleaseHandle()
  {
    lock (PdfiumNative.Gate)
    {
      PdfiumNative.CloseDocument(handle);
    }

    return true;
  }
}