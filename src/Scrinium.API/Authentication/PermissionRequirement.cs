using Microsoft.AspNetCore.Authorization;

namespace Scrinium.API.Authentication;

/// <summary>Met when the caller holds any of <see cref="AnyOf"/> (POC-3 slice 2).</summary>
public sealed class PermissionRequirement : IAuthorizationRequirement
{
  /// <summary>Creates the requirement.</summary>
  /// <exception cref="ArgumentException">No permission is given.</exception>
  public PermissionRequirement(IReadOnlyList<string> anyOf)
  {
    ArgumentNullException.ThrowIfNull(anyOf);
    if (anyOf.Count == 0)
    {
      throw new ArgumentException("At least one permission is required.", nameof(anyOf));
    }

    AnyOf = anyOf;
  }

  /// <summary>The permissions, any of which meets the requirement.</summary>
  public IReadOnlyList<string> AnyOf { get; }
}