using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Health.Checks;

/// <summary>
/// Checks that blob storage answers a cheap read (ADMIN-1): opening a key that is never
/// written. "No such blob" is healthy; an error (a missing bucket or refused keys included) or no answer is not.
/// </summary>
public sealed class BlobStorageCheck : IHealthCheck
{
  /// <summary>The key the check asks about; nothing writes it.</summary>
  public const string ProbeKey = "health-check/probe";

  private readonly IStorageService _storage;

  /// <summary>Creates the check.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="storage"/> is null.</exception>
  public BlobStorageCheck(IStorageService storage)
  {
    ArgumentNullException.ThrowIfNull(storage);
    _storage = storage;
  }

  /// <inheritdoc />
  public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
  {
    StoredBlob? probe = await _storage.OpenBlobAsync(ProbeKey, cancellationToken);
    if (probe is not null)
    {
      await probe.Content.DisposeAsync();
    }

    return HealthCheckResult.Healthy("Answers reads.");
  }
}