using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Data;

/// <summary>
/// The pages that hold each of a few words, read from the generated text itself, so the answers of the index can be
/// checked against it.
/// </summary>
public sealed class WordPages
{
  private readonly Dictionary<string, HashSet<PageRef>> _pages;
  private readonly HashSet<PageRef> _phrasePages;

  private WordPages(Dictionary<string, HashSet<PageRef>> pages, HashSet<PageRef> phrasePages)
  {
    _pages = pages;
    _phrasePages = phrasePages;
  }

  /// <summary>Reads every page of <paramref name="world"/> and notes where <paramref name="words"/> are.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static WordPages Read(BenchWorld world, BenchDocuments documents, IEnumerable<string> words)
  {
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(documents);
    ArgumentNullException.ThrowIfNull(words);

    Dictionary<string, HashSet<PageRef>> pages = words.Distinct(StringComparer.Ordinal).ToDictionary(w => w, _ => new HashSet<PageRef>(), StringComparer.Ordinal);
    HashSet<PageRef> phrasePages = [];
    object gate = new();
    Parallel.ForEach(
      world.Bundles,
      () => new List<(string Word, PageRef Page)>(),
      (bundle, _, found) =>
      {
        for (int page = 0; page < bundle.SheetCount; page++)
        {
          PageRef reference = new(bundle.Index, page);
          foreach (string word in documents.PageTextOf(bundle, page).Split(' '))
          {
            if (pages.ContainsKey(word))
            {
              found.Add((word, reference));
            }
          }
        }

        return found;
      },
      found =>
      {
        lock (gate)
        {
          foreach ((string word, PageRef page) in found)
          {
            pages[word].Add(page);
          }
        }
      });

    foreach (BenchBundle bundle in world.Bundles)
    {
      if (PlantedPairs.For(world.Shape, bundle) is { Placement: PlantedPlacement.SamePage } planted)
      {
        phrasePages.Add(new PageRef(bundle.Index, planted.FirstPage));
      }
    }

    return new WordPages(pages, phrasePages);
  }

  /// <summary>What <paramref name="query"/> finds. A phrase must be a planted pair.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
  /// <exception cref="ArgumentException">The query is blank, or has a word that wasn't read.</exception>
  public ExpectedMatches Match(BundleQuery query)
  {
    ArgumentNullException.ThrowIfNull(query);
    if (query.IsBlank)
    {
      throw new ArgumentException("A blank query matches every bundle.", nameof(query));
    }

    List<HashSet<PageRef>> required = query.Required.Select(PagesOf).ToList();
    if (query.IsPhrase)
    {
      required = [required.Aggregate(_phrasePages, Intersect)];
    }

    HashSet<PageRef> together = required.Aggregate(Intersect);
    HashSet<PageRef> excluded = query.Excluded.SelectMany(PagesOf).ToHashSet();
    HashSet<int> excludedBundles = BundlesOf(excluded);
    HashSet<int> whole = required.Select(BundlesOf).Aggregate((a, b) => a.Where(b.Contains).ToHashSet());

    return new ExpectedMatches(
      whole.Where(b => !excludedBundles.Contains(b)).Order().ToList(),
      BundlesOf(together.Where(p => !excluded.Contains(p))).Order().ToList(),
      BundlesOf(together),
      required.SelectMany(p => p).Distinct().GroupBy(p => p.Bundle).ToDictionary(g => g.Key, g => g.Count()));
  }

  private HashSet<PageRef> PagesOf(string word) =>
    _pages.TryGetValue(word, out HashSet<PageRef>? pages) ? pages : throw new ArgumentException($"The word '{word}' wasn't read.", nameof(word));

  private static HashSet<PageRef> Intersect(HashSet<PageRef> a, HashSet<PageRef> b) => a.Where(b.Contains).ToHashSet();

  private static HashSet<int> BundlesOf(IEnumerable<PageRef> pages) => pages.Select(p => p.Bundle).ToHashSet();
}