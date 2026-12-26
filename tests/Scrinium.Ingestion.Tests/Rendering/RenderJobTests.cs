using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

public class RenderJobTests
{
  [Fact]
  public void ToJsonFromJson_Job_RoundTripsToTheSameRequest()
  {
    RenderRequest request = new([2, 0], [RenditionKind.Preview, RenditionKind.Thumbnail]);

    RenderJob job = RenderJob.FromJson(RenderJob.For("/tmp/source", "Synthetic.pdf", request).ToJson());

    Assert.Equal(("/tmp/source", "Synthetic.pdf"), (job.SourcePath, job.FileName));
    Assert.Equal(request, job.ToRequest());
  }

  [Fact]
  public void ToJsonFromJson_AllPages_KeepsTheIndexesNull()
  {
    RenderJob job = RenderJob.FromJson(RenderJob.For("source", "a.pdf", RenderRequest.AtUpload).ToJson());

    Assert.Null(job.SourceIndexes);
    Assert.Equal(RenderRequest.AtUpload, job.ToRequest());
  }

  [Fact]
  public void ToJsonFromJson_StraighteningJob_KeepsTheFlag()
  {
    RenderJob job = RenderJob.FromJson(RenderJob.ForStraightening("source").ToJson());

    Assert.Equal(("source", true), (job.SourcePath, job.Straighten));
    Assert.False(RenderJob.FromJson(RenderJob.For("source", "a.pdf", RenderRequest.AtUpload).ToJson()).Straighten);
  }

  [Fact]
  public void ToJson_Kinds_AreWrittenByName()
  {
    string json = RenderJob.For("source", "a.pdf", new RenderRequest(null, [RenditionKind.Page])).ToJson();

    Assert.Contains("\"kinds\":[\"page\"]", json, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("not json")]
  [InlineData("null")]
  [InlineData("""{"fileName":"a.pdf","kinds":["page"]}""")]
  [InlineData("""{"sourcePath":"s","fileName":"a.pdf"}""")]
  public void FromJson_InvalidRequest_ThrowsFormatException(string json)
  {
    Assert.Throws<FormatException>(() => RenderJob.FromJson(json));
  }

  [Theory]
  [InlineData("""{"sourcePath":"s","fileName":"a.pdf","kinds":["poster"]}""")]
  [InlineData("""{"sourcePath":"s","fileName":"a.pdf","kinds":[]}""")]
  [InlineData("""{"sourcePath":"s","fileName":"a.pdf","sourceIndexes":[-1],"kinds":["page"]}""")]
  public void ToRequest_InvalidKindsOrIndexes_ThrowsFormatException(string json)
  {
    RenderJob job = RenderJob.FromJson(json);

    Assert.Throws<FormatException>(job.ToRequest);
  }

  [Fact]
  public void ManifestToJsonFromJson_Manifest_RoundTrips()
  {
    RenderManifest manifest = new(RenderManifest.Rendered, null, 4, [new RenderedPageFiles(3, "3-thumbnail.jpg", null, "3-preview.jpg")]);

    RenderManifest read = RenderManifest.FromJson(manifest.ToJson());

    Assert.Equal((RenderManifest.Rendered, (string?)null, 4), (read.Status, read.Reason, read.PageCount));
    Assert.Equal(manifest.Pages, read.Pages);
  }

  [Fact]
  public void ForRejection_Reason_IsARejectedManifestWithoutPages()
  {
    RenderManifest read = RenderManifest.FromJson(RenderManifest.ForRejection("Too big.").ToJson());

    Assert.Equal((RenderManifest.Rejected, "Too big.", 0), (read.Status, read.Reason, read.PageCount));
    Assert.Empty(read.Pages);
  }

  [Theory]
  [InlineData("{")]
  [InlineData("""{"status":"done","pageCount":1,"pages":[]}""")]
  [InlineData("""{"status":"rendered","pageCount":1}""")]
  public void ManifestFromJson_Invalid_ThrowsFormatException(string json)
  {
    Assert.Throws<FormatException>(() => RenderManifest.FromJson(json));
  }

  [Fact]
  public void ToJsonFromJson_BarcodeJob_KeepsThePagesAndTypes()
  {
    RenderJob job = RenderJob.FromJson(RenderJob.ForBarcodes("source", [2, 0], [BarcodeType.Qr, BarcodeType.Code128]).ToJson());

    Assert.Equal([2, 0], job.SourceIndexes);
    Assert.Equal([BarcodeType.Qr, BarcodeType.Code128], job.ToBarcodeTypes());
    Assert.Null(RenderJob.For("source", "a.pdf", RenderRequest.AtUpload).ToBarcodeTypes());
  }

  [Theory]
  [InlineData("""{"sourcePath":"s","kinds":[],"sourceIndexes":[0],"barcodeTypes":["Ogham"]}""")]
  [InlineData("""{"sourcePath":"s","kinds":[],"sourceIndexes":[0],"barcodeTypes":[]}""")]
  [InlineData("""{"sourcePath":"s","kinds":[],"barcodeTypes":["Qr"]}""")]
  [InlineData("""{"sourcePath":"s","kinds":[],"sourceIndexes":[-1],"barcodeTypes":["Qr"]}""")]
  public void ToBarcodeTypes_InvalidJob_ThrowsFormatException(string json)
  {
    RenderJob job = RenderJob.FromJson(json);

    Assert.Throws<FormatException>(job.ToBarcodeTypes);
  }
}