using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Client.Authentication;
using Scrinium.Client.Help;
using Scrinium.Client.Preferences;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client;

/// <summary>Registers the client's services.</summary>
public static class ClientServiceCollectionExtensions
{
  /// <summary>How long one API call may take before it counts as unreachable.</summary>
  public static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(10);

  /// <summary>How long one upload may take; files can be 50 MB.</summary>
  public static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(5);

  /// <summary>
  /// Adds the API client (which sends the signed-in user's token, renewed when needed), the
  /// authentication service, the identity provider's <see cref="OidcTokenClient.HttpClientName"/>
  /// client, the machine's preferences file (<see cref="JsonFileLocalPreferencesStore"/>, unless the host registered
  /// another <see cref="ILocalPreferencesStore"/> first) with the one <see cref="LocalPreferencesService"/> that owns
  /// it (PREF-1), and the view models. The host must also register an
  /// <see cref="ISignInFlow"/> and an <see cref="IFilePicker"/>.
  /// </summary>
  /// <param name="services">The service collection.</param>
  /// <param name="settings">The settings from <see cref="ClientArguments.Parse(string[], ClientSettings)"/>.</param>
  /// <returns><paramref name="services"/>.</returns>
  public static IServiceCollection AddScriniumClient(this IServiceCollection services, ClientSettings settings)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(settings);

    services.Configure<ScriniumClientOptions>(o =>
    {
      o.ApiBaseUrl = BaseAddress.Create(settings.ApiBaseUrl.ToString());
      o.Authority = settings.Authority;
      o.HidePlanned = settings.HidePlanned;
      o.UserGuideUrl = settings.UserGuideUrl ?? ScriniumClientOptions.DefaultUserGuideUrl;
    });
    services.TryAddSingleton(TimeProvider.System);
    services.AddSingleton<ITokenStore, InMemoryTokenStore>();
    services.AddHttpClient(OidcTokenClient.HttpClientName, client => client.Timeout = ApiTimeout);
    services.AddSingleton<ITokenClient, OidcTokenClient>();
    services.AddSingleton<AuthenticationService>();
    services.AddSingleton<IAuthenticationService>(provider => provider.GetRequiredService<AuthenticationService>());
    services.AddSingleton<IAccessTokenSource>(provider => provider.GetRequiredService<AuthenticationService>());
    services.AddTransient<BearerTokenHandler>();
    services.AddHttpClient<IScriniumApiClient, ScriniumApiClient>((provider, client) =>
    {
      client.BaseAddress = provider.GetRequiredService<IOptions<ScriniumClientOptions>>().Value.ApiBaseUrl;
      // The longest call (an upload); ScriniumApiClient cuts every other call off after ApiTimeout.
      client.Timeout = UploadTimeout;
    })
      .AddHttpMessageHandler<BearerTokenHandler>();
    services.TryAddSingleton<ILocalPreferencesStore>(provider => new JsonFileLocalPreferencesStore(
      provider.GetRequiredService<IOptions<ScriniumClientOptions>>().Value.PreferencesFilePath,
      provider.GetRequiredService<ILogger<JsonFileLocalPreferencesStore>>()));
    services.AddSingleton<LocalPreferencesService>();
    services.AddSingleton<Metadata.MetadataLists>();
    services.AddTransient<SearchViewModel>();
    services.AddTransient<UploadChoiceViewModel>();
    services.AddTransient<UploadViewModel>();
    services.AddTransient<DocumentWorkspaceViewModel>();
    services.AddTransient<HomeViewModel>();
    services.AddTransient<SystemStatusViewModel>();
    services.AddTransient<SystemHealthViewModel>();
    services.AddTransient<SearchIndexViewModel>();
    services.AddTransient<TagListViewModel>();
    services.AddTransient<DocumentTypeListViewModel>();
    services.AddTransient<StatusListViewModel>();
    services.AddTransient<AccessTagListViewModel>();
    services.AddTransient<SettingsViewModel>();
    services.AddTransient<PreferencesViewModel>();
    services.AddTransient<AccountViewModel>();
    services.TryAddSingleton<IThirdPartyNotices>(_ => new FolderThirdPartyNotices(Path.Combine(AppContext.BaseDirectory, FolderThirdPartyNotices.FolderName)));
    services.AddTransient(provider => new HelpViewModel(
      provider.GetRequiredService<IOptions<ScriniumClientOptions>>().Value.UserGuideUrl,
      provider.GetRequiredService<IThirdPartyNotices>(),
      AppVersion.Of(Assembly.GetEntryAssembly() ?? typeof(HelpViewModel).Assembly)));
    // The Processing screen shows the same uploads as the main window's upload button and drop.
    services.AddTransient(provider =>
    {
      IScriniumApiClient apiClient = provider.GetRequiredService<IScriniumApiClient>();
      IAuthenticationService authentication = provider.GetRequiredService<IAuthenticationService>();
      UploadViewModel upload = provider.GetRequiredService<UploadViewModel>();
      return new MainWindowViewModel(
        apiClient,
        authentication,
        provider.GetRequiredService<IOptions<ScriniumClientOptions>>(),
        provider.GetRequiredService<SearchViewModel>(),
        upload,
        provider.GetRequiredService<DocumentWorkspaceViewModel>(),
        provider.GetRequiredService<HomeViewModel>(),
        provider.GetRequiredService<SystemStatusViewModel>(),
        new ProcessingViewModel(apiClient, authentication, upload, provider.GetRequiredService<TimeProvider>()),
        provider.GetRequiredService<SettingsViewModel>(),
        provider.GetRequiredService<HelpViewModel>(),
        provider.GetRequiredService<LocalPreferencesService>(),
        provider.GetRequiredService<PreferencesViewModel>(),
        provider.GetRequiredService<AccountViewModel>());
    });
    return services;
  }
}