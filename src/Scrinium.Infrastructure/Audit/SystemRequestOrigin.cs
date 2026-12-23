using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Audit;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Audit;

/// <summary>
/// The origin of a process's own work (AUDIT-0): its service principal (no issuer, the process's client id),
/// created the first time it is needed and then kept. A failed lookup is tried again on the next call.
/// </summary>
public sealed class SystemRequestOrigin : IRequestOrigin, IDisposable
{
  private readonly IServiceScopeFactory _scopes;
  private readonly string _clientId;
  private readonly string _displayName;
  private readonly SemaphoreSlim _gate = new(1, 1);
  private Actor? _actor;

  /// <summary>Creates the origin.</summary>
  /// <param name="scopes">Gives the scope the principal is looked up in.</param>
  /// <param name="clientId">The process's client id, e.g. <see cref="SystemProcesses.Worker"/>.</param>
  /// <param name="displayName">The principal's display name.</param>
  /// <exception cref="ArgumentNullException"><paramref name="scopes"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="clientId"/> or <paramref name="displayName"/> is blank.</exception>
  public SystemRequestOrigin(IServiceScopeFactory scopes, string clientId, string displayName)
  {
    ArgumentNullException.ThrowIfNull(scopes);
    ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
    ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
    _scopes = scopes;
    _clientId = clientId;
    _displayName = displayName;
  }

  /// <inheritdoc />
  public async Task<Actor> GetActorAsync(CancellationToken ct = default)
  {
    if (_actor is { } known)
    {
      return known;
    }

    await _gate.WaitAsync(ct);
    try
    {
      if (_actor is null)
      {
        await using (AsyncServiceScope scope = _scopes.CreateAsyncScope())
        {
          IPrincipalRepository principals = scope.ServiceProvider.GetRequiredService<IPrincipalRepository>();
          Principal principal = await principals.ResolveServiceAsync(null, _clientId, _displayName, ct);
          _actor = Actor.ForSystem(principal.Id);
        }
      }

      return _actor;
    }
    finally
    {
      _gate.Release();
    }
  }

  /// <inheritdoc />
  public void Dispose() => _gate.Dispose();
}