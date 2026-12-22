namespace Scrinium.DocumentGenerator.Samples;

/// <summary>Keeps a seed run's <see cref="SeedProgress"/> between runs.</summary>
public interface ISeedProgressStore
{
  /// <summary>The progress recorded for <paramref name="seed"/>, or <c>null</c> when there is none.</summary>
  Task<SeedProgress?> LoadAsync(int seed, CancellationToken cancellationToken);

  /// <summary>Records <paramref name="progress"/>, replacing what was recorded for its seed.</summary>
  Task SaveAsync(SeedProgress progress, CancellationToken cancellationToken);
}