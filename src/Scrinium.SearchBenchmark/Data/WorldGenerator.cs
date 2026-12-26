using System.Globalization;
using Scrinium.Core.Security;

namespace Scrinium.SearchBenchmark.Data;

/// <summary>
/// Generates the <see cref="BenchWorld"/> for a <see cref="DataShape"/>. Deterministic: one
/// <see cref="Random"/> seeded from <see cref="DataShape.Seed"/> makes every choice in a fixed order.
/// </summary>
public static class WorldGenerator
{
  /// <summary>The role granted on every container and every bundle override (the everything profile).</summary>
  public const string AdminToken = "role_admin";

  /// <summary>The first bundle's creation time; each next bundle is <see cref="BundleSpacing"/> later.</summary>
  public static readonly DateTimeOffset FirstBundleAt = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

  /// <summary>The time between two bundles' creation.</summary>
  public static readonly TimeSpan BundleSpacing = TimeSpan.FromSeconds(30);

  private const double BundleSizeSigma = 1.0;
  private const int MaxContainerTokens = 5;
  private const int MaxUserGroups = 3;
  private const int MaxOverrideTokens = 3;
  private const double WideRoleContainerShare = 0.5;
  private const double UserTokenOverrideShare = 1.0 / 3;

  /// <summary>The department token for number <paramref name="index"/>.</summary>
  public static string Department(int index) => "dept_d" + index.ToString("D3", CultureInfo.InvariantCulture);

  /// <summary>The role token for number <paramref name="index"/>; the first <see cref="DataShape.WideRoles"/> are the wide ones.</summary>
  public static string Role(int index) => "role_r" + index.ToString("D3", CultureInfo.InvariantCulture);

  /// <summary>Generates the world.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="shape"/> is null.</exception>
  /// <exception cref="ArgumentException">The shape is invalid (see <see cref="DataShape.Validate"/>).</exception>
  public static BenchWorld Generate(DataShape shape)
  {
    ArgumentNullException.ThrowIfNull(shape);
    shape.Validate();

    Random random = new(shape.Seed);
    string[] departments = Enumerable.Range(0, shape.Departments).Select(Department).ToArray();
    string[] wideRoles = Enumerable.Range(0, shape.WideRoles).Select(Role).ToArray();
    string[] regularRoles = Enumerable.Range(shape.WideRoles, shape.Roles - shape.WideRoles).Select(Role).ToArray();
    string[] groups = [.. departments, .. regularRoles];

    List<BenchContainer> containers = GenerateContainers(shape, random, groups, wideRoles);
    List<BenchUser> users = GenerateUsers(shape, random, departments, regularRoles, wideRoles);
    List<BenchBundle> bundles = GenerateBundles(shape, random, groups, users);
    return new BenchWorld(shape, new Vocabulary(shape.VocabularySize, shape.ZipfExponent), containers, bundles, users);
  }

  private static List<BenchContainer> GenerateContainers(DataShape shape, Random random, string[] groups, string[] wideRoles)
  {
    List<BenchContainer> containers = new(shape.Containers);
    for (int i = 0; i < shape.Containers; i++)
    {
      List<string> tokens = Pick(random, groups, random.Next(1, MaxContainerTokens + 1));
      foreach (string wide in wideRoles)
      {
        if (random.NextDouble() < WideRoleContainerShare)
        {
          tokens.Add(wide);
        }
      }

      tokens.Add(AdminToken);
      containers.Add(new BenchContainer(i, "cont_" + i.ToString("D4", CultureInfo.InvariantCulture), tokens));
    }

    return containers;
  }

  private static List<BenchUser> GenerateUsers(DataShape shape, Random random, string[] departments, string[] regularRoles, string[] wideRoles)
  {
    List<BenchUser> users = new(shape.Users);
    for (int i = 0; i < shape.Users; i++)
    {
      List<string> tokens = [UserToken(shape.Seed, StableHash.Purpose.User, i)];
      tokens.AddRange(Pick(random, departments, random.Next(1, MaxUserGroups + 1)));
      tokens.AddRange(Pick(random, regularRoles, random.Next(1, MaxUserGroups + 1)));
      if (wideRoles.Length > 0 && random.NextDouble() < shape.WideRoleUserShare)
      {
        tokens.Add(wideRoles[random.Next(wideRoles.Length)]);
      }

      if (random.NextDouble() < shape.AdminUserShare)
      {
        tokens.Add(AdminToken);
      }

      users.Add(new BenchUser(i, tokens));
    }

    return users;
  }

  private static List<BenchBundle> GenerateBundles(DataShape shape, Random random, string[] groups, List<BenchUser> users)
  {
    double[] containerCumulative = ZipfCumulative(shape.Containers);
    double mu = Math.Log(shape.MeanBundleSize) - (BundleSizeSigma * BundleSizeSigma / 2);
    List<BenchBundle> bundles = new((int)Math.Min(int.MaxValue, (shape.Sheets / shape.MeanBundleSize) + 16));
    long sheets = 0;
    bool anyLong = false;
    while (sheets < shape.Sheets)
    {
      int index = bundles.Count;
      double normal = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
      int size = (int)Math.Clamp(Math.Round(Math.Exp(mu + (BundleSizeSigma * normal))), 1, shape.MaxBundleSize);
      if (StableHash.Draw(shape.Seed, StableHash.Purpose.LongBundle, index) < shape.LongBundleShare)
      {
        // Drawn from the hash, not from random, so the other bundles stay the same with or without long ones.
        double length = StableHash.Draw(shape.Seed, StableHash.Purpose.LongBundle, index, 1);
        size = anyLong ? DataShape.LongBundleMinimum + (int)(length * (shape.MaxBundleSize - DataShape.LongBundleMinimum + 1)) : shape.MaxBundleSize;
        anyLong = true;
      }

      size = (int)Math.Min(size, shape.Sheets - sheets);

      int found = Array.BinarySearch(containerCumulative, random.NextDouble());
      int container = Math.Min(found >= 0 ? found : ~found, shape.Containers - 1);

      List<string>? overrideTokens = null;
      if (random.NextDouble() < shape.OverrideShare)
      {
        int count = random.Next(1, MaxOverrideTokens + 1);
        overrideTokens = [];
        if (random.NextDouble() < UserTokenOverrideShare)
        {
          overrideTokens.Add(users[random.Next(users.Count)].UserToken);
          count--;
        }

        overrideTokens.AddRange(Pick(random, groups, count));
        overrideTokens.Add(AdminToken);
      }

      long createdMs = (FirstBundleAt + (BundleSpacing * index)).ToUnixTimeMilliseconds();
      Guid id = StableHash.Uuid7(shape.Seed, StableHash.Purpose.Bundle, index, 0, createdMs);
      bundles.Add(new BenchBundle(index, id, container, size, sheets, overrideTokens));
      sheets += size;
    }

    return bundles;
  }

  /// <summary>A <c>user_</c> token with a 32-hex-digit subject.</summary>
  public static string UserToken(int seed, StableHash.Purpose purpose, long index, long subIndex = 0) =>
    "user_" + StableHash.Hex(seed, purpose, index, subIndex * 2);

  // Container i gets weight 1/(i+1): a few large containers, many small ones.
  private static double[] ZipfCumulative(int count)
  {
    double[] cumulative = new double[count];
    double total = 0;
    for (int i = 0; i < count; i++)
    {
      total += 1.0 / (i + 1);
      cumulative[i] = total;
    }

    for (int i = 0; i < count; i++)
    {
      cumulative[i] /= total;
    }

    cumulative[count - 1] = 1.0;
    return cumulative;
  }

  private static List<string> Pick(Random random, string[] from, int count)
  {
    List<string> picked = new(count);
    while (picked.Count < Math.Min(count, from.Length))
    {
      string candidate = from[random.Next(from.Length)];
      if (!picked.Contains(candidate, StringComparer.Ordinal))
      {
        picked.Add(candidate);
      }
    }

    return picked;
  }
}