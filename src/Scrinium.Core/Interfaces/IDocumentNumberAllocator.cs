namespace Scrinium.Core.Interfaces;

/// <summary>Hands out document numbers for new bundles. Numbers are never reused; gaps are allowed.</summary>
public interface IDocumentNumberAllocator
{
  /// <summary>Allocates the next document number, inside the current unit of work.</summary>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>A number of at least 1 that has never been handed out before.</returns>
  Task<long> NextAsync(CancellationToken ct = default);
}