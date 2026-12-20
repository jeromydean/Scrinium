using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Ids;

/// <summary>
/// Makes UUIDv7 ids (RFC 9562): the first 48 bits are the Unix time in milliseconds from
/// <see cref="TimeProvider"/>, so new primary keys fill PostgreSQL indexes in order instead of
/// fragmenting them. Ids made in the same millisecond are unique but not ordered among themselves.
/// </summary>
public sealed class UuidV7IdGenerator : IIdGenerator
{
  private readonly TimeProvider _timeProvider;

  public UuidV7IdGenerator(TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(timeProvider);
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public Identity NewId() => Identity.FromGuid(Guid.CreateVersion7(_timeProvider.GetUtcNow()));
}