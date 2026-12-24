using Scrinium.Client.Api;
using Scrinium.DocumentGenerator.Load;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SearchQueryMixTests
{
  [Fact]
  public void Next_SameSeed_GivesTheSameActions()
  {
    Assert.Equal(Take(3, 1000), Take(3, 1000));
    Assert.NotEqual(Take(3, 1000), Take(4, 1000));
  }

  [Fact]
  public void Next_ManyActions_EveryKindAndExtraHasItsShare()
  {
    SearchAction[] actions = Take(1, 10_000);

    double Share(Func<SearchAction, bool> chosen) => actions.Count(chosen) / (double)actions.Length;
    Assert.Equal(0.50, Share(a => a.Kind == SearchActionKind.Word), 0.05);
    Assert.Equal(0.20, Share(a => a.Kind == SearchActionKind.Expected), 0.05);
    Assert.Equal(0.15, Share(a => a.Kind == SearchActionKind.TwoWords), 0.05);
    Assert.Equal(0.10, Share(a => a.Kind == SearchActionKind.Marker), 0.05);
    Assert.InRange(Share(a => a.Kind == SearchActionKind.Browse), 0.001, 0.10);
    Assert.Equal(0.25, Share(a => a.LoadsNextPage), 0.05);
    Assert.InRange(Share(a => a.OpensSimilar), 0.001, 0.10);
  }

  [Fact]
  public void Next_ManyActions_QueriesComeOnlyFromTheSampleSet()
  {
    HashSet<string> words = new(
      SampleVocabulary.Topics.Concat(SampleVocabulary.Services).Concat(SampleVocabulary.Drugs).SelectMany(p => p.Split(' ')),
      StringComparer.Ordinal);
    HashSet<string> expected = new(SampleCore.ExpectedSearches(SampleCore.Size).Select(s => s.Query), StringComparer.Ordinal);

    Assert.All(Take(1, 10_000), action => Assert.True(
      action.Kind switch
      {
        SearchActionKind.Word => words.Contains(action.Query),
        SearchActionKind.Expected => expected.Contains(action.Query),
        SearchActionKind.TwoWords => action.Query.Split(' ') is [string first, string second] && words.Contains(first) && words.Contains(second),
        SearchActionKind.Marker => action.Query == SampleVocabulary.Marker,
        _ => action.Query.Length == 0,
      },
      action.ToString()));
  }

  [Fact]
  public void Next_Browse_SortsNewestFirstAndOthersByRelevance()
  {
    Assert.All(Take(1, 1000), a => Assert.Equal(a.Kind == SearchActionKind.Browse ? SearchSort.UploadedNewest : SearchSort.Relevance, a.Sort));
  }

  private static SearchAction[] Take(int seed, int count)
  {
    SearchQueryMix mix = new(seed);
    return [.. Enumerable.Range(0, count).Select(_ => mix.Next())];
  }
}