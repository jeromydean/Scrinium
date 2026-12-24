using Moq;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// PREF-1: the one owner of the machine's preferences.
public sealed class LocalPreferencesServiceTests
{
  private readonly Mock<ILocalPreferencesStore> _store = TestPreferences.Mock();

  [Fact]
  public void Constructor_Always_LoadsOnce()
  {
    _store.Setup(s => s.Load()).Returns(new LocalPreferences(ResultView.Grid));

    LocalPreferencesService service = new(_store.Object);
    _ = service.Current;
    _ = service.Current;

    Assert.Equal(ResultView.Grid, service.Current.View);
    _store.Verify(s => s.Load(), Times.Once);
  }

  [Fact]
  public void Constructor_NullStore_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new LocalPreferencesService(null!)); // null! tests the guard.
  }

  [Fact]
  public async Task Update_NewValue_RaisesChangedOnceWithBothValuesAndSavesIt()
  {
    LocalPreferencesService service = new(_store.Object);
    List<LocalPreferencesChangedEventArgs> raised = [];
    service.Changed += (_, e) => raised.Add(e);

    service.Update(p => p with { Theme = ThemePreference.Dark });
    await service.PendingSave;

    LocalPreferencesChangedEventArgs change = Assert.Single(raised);
    Assert.Equal(LocalPreferences.Default, change.Previous);
    Assert.Equal(new LocalPreferences(Theme: ThemePreference.Dark), change.Current);
    Assert.Equal(change.Current, service.Current);
    LocalPreferences dark = new(Theme: ThemePreference.Dark);
    _store.Verify(s => s.SaveAsync(dark, CancellationToken.None), Times.Once);
  }

  [Fact]
  public async Task Update_EqualValue_RaisesNothingAndSavesNothing()
  {
    LocalPreferencesService service = new(_store.Object);
    int raised = 0;
    service.Changed += (_, _) => raised++;

    service.Update(p => p with { View = ResultView.List });
    await service.PendingSave;

    Assert.Equal(0, raised);
    _store.Verify(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task Update_TwiceWhileTheFirstSaveIsHeld_WritesTheLatestLastWithoutOverlap()
  {
    TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    List<LocalPreferences> written = [];
    int running = 0;
    int mostAtOnce = 0;
    _store.Setup(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>()))
      .Returns(async (LocalPreferences value, CancellationToken _) =>
      {
        mostAtOnce = Math.Max(mostAtOnce, Interlocked.Increment(ref running));
        written.Add(value);
        if (written.Count == 1)
        {
          await held.Task;
        }

        Interlocked.Decrement(ref running);
      });
    LocalPreferencesService service = new(_store.Object);

    service.Update(p => p with { View = ResultView.Table });
    service.Update(p => p with { View = ResultView.Grid });
    service.Update(p => p with { Theme = ThemePreference.Light });
    held.SetResult();
    await service.PendingSave;

    Assert.Equal(1, mostAtOnce);
    Assert.Equal(new LocalPreferences(ResultView.Table), written[0]);
    Assert.Equal(new LocalPreferences(ResultView.Grid, ThemePreference.Light), written[^1]);
    Assert.Equal(2, written.Count);
  }

  [Fact]
  public async Task Update_RelevanceDescending_IsNormalizedToAscending()
  {
    LocalPreferencesService service = new(_store.Object);

    service.Update(p => p with { DefaultSortField = SearchSortField.Relevance, DefaultSortDescending = true });
    await service.PendingSave;

    Assert.False(service.Current.DefaultSortDescending);
    _store.Verify(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void Constructor_StoreGivesRelevanceDescending_IsNormalized()
  {
    _store.Setup(s => s.Load()).Returns(new LocalPreferences(DefaultSortDescending: true));

    Assert.False(new LocalPreferencesService(_store.Object).Current.DefaultSortDescending);
  }

  [Fact]
  public void Update_NullChange_ThrowsArgumentNullException()
  {
    LocalPreferencesService service = new(_store.Object);

    Assert.Throws<ArgumentNullException>(() => service.Update(null!)); // null! tests the guard.
  }

  [Fact]
  public void Normalized_TitleDescending_KeepsTheDirection()
  {
    LocalPreferences value = new(DefaultSortField: SearchSortField.Title, DefaultSortDescending: true);

    Assert.Same(value, value.Normalized());
  }
}