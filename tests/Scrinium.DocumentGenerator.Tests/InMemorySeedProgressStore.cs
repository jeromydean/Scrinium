using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

/// <summary>Keeps seed progress in memory and records every save.</summary>
public sealed class InMemorySeedProgressStore : ISeedProgressStore
{
  private readonly List<SeedProgress> _saves = [];

  /// <summary>The progress a load returns.</summary>
  public SeedProgress? Current { get; set; }

  /// <summary>Every saved progress, in order.</summary>
  public IReadOnlyList<SeedProgress> Saves => _saves;

  /// <inheritdoc />
  public Task<SeedProgress?> LoadAsync(int seed, CancellationToken cancellationToken) =>
    Task.FromResult(Current?.Seed == seed ? Current : null);

  /// <inheritdoc />
  public Task SaveAsync(SeedProgress progress, CancellationToken cancellationToken)
  {
    _saves.Add(progress);
    Current = progress;
    return Task.CompletedTask;
  }
}