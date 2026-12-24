using Moq;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Tests;

/// <summary>A preferences store for tests: it loads the given view and saves nowhere.</summary>
internal static class TestPreferences
{
  public static ILocalPreferencesStore Store(ResultView view = ResultView.List) => Mock(view).Object;

  public static Mock<ILocalPreferencesStore> Mock(ResultView view = ResultView.List)
  {
    Mock<ILocalPreferencesStore> store = new();
    store.Setup(s => s.Load()).Returns(new LocalPreferences(view));
    store.Setup(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    return store;
  }
}