using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5b slice 5: the "Routed to me" toggle at the top of the filter panel's Tags section.
public sealed class SearchFiltersRoutedToMeTests
{
  [Fact]
  public void SetRouting_NoRoutedTag_DisablesTheToggleWithTheReason()
  {
    SearchFiltersViewModel filters = new();

    filters.SetRouting(false);

    Assert.False(filters.IsRoutedToMeEnabled);
    Assert.Equal(SearchFiltersViewModel.NoRoutedTagsText, filters.RoutedToMeTooltip);
  }

  [Fact]
  public void SetRouting_RoutedTag_EnablesTheToggle()
  {
    SearchFiltersViewModel filters = new();

    filters.SetRouting(true);

    Assert.True(filters.IsRoutedToMeEnabled);
    Assert.Equal(SearchFiltersViewModel.RoutedToMeTip, filters.RoutedToMeTooltip);
  }

  [Fact]
  public void RoutedToMe_On_CountsAsAFilterAppliesAtOnceAndIsSent()
  {
    SearchFiltersViewModel filters = new();
    filters.SetRouting(true);
    int applied = 0;
    filters.AppliesAtOnceChanged += (_, _) => applied++;

    filters.RoutedToMe = true;

    Assert.Equal(1, applied);
    Assert.Equal(1, filters.ActiveCount);
    Assert.True(filters.TryBuild(new DateOnly(2026, 12, 23), out SearchFilters built, out _));
    Assert.True(built.RoutedToMe);
    Assert.Equal(["Routed to me"], SearchFilterChips.For(filters).Select(c => c.Text));
  }

  [Fact]
  public void Remove_RoutedToMe_TurnsItOff()
  {
    SearchFiltersViewModel filters = new();
    filters.SetRouting(true);
    filters.RoutedToMe = true;

    filters.Remove(SearchFilterKind.RoutedToMe);

    Assert.False(filters.RoutedToMe);
    Assert.Equal(0, filters.ActiveCount);
  }

  [Fact]
  public void RoutedToMe_OnWhenRoutingGoesAway_StaysSwitchableSoItCanBeTurnedOff()
  {
    SearchFiltersViewModel filters = new();
    filters.SetRouting(true);
    filters.RoutedToMe = true;

    filters.SetRouting(false);

    Assert.True(filters.IsRoutedToMeEnabled);
  }

  [Fact]
  public void SetLists_AccessTag_OptionShowsTheShieldAndItsGrants()
  {
    SearchFiltersViewModel filters = new();
    TagSummary coding = new(Guid.NewGuid(), "Coding", "teal", null, false, TagKinds.Access);
    TagSummary finance = new(Guid.NewGuid(), "Finance", "blue", null, false);

    filters.SetLists([], [coding, finance], _ => "Access tag: Engineering gets Write while this tag is on");

    MetadataFilterOption access = filters.TagOptions.Single(o => o.Name == "Coding");
    Assert.True(access.IsAccess);
    Assert.Equal("Access tag: Engineering gets Write while this tag is on", access.TipText);
    MetadataFilterOption plain = filters.TagOptions.Single(o => o.Name == "Finance");
    Assert.False(plain.IsAccess);
    Assert.Equal("Finance", plain.TipText);
  }
}