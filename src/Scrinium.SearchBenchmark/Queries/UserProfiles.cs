using Scrinium.SearchBenchmark.Data;

namespace Scrinium.SearchBenchmark.Queries;

/// <summary>Sorts users into <see cref="UserProfile"/>s by what they may see.</summary>
public static class UserProfiles
{
  /// <summary>Every profile, in report order.</summary>
  public static IReadOnlyList<UserProfile> All { get; } = [UserProfile.Narrow, UserProfile.Medium, UserProfile.Broad, UserProfile.Everything];

  /// <summary>The profile a user who sees <paramref name="visible"/> of <paramref name="total"/> bundles belongs to, or <c>null</c> for none.</summary>
  public static UserProfile? Classify(int visible, int total)
  {
    if (total <= 0 || visible <= 0)
    {
      return null;
    }

    if (visible >= total)
    {
      return UserProfile.Everything;
    }

    double share = (double)visible / total;
    return share switch
    {
      <= 0.005 => UserProfile.Narrow,
      >= 0.025 and <= 0.10 => UserProfile.Medium,
      >= 0.30 and <= 0.70 => UserProfile.Broad,
      _ => null,
    };
  }

  /// <summary>The users of each profile, in user order; a profile without users maps to an empty list.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
  public static IReadOnlyDictionary<UserProfile, IReadOnlyList<BenchUser>> Select(BenchWorld world)
  {
    ArgumentNullException.ThrowIfNull(world);
    Dictionary<UserProfile, List<BenchUser>> pools = All.ToDictionary(p => p, _ => new List<BenchUser>());
    foreach (BenchUser user in world.Users)
    {
      if (Classify(world.VisibleBundleCount(user.Tokens), world.Bundles.Count) is UserProfile profile)
      {
        pools[profile].Add(user);
      }
    }

    return pools.ToDictionary(p => p.Key, p => (IReadOnlyList<BenchUser>)p.Value);
  }

  /// <summary>The label of a profile, e.g. <c>narrow (≤ 0.5%)</c>.</summary>
  public static string Label(this UserProfile profile) => profile switch
  {
    UserProfile.Narrow => "narrow (≤ 0.5%)",
    UserProfile.Medium => "medium (~5%)",
    UserProfile.Broad => "broad (~50%)",
    UserProfile.Everything => "everything (100%)",
    _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unknown profile."),
  };
}