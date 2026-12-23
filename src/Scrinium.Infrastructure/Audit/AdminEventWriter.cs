using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Audit;

/// <summary>EF Core implementation of <see cref="IAdminEventWriter"/> (ADMIN-1).</summary>
public sealed class AdminEventWriter : IAdminEventWriter
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the writer.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public AdminEventWriter(ScriniumDbContext dbContext, IIdGenerator idGenerator, IRequestOrigin origin, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public async Task WriteAsync(string type, string payload, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(type);
    ArgumentNullException.ThrowIfNull(payload);
    DateTimeOffset at = _timeProvider.GetUtcNow();
    await _dbContext.OutboxMessages.AddAsync(new OutboxMessage(_idGenerator.NewId(), type, payload, at.UtcDateTime, await _origin.GetActorAsync(ct), at), ct);
    await _dbContext.SaveChangesAsync(ct);
  }
}