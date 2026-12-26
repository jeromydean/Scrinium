# AGENTS.md

Instructions for any AI coding agent working in this repository. Keep this file
agent-neutral: tool- or editor-specific guidance belongs in that agent's own
config (e.g. `.clinerules/` for Cline).

## Project

- Purpose: Scrinium is a document management system. The API ingests files, splits them into Sheets grouped in Bundles, stores blobs in SeaweedFS and metadata/ACLs in PostgreSQL, and a Worker syncs an OpenSearch index through a transactional outbox. Search is filtered by each user's access tokens. Ingestion rules are in `INGESTION.md`; the roadmap is in `PLAN.md`.
- Layout (create projects to match):
  - `Scrinium.slnx` — solution at the repo root. **Only projects listed in it are built and tested.** A new project must be added with `dotnet sln add`.
  - `src/<Project>/` — production code
  - `tests/<Project>.Tests/` — xUnit test project per production project
- Shared build settings live in `Directory.Build.props`. SDK is pinned in `global.json`.
- **Development phase: breaking changes are allowed** (set by the user 2026-12-20, until they change it near release). There is no data to keep. Change the database schema, the OpenSearch mapping, ids and stored formats freely. Don't write data migrations, backfills, compatibility shims or code paths for older schema versions, and don't let keeping existing rows or index documents shape a design. When a change needs fresh data, reset the dev stack with `.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`, and say so in the task's notes. EF schema migrations are still generated for every model change, so `up.ps1` and the migration tests keep working.

## Stack

- .NET 10, target framework `net10.0`, C# 14 (`LangVersion` latest).
- SDK pinned to 10.0.4xx by `global.json`. Newer SDKs (e.g. .NET 11) may be installed; the pin is intentional.
- Do not change the target framework, SDK version, or `global.json`.

## Commands

Run from the repo root. These work in any shell.

| Task | Command |
|---|---|
| Restore | `dotnet restore` |
| Build | `dotnet build --nologo -v q --tl:off` |
| Test (all) | `dotnet test --nologo -v q --tl:off --blame-hang-timeout 2m --blame-hang-dump-type none` |
| Test (one) | `dotnet test tests/<Project>.Tests --nologo -v q --tl:off --blame-hang-timeout 2m --blame-hang-dump-type none --filter "FullyQualifiedName~TestName" -- RunConfiguration.TreatNoTestsAsError=true` |
| Check format | `dotnet format --verify-no-changes` |
| Test (containers) | `.\docker\container-tests.ps1` (Podman or Docker; the dev stack isn't needed). `-Filter <Class>` runs one class. Plain `dotnet test` reports these tests as skipped |
| UI live check | `.\docker\ui-live-check.ps1` (needs the dev stack, API, Worker and processing worker; see below). `-Only <check>` runs one check |
| Fix format | `dotnet format` |
| New class library | `dotnet new classlib -n <Name> -o src/<Name>`, `dotnet sln add src/<Name>`, then delete the template's empty `src/<Name>/Class1.cs` |
| New test project | `dotnet new xunit -n <Name>.Tests -o tests/<Name>.Tests`, `dotnet sln add tests/<Name>.Tests`, `dotnet add tests/<Name>.Tests reference src/<Name>`. The template is xUnit v2: in the `.csproj` replace `xunit` with `xunit.v3` `3.2.2`, set `xunit.runner.visualstudio` to `3.1.5`, and add `<OutputType>Exe</OutputType>`. Then replace `UnitTest1.cs` with real tests |
| Add a package | **Only the pre-approved packages in Boundaries; ask first for any other.** `dotnet add <project> package <Id>`. For `Microsoft.Extensions.*` packages always add `--version 10.*` to match `net10.0` (otherwise newer 11.x packages get pulled in). |

What the flags do:
- `--tl:off` turns off the MSBuild terminal logger, so output is plain text.
- `--blame-hang-timeout` kills a test that hangs for 2 minutes and reports which one.
- `TreatNoTestsAsError` makes a filter that matches nothing fail, instead of "passing" with zero tests. It applies per test project, so name the test project: across the whole solution, every project without a matching test fails the run.

Do not run `dotnet watch` or long-running `dotnet run` servers unless asked.

**Local dev stack: this machine has Podman, not Docker.** `docker` is not on the PATH; don't conclude the stack can't run. Use `.\docker\up.ps1` / `.\docker\down.ps1` (they pick Podman), `podman ps` to see containers, and `podman machine start` if Podman can't reach its machine. Details in `docker/README.md`.

**Verify desktop UI changes yourself with the UI live check** (`src/Scrinium.Desktop.LiveCheck`, run by `docker/ui-live-check.ps1`). It uploads a fresh document through the running API, drives the real `MainWindow` headless against it with real clicks and keys, prints `PASS`/`FAIL` per check, writes screenshots, and exits 0 (all pass), 1 (a check failed or the stack isn't ready) or 2 (bad arguments). To run it: `.\docker\up.ps1`; then start the API (`dotnet run --project src/Scrinium.API --launch-profile http --no-build`) the Worker (`dotnet run --project src/Scrinium.Worker --no-build`) and the processing worker (`dotnet run --project src/Scrinium.Processing --no-build`) as background tasks; run the script; look at the screenshots it lists; stop the three afterwards. For a UI change, add a check under `Checks/` and register it in `Program.Checks`. It is not a test project on purpose: `dotnet test` must not need the stack. It can't see the real Keycloak sign-in dialog or the page drawn by WebView2; those still need the user.

**Container tests** (`tests/Scrinium.Containers.Tests`) check what only real PostgreSQL, OpenSearch and SeaweedFS can: the outbox claim SQL, `NOTIFY`, the dead-letter view, migrations, Npgsql query translation, the OpenSearch mapping, search and highlighting, and blob storage. They start their own containers and run only when `SCRINIUM_CONTAINER_TESTS=1`, so a plain `dotnet test` shows them as **skipped**; that "Skipped" count is expected, not a failure. Run them with `.\docker\container-tests.ps1`, which sets everything up for Podman and stops the run after a time limit (details in `docker/README.md` "Container tests").

**If the build breaks for reasons outside your change:**
- `NU1901`–`NU1904` means a NuGet package has a published vulnerability. Stop and report the package to the user. Don't suppress the warning or change versions yourself.
- `MSB3026`/`MSB3027`/`MSB3021` ("file is being used by another process") means a leftover build or test process is holding a file. Run `dotnet build-server shutdown` once, then build again.

## Definition of done

A task is complete only when all of these are true:

1. `dotnet build` succeeds with **0 warnings and 0 errors** (warnings are errors here).
2. `dotnet test` passes.
3. `dotnet format --verify-no-changes` passes.
4. Every behavior change has a new or updated test.
5. When the task touches persistence (EF model, migrations, repositories, raw SQL), the outbox, OpenSearch or blob storage: `.\docker\container-tests.ps1` passes.

Finish every task with this sequence, in order:

1. `dotnet format` (fixes indentation, final newlines and usings).
2. `dotnet build --nologo -v q --tl:off`
3. `dotnet test --nologo -v q --tl:off --blame-hang-timeout 2m --blame-hang-dump-type none`
4. `dotnet format --verify-no-changes`
5. `.\docker\container-tests.ps1`, for tasks in the areas of item 5 above.

In your final reply:
- Copy the actual summary line of each command (e.g. `0 Warning(s) 0 Error(s)`, `Passed: 47, Failed: 0`, format exit code). Never report a result you did not see.
- List each behavior change next to the name of the test that covers it.

If you cannot meet one of these, say which one and why instead of claiming success.

## Code conventions

- Nullable reference types are on; do not suppress with `!` unless there is no alternative, and comment why.
- File-scoped namespaces; namespace matches folder path.
- One public type per file; file name matches the type name.
- Async methods end in `Async`, accept a `CancellationToken` where reasonable, and pass it through. No `async void` (except event handlers). No `.Result` / `.Wait()`.
- Prefer `record` / `record struct` for DTOs and value objects; `sealed` classes by default.
- Throw specific exceptions (`ArgumentNullException.ThrowIfNull`, `ArgumentException`, etc.); don't catch `Exception` without rethrowing or logging.
- Logging uses source-generated `[LoggerMessage]` methods. The analyzers reject `_logger.LogInformation(...)` (CA1848, CA1873). Make the class `partial` and add:
  `[LoggerMessage(Level = LogLevel.Information, Message = "Order {OrderId} paid")] private static partial void LogOrderPaid(ILogger logger, Guid orderId);`
  Then call `LogOrderPaid(_logger, id);`.
- Keep public APIs documented with `///` XML comments.
- Follow `.editorconfig`; let `dotnet format` decide formatting.
- **Never build JSON, queries, or URLs with string interpolation or concatenation.** Use `JsonSerializer`, `Uri.EscapeDataString`, or C# raw string literals (`"""..."""`). Hand-escaped quotes (`\"`) are where both bugs and failed edits come from.

### Style the build enforces

These are build errors, not suggestions. Write them correctly the first time:

- **2-space** indentation (not 4).
- Explicit types; **no `var`** (IDE0008). Target-typed `new()` is fine: `List<string> names = new();`
- Braces on every `if`/`for`/`foreach`/`while`, even one-liners.
- File-scoped namespaces: `namespace Scrinium.Core.Models;`
- **No newline at the end of the file.**

### Common build errors and the fix

| Error | Fix |
|---|---|
| IDE0008 (use explicit type) | Replace `var` with the type name. |
| CA1848 / CA1873 (logging) | Use a `[LoggerMessage]` method (see above); make the class `partial`. |
| CA1852 (type can be sealed) | Add `sealed`. |
| CA1861 (constant array argument) | Move the array to a `private static readonly` field. |
| CA1716 (parameter named like a keyword, e.g. `error`) | Rename the parameter (e.g. `errorMessage`). |
| CS1061 `AddHttpClient` not found | Add the pre-approved `Microsoft.Extensions.Http` package (`--version 10.*`). |
| CS7036 (missing constructor argument) | Update every caller, including tests and `Program.cs` registrations. |
| WHITESPACE / FINALNEWLINE / IMPORTS (from `dotnet format`) | Run `dotnet format`; don't fix by hand. |

**Never** fix an analyzer error with `#pragma warning disable`, `[SuppressMessage]`, `GlobalSuppressions.cs`, or `<NoWarn>`. Fix the code. If you can't, stop and ask.

## Copy these files

When adding something that already has an example, read the example and its test first and follow the same shape:

| To add… | Copy | And its test |
|---|---|---|
| Outbox consumer (Worker) | `src/Scrinium.Worker/Handlers/SearchIndexConsumer.cs` | `tests/Scrinium.Worker.Tests/SearchIndexConsumerTests.cs` |
| Pure validation/mapping logic | `src/Scrinium.Core/Ingestion/UploadValidator.cs` | `tests/Scrinium.Core.Tests/UploadValidatorTests.cs` |
| Service that calls an HTTP API | `src/Scrinium.Infrastructure/Search/OpenSearch/OpenSearchSearchService.cs` | `tests/Scrinium.Infrastructure.Tests/OpenSearchSearchServiceTests.cs` (fake `RecordingHttpMessageHandler`, no network) |
| Repository (EF Core) | `src/Scrinium.Infrastructure/Persistence/Repositories/OutboxRepository.cs` | `tests/Scrinium.Ingestion.Tests/OutboxRepositoryTests.cs` (SQLite in-memory) |
| Service with mocked dependencies | `src/Scrinium.Infrastructure/Outbox/OutboxDispatcher.cs` | `tests/Scrinium.Infrastructure.Tests/OutboxDispatcherTests.cs` (Moq) |
| Multi-step workflow over a real DB | `src/Scrinium.Infrastructure/Services/DocumentIngestionService.cs` | `tests/Scrinium.Ingestion.Tests/DocumentIngestionIntegrationTests.cs` |
| Client view model | `src/Scrinium.Client/ViewModels/MainWindowViewModel.cs` | `tests/Scrinium.Client.Tests/MainWindowViewModelTests.cs` (Moq `IScriniumApiClient`) |
| Avalonia view (headless) | `src/Scrinium.Desktop/Views/MainWindow.axaml` (`x:Name` on controls tests use) | `tests/Scrinium.Desktop.Tests/MainWindowTests.cs` (`[AvaloniaFact]`, real mouse clicks, `ViewCapture.SavePng` screenshots) |
| Container test (real PostgreSQL, OpenSearch or SeaweedFS) | `tests/Scrinium.Containers.Tests/OutboxClaimTests.cs` (PostgreSQL: `PostgresFixture.DatabaseForAsync(GetType(), ct)`, own rows per test), `OpenSearchSearchTests.cs` (own index per class, own token per test, `refresh=true` or `Poll` for the refresh interval), `SeaweedFsStorageTests.cs` (own keys) | Mark tests `[ContainerFact]`; run `.\docker\container-tests.ps1 -Filter <Class>` |
| UI live check (real window against the running stack) | `src/Scrinium.Desktop.LiveCheck/Checks/ThumbnailStripCheck.cs` (`ILiveCheck`, `LiveSession` helpers), registered in `Program.Checks` | Run `.\docker\ui-live-check.ps1 -Only <name>`; pure helpers are tested in `tests/Scrinium.Desktop.LiveCheck.Tests/` |

Unfamiliar term (Bundle, Sheet, principal token, outbox…)? See the glossary in `docs/ARCHITECTURE.md`. Before changing a design decision listed there, ask the user.

## Design for testability

Write code so every class can be unit-tested without touching the outside world.

- **Constructor injection only.** Each dependency is a `private readonly` field set by the constructor, with `ArgumentNullException.ThrowIfNull`. No service locators, no `static` mutable state, and no `new` of a service inside another service.
- **Put interfaces at the boundaries**, not on every class:

  | Boundary | Use this abstraction |
  |---|---|
  | time | `TimeProvider` (never `DateTime.Now` / `UtcNow`) |
  | randomness, GUIDs | a small interface, e.g. `IIdGenerator` |
  | files, environment | a small interface such as `IFileStore` |
  | HTTP | `HttpClient` from `IHttpClientFactory` or a typed client |
  | database | a repository interface |
  | other external services | an interface named for what it does |
  | logging | `ILogger<T>` with `[LoggerMessage]` methods (see Code conventions) |
  | configuration | `IOptions<T>` |

  Pure logic (calculations, mapping, validation) stays in concrete classes and is tested directly, without mocks.
- **Keep interfaces small:** one role each, named for what callers need (`IOrderRepository`, not `IOrderManager`). An interface used by tests is `public`.
- **Keep side effects at the edges.** Make decisions in pure methods that return values, and keep the I/O in a thin outer layer. This keeps most tests mock-free.
- **One composition root.** Services are registered with `Microsoft.Extensions.DependencyInjection` in one place per app (e.g. `Program.cs` or an `AddXxx(this IServiceCollection)` extension). Libraries expose that extension and don't build containers themselves.

## Tests

- xUnit. Test names: `MethodName_Scenario_ExpectedResult`.
- Use `[Fact]` for a single case. For one behavior across several inputs, use `[Theory]` with `[InlineData(...)]` (or `[MemberData]` for complex values) instead of copying tests.
- Assert with xUnit's built-in `Assert` (`Assert.Equal`, `Assert.ThrowsAsync<T>`, `Assert.Collection`, …). Don't add assertion libraries such as FluentAssertions or Shouldly.
- Arrange / Act / Assert, one behavior per test. Cover the normal case, at least one edge case (empty, null, zero, boundary), and each error path the code throws.
- **xUnit v3 3.2.2** in every test project (`xunit.v3`, runner `xunit.runner.visualstudio` 3.1.5). Not 4.x until `Avalonia.Headless.XUnit` allows it; then move all projects together. Pass `TestContext.Current.CancellationToken` to calls that take a `CancellationToken` (analyzer xUnit1051).
- **Mocks: Moq** (`dotnet add tests/<Name>.Tests package Moq`).
  - Mock interfaces only, never concrete classes or records.
  - `Mock<IOrderRepository> repo = new();`
  - `repo.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(order);`
  - Pass `repo.Object` to the class under test.
  - Use `repo.Verify(r => r.SaveAsync(It.IsAny<Order>(), It.IsAny<CancellationToken>()), Times.Once);` only when the call itself is the behavior being tested.
  - Don't mock what you can build: create real values, records and pure classes directly.
- **Time:** use `FakeTimeProvider` (`dotnet add tests/<Name>.Tests package Microsoft.Extensions.TimeProvider.Testing --version 10.*`).
- **Logging:** use `NullLogger<T>.Instance`.
- No network, no real clock, and no file system outside a temp directory in unit tests.
- Never weaken or delete an existing assertion to make a test pass. Fix the code, or ask if the test looks wrong.

## Merge conflicts

Resolve conflicts only when the user asks.

1. `git --no-pager status` and `git --no-pager diff --name-only --diff-filter=U` list the conflicted files.
2. For each file, read the `<<<<<<<`, `=======` and `>>>>>>>` blocks and work out what each side intended. `git --no-pager log -n 5 --oneline -- <file>` on each branch helps.
3. Edit the file so it keeps both intents and contains no conflict markers. If the intents truly contradict each other, ask the user instead of picking one.
4. Build and test. Then `git add <file>` for each resolved file. Staging is allowed here, and only here.
5. Stop. Report which files were resolved and how. Do **not** run `--continue` or commit. The user finishes the merge.

## Boundaries

**OK without asking**
- Read, search, create, and edit files inside this repository.
- Run restore, build, test, format, and read-only git (`git status`, `git diff`, `git log`, `git show`, `git ls-files`).
- `git add <file>` for resolved files while resolving a merge conflict the user asked about (see above).

**Ask first**
- Deleting or renaming files.
- Adding, removing, or upgrading NuGet packages, **except** these pre-approved ones:
  - `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Options`, `Microsoft.Extensions.Http` in production projects
  - `Moq`, `Microsoft.Extensions.TimeProvider.Testing`, `xunit.v3` (3.2.2) and `xunit.runner.visualstudio` (3.1.5) in test projects
  - `AWSSDK.S3` (with its dependency `AWSSDK.Core`) in production projects, for S3 storage (STOR-1 to STOR-3)
  - `Testcontainers` and `Testcontainers.PostgreSql` in the container-based integration test project (TEST-2) only
  - `Microsoft.AspNetCore.Mvc.Testing` in test projects (API endpoint tests, TEST-1)
  - `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore`, `OpenTelemetry.Instrumentation.Http` and `OpenTelemetry.Exporter.OpenTelemetryProtocol` in the API, Worker and processing worker (OPS-3)
  - `Microsoft.Extensions.Http.Resilience` in production projects with typed `HttpClient`s
  - `Microsoft.Extensions.Diagnostics.HealthChecks` (and its `.Abstractions`) in production projects, for dependency checks and probes (ADMIN-1; approved by the user 2026-12-23)
  - `Microsoft.Extensions.Configuration.Json` (and `Microsoft.Extensions.Configuration.Binder` if needed) in `Scrinium.Client` and `Scrinium.Desktop`, for the desktop app's `appsettings.json` (HELP-1; approved by the user 2026-12-23)
  - `PDFtoImage` (with `SkiaSharp` and the `bblanchon.PDFium.*` natives), `PDFsharp`, `SkiaSharp` and `BitMiracle.LibTiff.NET` in the processing worker (ING-1) and the bundle PDF assembler (ASM-2), never in the API
  - `ZXingCpp` (0.5.4, pinned; Apache 2.0) in `Scrinium.Ingestion`, run only by the processing worker, never in the API, for reading barcodes; the sample data generator, the UI live check and tests may also draw synthetic barcodes with it, through `SyntheticBarcode` (ING-8; approved by the user 2026-12-26)
  - the CycloneDX .NET tool as a local tool in `dotnet-tools.json` (OPS-2)
  - `Bogus` (pinned, 35.6.5) in `Scrinium.DocumentGenerator` and `tests/Scrinium.DocumentGenerator.Tests` only, for the sample document set (TEST-5; approved by the user 2026-12-22)
  - `Dock.Avalonia` (with the packages it needs for its theme and model, pinned) in `Scrinium.Desktop` only, for docked tabs, split panes and floating windows (DOCK-1; approved by the user 2026-12-22)
  - `LiveChartsCore.SkiaSharpView.Avalonia` (2.2.0, pinned) with `SkiaSharp.HarfBuzz` (3.119.4, pinned beside it) in `Scrinium.Desktop` only, for charts (CHART-1, built in POC-4; approved by the user 2026-12-22)
  - `Avalonia.Controls.DataGrid` (12.1.2, pinned; MIT) in `Scrinium.Desktop` only, for the file metadata window (UI-42; approved by the user 2026-12-24)

  Approved 2026-12-20 in the architecture review; setup notes and licenses are in `docs/ARCHITECTURE_REVIEW.md` "Package approvals". Pin their versions when adding them and add their notices to `third-party/`.

  Use `--version 10.*` for the `Microsoft.Extensions.*` ones.
- Editing `global.json`, `Directory.Build.props`, `.editorconfig`, or a project's target framework.
- `git stash`, `git reset` (without `--hard`), `git checkout`/`git restore` of files, `git merge --abort`, or `git rebase --abort`.
- Anything outside this repository folder, installing tools, or network access.

**Never**
- Run anything that creates a git commit: `git commit`, `git merge`, `git pull`, `git rebase`, `git cherry-pick`, `git revert`, `git am`, or any `--continue`. The user makes every commit. Leave finished work uncommitted.
- Run irreversible git operations: `git push`, `git reset --hard`, `git clean -f`, `git stash drop`/`clear`, `git branch -D`.
- Edit files outside this repository, inside `.git/`, or in `.clinerules/hooks/`.
- Write secrets, keys, or connection strings into files; use user-secrets or environment variables. **One exception:** the local dev stack may use obvious dev-only defaults in `.env.example`, `docker-compose.yml`, `docker/` and the Keycloak dev realm (e.g. `scrinium-dev-only`, `password`). Never put a real or shared credential there, and never copy those defaults into `appsettings*.json`.
- Put real patient data or other PHI/PII in code, tests, fixtures, logs, or prompts. Use obviously synthetic data only.
- Disable or skip tests, or suppress analyzer warnings, to make a build pass.

## Plan tracking (PLAN.md)

`PLAN.md` is the project's only working memory. Don't create other memory or context files.

- **"Implement <ID>"** (e.g. `implement DOC-1`): find the ID in `PLAN.md`. If the item says *(blocked by: …)*, tell the user what it waits for before starting. If it links a spec in `docs/tasks/`, follow that spec exactly; it is your task. If there is no spec, write `docs/tasks/<ID>.md` from `docs/TASK_TEMPLATE.md`, then stop and ask the user to review it before writing any code. Never start an item marked *(user)*.
- **Start:** read the **Current focus** block at the top of `PLAN.md`, then only the roadmap item your task touches. Read `docs/ARCHITECTURE.md`, `docs/HISTORY.md` or `INGESTION.md` only when the task needs them.
- **End:** overwrite **Current focus** (max 15 lines: updated date, goal, last done, next, blockers, key files, watch out). Replace it; never append to it.
- **Finished items:** move `- [x]` items out of `PLAN.md` into `docs/HISTORY.md` under a dated heading, newest first. `PLAN.md` keeps open items only.
- **Done means verified.** Mark an item `- [x]` only when:
  1. the Definition of done passes, **and**
  2. a passing test covers the behavior, or you actually ran it and saw it work. For desktop UI items, a passing UI live check (with its screenshots looked at) counts as running it.
  
  If it builds but you couldn't verify it, leave it `- [ ]` and append `(implemented, unverified)`.
- A project that is not in `Scrinium.slnx` is not built, so nothing in it can be marked done.
- Never add an item and mark it `[x]` in the same edit.
- Don't mark partially finished work as done. Add follow-ups and blockers you discover as new `- [ ]` items instead of silently skipping them.
- Keep the file's existing format and sections.

