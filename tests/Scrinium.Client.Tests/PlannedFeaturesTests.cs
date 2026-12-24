using System.Text.RegularExpressions;
using Scrinium.Client.Planned;

namespace Scrinium.Client.Tests;

public sealed partial class PlannedFeaturesTests
{
  [Fact]
  public void ToolTip_OnePlanItem_NamesThePartTheItemAndTheDescription()
  {
    PlannedFeature feature = new("Save this search", "Save the query and filters to run again", ["SEARCH-18"]);

    Assert.Equal("Coming soon: Save this search (SEARCH-18)\nSave the query and filters to run again", feature.ToolTip);
  }

  [Fact]
  public void ToolTip_TwoPlanItems_ListsBoth()
  {
    PlannedFeature feature = new("Tags", "Tags and the documents that carry them", ["LATER-1", "UI-22"]);

    Assert.Equal("LATER-1, UI-22", feature.PlanIdText);
    Assert.StartsWith("Coming soon: Tags (LATER-1, UI-22)\n", feature.ToolTip, StringComparison.Ordinal);
  }

  [Fact]
  public void AccessibleName_Always_IsTheNameAndComingSoon()
  {
    Assert.Equal("Save this search, coming soon", PlannedFeatures.SaveSearch.AccessibleName);
  }

  [Fact]
  public void Heading_Always_IsTheNameInCapitals()
  {
    Assert.Equal("SAVED SEARCHES", PlannedFeatures.SavedSearches.Heading);
  }

  [Fact]
  public void All_EveryEntry_HasANameADescriptionAndPlanIdsShapedLikePlanItems()
  {
    Assert.All(PlannedFeatures.All, feature =>
    {
      Assert.False(string.IsNullOrWhiteSpace(feature.Name));
      Assert.False(string.IsNullOrWhiteSpace(feature.Description));
      Assert.NotEmpty(feature.PlanIds);
      Assert.All(feature.PlanIds, id => Assert.Matches(PlanIdPattern(), id));
    });
  }

  [Fact]
  public void All_EveryStaticEntry_IsListedOnce()
  {
    List<PlannedFeature> declared = typeof(PlannedFeatures).GetProperties()
      .Where(p => p.PropertyType == typeof(PlannedFeature))
      .Select(p => p.GetValue(null))
      .OfType<PlannedFeature>()
      .ToList();

    Assert.Equal(declared.Count, PlannedFeatures.All.Count);
    Assert.All(declared, feature => Assert.Single(PlannedFeatures.All, f => ReferenceEquals(f, feature)));
  }

  // UI-18 and VIEW-2 shipped: zoom, fit, rotate, find, the OCR text, the Hits tab, matching pages and the rail's Open.
  // PREF-1 shipped the Preferences screen.
  [Theory]
  [InlineData("UI-18")]
  [InlineData("VIEW-2")]
  [InlineData("PREF-1")]
  public void All_AfterTheItemShipped_NamesItNoMore(string planId)
  {
    Assert.DoesNotContain(PlannedFeatures.All, feature => feature.PlanIds.Contains(planId));
  }

  // PREF-1 moved Settings' Personal entries to the Preferences screen; their items are still open.
  [Fact]
  public void PreferencesEntries_MovedFromSettings_KeepTheirTextsAndItems()
  {
    Assert.Equal(("Notifications", "Which events notify you, and how", "NOTIFY-1"), (PlannedFeatures.PreferencesNotifications.Name, PlannedFeatures.PreferencesNotifications.Description, PlannedFeatures.PreferencesNotifications.PlanIdText));
    Assert.Equal(("Saved searches", "Rename and delete your saved searches", "SEARCH-18"), (PlannedFeatures.PreferencesSavedSearches.Name, PlannedFeatures.PreferencesSavedSearches.Description, PlannedFeatures.PreferencesSavedSearches.PlanIdText));
    Assert.Contains(PlannedFeatures.PreferencesNotifications, PlannedFeatures.All);
    Assert.Contains(PlannedFeatures.PreferencesSavedSearches, PlannedFeatures.All);
  }

  [GeneratedRegex("^[A-Z]+-[0-9]+$")]
  private static partial Regex PlanIdPattern();
}