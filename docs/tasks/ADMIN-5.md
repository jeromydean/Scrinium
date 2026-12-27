# ADMIN-5: Database health

**PLAN item:** Backlog §1 "Features": ADMIN-5. **Status:** draft, waiting for the user's review. Written 2026-12-27. Answer the **Questions for the review** first; each has a recommendation, and the rest of the spec assumes it.

**Goal:** An admin with `system.health` sees whether PostgreSQL's tables and indexes are in good shape, and System status warns about the faults that need someone to act. Read-only: repairs are ADMIN-6.

## Questions for the review

1. **Where does it go?** Recommended: its own Settings page, **Database**, below Search index. The database has 25 tables and 58 indexes today, too many for a card on System status. The problems still appear on System status.
2. **Which findings are problems, and which are only marked on the page?** Recommended: four problems (invalid index, cleanup falling behind, a transaction open over 1 hour, changed text sorting). Wasted index space is only marked, because it slows things down rather than breaking them, and until ADMIN-6 the app offers no fix.
3. **Is an estimate of wasted space good enough?** Recommended: yes. The exact number needs the `pgstattuple` extension, extra rights, and a read of every index in full. The estimate's one blind spot is under **Measured**.

**What exists (read before writing code):**
- `IDatabaseStatsReader` / `DatabaseStatsRepository`: the database's size, its 5 largest tables, and the latest migration. It returns `null` on SQLite.
- `SystemHealthService` builds `HealthSnapshot`; `HealthProblemDetector` (pure) turns it into problems; `HealthThresholds` is bound from `Health:Thresholds`.
- The page to copy: `AdminSearchIndexEndpoints`, `SearchIndexViewModel`, `Views/Settings/SearchIndexView.axaml`, and its entry in `SettingsPage`, `SettingsViewModel` and `SettingsView.axaml`.
- `AdminHealthQueryTests` (container tests of the health queries).

## Measured on PostgreSQL 19.0, 2026-12-27

On the dev stack (read-only) and a throwaway container with a 200,000-row table:

- **Cost:** the table query took 13 ms and the index query 26 ms, with 25 tables and 58 indexes.
- **The row statistics can be lost.** On the dev stack `n_live_tup` said 193 for `Sheets`, while `pg_class.reltuples` said 16,726, and most tables had no vacuum or analyze time. PostgreSQL discards these counters after an unclean stop. So row counts come from `reltuples`, and a missing vacuum time is not a fault.
- **`reltuples` is -1** for a table that was never analyzed: shown as unknown.
- **The wasted space estimate was close to `pgstatindex`**, except for indexes with many equal values:

  | Index | Estimated | Real |
  |---|---|---|
  | Primary key, freshly built | 1% | 0% |
  | Primary key, after deleting 70% of the rows | 70% | 70% |
  | Two distinct values, after deleting 70% | 3% | 68% |

  PostgreSQL stores equal values once, so such an index is smaller than the estimate expects. The estimate can miss waste there; it doesn't invent any.
- **Some waste is normal.** Healthy dev indexes show up to about 50% (`IX_Sheets_BundleId_Position`), so the mark starts at 60%.
- **A failed `CREATE INDEX CONCURRENTLY` leaves an index with `indisvalid` false.** An index still being built can look the same, so that case is told apart with `pg_stat_progress_create_index`.
- **A login without `pg_read_all_stats` sees no transaction times of other logins.** They come back empty, not as an error, so "none" and "not allowed to see" must be told apart. Table and index statistics were visible without it.
- **The dev image reports no text sorting version** (Alpine), so the sorting check can never fire there. It works on images that report one.

## Decisions already made (don't revisit)

1. **Read-only.** Rebuilding an index and vacuuming are ADMIN-6 (agreed with the user 2026-12-27: health first).
2. **No PostgreSQL extension, no extra rights required.** What the login may not see is shown as unknown.
3. **"Never used" is information, not a problem.** Unique indexes enforce rules even when no query reads them, and the counters start again when statistics are lost.
4. **No query text, user name or client address** of a transaction is read or shown: SQL can contain document data. Only the process id, application name and start time.
5. **No history or chart** (ADMIN-1's decision; OPS-3 is the place for that).
6. **No new packages, no EF model change, no migration.**

## Thresholds (`Health:Thresholds`)

| Setting | Default | Meaning |
|---|---|---|
| `DeadRowsMinimum` | `10000` | Fewer dead rows than this are never a problem. |
| `VacuumBehindFactor` | `2` | Dead rows above this many times the table's autovacuum trigger are a problem. |
| `OldTransaction` | `01:00:00` | A transaction open longer than this is a problem. |
| `IndexWastePercent` | `60` | Together with the next one: the page marks the index. |
| `IndexWasteMinimumBytes` | `52428800` (50 MB) | Less wasted space than this is never marked. |

## Changes

1. **Core, `Health/`** (records, one per file, documented).
   - `DatabaseTableHealth(string Name, long? Rows, long DeadRows, long TableBytes, long IndexBytes, DateTime? LastVacuumAt, DateTime? LastAnalyzeAt, long? VacuumTrigger)`. `VacuumTrigger` is `null` when autovacuum is off for the table or `Rows` is unknown.
   - `DatabaseIndexHealth(string Table, string Name, string Method, long Bytes, bool IsValid, bool IsBuilding, bool IsUnique, long Scans, DateTime? LastUsedAt, long? ExpectedBytes)` with `long? WastedBytes` (never below 0) and `double? WastedPercent`. Both are `null` without `ExpectedBytes`, or when the index is under 1 MB: a few pages of rounding would look like waste.
   - `OpenTransaction(int ProcessId, string Application, DateTime StartedAt)`.
   - `DatabaseHealth(DateTime CheckedAt, IReadOnlyList<DatabaseTableHealth> Tables, IReadOnlyList<DatabaseIndexHealth> Indexes, OpenTransaction? OldestTransaction, bool CanSeeTransactions, bool SortingChanged)`.
   - `HealthThresholds` gets the settings above, `bool IsVacuumBehind(DatabaseTableHealth)` and `bool IsWasteful(DatabaseIndexHealth)`, so the detector and the API can't disagree.
   - `HealthSnapshot` gets `DatabaseHealth? DatabaseHealth { get; init; }`.
   - `IDatabaseHealthReader` with `Task<DatabaseHealth?> ReadAsync(CancellationToken ct = default)`; `null` when unknown.

2. **Problems** (`HealthProblemDetector`, `HealthProblemCodes`). All are warnings. Action: the new `OpenDatabase`, which leads to the page (`HealthNavigation.Database`).

   | Code | When | Title |
   |---|---|---|
   | `db-index-invalid` | One for all indexes with `IsValid` false and `IsBuilding` false | "A database index is broken" / "3 database indexes are broken" |
   | `db-vacuum-behind` | One for all tables where `IsVacuumBehind` | "Database cleanup is falling behind" |
   | `db-old-transaction` | The oldest transaction is older than `OldTransaction` | "A database transaction has been open for 3 hours" |
   | `db-sorting-changed` | `SortingChanged` | "The database's text sorting changed" |

   The explanations say what it means, then what to do, like the existing ones:
   - Broken index: names them. "Searches of the database can't use it, and a unique one may not prevent duplicates. This usually follows an index build that failed. A database administrator should rebuild or drop it."
   - Cleanup: names up to three tables with their dead rows. "Deleted and changed rows pile up, which slows uploads and search updates. Check that autovacuum is on and that no old transaction holds it back."
   - Old transaction: process id, application and start time (`Since` is the start). "PostgreSQL can't clean up rows while it is open. Check that program; restarting it ends the transaction."
   - Sorting: "The operating system or its libraries were updated, so indexes on text may be out of order and miss rows. A database administrator should rebuild the indexes, then run ALTER DATABASE … REFRESH COLLATION VERSION."

3. **Infrastructure.**
   - `DatabaseHealthRepository` (`Persistence/Repositories/`): the queries, as raw string literals. `null` when the database isn't PostgreSQL. System schemas are left out, as in `LargestTablesSql`.
     - **Command timeout 5 s.** The size functions wait for a table that is exclusively locked, and the page must not hang on it.
     - **Tables:** `pg_class` joined to `pg_stat_user_tables`. `Rows` is `reltuples`, `null` below 0. The times are the later of the manual and automatic one. `VacuumTrigger` is `threshold + scale factor × rows`, capped at `autovacuum_vacuum_max_threshold` when the server has that setting. A table's own options win over the server's, so OPS-8's tuning is respected.
     - **Indexes:** the query below, tested on 2026-12-27.
     - **Oldest transaction:** `pg_stat_activity` for the current database, `backend_type = 'client backend'`, without the reader's own `pg_backend_pid()`. `CanSeeTransactions` is `pg_has_role(current_user, 'pg_read_all_stats', 'USAGE')`; without it `OldestTransaction` is `null`.
     - **`SortingChanged`:** `datcollversion` and `pg_database_collation_actual_version(oid)` are both known and differ.
   - `CachedDatabaseHealthReader : IDatabaseHealthReader` (singleton) keeps a result for **30 s**, and opens its own scope to read. System status polls every 5 s for every admin, and so does the status bar's summary. Concurrent callers share one read.
     - A `NpgsqlException` or timeout is logged and gives `null`, also kept for 30 s, so a locked table doesn't cost every request 5 s. The caller's cancellation is rethrown and not kept.
     - ADMIN-3 plans a `TimedCache<T>`. Whichever is built first creates it, and the other uses it. The rule for failures above stays in this reader.
   - `SystemHealthService` takes the reader and sets `DatabaseHealth`.

   ```sql
   SELECT t.relname AS "Table", c.relname AS "Name", am.amname AS "Method",
     pg_relation_size(c.oid) AS "Bytes", i.indisvalid AS "IsValid", i.indisunique AS "IsUnique",
     EXISTS (SELECT 1 FROM pg_stat_progress_create_index AS p WHERE p.index_relid = c.oid) AS "IsBuilding",
     s.idx_scan AS "Scans", s.last_idx_scan AS "LastUsedAt",
     CASE WHEN am.amname = 'btree' AND c.reltuples >= 0 AND w.columns = i.indnatts
       THEN (1 + ceil(c.reltuples * (4 + 8 * ceil((8 + w.width) / 8.0))
         / ((current_setting('block_size')::int - 40) * coalesce(f.fill, 90) / 100.0))) * current_setting('block_size')::int
     END::bigint AS "ExpectedBytes"
   FROM pg_index AS i
   JOIN pg_class AS c ON c.oid = i.indexrelid
   JOIN pg_class AS t ON t.oid = i.indrelid
   JOIN pg_namespace AS n ON n.oid = t.relnamespace
   JOIN pg_am AS am ON am.oid = c.relam
   LEFT JOIN pg_stat_user_indexes AS s ON s.indexrelid = c.oid
   LEFT JOIN LATERAL (
     SELECT o.option_value::int AS fill FROM pg_options_to_table(c.reloptions) AS o WHERE o.option_name = 'fillfactor') AS f ON true
   LEFT JOIN LATERAL (
     SELECT count(*) AS columns, sum(ps.avg_width) AS width
     FROM unnest(i.indkey::smallint[]) AS k(attnum)
     JOIN pg_attribute AS a ON a.attrelid = t.oid AND a.attnum = k.attnum
     JOIN pg_stats AS ps ON ps.schemaname = n.nspname AND ps.tablename = t.relname AND ps.attname = a.attname) AS w ON true
   WHERE n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg_toast%'
   ```
   An entry is 4 bytes of line pointer plus an 8-byte header and the columns' average width, rounded up to 8. `ExpectedBytes` is `NULL` for other index types, indexes on expressions, and tables without statistics.

4. **API.** `GET /api/admin/database` (`AdminDatabaseEndpoints`), needs `system.health`: the tables and indexes, largest first, with `vacuumBehind`, `wastedBytes`, `wastedPercent` (one decimal) and `isWasteful` worked out by the server; the oldest transaction and `canSeeTransactions`; `checkedAt`. It answers 503 with a problem description when the reader gives `null`.

5. **Client and desktop.**
   - `DatabaseHealthViewModel`, polling every 30 s while shown. `SettingsPage.Database`; the nav button `NavDatabase` below Search index, enabled by `CanViewSystem`.
   - `DatabaseHealthView`, three cards:
     - **Overview:** total table and index size, the oldest open transaction ("None", "Open for 3 hours", or "Unknown: the database login may not see it"), and "Checked at 14:02".
     - **Tables:** name, rows, dead rows, size, index size, last cleanup. An unknown time is "Not recorded".
     - **Indexes:** name, table, size, wasted space ("about 70% (120 MB)", or "–"), uses, last used, and state ("Broken", "Being built", or empty). Broken and wasteful ones come first, then the largest.
   - A line under Indexes: "Wasted space is an estimate and can be too low for columns with many equal values. Counts start again when PostgreSQL loses its statistics, such as after a crash."
   - No buttons, and no planned part for ADMIN-6 on the page.

6. **Docs.** `docs/ARCHITECTURE.md` "Decisions (and why)": a row "Database health from PostgreSQL's own statistics" with decisions 1 to 4 and the measurements behind them. `docker/README.md`: the thresholds, and that a production login needs `pg_read_all_stats` to show open transactions. `README.md`, "System health" bullet. `PLAN.md` and `docs/HISTORY.md` as usual.

## Done when

- **Core** (`HealthProblemDetectorTests`, `HealthThresholdsTests`, `DatabaseIndexHealthTests`):
  - each problem present, and absent just below its threshold; an index being built gives none; several broken indexes give one problem; no `DatabaseHealth` gives none;
  - `IsVacuumBehind` below the minimum, at and above the factor, and without a trigger;
  - wasted space for a normal index, one smaller than expected (0), one under 1 MB and one without an estimate (`null`); `IsWasteful` needs both limits.
- **Infrastructure:** the reader keeps a result for 30 s, shares one read between concurrent callers, turns a database error into `null`, and rethrows the caller's cancellation; `SystemHealthServiceTests` carries the result; `null` on SQLite.
- **API:** 200 with the computed fields, 401, 403, and 503 without a result. No field carries query text.
- **Client and desktop:** every text form above, the order of the indexes, `Clear()`, polling only while shown, the problem's button opens the page; a headless view test with light and dark screenshots showing a broken, a wasteful and a normal index.
- **Container tests** (own tables in the class's database):
  - every table and index of the real schema is listed, all valid;
  - an index left by a failed `CREATE UNIQUE INDEX CONCURRENTLY` is invalid and not being built;
  - after deleting 70% of a table's rows and `VACUUM ANALYZE`, the primary key's `WastedPercent` is between 60 and 80, and below 10 after a rebuild;
  - a table's own autovacuum options change its `VacuumTrigger`, and `autovacuum_enabled = false` gives `null`;
  - a transaction held open on another connection is found; a login without `pg_read_all_stats` gets `CanSeeTransactions` false and no error;
  - a table locked with `ACCESS EXCLUSIVE` gives `null` after the timeout instead of hanging.
- **UI live check:** a new `database-health` check opens the page, finds `Sheets` and `PK_Sheets`, and sees no broken index. Look at its screenshots.
- The Definition of done in AGENTS.md passes, container tests included.

## Files

- New: the Core records and `IDatabaseHealthReader`, `DatabaseHealthRepository`, `CachedDatabaseHealthReader`, `AdminDatabaseEndpoints` with its responses, the client records, `DatabaseHealthViewModel`, `DatabaseHealthView`, `Checks/DatabaseHealthCheck.cs`, and the tests.
- Changed: the files under **What exists**, `HealthProblemAction`, `HealthNames`, `HealthNavigation`, `IScriniumApiClient` and `ScriniumApiClient`, `Program.cs` of the API and of the live check, and the docs.

More than the usual 5 files: one feature from the database to the page. ADMIN-3 changes `HealthSnapshot`, `SystemHealthService` and the detector too, so don't build the two at the same time in one working tree.

## Out of scope

- Rebuilding indexes, vacuuming, ending transactions (ADMIN-6, or a database administrator).
- Changing autovacuum settings (OPS-8). This page shows whether they work.
- Slow queries (`pg_stat_statements`), missing-index advice, locks, connections, replication and backups.
- Checking for corruption (`amcheck`): it reads whole indexes.
- Keycloak's database.

## Decided during build

_(filled in by the implementing session)_
