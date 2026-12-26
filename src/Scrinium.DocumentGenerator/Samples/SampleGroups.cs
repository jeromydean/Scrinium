namespace Scrinium.DocumentGenerator.Samples;

/// <summary>The department groups of the dev realm; names and ids are those in docker/keycloak/import.</summary>
public static class SampleGroups
{
  /// <summary>Engineering.</summary>
  public static SampleGroup Engineering { get; } = new("engineering", "0b1c4d2e-0000-4000-8000-000000000a03");

  /// <summary>Finance.</summary>
  public static SampleGroup Finance { get; } = new("finance", "0b1c4d2e-0000-4000-8000-000000000a04");

  /// <summary>Legal.</summary>
  public static SampleGroup Legal { get; } = new("legal", "0b1c4d2e-0000-4000-8000-000000000a05");

  /// <summary>Clinical staff.</summary>
  public static SampleGroup Clinical { get; } = new("clinical", "0b1c4d2e-0000-4000-8000-000000000a06");

  /// <summary>Insurance claims.</summary>
  public static SampleGroup Claims { get; } = new("claims", "0b1c4d2e-0000-4000-8000-000000000a07");

  /// <summary>Auditors.</summary>
  public static SampleGroup Auditors { get; } = new("auditors", "0b1c4d2e-0000-4000-8000-000000000a08");

  /// <summary>Every group above.</summary>
  public static IReadOnlyList<SampleGroup> All { get; } = [Engineering, Finance, Legal, Clinical, Claims, Auditors];
}