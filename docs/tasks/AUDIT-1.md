# AUDIT-1: Audit log of reads and changes

**PLAN item:** Backlog §2, AUDIT-1 (D14). **Status:** draft, waiting for the user's review. Written 2026-12-30 from a decision session with the user. Three slices, one session each. Anything settled during the build goes under **Decided during build** at the end of this file.

**Goal:** Scrinium keeps a protected record of who viewed, searched, uploaded and changed what, when and from where. Each deployment chooses how much is recorded and for how long. Auditors can search and export the log through the API, and anyone who can open a document can ask for its change history. The screens come with AUDIT-2.

## Decisions already made (don't revisit)

By the user, 2026-12-30:

1. **Four audit levels, Full by default.**

   | Level | Views | Searches | Refused attempts | Changes |
   |---|---|---|---|---|
   | `Full` | every page sent, preloads marked | text, filters, the documents returned | yes | yes |
   | `Standard` | one entry per document opened | text, filters, result count | yes | yes |
   | `ChangesOnly` | no | no | no | yes |
   | `Off` | no | no | no | no |

2. **The level and the retention periods are server configuration.** They can't be changed from inside the app. A change of level is always recorded, including to and from `Off`.
3. **Views:** at Full, one entry for each page image, page PDF or page text the API sends. The desktop marks the pages it preloads and reports when one is shown, so the log tells "sent" from "seen".
4. **Thumbnails get no entries.** The search entry lists the documents it returned.
5. **Search text is kept.** Searches the app runs by itself (e.g. on Home) are marked automatic.
6. **Reads skip the outbox** and are written in batches straight to the audit table. **The response waits until its batch is saved; if that fails, the read is refused.** Changes keep coming through the outbox. This changes D14's "fed by the event log" for reads.
7. **Retention: 6 years by default, set separately for reads and changes.** Expired months are dropped whole.
8. **The database blocks changing and deleting entries** for the account Scrinium runs with. A separate maintenance account drops expired months. Accepted limit: a database superuser can still alter entries. No checksums.
9. **No emergency ("break-glass") access now.** It is a backlog item of its own (SEC-13). Until then an Access administrator can add someone to a document's access list, which is recorded in detail.
10. **Auditors see document numbers and titles**, but open no documents. Reading and exporting the log is itself recorded.
11. **Refused attempts are recorded** at Full and Standard: a document that exists but that the person can't see, and refused admin actions. The API's answers don't change.
12. **Entries keep names as they were at the time, plus ids:** statuses, tags, document types and people.
13. **A document's change history** covers how and when it arrived, its title, type, status, assignee and dates, and its tags and Access tags. Anyone who can open the document may see it. Changes to the access list show only to people with Manage. It never shows views or searches. Later workflows add their own entry types to the same history.
14. **Audit searches run in PostgreSQL.** No copy in OpenSearch.
15. **AUDIT-1 is the log and the API; AUDIT-2 is the screens.**
16. **AUDIT-1 doesn't wait for TEST-6.** It measures its own cost (slice 3). TEST-6 later measures the whole system with auditing on.

Proposed while writing this spec (**please check these**):

17. **At Standard, "opened" means the first page or page text sent** to that person for that document; more pages within 30 minutes add nothing. Each API instance keeps its own window, so two instances may record the same opening twice. Counting pages rather than page-list calls means a client can't skip the entry.
18. **What makes no entry:** facet counts, a document's facts and file metadata in the inspector, the lists of tags, types and statuses, and System status. "Similar documents" and finding text inside a document are recorded as searches.
19. **Preload and automatic marks come from the client**, so a modified client could send false ones. They only add a mark and never remove an entry. A request without a mark counts as seen, or as typed by the person.
20. **Sign-ins stay in the identity provider's log** (Keycloak in the dev stack).
21. **Reading the log is recorded at every level except `Off`**, also at `ChangesOnly`, and kept as long as changes.
22. **If the maintenance job stops, reads keep working:** months are created three ahead, and a default partition catches anything beyond them.

## Slice 1: the log, its protection and changes

1. **Tables.** `AuditReads` and `AuditChanges`, partitioned by month on `OccurredAt`. They are separate so each has its own retention. Common columns:
   - id, `OccurredAt`, category (`Read`, `Change`, `Access`, `Admin`), type, outcome (`Done`, `Refused`);
   - AUDIT-0's actor, client id and IP address, and the actor's name;
   - bundle id, document number and title where the entry is about a document;
   - `Details` (`jsonb`) for what is specific to the type.

   Indexes on time with actor, bundle and type. No foreign keys: entries outlive what they describe.
2. **Database accounts.** The dev stack uses one superuser for everything today. Add:
   - an application account for the API, Worker and processing worker, with only `INSERT` and `SELECT` on the audit tables;
   - a maintenance account that owns the audit tables, creates and drops their partitions, and is used only by the Worker's maintenance job through its own connection string.

   Migrations keep the existing owner account. `up.ps1`, the smoke test, the sample data script and the container tests follow. Dev-only passwords go in `.env.example`; nothing goes into `appsettings*.json`.
3. **Settings.** An `Audit` section: `Level`, `ReadRetentionMonths` (72) and `ChangeRetentionMonths` (72). An unknown level or a period below 1 stops startup with a clear message. Each process compares its level with the last one recorded for it and writes `AuditLevelChanged` when they differ, once even when several instances start together.
4. **Audit consumer** in the Worker (`audit`), copying `SearchIndexConsumer`. It subscribes to every event except `SheetIndexed`, `SheetRemoved` and `BundleIndexed`. The entry's id is the outbox message's id, so a repeated delivery adds nothing. At `Off` it completes deliveries without writing.
5. **Events that say enough.** The Worker reads events later, so names are added when the event is written:
   - `BundleAccessChanged` from a manual edit (`BundleAccessService`) and `RoleMappingChanged` carry only an id today. They get what was added and removed.
   - `BundleTagged`, `BundleUntagged` and `BundlePropertiesChanged` get names next to their ids. Titles, types, statuses, assignees and dates already have old and new values.
   - New `UploadReceived` (file name, size, person or import service, new or existing document), written in the upload's transaction; `UploadAttached` (page count); `UploadFailed` (reason).
6. **Maintenance job** in the Worker, daily: creates partitions three months ahead and drops months that are wholly past their retention. Each drop is recorded as an entry.

## Slice 2: reads

1. **Batch writer** in the API: requests hand over their entry and wait. A batch is written when the previous one finishes or after a few milliseconds, whichever is later, up to a maximum size. A failed save answers `503` for every request in the batch, before any content is sent.
2. **Views** from the rendition endpoint (previews and page PDFs, not thumbnails) and the page text endpoint, following the level (decisions 1, 3 and 17).
3. **Preloads.** The desktop sends a header with preloaded pages, and a new `POST /api/sheets/{id}/viewed` when one is shown. A failed report doesn't disturb the user: the page was already recorded as sent. The endpoint checks access like the page itself.
4. **Searches** from `GET /api/search` and Similar: text, filters, sort, offset, result count, and at Full the ids of the documents returned. The desktop marks automatic searches with a header.
5. **Refused attempts.** Only when a read is about to answer 404 does one extra query check whether the document exists. The answer is the same either way. A 403 from a permission check is recorded with the permission's name.
6. At `ChangesOnly` and `Off`, reads write nothing and wait for nothing.

## Slice 3: reading the log

1. **Permission and role.** `audit.read`, held by a new **Auditor** role that has no other permission. In the dev realm it is mapped to the existing `auditors` group. No other role gets it, including System and Access administrators.
2. **`GET /api/audit`:** filters for person, document, category, type, outcome and time; newest first; paged by position in the log, not by offset. A time range is required, so a search reads only the months it needs.
3. **`GET /api/audit/export`:** the same filters as CSV, streamed, with a row limit that is reported when reached. Cells that a spreadsheet would run as a formula are escaped.
4. **`GET /api/bundles/{id}/history`:** decision 13. A caller who can't see the document gets the same 404 as elsewhere.
5. Reading and exporting the log write entries of their own at every level except `Off`. They count as changes for retention, and at `ChangesOnly` they are still written.
6. **Measurement** against the dev stack with the sample data: page and search times (p50, p95) with several concurrent users at Full and at Off, and bytes per entry. Results go to `docs/benchmarks/AUDIT-1.md`.
7. **Docs:** `docs/ARCHITECTURE.md` (D14 row, database accounts, glossary), `docs/ARCHITECTURE_REVIEW.md` (D14 note), `docker/README.md` (accounts and settings), `PLAN.md`, `docs/HISTORY.md`.

## Done when

- **Levels:** tests cover what each of the four levels writes for a view, a preload, a search, a refused attempt and a change.
- **Guarantee:** when the audit save fails, a page, its text and a search answer 503 and send no content. At `ChangesOnly` and `Off` they still answer.
- **Batching:** concurrent requests share a batch, and each waits for its own batch.
- **Changes:** every subscribed event type gives a readable entry with names as they were, still correct after a rename. A repeated delivery gives one entry.
- **Level change:** recorded once with several instances starting together, and not again on an unchanged restart.
- **History:** a document uploaded, tagged, retitled and moved to another status returns those steps in order with old and new values. A reader without Manage gets no access-list entries, and no caller gets views or searches.
- **Roles:** only an Auditor gets `/api/audit`, and an Auditor without an ACL entry still can't open a document.
- **Container tests** (real PostgreSQL): the application account can't update, delete or truncate audit rows or drop a partition. Maintenance creates and drops the right months, reads and changes separately. An entry beyond the last partition is still saved. A filtered query reads only its months.
- **Desktop:** view model tests for the preload header, the "viewed" report and the automatic mark. The full UI live check still passes.
- The measurement is written up. If Full adds more than 20 ms to the p95 of a page or a search, tell the user before closing the item.
- The definition of done in AGENTS.md passes for each slice, including `.\docker\container-tests.ps1`.

**Needs a dev stack reset** (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`): the accounts and tables are new, and earlier events aren't replayed.

## Files

- Core: `Audit/`, `Constants/OutboxMessageTypes.cs`, `Outbox/OutboxSubscriptions.cs`, `Metadata/` (event payloads), `Security/Permissions.cs`, `Security/DefaultRoles.cs`.
- Infrastructure: `Audit/`, a migration, `Services/` (`BundleAccessService`, `BundlePropertiesService`, `DocumentIngestionService`, `Processing/AttachStage`), `Persistence/Repositories/RoleMappingRepository.cs`.
- API: `Endpoints/` (`BundleEndpoints`, `SearchEndpoints`, `SimilarEndpoints`, new audit and history endpoints), `Program.cs`.
- Worker: `Handlers/AuditConsumer.cs`, the maintenance job. Client: `ScriniumApiClient`, `DocumentViewModel`, `HomeViewModel`.
- `docker/`, `docker-compose.yml`, `.env.example`, and the matching test projects.

## Out of scope

- Every screen: the Audit screen, the History tab and tag history in the inspector (AUDIT-2). Their "coming soon" entries stay.
- Emergency access (SEC-13), checksums, a settings screen for the level, sending the log to other systems.
- Recording actions that don't exist yet: downloads, deletes, exporting results, moving pages between documents. `SheetHierarchyService` can move pages, but no endpoint calls it. The task that adds each action adds its event.
- New packages.
