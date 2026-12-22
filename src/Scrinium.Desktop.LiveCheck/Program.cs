using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.LiveCheck.Checks;
using Scrinium.Desktop.Viewer;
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
  private static readonly ILiveCheck[] Checks = [new SearchAndOpenCheck(), new ThumbnailStripCheck(), new ResultRowCheck(), new LookCheck(), new ShellCheck(), new SessionRenewalCheck(), new UploadProcessingCheck(), new RealPagesCheck(), new ConvertedUploadCheck(), new PageTextSearchCheck(), new OcrSearchCheck(), new SearchScreenCheck(), new PlannedCheck()];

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
        Environment.GetEnvironmentVariable(LiveCheckOptions.RefreshTokenVariable));
      if (options.Only is { } only && !Checks.Any(c => string.Equals(c.Name, only, StringComparison.OrdinalIgnoreCase)))
      {
        throw new ArgumentException($"No check named '{only}'. Checks: {string.Join(", ", Checks.Select(c => c.Name))}.");
      }
    }
    catch (ArgumentException ex)
    {
      await Console.Error.WriteLineAsync(ex.Message);
      await Console.Error.WriteLineAsync(LiveCheckOptions.Usage);
      return LiveCheckReport.UsageError;
    }

    // Not disposed: HeadlessUnitTestSession.Dispose() never returned when called here (the run had
    // finished and the window was closed), so the process hung. The process ends right after anyway.
    HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(LiveCheckApp));
    return await session.Dispatch(() => RunAsync(options, Console.Out, CancellationToken.None), CancellationToken.None);
  }

  private static async Task<int> RunAsync(LiveCheckOptions options, TextWriter output, CancellationToken ct)
  {
    ServiceCollection services = new();
    // The real dev realm: renewing the token goes to Keycloak like in the app.
    services.AddScriniumClient(new ClientSettings(options.ApiUrl, ScriniumClientOptions.DefaultAuthority));
    services.Configure<ScriniumClientOptions>(o => o.ClientId = DevClientId);
    services.AddSingleton<ISignInFlow>(new TokenSignInFlow(options.Token, options.RefreshToken));
    services.AddSingleton<IFilePicker>(new NoFilePicker());
    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      IScriniumApiClient apiClient = provider.GetRequiredService<IScriniumApiClient>();
      MainWindowViewModel viewModel = provider.GetRequiredService<MainWindowViewModel>();
      await output.WriteLineAsync($"UI live check against {options.ApiUrl}");

      MainWindow window = new() { DataContext = viewModel, Width = 1440, Height = 900 };

      // WebView2 can't run headless; checks read the page PDFs from the view model instead.
      NamedControlFinder.Find<PdfPageView>(window, "PageView").WebViewFactory = () => null;
      NamedControlFinder.Find<PdfPageView>(window, "PreviewPageView").WebViewFactory = () => null;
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
        LiveSession session = new(window, viewModel, apiClient, upload, options.OutputDirectory, TimeProvider.System, output)
        {
          Tokens = new LiveTokens(options.Token, options.RefreshToken is not null, provider.GetRequiredService<ITokenStore>()),
        };
        IReadOnlyList<CheckResult> results = await LiveCheckRunner.RunAsync(Checks, options.Only, async check =>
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
}