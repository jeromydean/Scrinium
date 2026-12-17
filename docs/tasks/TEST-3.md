# TEST-3: Move every test project to xUnit v3

**PLAN item:** new, Roadmap §1 (before UI-5). **Status:** done 2026-12-17 (see docs/HISTORY.md).

**Goal:** Every test project uses the same xUnit: **xUnit v3 3.2.2**. The headless UI tests (UI-5) can then use `Avalonia.Headless.XUnit`, which needs xUnit v3, without a second xUnit in the repo.

**Findings that shaped this spec (checked on nuget.org 2026-12-17):**
- `Avalonia.Headless.XUnit` 12.2.2 (latest) depends on `xunit.v3.extensibility.core` **[3.2.2, 4.0.0)**. It doesn't accept xUnit v3 4.x (latest `xunit.v3` is 4.0.4). No Avalonia release allows 4.x yet.
- The newest 3.x is `xunit.v3` **3.2.2** (Apache-2.0). `xunit.runner.visualstudio` **3.1.5** (already used by five of the six projects) runs xUnit v3 3.x. 4.x of the runner pairs with xUnit 4.
- Today all six test projects use `xunit` 2.9.3, `Microsoft.NET.Test.Sdk` 17.14.1 and `coverlet.collector` 6.0.4. `Scrinium.Client.Tests` uses `xunit.runner.visualstudio` 3.1.4, the others 3.1.5.
- v2-only APIs in use: none. The only fixture is `IClassFixture<ScriniumApiFactory>` (API tests), which works unchanged in v3. No `ITestOutputHelper`, `IAsyncLifetime`, collections or `Xunit.Abstractions`.

**Decisions already made (don't revisit):**
- **Version:** `xunit.v3` **3.2.2** in all six test projects, pinned exactly, not `3.*`. Upgrade to 4.x only when `Avalonia.Headless.XUnit` allows it, and then do all projects together. Record this in `docs/ARCHITECTURE.md`.
- `xunit.runner.visualstudio` **3.1.5** everywhere. `Microsoft.NET.Test.Sdk` and `coverlet.collector` keep their versions (no unrelated upgrades).
- Set `<OutputType>Exe</OutputType>` in each test project. xUnit v3 test projects are executables.
- **Shared settings stay in each `.csproj`.** Don't move package versions into `Directory.Build.props` or add central package management; that needs a separate decision.
- The AGENTS.md "New test project" command creates an xUnit v2 project (`dotnet new xunit`). Update that row: after creating the project, replace `xunit` with `xunit.v3` 3.2.2, set `OutputType` to `Exe`, and use runner 3.1.5. Also add `xunit.v3` and `xunit.runner.visualstudio` to the test-project packages in AGENTS.md "Boundaries" (approved by the user 2026-12-17).
- **Analyzer findings from xUnit v3** (e.g. xUnit1051, "use `TestContext.Current.CancellationToken`") are fixed in the code, never suppressed: pass `TestContext.Current.CancellationToken` where a test calls a method that takes a `CancellationToken`. Don't change what any test asserts. If the number of such edits is very large (more than about 150 calls), stop and report the count before doing them.
- `dotnet test` stays the command. No switch to Microsoft.Testing.Platform's `dotnet run`-based runner, and the commands in AGENTS.md don't change.

**Done when:**
- All six test projects reference `xunit.v3` 3.2.2 and `xunit.runner.visualstudio` 3.1.5, have `OutputType` `Exe`, and no longer reference `xunit` (v2).
- `dotnet test` runs the same tests as before, with the same per-project counts: Core 114, Client 26, Worker 11, Infrastructure 93, Ingestion 67, API 32 (total 343). Report any difference in a count and explain it.
- The "Test (one)" command in AGENTS.md (`--filter ... -- RunConfiguration.TreatNoTestsAsError=true`) still fails on a filter that matches nothing, and still passes on one that matches. Run both and report.
- AGENTS.md (new-test-project row, Boundaries) and `docs/ARCHITECTURE.md` (xUnit v3 3.2.2 and why not 4.x) are updated.
- Definition of done in AGENTS.md passes.

**Files:** `tests/*/*.csproj` (six), test `.cs` files only where an analyzer requires it, `AGENTS.md`, `docs/ARCHITECTURE.md`.

**Out of scope:** new tests, `Avalonia.Headless.XUnit` (UI-5), central package management, upgrading other test packages, Microsoft.Testing.Platform.