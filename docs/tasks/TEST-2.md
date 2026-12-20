# TEST-2: Integration tests against real PostgreSQL, Solr and SeaweedFS

**PLAN item:** Roadmap §1 "Architecture foundations", TEST-2. **Status:** done 2026-12-20. Approved by the user and built as one unit, not three steps; open questions taken with the recommendations. Notes in `docs/HISTORY.md`.

**Goal:** The code that only real services can check is tested against them, in containers the tests start themselves: the outbox claim with `FOR UPDATE SKIP LOCKED`, the `NOTIFY` trigger and listener, the dead-letter view, the document number sequence and the EF migrations on PostgreSQL; schema setup, indexing, ACL-filtered search and deletes on Solr; blob round trips on SeaweedFS. The existing test projects keep running without any container.

**Why it is split:** about 15 new files across three services. Like ARCH-1, it is one design built in three steps, each its own `implement TEST-2a` / `2b` / `2c` conversation that ends with the Definition of done passing. PLAN.md gets three lines pointing here.

**What is there today (checked 2026-12-20):**
- SQLite in-memory stands in for PostgreSQL in `tests/Scrinium.Ingestion.Tests` (`SqliteTestDatabase`). `OutboxRepositoryTests` fakes a claim by setting the lock directly; its header comment says TEST-2 covers the claim itself.
- PostgreSQL-only code: `OutboxRepository.ClaimAsync` (raw SQL, `NpgsqlParameter`), `PostgresDocumentNumberAllocator` (`nextval('"DocumentNumbers"')`; the sequence exists only when `Database.IsNpgsql()`), `PostgresOutboxSignal` (`LISTEN scrinium_outbox` on an `NpgsqlDataSource`), and in the migrations the notify trigger on `OutboxDeliveries` and the `outbox_dead_letters` view.
- Solr and SeaweedFS are tested only with `RecordingHttpMessageHandler` (no network).
- Images pinned in `docker-compose.yml`: `postgres:19-alpine`, `solr:10.1` (`solr-precreate scrinium`), `chrislusf/seaweedfs:4.58` (`server -dir=/data -filer`, filer on 8888).
- This machine runs Podman, not Docker. `--blame-hang-timeout` does not stop a hung xUnit v3 test (ISSUE-10).

## Decisions already made (don't revisit)

- **Packages** (approved 2026-12-20, `docs/ARCHITECTURE_REVIEW.md` "Package approvals"): `Testcontainers` and `Testcontainers.PostgreSql`, newest stable version at implementation, pinned exactly; licenses and notices into `third-party/`. Solr and SeaweedFS use the generic `ContainerBuilder`. Npgsql already comes with the EF provider. No other package; stop on `NU1901`–`NU1904`.
- **Own project: `tests/Scrinium.Containers.Tests`**, created with the AGENTS.md "New test project" steps (xUnit v3 3.2.2, runner 3.1.5, `OutputType` `Exe`), referencing `Scrinium.Infrastructure` and `Scrinium.Core`, plus `Moq` and `Microsoft.Extensions.TimeProvider.Testing` as needed. It is **added to `Scrinium.slnx`**, so it is built, formatted and analyzed like every project.
- **Opt-in with an environment variable, so `dotnet test` needs no containers.** Container tests run only when `SCRINIUM_CONTAINER_TESTS=1`. Without it, each is reported as **skipped** with a reason naming `docker/container-tests.ps1` (xUnit v3's `Skip`/`SkipUnless`, through one attribute such as `[ContainerFact]`), no container starts and no Docker endpoint is contacted. With it set, a missing or broken container runtime **fails** the tests; it never turns into a skip. Detecting the runtime automatically is ruled out: a broken Podman would silently skip everything. The default `dotnet test` summary therefore shows a "Skipped" count; that is expected, and AGENTS.md says so.
- **Plain unit tests in the project always run.** The image check below and any pure helper tests are ordinary `[Fact]`s.
- **One container per service per test run** (xUnit v3 assembly fixtures: `PostgresFixture`, `SolrFixture`, `SeaweedFsFixture`), started on first use, disposed at the end. Ports are random (Testcontainers' mapped ports), so the tests run while the dev stack is up and never touch its data.
- **Isolation inside a container:**
  - PostgreSQL: each test class creates its own database (`CREATE DATABASE` with a generated name; the name comes from code, never from input, and is quoted with `NpgsqlCommandBuilder.QuoteIdentifier`) and applies the real migrations with `MigrateAsync()`. Tests in a class share that database and use their own rows (fresh ids, their own consumer name).
  - Solr: each test class creates its own core with the CoreAdmin API (`action=CREATE`, `configSet=_default`) and runs `SolrSchemaInitializer` on it, as the Worker does. If CoreAdmin can't create a core on `solr:10.1` in standalone mode, use the one precreated core with unique tokens and ids per test, and say so in the PR notes.
  - SeaweedFS: unique blob keys per test.
- **Images live in one place in the test code and are checked against `docker-compose.yml`.** `ContainerImages` holds the three image tags as constants. An ordinary unit test reads `docker-compose.yml` from the repo root and asserts the three tags match, so the tests can't drift from the dev stack. Updating an image means changing both.
- **Podman support lives in a script, not in the tests:** `docker/container-tests.ps1` (pwsh), shaped like `docker/ui-live-check.ps1`:
  - finds Podman's Docker-compatible endpoint (`podman machine inspect` on Windows; the pipe or socket path) and sets `DOCKER_HOST`; uses an existing `DOCKER_HOST` if one is set;
  - sets `TESTCONTAINERS_RYUK_DISABLED=true` when it is talking to Podman (Ryuk needs a privileged socket mount that rootless Podman doesn't give), and `SCRINIUM_CONTAINER_TESTS=1`;
  - runs `dotnet test tests/Scrinium.Containers.Tests` with the AGENTS.md flags, passing `-Filter` through, and **stops the run after a time limit** (default 15 minutes, `-TimeoutMinutes`), because of ISSUE-10;
  - with Ryuk off, the fixtures dispose their containers; the script then removes any container still labelled with this run's session label (each fixture adds `scrinium.tests.session=<id>`, the id passed in by the script), and only those;
  - exits 0 when all tests pass, 1 when a test fails or the runtime can't be reached, 2 for bad arguments.
- **Every container test has a timeout** (`[ContainerFact(Timeout = 60_000)]` or similar on async tests), and every container start has a wait strategy with a 2-minute limit, so a hang fails instead of blocking.
- **Time:** where the code under test takes `TimeProvider`, use `FakeTimeProvider` (the claim passes `@now` as a parameter, so PostgreSQL's own clock doesn't matter). Solr writes use `commitWithin=1000`: poll the search for up to 10 seconds instead of sleeping.
- **The SQLite tests stay** as the fast suite. Only the comment in `OutboxRepositoryTests` changes, to name the new claim tests.
- **Data:** synthetic only (`Synthetic Document 1`, tokens like `user_test-a`). No PHI.

## Steps

### TEST-2a: Project, fixtures, script, migrations and the outbox claim

**Done when:**
- `tests/Scrinium.Containers.Tests` exists, is in `Scrinium.slnx`, has `ContainerFactAttribute`, `PostgresFixture`, `ContainerImages`, and the packages with notices in `third-party/`.
- `ContainerImagesTests.Tags_MatchDockerCompose` passes in a plain `dotnet test`.
- A plain `dotnet test` (no variable) reports the container tests as skipped, starts no container, and passes. Check it with Podman's machine stopped, and report the summary line.
- `docker/container-tests.ps1` runs the project against Podman on this machine and passes. Report its summary line and that no container from the run is left (`podman ps -a`).
- `MigrationTests` (PostgreSQL):
  - every migration applies to an empty database, and `GetPendingMigrationsAsync` is then empty;
  - the notify trigger on `OutboxDeliveries` exists (`pg_trigger`), and the `outbox_dead_letters` view exists (`information_schema.views`);
  - `PostgresDocumentNumberAllocator` returns increasing, distinct numbers across two `DbContext`s.
- `OutboxClaimTests` (PostgreSQL, `OutboxRepository.ClaimAsync`):
  - returns the oldest pending deliveries first, at most `batchSize`, and only the given consumer's;
  - skips processed deliveries, deliveries with `Attempts >= maxAttempts`, and deliveries whose lease hasn't run out; takes one whose lease ran out;
  - sets `LockedBy` and `LockedUntil = now + lease`;
  - **`SKIP LOCKED`:** while context A holds an open transaction over its claim, context B's claim at the same `now` returns only other deliveries;
  - **no double claim:** 200 deliveries claimed by 8 concurrent claims on separate contexts, batch size 30: every delivery is claimed exactly once;
  - `CompleteAsync` after a claim marks the deliveries processed, and a claim by another worker after the lease ran out makes the first worker's `CompleteAsync` change nothing (the lease check on PostgreSQL).
- `docker/README.md` has a "Container tests" section (what the script does, Podman notes, the variable). AGENTS.md: a "Test (containers)" row in Commands, the skipped count explained, and a "Copy these files" row for a container test.
- Definition of done in AGENTS.md passes, **and** `docker/container-tests.ps1` passes.

**Files:** `tests/Scrinium.Containers.Tests/` (csproj, `ContainerFactAttribute.cs`, `ContainerImages.cs`, `ContainerImagesTests.cs`, `PostgresFixture.cs`, `PostgresTestDatabase.cs`, `MigrationTests.cs`, `OutboxClaimTests.cs`), `Scrinium.slnx`, `docker/container-tests.ps1`, `docker/README.md`, `AGENTS.md`, `third-party/`, the comment in `tests/Scrinium.Ingestion.Tests/OutboxRepositoryTests.cs`. Copy the test shape of `OutboxRepositoryTests.cs`.

### TEST-2b: The rest of PostgreSQL

**Done when:**
- `OutboxSignalTests` (`PostgresOutboxSignal`, run the way the Worker runs it through `OutboxSignalListener`):
  - `WaitAsync` returns well before its timeout (timeout 30 s, returns in under 5 s) when another context adds an outbox message;
  - it returns at the timeout when nothing is added;
  - after the listening backend is killed (`pg_terminate_backend` from another connection), a later insert still wakes it once it has reconnected.
- `DeadLetterViewTests`: a delivery failed 5 times shows in `outbox_dead_letters` with its message id, type, payload, consumer, attempts, last error and created-at; a delivery with fewer attempts or already processed doesn't.
- `OutboxRetentionTests` (PostgreSQL): an old event with all deliveries processed is deleted with its deliveries (cascade); an old event with a pending or dead delivery stays; a recent processed event stays.
- `RepositoryTests` (PostgreSQL), short versions of the SQLite tests, to catch Npgsql translation differences: `SheetRepository.GetByIdsAsync`, `SourceFileRepository.GetByIdsAsync` and `GetMetadataForFilesAsync`, `OutboxRepository.AddSheetIndexMessagesForAllSheetsAsync`.
- `DocumentIngestionTests` (PostgreSQL): `DocumentIngestionService` with a fake `IStorageService` and the mock splitter stores the root, children, source file, ACL rows and outbox messages with deliveries, with the document number taken from the real sequence.
- Definition of done in AGENTS.md passes, and `docker/container-tests.ps1` passes.

**Files:** `tests/Scrinium.Containers.Tests/` (`OutboxSignalTests.cs`, `DeadLetterViewTests.cs`, `OutboxRetentionTests.cs`, `RepositoryTests.cs`, `DocumentIngestionTests.cs`, a fake storage if the Ingestion tests' one can't be shared). Copy `DocumentIngestionIntegrationTests.cs` for the ingestion test.

### TEST-2c: Solr and SeaweedFS

**Done when:**
- `SolrFixture` starts `solr:10.1` and waits for the admin API; `SeaweedFsFixture` starts `chrislusf/seaweedfs:4.58` with the compose command and waits for the filer.
- `SolrSchemaTests`: `SolrSchemaInitializer` applies the schema to a fresh core, and a second run changes nothing.
- `SolrSearchTests` (`SolrSearchService` on a real core):
  - `UpdateSheetsAsync` indexes sheets, and a search finds them by text (polling for `commitWithin`);
  - a search with tokens returns only sheets whose ACL has one of them; a search without a matching token returns nothing;
  - a delete in `UpdateSheetsAsync` removes the sheet from results;
  - highlighting returns a snippet with the match marked;
  - the rebuild's reset (SEARCH-3) empties the core.
- `SeaweedFsStorageTests` (`SeaweedFSStorageService` against the filer): upload then open returns the same bytes and content type; `PutBlobAsync` with a key, `BlobExistsAsync` true, `DeleteBlobAsync`, then `BlobExistsAsync` false and `OpenBlobAsync` null; a 5 MB blob round-trips intact (hash compare); opening a key that never existed returns null.
- Definition of done in AGENTS.md passes, and `docker/container-tests.ps1` passes.

**Files:** `tests/Scrinium.Containers.Tests/` (`SolrFixture.cs`, `SolrTestCore.cs`, `SolrSchemaTests.cs`, `SolrSearchTests.cs`, `SeaweedFsFixture.cs`, `SeaweedFsStorageTests.cs`). Copy the request setup of `SolrSearchServiceTests.cs`, but with a real `HttpClient`.

## Out of scope

- CI (OPS-1). It will set `SCRINIUM_CONTAINER_TESTS=1` and needs a container runtime; note that in the OPS-1 line, don't build it.
- Keycloak, Tika and Gotenberg containers; API endpoint tests against containers (TEST-1 covers endpoints in memory).
- S3 storage tests: STOR-1 adds them to this project against the SeaweedFS S3 gateway, and retires the filer tests with the filer service.
- Moving or deleting the SQLite tests, or adding `Microsoft.EntityFrameworkCore.Sqlite` anywhere else.
- Fixing ISSUE-10; the script's time limit works around it.
- Any production code change. If a test finds a bug, stop and report it with the failing test; fixing it is a new PLAN item unless it's a one-line fix the user approves.

## Open questions for the review

1. **Skip versus not in the solution.** The spec puts the project in `Scrinium.slnx` and skips its container tests unless `SCRINIUM_CONTAINER_TESTS=1`, so `dotnet test` shows a skipped count. The alternative is to leave the project out of the solution and run it only through the script; then it isn't built or format-checked by the Definition of done, and AGENTS.md says such a project can't be marked done. Recommendation: in the solution, skipped by default.
2. **Should the Definition of done require `docker/container-tests.ps1`** for tasks that touch persistence, the outbox, Solr or storage? Recommendation: yes, added to AGENTS.md in TEST-2a for those areas only.
3. **Project name:** `Scrinium.Containers.Tests` (says what it needs) or `Scrinium.Integration.Tests`.
