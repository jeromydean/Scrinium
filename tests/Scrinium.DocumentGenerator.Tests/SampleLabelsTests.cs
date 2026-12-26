using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SampleLabelsTests
{
  private const int Count = 3000;

  private static readonly SampleDocument[] Bundles = [.. SampleCorpus.Enumerate(1, Count, fast: true).Where(d => d.CreatesBundle)];

  [Fact]
  public void For_SameSeedAndDocument_GivesTheSameLabels()
  {
    foreach (SampleDocument document in Bundles.Take(200))
    {
      SampleLabelSet first = SampleLabels.For(1, document);
      SampleLabelSet second = SampleLabels.For(1, document);

      Assert.Equal(first.TypeName, second.TypeName);
      Assert.Equal(first.TagNames, second.TagNames);
      Assert.Equal(first.AccessTagNames, second.AccessTagNames);
    }
  }

  [Fact]
  public void For_ManyBundles_KeepsTheShares()
  {
    SampleLabelSet[] labels = [.. Bundles.Select(d => SampleLabels.For(1, d))];

    Assert.InRange(labels.Count(l => l.TypeName is null) / (double)labels.Length, 0.07, 0.13);
    Assert.InRange(labels.Count(l => l.TagNames.Count > 0) / (double)labels.Length, 0.56, 0.64);
    Assert.InRange(labels.Count(l => l.AccessTagNames.Count > 0) / (double)labels.Length, 0.30, 0.40);
    Assert.All(labels, l => Assert.InRange(l.TagNames.Count, 0, 2));
    Assert.All(labels, l => Assert.InRange(l.AccessTagNames.Count, 0, 2));
    Assert.Equal(SampleLabels.TypeNames.Order(), labels.Select(l => l.TypeName).OfType<string>().Distinct().Order());
    Assert.Equal(SampleLabels.Tags.Select(t => t.Name).Order(), labels.SelectMany(l => l.TagNames).Distinct().Order());
    Assert.Equal(SampleLabels.AccessTags.Select(t => t.Name).Order(), labels.SelectMany(l => l.AccessTagNames).Distinct().Order());
  }

  [Fact]
  public void For_AccessTags_GoOnlyOnTheirKindsWithAtMostOneReviewTag()
  {
    foreach (SampleDocument document in Bundles)
    {
      IReadOnlyList<string> names = SampleLabels.For(1, document).AccessTagNames;

      Assert.All(names, name => Assert.Contains(document.Kind, SampleLabels.AccessTags.Single(t => t.Name == name).Kinds));
      Assert.InRange(names.Count(name => name != "External audit"), 0, 1);
    }
  }

  [Fact]
  public void For_PaidAndUnpaid_AreOnlyOnInvoicesAndNeverTogether()
  {
    foreach (SampleDocument document in Bundles)
    {
      IReadOnlyList<string> tags = SampleLabels.For(1, document).TagNames;
      int payment = tags.Count(t => t is SampleLabels.Paid or SampleLabels.Unpaid);

      Assert.InRange(payment, 0, document.Kind == SampleKind.Invoice ? 1 : 0);
      Assert.Equal(tags.Count, tags.Distinct().Count());
    }
  }

  [Fact]
  public void TypeOf_EveryKind_IsAListedType()
  {
    Assert.All(Enum.GetValues<SampleKind>(), kind => Assert.Contains(SampleLabels.TypeOf(kind), SampleLabels.TypeNames));
    Assert.Throws<ArgumentOutOfRangeException>(() => SampleLabels.TypeOf((SampleKind)999));
  }
}