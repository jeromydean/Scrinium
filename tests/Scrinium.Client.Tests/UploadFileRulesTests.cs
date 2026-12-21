using Scrinium.Client.Uploads;

namespace Scrinium.Client.Tests;

public class UploadFileRulesTests
{
  [Theory]
  [InlineData("Invoice.pdf", "application/pdf")]
  [InlineData("Invoice.PDF", "application/pdf")]
  [InlineData("photo.jpg", "image/jpeg")]
  [InlineData("photo.JpG", "image/jpeg")]
  [InlineData("photo.jpeg", "image/jpeg")]
  [InlineData("photo.JPEG", "image/jpeg")]
  [InlineData("scan.png", "image/png")]
  [InlineData("scan.Png", "image/png")]
  [InlineData("fax.tif", "image/tiff")]
  [InlineData("fax.TIF", "image/tiff")]
  [InlineData("fax.tiff", "image/tiff")]
  [InlineData("fax.TiFF", "image/tiff")]
  [InlineData("my.report.2026.pdf", "application/pdf")]
  [InlineData("report.doc", "application/msword")]
  [InlineData("report.DOC", "application/msword")]
  [InlineData("report.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
  [InlineData("report.rtf", "application/rtf")]
  [InlineData("report.odt", "application/vnd.oasis.opendocument.text")]
  [InlineData("notes.txt", "text/plain")]
  [InlineData("report.xls", "application/vnd.ms-excel")]
  [InlineData("report.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
  [InlineData("report.ods", "application/vnd.oasis.opendocument.spreadsheet")]
  [InlineData("report.ppt", "application/vnd.ms-powerpoint")]
  [InlineData("report.pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation")]
  [InlineData("report.odp", "application/vnd.oasis.opendocument.presentation")]
  public void Check_AllowedExtension_ReturnsTheContentType(string fileName, string expected)
  {
    UploadFileCheck check = UploadFileRules.Check(fileName, 1024);

    Assert.True(check.IsAllowed);
    Assert.Equal(expected, check.ContentType);
    Assert.Null(check.Error);
  }

  [Theory]
  [InlineData("notes.xyz")]
  [InlineData("archive.pdf.zip")]
  [InlineData("README")]
  [InlineData("pdf")]
  [InlineData("trailing.")]
  [InlineData("")]
  public void Check_UnknownOrMissingExtension_IsRefused(string fileName)
  {
    UploadFileCheck check = UploadFileRules.Check(fileName, 1024);

    Assert.False(check.IsAllowed);
    Assert.Null(check.ContentType);
    Assert.Equal("Scrinium accepts PDF, JPEG, PNG, TIFF, DOC, DOCX, RTF, ODT, TXT, XLS, XLSX, ODS, PPT, PPTX and ODP files.", check.Error);
  }

  [Theory]
  [InlineData("report.docm")]
  [InlineData("template.dotm")]
  [InlineData("budget.xlsm")]
  [InlineData("template.xltm")]
  [InlineData("deck.pptm")]
  [InlineData("template.potm")]
  [InlineData("show.ppsm")]
  public void Check_MacroEnabledExtension_IsRefusedWithTheMacroMessage(string fileName)
  {
    UploadFileCheck check = UploadFileRules.Check(fileName, 1024);

    Assert.False(check.IsAllowed);
    Assert.Equal("Macro-enabled Office files (DOCM, XLSM, PPTM) are not accepted. Save the file without macros and upload it again.", check.Error);
  }

  [Fact]
  public void Check_ZeroBytes_IsRefusedAsEmpty()
  {
    UploadFileCheck check = UploadFileRules.Check("Invoice.pdf", 0);

    Assert.False(check.IsAllowed);
    Assert.Equal("The file is empty.", check.Error);
  }

  [Fact]
  public void Check_Exactly50MB_IsAllowed()
  {
    UploadFileCheck check = UploadFileRules.Check("Invoice.pdf", 50L * 1024 * 1024);

    Assert.True(check.IsAllowed);
  }

  [Fact]
  public void Check_50MBPlusOneByte_IsRefusedAsTooLarge()
  {
    UploadFileCheck check = UploadFileRules.Check("Invoice.pdf", (50L * 1024 * 1024) + 1);

    Assert.False(check.IsAllowed);
    Assert.Equal("The file is larger than 50 MB.", check.Error);
  }

  [Fact]
  public void Check_NullFileName_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => UploadFileRules.Check(null!, 1)); // null! tests the guard.
  }
}