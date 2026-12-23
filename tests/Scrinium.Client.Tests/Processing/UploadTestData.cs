using Scrinium.Client.Api;

namespace Scrinium.Client.Tests.Processing;

// Synthetic uploads as the API lists them.
internal static class UploadTestData
{
  public static readonly DateTimeOffset UploadedAt = new(2026, 12, 22, 14, 6, 2, TimeSpan.Zero);

  public static UploadEntry Entry(string fileName = "a.pdf", string state = UploadEntry.ProcessingState, string? stage = "Split", bool indexed = false, Guid? jobId = null) =>
    new(
      jobId ?? Guid.NewGuid(),
      Guid.NewGuid(),
      10452,
      fileName,
      "application/pdf",
      2_516_582,
      38,
      false,
      UploadedAt,
      UploadEntry.You,
      state,
      stage,
      [new UploadStage("Received", "done"), new UploadStage("Split", state == UploadEntry.FailedState ? "failed" : "active"), new UploadStage("Indexed", "pending")],
      null,
      state == UploadEntry.FailedState ? "The PDF is damaged." : null,
      indexed,
      state == UploadEntry.FailedState);

  public static UploadList List(params UploadEntry[] entries) =>
    new(entries, null, new UploadCounts(entries.Length, entries.Count(e => e.State == UploadEntry.ProcessingState), entries.Count(e => e.State == UploadEntry.FailedState), entries.Length));
}