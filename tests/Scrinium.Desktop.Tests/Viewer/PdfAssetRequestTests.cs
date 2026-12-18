using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Tests.Viewer;

public class PdfAssetRequestTests
{
  [Theory]
  [InlineData("asset:1:cMapUrl:UniJIS-UCS2-H.bcmap", "cmaps")]
  [InlineData("asset:2:standardFontDataUrl:FoxitSymbol.pfb", "standard_fonts")]
  [InlineData("asset:3:standardFontDataUrl:LiberationSans-Regular.ttf", "standard_fonts")]
  [InlineData("asset:4:wasmUrl:openjpeg.wasm", "wasm")]
  public void Parse_EachKind_MapsToItsFolder(string message, string folder)
  {
    PdfAssetRequest? request = PdfAssetRequest.Parse(message);

    Assert.NotNull(request);
    Assert.Equal(folder, request.Folder);
    Assert.Equal(Path.Combine("root", folder, request.FileName), request.GetPath("root"));
  }

  [Fact]
  public void Parse_ValidRequest_RoundTripsIdKindAndFileName()
  {
    PdfAssetRequest? request = PdfAssetRequest.Parse("asset:42:wasmUrl:jbig2.wasm");

    Assert.Equal(new PdfAssetRequest(42, "wasmUrl", "jbig2.wasm"), request);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("ready")]
  [InlineData("key:ArrowLeft")]
  [InlineData("asset:")]
  [InlineData("asset:1")]
  [InlineData("asset:1:wasmUrl")]
  [InlineData("asset:1:wasmUrl:")]
  [InlineData("asset:0:wasmUrl:openjpeg.wasm")]
  [InlineData("asset:-1:wasmUrl:openjpeg.wasm")]
  [InlineData("asset:x:wasmUrl:openjpeg.wasm")]
  [InlineData("asset: 1:wasmUrl:openjpeg.wasm")]
  [InlineData("asset:99999999999:wasmUrl:openjpeg.wasm")]
  [InlineData("asset:1:iccUrl:qcms_bg.wasm")]
  [InlineData("asset:1:WASMURL:openjpeg.wasm")]
  [InlineData("asset:1:wasmUrl:../pdf.mjs.wasm")]
  [InlineData("asset:1:wasmUrl:..\\pdf.mjs.wasm")]
  [InlineData("asset:1:wasmUrl:..wasm")]
  [InlineData("asset:1:wasmUrl:.wasm")]
  [InlineData("asset:1:wasmUrl:sub/openjpeg.wasm")]
  [InlineData("asset:1:wasmUrl:sub\\openjpeg.wasm")]
  [InlineData("asset:1:wasmUrl:/etc/openjpeg.wasm")]
  [InlineData("asset:1:wasmUrl:C:openjpeg.wasm")]
  [InlineData("asset:1:wasmUrl:C:\\Windows\\openjpeg.wasm")]
  [InlineData("asset:1:wasmUrl:open jpeg.wasm")]
  [InlineData("asset:1:wasmUrl:openjpeg_nowasm_fallback.js")]
  [InlineData("asset:1:wasmUrl:openjpeg.wasm.js")]
  [InlineData("asset:1:cMapUrl:UniJIS-UCS2-H")]
  [InlineData("asset:1:cMapUrl:LICENSE")]
  [InlineData("asset:1:standardFontDataUrl:FoxitSymbol.wasm")]
  [InlineData("asset:1:standardFontDataUrl:LICENSE_FOXIT")]
  public void Parse_AnythingButAnAllowedFile_ReturnsNull(string? message)
  {
    Assert.Null(PdfAssetRequest.Parse(message));
  }

  [Theory]
  [InlineData("asset:7:iccUrl:qcms_bg.wasm", 7)]
  [InlineData("asset:8:wasmUrl:../secret.wasm", 8)]
  [InlineData("asset:9", 9)]
  public void TryReadId_RefusedRequestWithAnId_StillReadsTheId(string message, int expected)
  {
    Assert.True(PdfAssetRequest.TryReadId(message, out int id));
    Assert.Equal(expected, id);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("ready")]
  [InlineData("asset:")]
  [InlineData("asset:0:wasmUrl:openjpeg.wasm")]
  [InlineData("asset:abc:wasmUrl:openjpeg.wasm")]
  public void TryReadId_NoPositiveId_ReturnsFalse(string? message)
  {
    Assert.False(PdfAssetRequest.TryReadId(message, out _));
  }

  [Fact]
  public void GetPath_NullDirectory_ThrowsArgumentNullException()
  {
    PdfAssetRequest request = new(1, "wasmUrl", "openjpeg.wasm");

    Assert.Throws<ArgumentNullException>(() => request.GetPath(null!)); // null! tests the guard.
  }

  [Fact]
  public void Folder_UnknownKind_ThrowsInvalidOperationException()
  {
    PdfAssetRequest request = new(1, "iccUrl", "qcms_bg.wasm");

    Assert.Throws<InvalidOperationException>(() => request.Folder);
  }
}