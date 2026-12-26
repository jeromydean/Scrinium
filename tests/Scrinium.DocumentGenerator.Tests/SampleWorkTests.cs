using System.Globalization;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SampleWorkTests
{
  private static readonly DateOnly Today = new(2026, 12, 26);

  private static readonly (SampleDocument Document, SampleLabelSet Labels, SampleWorkSet Work)[] Bundles =
  [
    .. SampleCorpus.Enumerate(1, 3000, fast: true).Where(d => d.CreatesBundle).Select(d =>
    {
      SampleLabelSet labels = SampleLabels.For(1, d);
      return (d, labels, SampleWork.For(1, d, labels, Today));
    }),
  ];

  [Fact]
  public void For_SameSeedDocumentAndDay_GivesTheSameValues() =>
    Assert.All(Bundles.Take(200), b => Assert.Equal(b.Work, SampleWork.For(1, b.Document, b.Labels, Today)));

  [Fact]
  public void For_Status_IsOneOfTheTypesOwn()
  {
    Assert.All(Bundles, b => Assert.Equal(SampleWork.StatusesOf(b.Labels.TypeName).Count > 0, b.Work.StatusName is not null));
    Assert.All(Bundles.Where(b => b.Work.StatusName is not null), b => Assert.Contains(b.Work.StatusName ?? string.Empty, SampleWork.StatusesOf(b.Labels.TypeName)));
    Assert.Equal(SampleWork.Statuses.Select(s => s.Name).Order(), Bundles.Select(b => b.Work.StatusName).OfType<string>().Distinct().Order());
  }

  [Fact]
  public void For_PaidUnpaidAndNeedsSignature_AreNeverContradicted()
  {
    foreach ((_, SampleLabelSet labels, SampleWorkSet work) in Bundles.Where(b => b.Work.StatusName is not null))
    {
      bool closed = SampleWork.Statuses.Single(s => s.Name == work.StatusName).IsClosed;
      if (labels.TagNames.Contains(SampleLabels.Paid))
      {
        Assert.Equal(SampleLabels.Paid, work.StatusName);
      }
      else if (labels.TagNames.Contains(SampleLabels.Unpaid) || labels.TagNames.Contains("Needs signature"))
      {
        Assert.False(closed, work.StatusName);
      }
    }
  }

  [Fact]
  public void For_Dates_MatchTheText()
  {
    foreach ((SampleDocument document, _, SampleWorkSet work) in Bundles)
    {
      string day = work.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
      Assert.True(document.AllLines.Any(line => line.Contains(day, StringComparison.Ordinal)), document.Number + " " + document.Kind + " " + day + " " + string.Join(" | ", document.AllLines.Take(9)));
      if (document.Kind is SampleKind.Invoice or SampleKind.PurchaseOrder && work.StatusName is not null)
      {
        string due = work.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "no due date";
        Assert.Contains(document.AllLines, line => line.Contains(due, StringComparison.Ordinal));
      }
    }
  }

  [Fact]
  public void For_ManyBundles_HasSomethingForEveryFilter()
  {
    HashSet<string> closed = [.. SampleWork.Statuses.Where(s => s.IsClosed).Select(s => s.Name)];
    DateOnly[] open = [.. Bundles.Where(b => b.Work.StatusName is null || !closed.Contains(b.Work.StatusName)).Select(b => b.Work.DueDate).OfType<DateOnly>()];

    Assert.Contains(open, d => d < Today);
    Assert.Contains(open, d => d == Today);
    Assert.Contains(open, d => d > Today && d <= Today.AddDays(7));
    Assert.Contains(open, d => d > Today.AddDays(7));
    Assert.Contains(Bundles, b => b.Work.ExpiresDate < Today);
    Assert.Contains(Bundles, b => b.Work.ExpiresDate >= Today);
    Assert.Contains(Bundles, b => b.Work.StatusName is null && b.Work.Assignee is not null);
    Assert.Equal(["admin", "claims", "finance", "legal", "user"], Bundles.Select(b => b.Work.Assignee).OfType<string>().Distinct().Order());
  }

  [Fact]
  public void For_AssignedToAGroup_TheGroupCanChangeTheDocument()
  {
    foreach ((_, SampleLabelSet labels, SampleWorkSet work) in Bundles.Where(b => b.Work.Assignee is not (null or SampleWork.User or SampleWork.Admin)))
    {
      Assert.Contains(
        SampleLabels.AccessTags.Where(t => labels.AccessTagNames.Contains(t.Name)).SelectMany(t => t.Grants),
        g => g.Group.Name == work.Assignee && g.Level == SampleLabels.Write);
    }
  }
}