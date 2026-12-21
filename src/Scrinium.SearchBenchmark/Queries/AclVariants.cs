namespace Scrinium.SearchBenchmark.Queries;

/// <summary>Names of the <see cref="AclVariant"/> values for the report and the command line.</summary>
public static class AclVariants
{
  /// <summary>Every variant, in report order.</summary>
  public static IReadOnlyList<AclVariant> All { get; } = [AclVariant.BundleJoin, AclVariant.ContainerIds, AclVariant.SheetTokens, AclVariant.ContainerJoin, AclVariant.SheetTokensCached, AclVariant.ContainerIdsCached];

  /// <summary>The variant's letter: A to F.</summary>
  public static string Letter(this AclVariant variant) => variant switch
  {
    AclVariant.BundleJoin => "A",
    AclVariant.ContainerIds => "B",
    AclVariant.SheetTokens => "C",
    AclVariant.ContainerJoin => "D",
    AclVariant.SheetTokensCached => "E",
    AclVariant.ContainerIdsCached => "F",
    _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown variant."),
  };

  /// <summary>The variant's letter and a short name, e.g. <c>A: bundle join</c>.</summary>
  public static string Label(this AclVariant variant) => variant switch
  {
    AclVariant.BundleJoin => "A: bundle join",
    AclVariant.ContainerIds => "B: container ids",
    AclVariant.SheetTokens => "C: tokens on sheets",
    AclVariant.ContainerJoin => "D: container join",
    AclVariant.SheetTokensCached => "E: tokens on sheets, cached per token",
    AclVariant.ContainerIdsCached => "F: container ids, cached per container",
    _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown variant."),
  };
}