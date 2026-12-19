using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// Stands in for the PostgreSQL sequence, which SQLite doesn't have: hands out 1, 2, 3… (or from a
/// chosen start) and counts the calls.
/// </summary>
public sealed class CountingDocumentNumberAllocator : IDocumentNumberAllocator
{
  private long _last;

  /// <summary>Creates an allocator whose first number is <paramref name="first"/>.</summary>
  public CountingDocumentNumberAllocator(long first = 1)
  {
    _last = first - 1;
  }

  /// <summary>How many numbers have been handed out.</summary>
  public int Allocated { get; private set; }

  /// <inheritdoc />
  public Task<long> NextAsync(CancellationToken ct = default)
  {
    Allocated++;
    return Task.FromResult(++_last);
  }
}