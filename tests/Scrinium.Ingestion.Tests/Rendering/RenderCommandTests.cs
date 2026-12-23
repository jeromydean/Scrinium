using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

public sealed class RenderCommandTests : IDisposable
{
  private readonly DirectoryInfo _work = Directory.CreateTempSubdirectory("scrinium-render-command-");

  private string Output => Directory.CreateDirectory(Path.Combine(_work.FullName, "out")).FullName;

  [Fact]
  public void Run_ValidPdf_WritesTheFilesAndARenderedManifestAndReturnsZero()
  {
    string request = WriteRequest(TestFiles.Pdf(2), RenderRequest.AtUpload);
    string output = Output;
    StringWriter error = new();

    int exitCode = RenderCommand.Run(request, output, error);

    Assert.Equal(RenderExitCodes.Rendered, exitCode);
    RenderManifest manifest = RenderManifest.FromJson(File.ReadAllText(Path.Combine(output, RenderManifest.FileName)));
    Assert.Equal((RenderManifest.Rendered, 2), (manifest.Status, manifest.PageCount));
    Assert.All(manifest.Pages, p => Assert.True(File.Exists(Path.Combine(output, p.Thumbnail!)))); // Thumbnail was asked for.
    Assert.Empty(error.ToString());
  }

  [Fact]
  public void Run_UnreadableFile_WritesARejectedManifestWithTheReasonAndReturnsThree()
  {
    string request = WriteRequest("%PDF-1.7\ngarbage"u8.ToArray(), RenderRequest.AtUpload);
    string output = Output;
    StringWriter error = new();

    int exitCode = RenderCommand.Run(request, output, error);

    Assert.Equal(RenderExitCodes.Rejected, exitCode);
    RenderManifest manifest = RenderManifest.FromJson(File.ReadAllText(Path.Combine(output, RenderManifest.FileName)));
    Assert.Equal((RenderManifest.Rejected, RenderLimits.TruncatedMessage), (manifest.Status, manifest.Reason));
    Assert.Contains("rejected", error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void Run_MissingOutputDirectory_ReturnsOne()
  {
    string request = WriteRequest(TestFiles.Pdf(1), RenderRequest.AtUpload);
    StringWriter error = new();

    int exitCode = RenderCommand.Run(request, Path.Combine(_work.FullName, "missing"), error);

    Assert.Equal(RenderExitCodes.BadArguments, exitCode);
    Assert.NotEmpty(error.ToString());
  }

  [Fact]
  public void Run_RequestIsNotJson_ReturnsOneAndWritesNoManifest()
  {
    string request = Path.Combine(_work.FullName, "request.json");
    File.WriteAllText(request, "not json");
    string output = Output;

    int exitCode = RenderCommand.Run(request, output, new StringWriter());

    Assert.Equal(RenderExitCodes.BadArguments, exitCode);
    Assert.False(File.Exists(Path.Combine(output, RenderManifest.FileName)));
  }

  [Fact]
  public void Run_SourceFileMissing_ReturnsTwoWithoutTheFileName()
  {
    string request = Path.Combine(_work.FullName, "request.json");
    File.WriteAllText(request, RenderJob.For(Path.Combine(_work.FullName, "gone"), "gone.pdf", RenderRequest.AtUpload).ToJson());
    StringWriter error = new();

    int exitCode = RenderCommand.Run(request, Output, error);

    Assert.Equal(RenderExitCodes.Failed, exitCode);
    // The end of standard error becomes the job's error, which admins see: it names no file (ADMIN-1).
    Assert.StartsWith("render: failed: System.IO.FileNotFoundException", error.ToString(), StringComparison.Ordinal);
    Assert.DoesNotContain("gone.pdf", error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void Run_NullErrorWriter_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => RenderCommand.Run("a", "b", null!)); // null! tests the guard.
  }

  public void Dispose() => _work.Delete(recursive: true);

  private string WriteRequest(byte[] source, RenderRequest request)
  {
    string sourcePath = Path.Combine(_work.FullName, "source");
    File.WriteAllBytes(sourcePath, source);
    string requestPath = Path.Combine(_work.FullName, "request.json");
    File.WriteAllText(requestPath, RenderJob.For(sourcePath, "Synthetic.pdf", request).ToJson());
    return requestPath;
  }
}