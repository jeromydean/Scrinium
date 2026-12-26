using Scrinium.Client.Api;

namespace Scrinium.Client.Tests.Home;

/// <summary>Synthetic uploads for Home's tests.</summary>
public static class HomeUploads
{
  /// <summary>An upload in OCR, the second of four stages.</summary>
  public static UploadEntry Running(string fileName) => Entry(fileName, UploadEntry.ProcessingState) with
  {
    Stage = "OCR",
    Stages = [new UploadStage("Convert", "done"), new UploadStage("OCR", "active"), new UploadStage("Attach", "pending"), new UploadStage("Indexed", "pending")],
  };

  /// <summary>A finished, searchable upload.</summary>
  public static UploadEntry Ready(string fileName) => Entry(fileName, UploadEntry.ReadyState) with { Indexed = true };

  /// <summary>A failed upload.</summary>
  public static UploadEntry Failed(string fileName, string reason) => Entry(fileName, UploadEntry.FailedState) with { Error = reason };

  private static UploadEntry Entry(string fileName, string state) =>
    new(Guid.NewGuid(), Guid.NewGuid(), 7, fileName, "application/pdf", 1000, 1, false, new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero), UploadEntry.You, state, null, [], null, null, false, false);
}