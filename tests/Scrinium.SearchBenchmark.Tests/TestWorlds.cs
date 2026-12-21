using Scrinium.SearchBenchmark.Data;

namespace Scrinium.SearchBenchmark.Tests;

// Small hand-built and generated worlds the tests share.
internal static class TestWorlds
{
  public static readonly DataShape SmallShape = new() { Sheets = 20_000, Users = 2000, Containers = 50, VocabularySize = 2000 };

  private static readonly Lazy<BenchWorld> Small = new(() => WorldGenerator.Generate(SmallShape));

  public static BenchWorld SmallGenerated => Small.Value;

  // Two containers: c0 grants dept_a, c1 grants dept_b. Bundle 0 and 1 in c0, bundle 2 in c1,
  // bundle 1 overridden to dept_b only.
  public static BenchWorld HandBuilt()
  {
    DataShape shape = new() { Sheets = 6, Users = 1, Containers = 2, VocabularySize = 100 };
    BenchContainer[] containers =
    [
      new(0, "cont_0000", ["dept_a"]),
      new(1, "cont_0001", ["dept_b"]),
    ];
    BenchBundle[] bundles =
    [
      new(0, Guid.Parse("00000000-0000-7000-8000-000000000000"), 0, 2, 0, null),
      new(1, Guid.Parse("00000000-0000-7000-8000-000000000001"), 0, 2, 2, ["dept_b"]),
      new(2, Guid.Parse("00000000-0000-7000-8000-000000000002"), 1, 2, 4, null),
    ];
    BenchUser[] users = [new(0, ["user_u", "dept_a"])];
    return new BenchWorld(shape, new Vocabulary(100, 1.0), containers, bundles, users);
  }
}