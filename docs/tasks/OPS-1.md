# OPS-1: Continuous integration on GitHub Actions

**PLAN item:** Roadmap §1 "Architecture foundations", OPS-1 (moved up by the architecture review, finding F8 in `docs/ARCHITECTURE_REVIEW.md`; also LIC-3 and ISSUE-10). **Status:** draft, written 2026-12-20. Waiting for the user's review of the questions at the end.

**Goal:** Every push to `main` and every pull request into it runs the Definition of done from `AGENTS.md` on GitHub's runners: build with 0 warnings, all tests, the format check and the container tests. Each run has a time limit, and a red run says which step failed.

**What is there today (checked 2026-12-20):**
- The repository is on GitHub (`origin` = `github.com/jeromydean/Scrinium`). There is no `.github/` folder and no CI of any kind.
- The SDK is pinned by `global.json` (10.0.405, `rollForward: latestFeature`). `Directory.Build.props` sets `TreatWarningsAsErrors`, so a NuGet vulnerability warning (NU1901–NU1904) already fails the build.
- Package versions float (`10.*`), and there are no lock files.
- `docker/container-tests.ps1` runs the container tests. It prefers Podman when it is installed, sets `DOCKER_HOST` and turns Ryuk off for Podman, pulls the images and kills `dotnet test` after `-TimeoutMinutes`. It has only been run on Windows, and two things in it would break on a Linux runner:
  - The project path is written with a backslash (`'tests\Scrinium.Containers.Tests'`), which PowerShell on Linux does not treat as a path separator.
  - GitHub's Ubuntu runners have both Podman and Docker installed. The script would pick Podman, whose rootless socket isn't running there; Docker is the runtime that works on those runners.
- `Scrinium.Desktop` is a `WinExe` that uses WebView2. Its headless tests (`Scrinium.Desktop.Tests`) have only ever run on Windows.
- `--blame-hang-timeout` does not stop a hung xUnit v3 test (ISSUE-10). Only an outer time limit does.

## Decisions already made (don't revisit)

- **The Definition of done is the CI contract.** CI runs the same commands as `AGENTS.md` "Commands", so a green local run and a green CI run mean the same thing. The commands are not changed for CI, except that CI adds `--logger trx` and a results directory.
- **The container tests run in CI**, with `SCRINIUM_CONTAINER_TESTS=1`, through `docker/container-tests.ps1`, under a time limit (PLAN line).
- **No secrets.** CI needs none: the tests use no external service, and the container tests start their own containers. The workflow gets `permissions: contents: read` and nothing more.
- **The agent never pushes** (`AGENTS.md` Boundaries). The agent writes the workflow; the user pushes it and reports the first run. So the item can be marked done only after the user has seen a green run (see "Done when").
- **Out of CI for now:** the UI live check (it needs the whole dev stack with Keycloak) and the e2e smoke test.

## Design

**One workflow file, `.github/workflows/ci.yml`, with two jobs that run in parallel:**

1. **`build-test` on `windows-latest`.** Windows is the platform the project is developed on, and the desktop app targets it.
   - Check out the code; `actions/setup-dotnet` with `global-json-file: global.json`; cache `~/.nuget/packages`, keyed on a hash of every `*.csproj`, `Directory.Build.props` and `global.json` (there are no lock files to key on).
   - `dotnet restore`
   - `dotnet build --nologo -v q --tl:off --no-restore`
   - `dotnet test --nologo -v q --tl:off --no-build --blame-hang-timeout 2m --blame-hang-dump-type none --logger trx --results-directory TestResults`. The step has `timeout-minutes: 15` because of ISSUE-10. The container tests show as skipped here, as they do locally.
   - `dotnet format --verify-no-changes --no-restore`
   - Always (pass or fail), upload as artifacts: `TestResults/**/*.trx` and the headless screenshots `tests/Scrinium.Desktop.Tests/bin/**/screenshots/*.png`. Keep them 14 days.
2. **`container-tests` on `ubuntu-latest`.** Windows runners can't run Linux containers; the Ubuntu runner has Docker.
   - Check out; setup-dotnet from `global.json`; the same NuGet cache.
   - `pwsh ./docker/container-tests.ps1 -Runtime docker -TimeoutMinutes 20`. The step's `timeout-minutes: 25` is a second limit behind the script's.
   - Ryuk stays **on** with Docker. That is the script's existing behavior: Ryuk is turned off only for Podman.

**Workflow settings:**
- Triggers: `push` to `main`, `pull_request` into `main`, and `workflow_dispatch` (run by hand).
- `concurrency: ci-${{ github.ref }}` with `cancel-in-progress: true`, so a new push cancels the older run of the same branch.
- Every job has `timeout-minutes: 30`.
- Third-party actions are pinned to a full commit SHA, with the version in a comment (`uses: actions/checkout@<sha> # v4.x.y`). A tag can be moved to point at other code; a SHA cannot.
- `DOTNET_CLI_TELEMETRY_OPTOUT=1`, `DOTNET_NOLOGO=1` and `AVALONIA_TELEMETRY_OPTOUT=1` (see `third-party/README.md` "Findings"). `NUGET_PACKAGES` is set to the cached folder.

**Changes to `docker/container-tests.ps1`:**
- New parameter `-Runtime auto|podman|docker` (default `auto`, which keeps today's order: Podman, then Docker). Any other value exits with code 2.
- The project path is built with `Join-Path $repoRoot 'tests' 'Scrinium.Containers.Tests'`, so it works on every OS.
- Nothing else changes: the session label, image pulls, kill on timeout and exit codes stay as they are.

**Docs:**
- `docker/README.md` "Container tests": the `-Runtime` parameter, and that CI runs the tests with Docker on Linux.
- `AGENTS.md`: one line under "Commands", saying CI (`.github/workflows/ci.yml`) runs the Definition of done on every push and PR, and that a red CI run is a broken build.
- `README.md`: a CI status badge.
- `third-party/README.md` "Used but not distributed": the GitHub Actions used (`actions/checkout`, `actions/setup-dotnet`, `actions/cache`, `actions/upload-artifact`; MIT, run by GitHub, never shipped).

## Done when

- `.github/workflows/ci.yml` exists as designed above.
- `docker/container-tests.ps1 -Runtime docker` and `-Runtime podman` both work locally (Podman on this machine). `-Runtime docker` without Docker installed exits with code 1 and says Docker wasn't found. `-Runtime bogus` exits with code 2.
- `.\docker\container-tests.ps1` (default `auto`) still passes locally, with the same count as before (61).
- The docs above are updated.
- The Definition of done in `AGENTS.md` passes locally.
- **The user pushes the change, and both jobs are green on GitHub.** Until the user confirms that, the PLAN line stays `- [ ]` with `(implemented, unverified)`. If the first run fails, the user pastes the failing step's log and the agent fixes it in the same task.

There are no new C# tests: the change is a workflow file, a script parameter and docs. The script change is checked by running it, as listed above.

**Files:** `.github/workflows/ci.yml` (new), `docker/container-tests.ps1`, `docker/README.md`, `AGENTS.md`, `README.md`, `third-party/README.md`, `PLAN.md`.

**Out of scope:**
- **CD**: publishing binaries, container images or releases, and the SBOM (OPS-2, which builds on this).
- The automated license and notice check (OPS-2, was LIC-3). CI makes it possible; it is part of OPS-2.
- Lock files or pinning the floating `10.*` versions. That changes `Directory.Build.props` and every project, so it is its own decision (question 4).
- A fix for ISSUE-10. CI only puts time limits around it.
- Branch protection and required checks. Those are GitHub settings that only the user can change (question 6).
- Running the UI live check or the e2e smoke test in CI.
- Code coverage reports, Dependabot and CodeQL.

## Review questions

1. **GitHub Actions** as the CI system? **Recommendation:** yes. The repository is already on GitHub, and Actions needs no extra service or account.
2. **Runners: Windows for build and tests, Ubuntu for the container tests?** On a private repository, Windows minutes count double against the free allowance (2,000 minutes a month on the Free plan). One run is expected to take about 8 to 12 Windows minutes and 5 Ubuntu minutes. If the repository is public, minutes are free. **Recommendation:** yes, as designed. The cheaper alternative is to run everything on Ubuntu, but nobody has tried the Avalonia headless tests on Linux yet; that could be a later item. Please also say whether the repository is public or private.
3. **Also run the plain unit tests on Ubuntu** in the `container-tests` job? This would catch Linux-only problems early, since the API and workers will probably run on Linux in production. It costs about 3 more Ubuntu minutes. If the desktop tests turn out to fail on Linux for platform reasons, that has to be decided then, because skipping tests isn't allowed. **Recommendation:** not in this item; add it as a follow-up item (`OPS-1b`) once CI is green.
4. **Lock files** (`RestorePackagesWithLockFile` in `Directory.Build.props`, and `dotnet restore --locked-mode` in CI)? With `10.*`, a new package release can change a CI run between two identical commits. **Recommendation:** not in OPS-1. Add a new PLAN item next to LIC-3, because it changes every project and needs your approval for `Directory.Build.props`.
5. **A newly published NuGet vulnerability turns CI red** with no code change, because NU1901–NU1904 are errors. That matches `AGENTS.md` (stop and report). **Recommendation:** keep it that way. Also add a weekly scheduled run (`schedule:`, Monday 06:00 UTC), so a new advisory shows up even in a week without pushes.
6. **Required checks on `main`** *(user)*: after the first green run, would you turn on branch protection with both jobs as required checks? Only you can change that setting. Note that this matters only if you work through pull requests; you currently commit straight to `main`. **Recommendation:** optional. CI still runs on every push to `main` either way.
7. **Pin actions by commit SHA** (more secure, but updating them is manual) or by major tag (`@v4`, simpler)? **Recommendation:** pin by SHA. Dependabot for actions could keep them current later, as its own item.
