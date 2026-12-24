using Moq;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Tests;

/// <summary>Preferences for tests: a service over a store that loads the given value and saves nowhere.</summary>
internal static class TestPreferences
{
  public static LocalPreferencesService Service(ResultView view = ResultView.List) => Service(new LocalPreferences(view));

  public static LocalPreferencesService Service(LocalPreferences initial) => new(Mock(initial).Object);

  public static Mock<ILocalPreferencesStore> Mock(LocalPreferences? initial = null)
  {
    Mock<ILocalPreferencesStore> store = new();
    store.Setup(s => s.Load()).Returns(initial ?? LocalPreferences.Default);
    store.Setup(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    return store;
  }
}