# UI-0: Desktop client skeleton and typed API client

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", UI-0. **Status:** ready (packages approved by the user 2026-12-17; versions checked on nuget.org the same day).

**Goal:** `dotnet run --project src/Scrinium.Desktop` opens an Avalonia window that shows the API's address and whether the API can be reached. The code is split so later steps (UI-4 sign-in, UI-2 search and upload, UI-3 viewer) only add to it.

**Decisions already made (don't revisit):**
- **Two production projects, one test project:**
  - `src/Scrinium.Client` is a class library with no Avalonia reference. It holds the typed API client, its DTOs and the view models (CommunityToolkit.Mvvm). Keeping it free of Avalonia lets a later WASM head (LATER-3) reuse it, and lets the view models be tested with plain xUnit.
  - `src/Scrinium.Desktop` is the Avalonia app (`WinExe`). It holds `Program`, `App`, the views (`.axaml`), and the single composition root (`ServiceCollection`).
  - `tests/Scrinium.Client.Tests` tests the API client and view models. It has no UI tests; those wait for UI-5.
  - All three are added to `Scrinium.slnx`.
- **No Avalonia templates.** Installing `Avalonia.Templates` is a tool install. Create the app with `dotnet new console`, then edit the `.csproj` by hand: set `OutputType` to `WinExe` and add the packages. Add `App.axaml`/`App.axaml.cs`, `MainWindow.axaml`/`.cs` and `Program.cs` (`[STAThread]`, `BuildAvaloniaApp().StartWithClassicDesktopLifetime(args)`). Use the Fluent theme.
- **Compiled bindings:** set `AvaloniaUseCompiledBindingsByDefault` to `true` and `x:DataType` on each view.
- **API address:** `ScriniumClientOptions.ApiBaseUrl` (`Uri`) defaults to `http://localhost:5233/`, the API's `http` launch profile. It can be overridden with `--api-url <url>` on the command line. Parse that in a pure, tested `ClientArguments.Parse(string[] args)`. No configuration files and no `Microsoft.Extensions.Configuration` in this task. Base addresses go through the existing `Scrinium.Infrastructure.Http.BaseAddress.Create` pattern (a trailing `/`), copied into `Scrinium.Client`. Don't reference `Scrinium.Infrastructure` from the client.
- **Typed client:** `IScriniumApiClient` and `ScriniumApiClient` take an `HttpClient` registered with `AddHttpClient<IScriniumApiClient, ScriniumApiClient>`. Copy the shape of `SolrSearchService` and its test (`RecordingHttpMessageHandler`, no network). In this task it has a single method, `ProbeAsync(CancellationToken)`, which returns an `ApiStatus` enum:
  - `GET api/search?limit=1` without a token returns **401** → `SignInRequired`. That is the expected result before UI-4 and means the API is up.
  - Any 2xx → `Reachable`.
  - Any other status → `Error`.
  - `HttpRequestException` or a timeout (`TaskCanceledException` not caused by the caller's token) → `Unreachable`.
  - Cancellation by the caller is rethrown.
  - There is no anonymous health endpoint, and adding one is out of scope.
- **View model:** `MainWindowViewModel` (`ObservableObject`) exposes:
  - `ApiBaseUrl` (string, shown in the window).
  - `Status` (`ApiStatus?`, null while checking).
  - `StatusText`, one fixed English sentence per status, e.g. "API reachable at http://localhost:5233/ (sign-in required)."
  - `IsChecking`.
  - `CheckApiCommand` (`[RelayCommand]`, async), run once when the window opens and again from a "Check again" button.

  It takes `IScriniumApiClient` and `IOptions<ScriniumClientOptions>`.
- **Window:** title "Scrinium", about 900×600. It shows the status line, a "Check again" button and an empty area with the text "Search, upload and viewing come next (UI-2, UI-3)." No menus and no styling work.
- **Logging:** none yet in the desktop app. Don't add a logging provider package.

**Done when:**
- `src/Scrinium.Client`, `src/Scrinium.Desktop` and `tests/Scrinium.Client.Tests` exist and are in `Scrinium.slnx`. The projects reference each other: Desktop → Client, Tests → Client.
- `ScriniumApiClient.ProbeAsync` maps 200/401/500/connection failure/timeout as above. The caller's cancellation is rethrown.
- `MainWindowViewModel.CheckApiCommand` sets `Status`/`StatusText` and toggles `IsChecking`. `ApiBaseUrl` comes from the options.
- `ClientArguments.Parse` returns the default URL with no args and the given URL with `--api-url`. It throws `ArgumentException` for a missing value or for a URL that isn't absolute http or https.
- Tests: `ScriniumApiClientTests` (each status mapping, request path `api/search?limit=1`, cancellation), `MainWindowViewModelTests` (Moq `IScriniumApiClient`: each status gives the right text, `IsChecking` is true during the call and false after), `ClientArgumentsTests`.
- **Live check:** with the API running, `dotnet run --project src/Scrinium.Desktop` opens the window and it shows "sign-in required". With the API stopped, it shows "unreachable" and "Check again" works after the API is started. The agent starts the app to confirm it launches without errors. The user confirms the window by eye. Until then the PLAN item stays `(implemented, unverified)`.
- `docs/ARCHITECTURE.md` lists the two new projects under the client layer. `README.md`'s status table shows the client as started.
- Definition of done in AGENTS.md passes. If `dotnet format` or the analyzers can't handle something in generated Avalonia code (e.g. the XAML-generated `InitializeComponent`), stop and ask; don't suppress anything.

**Files:** `src/Scrinium.Client/` (new: `IScriniumApiClient.cs`, `ScriniumApiClient.cs`, `ApiStatus.cs`, `ScriniumClientOptions.cs`, `ClientArguments.cs`, `BaseAddress.cs`, `ViewModels/MainWindowViewModel.cs`, `ClientServiceCollectionExtensions.cs` with `AddScriniumClient`). `src/Scrinium.Desktop/` (new: `Program.cs`, `App.axaml(.cs)`, `Views/MainWindow.axaml(.cs)`). `tests/Scrinium.Client.Tests/` (new, with its own copy of `RecordingHttpMessageHandler`). `Scrinium.slnx`, `docs/ARCHITECTURE.md`, `README.md`.

**Out of scope:** sign-in and tokens (UI-4), search, upload and their DTOs (UI-2), the WebView/pdf.js viewer and its package (UI-3), headless UI tests (UI-5), WASM, installers and publishing, app icons, settings files, Linux verification (that happens in UI-3, where the WebView makes it matter), and any API changes.

**Packages (approved by the user 2026-12-17; all MIT):**
- `Scrinium.Desktop`: `Avalonia`, `Avalonia.Desktop` and `Avalonia.Themes.Fluent` at **12.2.2** (latest stable); `Microsoft.Extensions.DependencyInjection` `10.*`.
- `Scrinium.Client`: `CommunityToolkit.Mvvm` **8.4.2**; `Microsoft.Extensions.Http` and `Microsoft.Extensions.Options` `10.*` (pre-approved).
- `Scrinium.Client.Tests`: `Moq` (pre-approved), same version as the other test projects.
- **Why Avalonia 12, not 11.x:** `Avalonia.Controls.WebView` became MIT with its **12.0.0** release (12.1.2 is the latest; it depends on `Avalonia` >= 12.0.0 and also targets the browser, which helps WASM later). The 11.x line of the WebView was a paid Accelerate package. The WebView itself is added in UI-3, not here. It also has a `WebAuthenticationBroker`, which UI-4 may consider for sign-in.
