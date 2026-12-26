namespace Scrinium.DocumentGenerator.Samples;

/// <summary>An Access tag of the sample set: what it gives whom, and which documents it goes on.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its palette colour's name.</param>
/// <param name="Grants">What it gives which groups.</param>
/// <param name="AddedBy">The groups that may add it without Manage.</param>
/// <param name="RemovedBy">The groups that may remove it without Manage.</param>
/// <param name="Kinds">The kinds of document it goes on.</param>
/// <param name="Share">The share of those documents that get it, 0 to 1.</param>
public sealed record SampleAccessTag(
  string Name,
  string Color,
  IReadOnlyList<SampleGrant> Grants,
  IReadOnlyList<SampleGroup> AddedBy,
  IReadOnlyList<SampleGroup> RemovedBy,
  IReadOnlyList<SampleKind> Kinds,
  double Share);