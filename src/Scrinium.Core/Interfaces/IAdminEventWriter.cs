namespace Scrinium.Core.Interfaces;

/// <summary>
/// Writes an admin action that changes no row (e.g. new index settings) as an outbox event with the
/// request's actor (AUDIT-0, ADMIN-1).
/// </summary>
public interface IAdminEventWriter
{
  /// <summary>Saves one event of <paramref name="type"/> with <paramref name="payload"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="type"/> has no subscription entry.</exception>
  Task WriteAsync(string type, string payload, CancellationToken ct = default);
}