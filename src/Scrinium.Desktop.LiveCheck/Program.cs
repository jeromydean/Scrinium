using System.Globalization;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.LiveCheck.Checks;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// Entry point and composition root of the UI live check (TEST-4): uploads a fresh document through
/// the running API, then drives the real main window headless against it. Run it with
/// <c>docker/ui-live-check.ps1</c>.
/// </summary>
internal static class Program
{
  // Add a new check here (one per UI behavior; see Checks/).
  private static readonly ILiveCheck[] Checks = [new SearchAndOpenCheck(), new ThumbnailStripCheck(), new ResultRowCheck(), new LookCheck(), new ShellCheck(), new SessionRenewalCheck(), new UploadProcessingCheck(), new RealPagesCheck(), new ConvertedUploadCheck(), new PageTextSearchCheck(), new BundleMatchingCheck(), new OcrSearchCheck(), new BarcodeCheck(), new SearchScreenCheck(), new PlannedCheck(), new DocumentTabsCheck(), new SideBySideCheck(), new InspectorCheck(), new FileMetadataCheck(), new StatusBarCheck(), new ProcessingCheck(), new HomeCheck(), new AccessCheck(), new SystemHealthCheck(), new SearchActivityCheck(), new HelpMenuCheck(), new SimilarCheck(), new DocumentPropertiesCheck(), new AccessTagsCheck(), new FacetsCheck(), new QuickFiltersCheck(), new WorkPropertiesCheck(), new FilterExcludeCheck(), new ResultViewsCheck(), new PreferencesCheck(), new PanelsCheck(), new AccountCheck(), new ResultLimitCheck(), new KeyboardCheck()];

  // Checks that need the real desktop platform and real web views; run with --real-window (DOCK-1).
  private static readonly ILiveCheck[] RealWindowChecks = [new DockingWebViewCheck(), new ViewerWebViewCheck(), new PanelsWebViewCheck()];

  // The Keycloak client get-dev-token.ps1 gets tokens from; a refresh must use the client that issued the token.
  private const string DevClientId = "scrinium-dev";

  public static async Task<int> Main(string[] args)
  {
    LiveCheckOptions options;
    try
    {
      options = LiveCheckOptions.Parse(
        args,
        Environment.GetEnvironmentVariable(LiveCheckOptions.TokenVariable),
        Path.Combine(AppContext.BaseDirectory, "screenshots"),
        Environment.GetEnvironmentVariable(LiveCheckOptions.RefreshTokenVariable),
        Environment.GetEnvironmentVariable(LiveCheckOptions.WitnessTokenVariable));
      ILiveCheck[] checks = options.RealWindow ? RealWindowChecks : Checks;
      if (options.Only is { } only && !checks.Any(c => string.Equals(c.Name, only, StringComparison.OrdinalIgnoreCase)))
      {
        string kind = options.RealWindow ? "Real-window checks" : "Checks (add --real-window for the real-window ones)";
        throw new ArgumentException($"No check named '{only}'. {kind}: {string.Join(", ", checks.Select(c => c.Name))}.");
      }
    }
    catch (ArgumentException ex)
    {
      await Console.Error.WriteLineAsync(ex.Message);
      await Console.Error.WriteLineAsync(LiveCheckOptions.Usage);
      return LiveCheckReport.UsageError;
    }

    if (options.RealWindow)
    {
      return await RunRealWindowAsync(options);
    }

    // Not disposed: HeadlessUnitTestSession.Dispose() never returned when called here (the run had
    // finished and the window was closed), so the process hung. The process ends right after anyway.
    HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(LiveCheckApp));
    return await session.Dispatch(() => RunAsync(options, Console.Out, CancellationToken.None), CancellationToken.None);
  }

  // The real desktop platform on its own UI thread (STA on Windows, as the app's [STAThread] Main):
  // the main window with real web views, and the system mouse for the docking drags.
  private static Task<int> RunRealWindowAsync(LiveCheckOptions options)
  {
    TaskCompletionSource<int> finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Thread uiThread = new(() =>
    {
      ExceptionDispatchInfo? failure = null;
      int exitCode = LiveCheckReport.Failed;
      AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .LogToTrace()
        .AfterSetup(builder => Dispatcher.UIThread.Post(() => _ = RunThenShutDownAsync()))
        .StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
      if (failure is null)
      {
        finished.SetResult(exitCode);
      }
      else
      {
        finished.SetException(failure.SourceException);
      }

      async Task RunThenShutDownAsync()
      {
        try
        {
          exitCode = await RunAsync(options, Console.Out, CancellationToken.None);
        }
        catch (Exception ex)
        {
          // Rethrown from Main once the platform has shut down.
          failure = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
          (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown(exitCode);
        }
      }
    });
    if (OperatingSystem.IsWindows())
    {
      uiThread.SetApartmentState(ApartmentState.STA);
    }

    uiThread.Start();
    return finished.Task;
  }

  private static async Task<int> RunAsync(LiveCheckOptions options, TextWriter output, CancellationToken ct)
  {
    ILiveCheck[] checks = options.RealWindow ? RealWindowChecks : Checks;
    ServiceCollection services = new();
    // The real dev realm: renewing the token goes to Keycloak like in the app.
    services.AddScriniumClient(new ClientSettings(options.ApiUrl, ScriniumClientOptions.DefaultAuthority));
    services.Configure<ScriniumClientOptions>(o =>
    {
      o.ClientId = DevClientId;

      // UI-30: a preferences file of this run, never the user's own.
      o.PreferencesFilePath = PreferencesFilePath(options);
    });
    services.AddSingleton<ISignInFlow>(new TokenSignInFlow(options.Token, options.RefreshToken));
    services.AddSingleton<IFilePicker>(new NoFilePicker());
    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      IScriniumApiClient apiClient = provider.GetRequiredService<IScriniumApiClient>();
      MainWindowViewModel viewModel = provider.GetRequiredService<MainWindowViewModel>();
      await output.WriteLineAsync($"UI live check against {options.ApiUrl}");

      MainWindow window = options.RealWindow ? RealWindow(viewModel) : new() { DataContext = viewModel, Width = 1440, Height = 900 };
      if (!options.RealWindow)
      {
        // WebView2 can't run headless; checks read the page PDFs from the view model instead.
        window.PageWebViewFactory = () => null;
      }

      window.Show();
      try
      {
        ApiStatus status = await apiClient.ProbeAsync(ct);
        if (status is not (ApiStatus.SignInRequired or ApiStatus.Reachable))
        {
          await output.WriteLineAsync($"  FAIL  setup: {MainWindowViewModel.Describe(status, options.ApiUrl.ToString())} Start the API (see docker/README.md).");
          return LiveCheckReport.Failed;
        }

        await viewModel.SignInCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        if (!viewModel.IsSignedIn)
        {
          await output.WriteLineAsync("  FAIL  setup: sign-in failed: " + viewModel.SignInError);
          return LiveCheckReport.Failed;
        }

        LiveUpload upload;
        try
        {
          upload = await LiveUpload.CreateAsync(apiClient, Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture), TimeProvider.System, ct);
        }
        catch (Exception ex) when (ex is ScriniumApiException or LiveCheckFailedException)
        {
          await output.WriteLineAsync("  FAIL  setup: upload: " + ex.Message);
          return LiveCheckReport.Failed;
        }

        await output.WriteLineAsync($"Uploaded {upload.FileName}: document {upload.DocumentNumber}, bundle {upload.BundleId}, {upload.SheetCount} sheet(s).");
        using ServiceProvider? witnessProvider = options.WitnessToken is null ? null : WitnessServices(options);
        LiveWitness? witness = witnessProvider is null ? null : await SignInWitnessAsync(witnessProvider, ct);
        LiveSession session = new(window, viewModel, apiClient, upload, options.OutputDirectory, TimeProvider.System, output)
        {
          Tokens = new LiveTokens(options.Token, options.RefreshToken is not null, provider.GetRequiredService<ITokenStore>()),
          Witness = witness,
          NewClientServices = path => ClientServices(options, path),
          PreferencesFilePath = PreferencesFilePath(options),
        };
        IReadOnlyList<CheckResult> results = await LiveCheckRunner.RunAsync(checks, options.Only, async check =>
        {
          await output.WriteLineAsync($"  ....  {check.Name}");
          session.Reset();
          await check.RunAsync(session, ct);
        });

        foreach (string line in LiveCheckReport.Lines(results))
        {
          await output.WriteLineAsync(line);
        }

        return LiveCheckReport.ExitCode(results);
      }
      finally
      {
        window.Close();
      }
    }
  }

  /// <summary>
  /// The preferences file the run's windows use (UI-30): in a folder of its own under the temp folder, so the
  /// user's own file is never read or written. Checks that need a fresh one make their own.
  /// </summary>
  public static string PreferencesFilePath(LiveCheckOptions options)
  {
    ArgumentNullException.ThrowIfNull(options);
    return Path.Combine(Path.GetTempPath(), "scrinium-live-check", Environment.ProcessId.ToString(CultureInfo.InvariantCulture), "desktop-preferences.json");
  }

  // A client of its own, signed out, on the given preferences file (UI-30: the result-views check opens a second window).
  private static ServiceProvider ClientServices(LiveCheckOptions options, string preferencesFilePath)
  {
    ServiceCollection services = new();
    services.AddScriniumClient(new ClientSettings(options.ApiUrl, ScriniumClientOptions.DefaultAuthority));
    services.Configure<ScriniumClientOptions>(o =>
    {
      o.ClientId = DevClientId;
      o.PreferencesFilePath = preferencesFilePath;
    });
    services.AddSingleton<ISignInFlow>(new TokenSignInFlow(options.Token, options.RefreshToken));
    services.AddSingleton<IFilePicker>(new NoFilePicker());
    return services.BuildServiceProvider();
  }

  // The second dev user's own client (SEC-1), signed in with the witness token and never renewed.
  private static ServiceProvider WitnessServices(LiveCheckOptions options)
  {
    ServiceCollection services = new();
    services.AddScriniumClient(new ClientSettings(options.ApiUrl, ScriniumClientOptions.DefaultAuthority));
    services.Configure<ScriniumClientOptions>(o =>
    {
      o.ClientId = DevClientId;
      o.PreferencesFilePath = PreferencesFilePath(options);
    });
    services.AddSingleton<ISignInFlow>(new TokenSignInFlow(options.WitnessToken ?? throw new ArgumentException("No witness token.", nameof(options))));
    services.AddSingleton<IFilePicker>(new NoFilePicker());
    return services.BuildServiceProvider();
  }

  private static async Task<LiveWitness> SignInWitnessAsync(ServiceProvider provider, CancellationToken ct)
  {
    IAuthenticationService authentication = provider.GetRequiredService<IAuthenticationService>();
    await authentication.SignInAsync(ct);
    return new LiveWitness(authentication.CurrentUser ?? string.Empty, provider.GetRequiredService<IScriniumApiClient>(), provider.GetRequiredService<MainWindowViewModel>());
  }

  // Smaller than the screen and at its left, so a tab can be dragged out of it to float.
  private static MainWindow RealWindow(MainWindowViewModel viewModel) => new()
  {
    DataContext = viewModel,
    Width = 1200,
    Height = 800,
    WindowStartupLocation = WindowStartupLocation.Manual,
    Position = new PixelPoint(40, 40),
  };
}