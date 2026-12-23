using Scrinium.Core.Interfaces;

namespace Scrinium.Core.Audit;

/// <summary>An origin that always names the same actor: a one-off tool's system actor, or a test's.</summary>
public sealed class FixedRequestOrigin : IRequestOrigin
{
  private readonly Task<Actor> _actor;

  /// <summary>Creates the origin.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="actor"/> is null.</exception>
  public FixedRequestOrigin(Actor actor)
  {
    ArgumentNullException.ThrowIfNull(actor);
    _actor = Task.FromResult(actor);
    Actor = actor;
  }

  /// <summary>The actor this origin names.</summary>
  public Actor Actor { get; }

  /// <inheritdoc />
  public Task<Actor> GetActorAsync(CancellationToken ct = default) => _actor;
}