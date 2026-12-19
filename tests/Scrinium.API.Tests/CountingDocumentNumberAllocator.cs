using Scrinium.Core.Interfaces;

namespace Scrinium.API.Tests;

/// <summary>Replaces the PostgreSQL sequence, which the tests' SQLite database doesn't have.</summary>
public sealed class CountingDocumentNumberAllocator : IDocumentNumberAllocator
{
  private long _last;

  /// <inheritdoc />
  public Task<long> NextAsync(CancellationToken ct = default) =>
    Task.FromResult(Interlocked.Increment(ref _last));
}