using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

/// <summary>Records the upload dates the seeder writes, and notes each batch in the fake API's log.</summary>
public sealed class RecordingUploadDateStore(FakeScriniumApi api) : IUploadDateStore
{
  /// <summary>Every batch written, in order.</summary>
  public List<IReadOnlyList<UploadDateChange>> Batches { get; } = [];

  /// <summary>Thrown by the next write, once.</summary>
  public Exception? Failure { get; set; }

  /// <inheritdoc />
  public Task WriteAsync(IReadOnlyList<UploadDateChange> changes, CancellationToken cancellationToken)
  {
    if (Failure is { } failure)
    {
      Failure = null;
      throw failure;
    }

    Batches.Add(changes);
    api.Note("dates");
    return Task.CompletedTask;
  }
}