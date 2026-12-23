using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A tag on a bundle (POC-5): one row per bundle and tag, with who added it and when.</summary>
public sealed class BundleTag
{
  private BundleTag()
  {
  }

  /// <summary>The bundle.</summary>
  public Identity BundleId { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>The tag.</summary>
  public Identity TagId { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>When it was added.</summary>
  public DateTimeOffset AddedAt { get; private set; }

  /// <summary>The principal who added it.</summary>
  public Identity AddedBy { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>Creates the row.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  public static BundleTag Create(Identity bundleId, Identity tagId, DateTimeOffset at, Identity addedBy)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(tagId);
    ArgumentNullException.ThrowIfNull(addedBy);
    return new BundleTag { BundleId = bundleId, TagId = tagId, AddedAt = at, AddedBy = addedBy };
  }
}