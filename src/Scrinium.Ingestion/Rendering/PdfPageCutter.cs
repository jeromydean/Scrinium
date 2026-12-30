using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Cuts single pages out of a PDF with PDFium (ING-13): the page is imported into a new document, so it stays vector
/// and keeps its text, links and form fields. The source document is opened once for all its pages.
/// </summary>
/// <remarks>PDFium parses an untrusted file here, so uploads are cut only in the <c>render</c> child process.</remarks>
public sealed unsafe class PdfPageCutter : IDisposable
{
  // PDFium reads the bytes as long as the document is open, so they must not move.
  private readonly PdfiumDocumentHandle _document;
  private GCHandle _pinnedPdf;

  /// <summary>Opens a PDF.</summary>
  /// <param name="pdf">The PDF file's bytes; must not change until the cutter is disposed.</param>
  /// <exception cref="ArgumentNullException"><paramref name="pdf"/> is null.</exception>
  /// <exception cref="InvalidDataException">PDFium can't open the PDF.</exception>
  public PdfPageCutter(byte[] pdf)
  {
    ArgumentNullException.ThrowIfNull(pdf);

    _pinnedPdf = GCHandle.Alloc(pdf, GCHandleType.Pinned);
    try
    {
      lock (PdfiumNative.Gate)
      {
        _document = PdfiumNative.LoadMemDocument((byte*)_pinnedPdf.AddrOfPinnedObject(), (nuint)pdf.Length, password: null);
        if (_document.IsInvalid)
        {
          nuint code = PdfiumNative.GetLastError().Value;
          throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"PDFium can't open the PDF (error {code})."));
        }
      }
    }
    catch
    {
      _pinnedPdf.Free();
      throw;
    }
  }

  /// <summary>Writes one page to <paramref name="output"/> as a PDF of its own.</summary>
  /// <param name="pageIndex">The 0-based page.</param>
  /// <param name="output">Where the PDF goes; stays open. An exception it throws stops the cut and is thrown on.</param>
  /// <exception cref="ArgumentNullException"><paramref name="output"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> is negative.</exception>
  /// <exception cref="InvalidDataException">PDFium can't cut the page, or the document has no such page.</exception>
  /// <exception cref="ObjectDisposedException">The cutter was disposed.</exception>
  public void CutPage(int pageIndex, Stream output)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
    ArgumentNullException.ThrowIfNull(output);
    ObjectDisposedException.ThrowIf(_document.IsClosed, this);

    lock (PdfiumNative.Gate)
    {
      using (PdfiumDocumentHandle page = PdfiumNative.CreateNewDocument())
      {
        if (page.IsInvalid || PdfiumNative.ImportPagesByIndex(page, _document, &pageIndex, new CULong(1), insertAt: 0) == 0)
        {
          throw CannotCut(pageIndex);
        }

        Save(page, pageIndex, output);
      }
    }
  }

  /// <inheritdoc />
  public void Dispose()
  {
    // The document first: closing it may still read the bytes.
    _document.Dispose();
    if (_pinnedPdf.IsAllocated)
    {
      _pinnedPdf.Free();
    }
  }

  private static void Save(PdfiumDocumentHandle page, int pageIndex, Stream output)
  {
    BlockWriter blocks = new(output);
    GCHandle state = GCHandle.Alloc(blocks);
    try
    {
      PdfiumNative.FileWrite writer = new() { Version = 1, WriteBlock = &WriteBlock, State = GCHandle.ToIntPtr(state) };
      bool saved = PdfiumNative.SaveAsCopy(page, &writer, new CULong(PdfiumNative.SaveNotIncremental)) != 0;
      blocks.Failure?.Throw();
      if (!saved)
      {
        throw CannotCut(pageIndex);
      }
    }
    finally
    {
      state.Free();
    }
  }

  // Called by PDFium. An exception must not cross native code, so it is kept and thrown after PDFium returns.
  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static int WriteBlock(PdfiumNative.FileWrite* writer, byte* data, CULong size)
  {
    BlockWriter? blocks = null;
    try
    {
      blocks = (BlockWriter?)GCHandle.FromIntPtr(writer->State).Target;
      if (blocks is null || blocks.Failure is not null)
      {
        return 0;
      }

      blocks.Output.Write(new ReadOnlySpan<byte>(data, checked((int)size.Value)));
      return 1;
    }
    catch (Exception ex)
    {
      blocks?.Failure = ExceptionDispatchInfo.Capture(ex);
      return 0;
    }
  }

  private static InvalidDataException CannotCut(int pageIndex) =>
    new(string.Create(CultureInfo.InvariantCulture, $"PDFium can't cut out page {pageIndex}."));

  private sealed class BlockWriter(Stream output)
  {
    public Stream Output { get; } = output;

    public ExceptionDispatchInfo? Failure { get; set; }
  }
}