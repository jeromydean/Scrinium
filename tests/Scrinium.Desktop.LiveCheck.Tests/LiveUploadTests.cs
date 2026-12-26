using System.Net;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class LiveUploadTests
{
  private const string RunId = "0123456789abcdef0123456789abcdef";
  private readonly Mock<IScriniumApiClient> _apiClient = new();
  private readonly Guid _bundleId = Guid.NewGuid();
  private readonly Guid _jobId = Guid.NewGuid();
  private readonly FakeTimeProvider _time = new();
  private readonly List<string> _uploaded = [];

  public LiveUploadTests()
  {
    _apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .Callback<Stream, string, string, UploadChoice, CancellationToken>((content, name, type, _, _) =>
      {
        using (StreamReader reader = new(content, Encoding.ASCII, leaveOpen: true))
        {
          _uploaded.Add(name + "|" + type + "|" + reader.ReadToEnd());
        }
      })
      .ReturnsAsync(new UploadAccepted(_jobId, _bundleId, 10423));
    AnswerStatuses(new UploadStatus(UploadProcessingState.Ready, null));
    _apiClient.Setup(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(_bundleId, 10423, [new BundleSheet(_bundleId, 1), new BundleSheet(Guid.NewGuid(), 2)]));
    _start = _time.GetUtcNow();
  }

  [Fact]
  public void FileNameFor_RunId_KeepsAHyphenAfterTheId()
  {
    Assert.Equal("scrinium-live-" + RunId + "-check.pdf", LiveUpload.FileNameFor(RunId));
  }

  [Fact]
  public void PageLinesWithWordOnPage2_RunId_PutsThePageTwoWordOnPageTwoOnlyAndTheRunIdOnEveryPage()
  {
    string word = LiveUpload.PageTwoWordFor(RunId);

    IReadOnlyList<IReadOnlyList<string>> pages = LiveUpload.PageLinesWithWordOnPage2(RunId);

    Assert.Equal(LiveUpload.PageCount, pages.Count);
    Assert.Equal([false, true, false], pages.Select(lines => lines.Any(line => line.Contains(word, StringComparison.Ordinal))));
    Assert.All(pages, lines => Assert.Contains(lines, line => line.Contains(RunId, StringComparison.Ordinal)));
    Assert.DoesNotContain(word, LiveUpload.FileNameFor(RunId), StringComparison.Ordinal);
  }

  [Fact]
  public void PageLinesWithFindWord_RunId_PutsTheFindWordOnPagesOneAndThreeOnlyAndTheRunIdOnEveryPage()
  {
    string word = LiveUpload.FindWordFor(RunId);

    IReadOnlyList<IReadOnlyList<string>> pages = LiveUpload.PageLinesWithFindWord(RunId);

    Assert.Equal(LiveUpload.PageCount, pages.Count);
    Assert.Equal([true, false, true], pages.Select(lines => lines.Any(line => line.Contains(word, StringComparison.Ordinal))));
    Assert.Equal([1, 3], LiveUpload.FindWordPages);
    Assert.All(pages, lines => Assert.Contains(lines, line => line.Contains(RunId, StringComparison.Ordinal)));
    Assert.DoesNotContain(word, LiveUpload.FileNameFor(RunId), StringComparison.Ordinal);
  }

  [Fact]
  public void PageLinesWithSplitWords_RunId_PutsEachWordOnItsOwnPageAndTheRunIdOnEveryPage()
  {
    (string first, string second) = LiveUpload.SplitWordsFor(RunId);

    IReadOnlyList<IReadOnlyList<string>> pages = LiveUpload.PageLinesWithSplitWords(RunId);

    Assert.Equal(LiveUpload.PageCount, pages.Count);
    Assert.Equal([false, true, false], pages.Select(lines => lines.Any(line => line.Contains(first, StringComparison.Ordinal))));
    Assert.Equal([false, false, true], pages.Select(lines => lines.Any(line => line.Contains(second, StringComparison.Ordinal))));
    Assert.Equal([2, 3], LiveUpload.SplitWordPages);
    Assert.All(pages, lines => Assert.Contains(lines, line => line.Contains(RunId, StringComparison.Ordinal)));
    Assert.DoesNotContain(first, LiveUpload.FileNameFor(RunId), StringComparison.Ordinal);
  }

  [Fact]
  public void SyntheticPdfWithSplitWords_RunId_IsAPdf()
  {
    Assert.Equal("%PDF", Encoding.ASCII.GetString(LiveUpload.SyntheticPdfWithSplitWords(RunId), 0, 4));
  }

  [Fact]
  public void SyntheticPdfWithFindWord_RunId_IsAPdf()
  {
    byte[] pdf = LiveUpload.SyntheticPdfWithFindWord(RunId);

    Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
  }

  [Fact]
  public void SyntheticPdfWithWordOnPage2_RunId_IsAPdf()
  {
    byte[] pdf = LiveUpload.SyntheticPdfWithWordOnPage2(RunId);

    Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
  }

  [Fact]
  public async Task CreateAsync_IndexedAtOnce_UploadsTheNamedPdfAndReturnsTheBundleWithItsNumber()
  {
    AnswerSearches(true);

    LiveUpload upload = await LiveUpload.CreateAsync(_apiClient.Object, RunId, _time, TestContext.Current.CancellationToken);

    Assert.Equal(new LiveUpload(_bundleId, 10423, RunId, LiveUpload.FileNameFor(RunId), 2), upload);
    string sent = Assert.Single(_uploaded);
    Assert.StartsWith(LiveUpload.FileNameFor(RunId) + "|application/pdf|%PDF-1.4", sent, StringComparison.Ordinal);
    Assert.Contains(RunId, sent.Split('|')[2], StringComparison.Ordinal);
    _apiClient.Verify(c => c.SearchAsync(RunId, It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 1, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task CreateAsync_IndexedLater_WaitsUntilSearchFindsTheBundle()
  {
    AnswerSearches(false, false, true);

    LiveUpload upload = await RunWithClockAsync(LiveUpload.CreateAsync(_apiClient.Object, RunId, _time, TestContext.Current.CancellationToken));

    Assert.Equal(2, upload.SheetCount);
    _apiClient.Verify(c => c.SearchAsync(RunId, It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 1, It.IsAny<CancellationToken>()), Times.Exactly(3));
  }

  [Fact]
  public async Task CreateAsync_NeverIndexed_FailsAfterTheTimeoutMentioningTheWorker()
  {
    AnswerSearches(false);

    LiveCheckFailedException ex = await Assert.ThrowsAsync<LiveCheckFailedException>(
      () => RunWithClockAsync(LiveUpload.CreateAsync(_apiClient.Object, RunId, _time, TestContext.Current.CancellationToken)));

    Assert.Contains("did not find " + LiveUpload.FileNameFor(RunId), ex.Message, StringComparison.Ordinal);
    Assert.Contains("Worker", ex.Message, StringComparison.Ordinal);
    Assert.True(_time.GetUtcNow() - _start >= LiveUpload.IndexTimeout);
  }

  [Fact]
  public async Task CreateAsync_ProcessedLater_WaitsForReadyBeforeReadingTheBundle()
  {
    AnswerStatuses(
      new UploadStatus(UploadProcessingState.Processing, null),
      new UploadStatus(UploadProcessingState.Processing, null),
      new UploadStatus(UploadProcessingState.Ready, null));
    AnswerSearches(true);

    LiveUpload upload = await RunWithClockAsync(LiveUpload.CreateAsync(_apiClient.Object, RunId, _time, TestContext.Current.CancellationToken));

    Assert.Equal(2, upload.SheetCount);
    _apiClient.Verify(c => c.GetUploadStatusAsync(_jobId, It.IsAny<CancellationToken>()), Times.Exactly(3));
  }

  [Fact]
  public async Task CreateAsync_ProcessingFailed_FailsWithTheServerError()
  {
    AnswerStatuses(new UploadStatus(UploadProcessingState.Failed, "The file has no pages."));

    LiveCheckFailedException ex = await Assert.ThrowsAsync<LiveCheckFailedException>(
      () => LiveUpload.CreateAsync(_apiClient.Object, RunId, _time, TestContext.Current.CancellationToken));

    Assert.Contains("The file has no pages.", ex.Message, StringComparison.Ordinal);
    _apiClient.Verify(c => c.GetBundleSheetsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task CreateAsync_NeverProcessed_FailsAfterTheTimeoutMentioningTheProcessingWorker()
  {
    AnswerStatuses(new UploadStatus(UploadProcessingState.Processing, null));

    LiveCheckFailedException ex = await Assert.ThrowsAsync<LiveCheckFailedException>(
      () => RunWithClockAsync(LiveUpload.CreateAsync(_apiClient.Object, RunId, _time, TestContext.Current.CancellationToken)));

    Assert.Contains("processing worker", ex.Message, StringComparison.Ordinal);
    Assert.True(_time.GetUtcNow() - _start >= LiveUpload.ProcessingTimeout);
  }

  [Fact]
  public async Task CreateAsync_NoSheets_Fails()
  {
    _apiClient.Setup(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(_bundleId, 1, []));

    await Assert.ThrowsAsync<LiveCheckFailedException>(
      () => LiveUpload.CreateAsync(_apiClient.Object, RunId, _time, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task CreateAsync_UploadFails_PassesTheApiErrorOn()
  {
    _apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached.", (HttpStatusCode?)null));

    await Assert.ThrowsAsync<ScriniumApiException>(
      () => LiveUpload.CreateAsync(_apiClient.Object, RunId, _time, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public async Task CreateAsync_EmptyRunId_Throws(string runId)
  {
    await Assert.ThrowsAsync<ArgumentException>(
      () => LiveUpload.CreateAsync(_apiClient.Object, runId, _time, TestContext.Current.CancellationToken));
  }

  private readonly DateTimeOffset _start;

  // Moves the fake clock a second at a time until the call finishes (at most 2 minutes of fake time).
  private async Task<T> RunWithClockAsync<T>(Task<T> call)
  {
    for (int i = 0; i < 120 && !call.IsCompleted; i++)
    {
      _time.Advance(TimeSpan.FromSeconds(1));
      await Task.Yield();
    }

    Assert.True(call.IsCompleted, "The call did not finish within 2 minutes of fake time.");
    return await call;
  }

  // Each status call answers the next status; the last one repeats.
  private void AnswerStatuses(params UploadStatus[] statuses)
  {
    int call = 0;
    _apiClient.Setup(c => c.GetUploadStatusAsync(_jobId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => statuses[Math.Min(call++, statuses.Length - 1)]);
  }

  // Each search answers whether it finds the bundle (one hit per bundle) or only another bundle; the last answer repeats.
  private void AnswerSearches(params bool[] found)
  {
    int call = 0;
    _apiClient.Setup(c => c.SearchAsync(RunId, It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 1, It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        Guid bundleId = found[Math.Min(call++, found.Length - 1)] ? _bundleId : Guid.NewGuid();
        return new SearchPage(1, 0, 1, [new SearchHit(bundleId, bundleId, 1, 1)]);
      });
  }
}