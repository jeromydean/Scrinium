using System.Globalization;
using Avalonia.Controls;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// CONV-1c: a DOCX upload goes through the Convert stage (Gotenberg to PDF) and becomes sheets like a
/// PDF upload does. The run's 3-page synthetic DOCX becomes 3 sheets with 3 loaded thumbnails.
/// </summary>
public sealed class ConvertedUploadCheck : ILiveCheck
{
  public string Name => "converted-upload";

  public string Description => "a 3-page DOCX converts to PDF through Gotenberg and becomes 3 sheets with 3 thumbnails";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string fileName = LiveUpload.FileNameForDocx(runId);
    LiveUpload upload = await LiveUpload.CreateAsync(session.ApiClient, runId, fileName, LiveUpload.SyntheticDocx(runId), ContentTypes.Docx, TimeProvider.System, ct);
    LiveSession.Expect(upload.SheetCount == LiveUpload.DocxPageCount, $"The {LiveUpload.DocxPageCount}-page DOCX became {LiveUpload.DocxPageCount} sheets (got {upload.SheetCount}).");

    await session.OpenAsync(upload, ct);
    DocumentViewModel viewer = session.ActiveDocument;
    await session.WaitForAsync(
      () => viewer.Thumbnails.Count == upload.SheetCount && viewer.Thumbnails.All(t => t.Image is not null || t.HasFailed),
      "every thumbnail to load",
      ct);
    LiveSession.Expect(viewer.Thumbnails.All(t => !t.HasFailed), "No thumbnail failed to load.");
    LiveSession.Expect(session.Find<ItemsControl>("ThumbnailList").ItemCount == upload.SheetCount, $"The strip shows {upload.SheetCount} thumbnail(s).");

    session.SaveScreenshot("converted-upload");
  }
}