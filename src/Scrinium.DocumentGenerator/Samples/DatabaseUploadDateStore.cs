using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>Writes upload dates to the local dev database (PostgreSQL).</summary>
public sealed class DatabaseUploadDateStore : IUploadDateStore
{
  private readonly DbContextOptions<ScriniumDbContext> _options;

  /// <summary>Creates the store.</summary>
  /// <param name="connectionString">The dev database; its host must be this machine.</param>
  /// <exception cref="ArgumentException">The host isn't <c>localhost</c> or <c>127.0.0.1</c>, or the text isn't a connection string.</exception>
  public DatabaseUploadDateStore(string connectionString)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
    NpgsqlConnectionStringBuilder connection = new(connectionString);
    if (connection.Host is not ("localhost" or "127.0.0.1"))
    {
      throw new ArgumentException("Upload dates are only changed in a database on localhost or 127.0.0.1.", nameof(connectionString));
    }

    _options = new DbContextOptionsBuilder<ScriniumDbContext>().UseNpgsql(connection.ConnectionString).Options;
  }

  /// <inheritdoc />
  public async Task WriteAsync(IReadOnlyList<UploadDateChange> changes, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(changes);
    Dictionary<Identity, DateTimeOffset> dates = changes.ToDictionary(c => Identity.FromGuid(c.JobId), c => c.UploadedAt.ToUniversalTime());
    List<Identity> ids = [.. dates.Keys];
    await using (ScriniumDbContext context = new(_options))
    await using (IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken))
    {
      List<IngestionJob> jobs = await context.IngestionJobs.AsNoTracking().Where(j => ids.Contains(j.Id)).ToListAsync(cancellationToken);
      foreach (IngestionJob job in jobs)
      {
        Identity jobId = job.Id;
        Identity bundleId = job.BundleId;
        Identity uploadedBy = job.UploadedBy;
        DateTimeOffset before = job.UploadedAt;
        DateTimeOffset after = dates[jobId];
        TimeSpan move = after - before;
        if (move == TimeSpan.Zero)
        {
          continue;
        }

        // Sheets don't name their job; one upload's sheets share its bundle, uploader and exact time.
        await context.Sheets
          .Where(s => s.BundleId == bundleId && s.UploadedBy == uploadedBy && s.UploadedAt == before)
          .ExecuteUpdateAsync(s => s.SetProperty(x => x.UploadedAt, after), cancellationToken);
        await context.IngestionJobEvents
          .Where(e => e.JobId == jobId)
          .ExecuteUpdateAsync(s => s.SetProperty(x => x.At, x => x.At + move), cancellationToken);
        DateTime createdAt = job.CreatedAt + move;
        DateTime updatedAt = job.UpdatedAt + move;
        await context.IngestionJobs
          .Where(j => j.Id == jobId)
          .ExecuteUpdateAsync(
            s => s.SetProperty(x => x.UploadedAt, after).SetProperty(x => x.CreatedAt, createdAt).SetProperty(x => x.UpdatedAt, updatedAt),
            cancellationToken);
      }

      await transaction.CommitAsync(cancellationToken);
    }
  }
}