namespace Scrinium.SearchBenchmark.Data;

/// <summary>
/// The generated data the benchmark needs in memory: containers, bundles (not their sheets), users and
/// the vocabulary, and the answers to "what may this user see".
/// </summary>
public sealed class BenchWorld
{
  private readonly int[] _plainBundleCounts;
  private readonly List<BenchBundle> _overridden;
  private readonly int[][] _bundlesByContainer;

  /// <summary>Creates the world from generated parts (see <see cref="WorldGenerator"/>).</summary>
  /// <exception cref="ArgumentNullException">A part is null.</exception>
  /// <exception cref="ArgumentException">A bundle names a container that doesn't exist.</exception>
  public BenchWorld(
    DataShape shape,
    Vocabulary vocabulary,
    IReadOnlyList<BenchContainer> containers,
    IReadOnlyList<BenchBundle> bundles,
    IReadOnlyList<BenchUser> users)
  {
    ArgumentNullException.ThrowIfNull(shape);
    ArgumentNullException.ThrowIfNull(vocabulary);
    ArgumentNullException.ThrowIfNull(containers);
    ArgumentNullException.ThrowIfNull(bundles);
    ArgumentNullException.ThrowIfNull(users);

    Shape = shape;
    Vocabulary = vocabulary;
    Containers = containers;
    Bundles = bundles;
    Users = users;

    _plainBundleCounts = new int[containers.Count];
    _overridden = [];
    List<int>[] byContainer = Enumerable.Range(0, containers.Count).Select(_ => new List<int>()).ToArray();
    foreach (BenchBundle bundle in bundles)
    {
      if (bundle.ContainerIndex < 0 || bundle.ContainerIndex >= containers.Count)
      {
        throw new ArgumentException($"Bundle {bundle.Index} names container {bundle.ContainerIndex}, which doesn't exist.", nameof(bundles));
      }

      byContainer[bundle.ContainerIndex].Add(bundle.Index);
      if (bundle.IsOverridden)
      {
        _overridden.Add(bundle);
      }
      else
      {
        _plainBundleCounts[bundle.ContainerIndex]++;
      }

      TotalSheets += bundle.SheetCount;
    }

    _bundlesByContainer = byContainer.Select(list => list.ToArray()).ToArray();
  }

  /// <summary>The shape the world was generated from.</summary>
  public DataShape Shape { get; }

  /// <summary>The words of the page text.</summary>
  public Vocabulary Vocabulary { get; }

  /// <summary>The containers.</summary>
  public IReadOnlyList<BenchContainer> Containers { get; }

  /// <summary>The bundles, in index order.</summary>
  public IReadOnlyList<BenchBundle> Bundles { get; }

  /// <summary>The users.</summary>
  public IReadOnlyList<BenchUser> Users { get; }

  /// <summary>How many sheets the bundles hold together.</summary>
  public long TotalSheets { get; }

  /// <summary>How many bundles have their own tokens.</summary>
  public int OverriddenBundleCount => _overridden.Count;

  /// <summary>The indexes of the bundles in container <paramref name="containerIndex"/>.</summary>
  public IReadOnlyList<int> BundlesIn(int containerIndex) => _bundlesByContainer[containerIndex];

  /// <summary>The tokens that grant a bundle: its own when it has them (they replace the container's), else its container's.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  public IReadOnlyList<string> EffectiveTokens(BenchBundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    return bundle.OverrideTokens ?? Containers[bundle.ContainerIndex].Tokens;
  }

  /// <summary>The containers whose ACL grants one of <paramref name="tokens"/> (variant B's list, which the API would read from PostgreSQL).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public IReadOnlyList<BenchContainer> GrantingContainers(IEnumerable<string> tokens)
  {
    HashSet<string> set = ToSet(tokens);
    return Containers.Where(c => Grants(c.Tokens, set)).ToList();
  }

  /// <summary>Whether a user with <paramref name="tokens"/> may see <paramref name="bundle"/>.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public bool CanSee(BenchBundle bundle, IEnumerable<string> tokens) => Grants(EffectiveTokens(bundle), ToSet(tokens));

  /// <summary>How many bundles a user with <paramref name="tokens"/> may see.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public int VisibleBundleCount(IEnumerable<string> tokens)
  {
    HashSet<string> set = ToSet(tokens);
    int count = 0;
    foreach (BenchContainer container in Containers)
    {
      if (Grants(container.Tokens, set))
      {
        count += _plainBundleCounts[container.Index];
      }
    }

    foreach (BenchBundle bundle in _overridden)
    {
      if (Grants(bundle.OverrideTokens!, set))
      {
        count++;
      }
    }

    return count;
  }

  /// <summary>The share of all bundles a user with <paramref name="tokens"/> may see, from 0 to 1.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public double VisibleShare(IEnumerable<string> tokens) =>
    Bundles.Count == 0 ? 0 : (double)VisibleBundleCount(tokens) / Bundles.Count;

  /// <summary>The bundles a user with <paramref name="tokens"/> may see, in index order (walks every bundle).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public IReadOnlyList<BenchBundle> VisibleBundles(IEnumerable<string> tokens)
  {
    HashSet<string> set = ToSet(tokens);
    return Bundles.Where(b => Grants(EffectiveTokens(b), set)).ToList();
  }

  private static HashSet<string> ToSet(IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    return new HashSet<string>(tokens, StringComparer.Ordinal);
  }

  private static bool Grants(IReadOnlyList<string> granted, HashSet<string> tokens)
  {
    foreach (string token in granted)
    {
      if (tokens.Contains(token))
      {
        return true;
      }
    }

    return false;
  }
}