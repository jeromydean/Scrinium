using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class ClientServiceCollectionExtensionsTests
{
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void AddScriniumClient_Settings_AreCopiedIntoTheOptions(bool hidePlanned)
  {
    ServiceCollection services = new();
    services.AddScriniumClient(new ClientSettings(new Uri("http://api.example"), new Uri("http://id.example/realms/x"), hidePlanned));

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      ScriniumClientOptions options = provider.GetRequiredService<IOptions<ScriniumClientOptions>>().Value;

      Assert.Equal(new Uri("http://api.example/"), options.ApiBaseUrl);
      Assert.Equal(new Uri("http://id.example/realms/x"), options.Authority);
      Assert.Equal(hidePlanned, options.HidePlanned);
    }
  }

  [Fact]
  public void AddScriniumClient_UserGuideUrl_IsCopiedIntoTheOptions()
  {
    ServiceCollection services = new();
    services.AddScriniumClient(ClientSettings.Default with { UserGuideUrl = new Uri("https://docs.example/guide") });

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      Assert.Equal(new Uri("https://docs.example/guide"), provider.GetRequiredService<IOptions<ScriniumClientOptions>>().Value.UserGuideUrl);
    }
  }

  [Fact]
  public void AddScriniumClient_NoUserGuideUrl_UsesTheReadme()
  {
    ServiceCollection services = new();
    services.AddScriniumClient(ClientSettings.Default);

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      Assert.Equal(ScriniumClientOptions.DefaultUserGuideUrl, provider.GetRequiredService<IOptions<ScriniumClientOptions>>().Value.UserGuideUrl);
    }
  }

  [Fact]
  public void AddScriniumClient_Always_KeepsPreferencesUnderTheLocalAppDataFolder()
  {
    ServiceCollection services = new();
    services.AddScriniumClient(ClientSettings.Default);

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Scrinium", "desktop-preferences.json");
      Assert.Equal(expected, provider.GetRequiredService<IOptions<ScriniumClientOptions>>().Value.PreferencesFilePath);
      Assert.IsType<JsonFileLocalPreferencesStore>(provider.GetRequiredService<ILocalPreferencesStore>());
    }
  }

  // PREF-1: one owner of the preferences for the whole app.
  [Fact]
  public void AddScriniumClient_Always_RegistersOnePreferencesServiceAndTheScreen()
  {
    ServiceCollection services = new();
    services.AddScriniumClient(ClientSettings.Default);
    services.AddSingleton<ILocalPreferencesStore>(TestPreferences.Mock().Object);

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      Assert.Same(provider.GetRequiredService<LocalPreferencesService>(), provider.GetRequiredService<LocalPreferencesService>());
      Assert.NotNull(provider.GetRequiredService<PreferencesViewModel>());
    }
  }
}