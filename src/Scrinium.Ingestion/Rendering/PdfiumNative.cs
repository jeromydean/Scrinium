using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// The few PDFium functions that cut a page out of a document (<see cref="PdfPageCutter"/>), which PDFtoImage has no
/// function for. They call the native library that PDFtoImage ships and also uses (the <c>bblanchon.PDFium.*</c>
/// packages). C's <c>unsigned long</c> is 32 bits on Windows and 64 on Linux and macOS, hence <see cref="CULong"/>.
/// </summary>
internal static unsafe partial class PdfiumNative
{
  /// <summary><c>FPDF_NO_INCREMENTAL</c>: write the whole file.</summary>
  public const uint SaveNotIncremental = 2;

  private const string Library = "pdfium";

  static PdfiumNative()
  {
    lock (Gate)
    {
      // Does nothing when PDFtoImage has initialized the library already. It is never destroyed: PDFtoImage uses it too.
      InitLibrary();
    }
  }

  /// <summary>
  /// Held around every use of PDFium in this process, the ones through PDFtoImage included: PDFium is not thread-safe,
  /// and PDFtoImage's own lock doesn't cover the calls made here. The <c>render</c> command uses one thread and never
  /// waits for it.
  /// </summary>
  public static Lock Gate { get; } = new();

  [LibraryImport(Library, EntryPoint = "FPDF_LoadMemDocument64", StringMarshalling = StringMarshalling.Utf8)]
  public static partial PdfiumDocumentHandle LoadMemDocument(byte* data, nuint size, string? password);

  [LibraryImport(Library, EntryPoint = "FPDF_CreateNewDocument")]
  public static partial PdfiumDocumentHandle CreateNewDocument();

  [LibraryImport(Library, EntryPoint = "FPDF_CloseDocument")]
  public static partial void CloseDocument(nint document);

  [LibraryImport(Library, EntryPoint = "FPDF_ImportPagesByIndex")]
  public static partial int ImportPagesByIndex(PdfiumDocumentHandle destination, PdfiumDocumentHandle source, int* pageIndexes, CULong length, int insertAt);

  [LibraryImport(Library, EntryPoint = "FPDF_SaveAsCopy")]
  public static partial int SaveAsCopy(PdfiumDocumentHandle document, FileWrite* writer, CULong flags);

  [LibraryImport(Library, EntryPoint = "FPDF_GetLastError")]
  public static partial CULong GetLastError();

  [LibraryImport(Library, EntryPoint = "FPDF_InitLibrary")]
  private static partial void InitLibrary();

  /// <summary>PDFium's <c>FPDF_FILEWRITE</c>, followed by our own <see cref="State"/>, which PDFium passes back untouched.</summary>
  [StructLayout(LayoutKind.Sequential)]
  public struct FileWrite
  {
    /// <summary>The version of PDFium's structure; must be 1.</summary>
    public int Version;

    /// <summary>Called with each block of the file; returns 0 to stop.</summary>
    public delegate* unmanaged[Cdecl]<FileWrite*, byte*, CULong, int> WriteBlock;

    /// <summary>A <see cref="GCHandle"/> of the managed object that takes the blocks.</summary>
    public nint State;
  }
}