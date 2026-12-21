using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

public class SearchFileTypesTests
{
  [Fact]
  public void All_Always_HasEveryAcceptedFormat()
  {
    SearchFileType[] expected =
    [
      new SearchFileType("PDF", "application/pdf"),
      new SearchFileType("JPEG", "image/jpeg"),
      new SearchFileType("PNG", "image/png"),
      new SearchFileType("TIFF", "image/tiff"),
      new SearchFileType("DOC", "application/msword"),
      new SearchFileType("DOCX", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
      new SearchFileType("RTF", "application/rtf"),
      new SearchFileType("ODT", "application/vnd.oasis.opendocument.text"),
      new SearchFileType("TXT", "text/plain"),
      new SearchFileType("XLS", "application/vnd.ms-excel"),
      new SearchFileType("XLSX", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
      new SearchFileType("ODS", "application/vnd.oasis.opendocument.spreadsheet"),
      new SearchFileType("PPT", "application/vnd.ms-powerpoint"),
      new SearchFileType("PPTX", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
      new SearchFileType("ODP", "application/vnd.oasis.opendocument.presentation"),
    ];

    Assert.Equal(expected, SearchFileTypes.All);
  }
}