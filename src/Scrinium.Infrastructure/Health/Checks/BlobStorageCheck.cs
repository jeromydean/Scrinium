using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Health.Checks;

/// <summary>
/// Checks that blob storage answers a cheap read (ADMIN-1): whether a key that is never written exists. Any answer
/// is healthy; an error or no answer is not.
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
    await _storage.BlobExistsAsync(ProbeKey, cancellationToken);
    return HealthCheckResult.Healthy("Answers reads.");
  }
}