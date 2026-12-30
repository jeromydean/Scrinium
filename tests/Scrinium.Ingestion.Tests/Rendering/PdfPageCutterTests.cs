using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

public sealed class PdfPageCutterTests
{
  [Fact]
  public void CutPage_OutputThatFails_ThrowsItsExceptionAndTheCutterStaysUsable()
  {
    // The write happens inside a call from PDFium, which an exception must not cross.
    using (MemoryStream readOnly = new([], writable: false))
    using (PdfPageCutter cutter = new(TestFiles.Pdf(2)))
    {
      Assert.Throws<NotSupportedException>(() => cutter.CutPage(0, readOnly));

      using (MemoryStream output = new())
      {
        cutter.CutPage(1, output);
        Assert.Equal("%PDF"u8.ToArray(), output.ToArray()[..4]);
      }
    }
  }

  [Fact]
  public void CutPage_PageTheDocumentDoesNotHave_ThrowsInvalidData()
  {
    using (PdfPageCutter cutter = new(TestFiles.Pdf(2)))
    using (MemoryStream output = new())
    {
      Assert.Throws<InvalidDataException>(() => cutter.CutPage(2, output));
      Assert.Equal(0, output.Length);
    }
  }

  [Fact]
  public void CutPage_NegativePage_ThrowsArgumentOutOfRange()
  {
    using (PdfPageCutter cutter = new(TestFiles.Pdf(1)))
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => cutter.CutPage(-1, Stream.Null));
    }
  }

  [Fact]
  public void CutPage_NullOutput_ThrowsArgumentNull()
  {
    using (PdfPageCutter cutter = new(TestFiles.Pdf(1)))
    {
      Assert.Throws<ArgumentNullException>(() => cutter.CutPage(0, null!)); // Null is the case under test.
    }
  }

  [Fact]
  public void CutPage_AfterDispose_ThrowsObjectDisposed()
  {
    PdfPageCutter cutter = new(TestFiles.Pdf(1));
    cutter.Dispose();
    cutter.Dispose();

    Assert.Throws<ObjectDisposedException>(() => cutter.CutPage(0, Stream.Null));
  }

  [Fact]
  public void Constructor_NotAPdf_ThrowsInvalidData()
  {
    Assert.Throws<InvalidDataException>(() => new PdfPageCutter([1, 2, 3]));
    Assert.Throws<InvalidDataException>(() => new PdfPageCutter([]));
  }

  [Fact]
  public void Constructor_NeedsAPassword_ThrowsInvalidData()
  {
    Assert.Throws<InvalidDataException>(() => new PdfPageCutter(TestFiles.PasswordProtectedPdf("synthetic-secret")));
  }

  [Fact]
  public void Constructor_Null_ThrowsArgumentNull()
  {
    Assert.Throws<ArgumentNullException>(() => new PdfPageCutter(null!)); // Null is the case under test.
  }
}