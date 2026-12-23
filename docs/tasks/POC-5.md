# POC-5: Document properties (title, type, tags)

**PLAN item:** Roadmap §0, milestone POC-5: ING-2 (narrowed to the document type), TITLE-1, LATER-1, UI-26 (the result checkboxes and selection bar, which come with the first bulk action) and UI-21's tag and set type actions (both added by the user 2026-12-23) (one spec for the milestone). **Status:** reviewed by the user 2026-12-23; all six slices built; slice 6 passed the full Definition of done and the `document-properties` live check (2026-12-23). POC-5 is done. A second end-user review the same day added decision 11 (two kinds of tag; Tags created by anyone with Write while tagging), built in slices 5 and 6, with Access tags left to POC-5b. Written 2026-12-23 while POC-4 was being built; the user answered the open questions the same day and, after an end-user review of the draft, added type and tags at upload, bulk tagging and the visibility fixes (**Decided at review**). Choices this spec makes on its own are in **Choices to review**. Anything settled during the build goes in **Decided during build**.

**Goal:** A person with Write on a document gives it a title, a document type and tags in the inspector, picks a type and tags as they upload, or tags and types many selected search results at once. Each field saves on its own, and the inspector tells them when someone else changed the same document. Search finds documents by title, filters by type and tags, and shows them on every result. People with Write create tags as they tag; a Records manager curates the tags and keeps the document-type list in Settings. Every change is an outbox event with AUDIT-0's who, when and from where.

**Needs:** POC-3 (permissions, `ICurrentPrincipal`, AUDIT-0's actor) and **POC-4** (the Settings area and its navigation, `GET /api/me` with the caller's permissions, the index behind an alias with `EnsureSchemaAsync` adding new fields). If POC-4 changed a name this spec uses, follow POC-4's code and note it in **Decided during build**.

**How to build it:** six slices, in this order, built as one unit of work. Each slice writes every test its **Done when** lists, but what gets *run* is tiered to save time and tokens (decided by the user 2026-12-23):

- **While building a slice:** only the test projects it touches, with `--filter`.
- **At the end of each slice (the slice check):** `dotnet format`, `dotnet build`, the full `dotnet test`, and `.\docker\container-tests.ps1 -Filter <Class>` for each container test class the slice adds or changes. A slice's "Definition of done passes, container tests included" means this check. Pipe test output through a filter that keeps summary lines and failures only (e.g. `| Select-String -Pattern 'Passed!|Failed!|error|\[FAIL\]'`).
- **After slice 6 (the full Definition of done):** the whole sequence from `AGENTS.md`, the full `.\docker\container-tests.ps1` and the `document-properties` live check included. Copy the command summary lines into the final reply only, not after each slice.

Slices 1 and 2 add migrations and slice 2 adds index fields, so reset the dev stack after slice 2 (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`) and say so in the task notes.

1. **Lists and permissions:** tags and document types, the Records manager role, the list API, the doc updates.
2. **Properties on the bundle:** title, type and tags stored, edited through the API with optimistic concurrency, indexed and searchable, shown with the title fallback.
3. **Search filters:** type and tag filters in the API and the filter panel (no counts), with type and tags on result rows.
4. **Inspector editing:** the Details tab's title, Classification section, "Saved · Undo" and the conflict notices.
5. **Type and tags at upload, and bulk tagging** (UI-26's selection).
6. **Settings pages** for tags and document types, and the live check.

Slice 5 also builds creating Tags from the "+ Add" picker (decision 11).

## What exists (read before writing code)

- **Bundle** (`Core/Models/Bundle.cs`): id, document number, created, updated, ACL entries loaded by the repository. No title, type or tags.
- **Title fallback today:** `Core/Models/BundleTitle.Display` (API) and `Client/DocumentTitle.ForResult` / `ForTab` (file's `dc:title`, else "Document 10423 · Invoice.pdf"), both marked as TITLE-1's fallback.
- **ACL edits** (`Infrastructure/Services/BundleAccessService.ReplaceAsync`) are the pattern for a bundle change: transaction, `IBundleRepository.LockAsync`, check the caller's level with `AccessDecision`, change the rows, then `BundleIndexed` (the indexer re-indexes every sheet of the bundle) plus an audit event, with `IRequestOrigin.GetActorAsync`. A bundle the caller can't see answers 404, never 403.
- **Index document** (`Infrastructure/Search/OpenSearch/OpenSearchSheetDocument.From(SheetIndexEntry)`), field names in `OpenSearchFields`; `SearchIndexConsumer` builds `SheetIndexEntry` from the bundle. The search box text goes through `OpenSearchMainQuery`; filters are parsed by `API/Endpoints/SearchRequestParser` into `SheetSearchFilters`.
- **Outbox:** `OutboxMessageTypes`, `OutboxSubscriptions` (an event type with no entry throws, so audit-only events get an entry with no consumers), `OutboxPayload`.
- **Permissions and roles:** `Core/Security/Permissions`, `DefaultRoles`; dev mappings in `src/Scrinium.API/appsettings.Development.json` (`Authentication:RoleMappings`; group `…0a01` is `scrinium-admins`).
- **Promote** (`SheetHierarchyService.PromoteAsync`) makes a new bundle from a sheet; `MoveToBundleAsync` moves a sheet into another bundle.
- **Desktop:** `InspectorViewModel` (Details, Text, Access tabs), `SearchFiltersViewModel`, `SearchResultItem`. Planned parts in `Client/Planned/PlannedFeatures.cs`: `EditTitle` (TITLE-1), `Classification` (ING-2, LATER-1), `DocumentType` filter (ING-2), `TagsFilter` (LATER-1), rail `Tags` (LATER-1, UI-22), and POC-4's Settings entries Tags (LATER-1) and Document types (ING-2).
- **Concept:** `design/ui-revamp/03-document-tabs-light.png` (inspector Classification), `02-search-light.png` (filter panel, tag chips on rows), `08-settings-tags-light.png` (Settings → Tags).

## Decided at review (the user, 2026-12-23; don't revisit)

1. **No document date.** The bundle gets no date of its own. Upload date and the file's created and modified dates already exist; the date a document is about comes from FIELD-1's typed date fields (POC-7), and UI-24 settles which date its timeline uses. ING-2 is narrowed to the document type. Correspondent stays a record type (REC-1).
2. **Document types are a flat list.** A bundle has at most one type, stored as the type's id, so a hierarchy could come later without changing stored data.
3. **The lists are kept by admins only:** a new permission `metadata.manage` in a new default role, **Records manager**. People with Write on a document pick from the lists; they can't add to them. The dev stack maps `scrinium-admins` to the role in configuration; the bootstrap group (Access and System administrator) is unchanged. *(Changed for tags by decision 11: anyone with Write creates Tags while tagging; the Records manager curates them and still keeps the document-type list alone.)*
4. **Removing a tag or type: archive, or delete when unused.** Archived ones disappear from pickers but stay on their documents and in filters, and can be restored. Delete is refused while any document uses it. Merging tags is a later item (TAG-1, new).
5. **Filters now, counts in POC-6.** POC-5 adds type and tag filters to the API and the filter panel without counts; POC-6 adds counts to them.
6. **Each field saves on its own.** Picking a type saves it; adding or removing a tag saves it; the title saves on Enter or when focus leaves the field; Esc cancels. One event per change.
7. **Optimistic concurrency, no locks.** No padlock and no "is editing" presence. Title and type (and FIELD-1's fields later) carry a version checked on every save (`ETag` / `If-Match`). Tags are added and removed one at a time and are not version-checked.
8. **People are always told when a save is refused or overtaken:**
   - same field changed by someone else: the field stays in edit mode with the user's text; a warning under it names who changed it to what, and when; **Use mine** saves again against the new version, **Keep theirs** drops the user's text;
   - a different field changed: the save goes through silently, the other field updates, and a note under the title says who also changed what;
   - the document is gone or access was lost: "You can no longer change this document", the fields turn read-only;
   - network or server error: the text stays and the notice offers Retry.

   Notices are announced to screen readers. Nothing polls: the inspector reloads the document's properties when its tab is opened or activated and when an edit starts.
9. **Tags will route documents between departments; POC-5 prepares for it, a new milestone builds it.** The user's use: a department hands a document to the next one by tagging it, and two departments may work it at once (two tags). That needs tags that grant access, so a new milestone after POC-5, **POC-5b: routing tags** (item SEC-5a, split out of SEC-5), builds: a rule per tag set by an Access administrator (the tag grants a fixed group a fixed level while present), per-tag delegation of who may add and who may remove it, removal taking back exactly what the tag granted (`AclSource.TagRule` with the rule id, POC-3), and audit. In POC-5 tags grant nothing, but every tag change asks one policy whether this caller may **add** or **remove** this tag, and the client shows only what the policy allows, so POC-5b plugs in without changing POC-5's code paths. *(Refined by decision 11: only Access tags, a separate kind, route documents and grant access.)*
10. **From the end-user review (the user, 2026-12-23):**
    - **Visible, not hidden:** controls a person can't use are shown disabled with a tooltip that says why ("No tags yet; a Records manager adds them in Settings → Tags", "You can view this document but not change it"), never hidden. Every save shows **"Saved · Undo"** for a few seconds; Undo saves the previous value (through the same version check). The title is edited with the pencil or F2 only, never by clicking the title, so selecting and copying it stays safe.
    - **Filter clarity:** the Tags filter is labelled "Any of these tags"; a tag chip anywhere (result row, preview, inspector) filters search by that tag when clicked; the filter panel has "Show archived" for tags and types.
    - **Type and tags at upload** for people (Import services stay IMPORT-1, was IMPORT-2), checked by the same `TagChangePolicy`.
    - **Bulk tagging:** select search results and add or remove tags or set the type on all of them at once. This builds UI-26's checkboxes and selection bar.
11. **Two kinds of tag, and Tags created while tagging** (second end-user review, the user, 2026-12-23):
    - **Tags and Access tags.** A tag's kind is set when it is created and never changes. A **Tag** classifies documents and filters search, nothing else: it never grants or restricts access and never drives retention, whatever rules are added later. An **Access tag** is the only kind that rules (SEC-5a, SEC-5) and retention (RET-1) can attach to. Access administrators create Access tags; they show with a shield icon wherever tags show, and adding or removing one first says what will change ("Coding gets Write while this tag is on"). To give the documents carrying a Tag an access effect, an admin creates an Access tag and applies it to those documents, explicitly and audited (SEC-5). Why: people can see what a tag does before they use it, and a Tag used casually on thousands of documents can never start granting access.
    - **POC-5 builds Tags only.** Every tag POC-5 creates is a Tag. The kind, Access tags and their admin page come with POC-5b, where they first do something. `TagChangePolicy` stays the one place that decides: Write for Tags; per-tag delegation for Access tags (POC-5b).
    - **Anyone with Write creates Tags while tagging** (changes decision 3 for tags). The "+ Add" picker (inspector, upload strip, bulk Tag) shows matching tags as you type, with **Create "…"** as the last entry, never the first. A Records manager still renames, recolours, archives and deletes them, and later merges them (TAG-1).
    - **Tag names are visible to everyone** (every signed-in user gets the list), so the create entry says so.
    - **Shared tags only;** personal tags are a later item (TAG-3).

## Slice 1: Lists and permissions

1. **Docs first** (the user's decisions above): in `docs/ARCHITECTURE.md` reword the UI revamp row "Document type and document date on the bundle…" to the type only (date dropped; FIELD-1 and UI-24), and add rows for "No locks for properties: optimistic concurrency" (decision 7) and "Lists kept by Records managers" (decision 3); add glossary entries Title, Tag, Document type, Properties version. In `PLAN.md` narrow ING-2's line, add to UI-24 "decides which date the timeline uses (no bundle date, POC-5)", add **TAG-1** (merge tags) under "After the POC", move **UI-26** into POC-5's milestone (its selection bar ships with Tag and Set type; the other bar actions stay planned under their own items), narrow **UI-21** to the bulk actions left (change access, download, merge and move), add the milestone **POC-5b: routing tags** after POC-5 with item **SEC-5a** (decision 9; needs a spec) and narrow SEC-5's line to what is left (default access at upload from tags, "apply to existing documents", restricting tags, precedence), and add to NOTIFY-1 "push 'document changed' so an open inspector refreshes (POC-5's version)".
2. **Permission and role:** `Permissions.MetadataManage = "metadata.manage"` (XML: keep the lists of tags and document types; grants no document content). `DefaultRoles.RecordsManager` (`records-manager`, "Records manager") with it. Dev: add `records-manager` to the `scrinium-admins` mapping in `appsettings.Development.json`.
3. **Models** (Core, EF, one migration):
   - `Tag`: `Id` (GUID v7), `Name` (trimmed, 1 to 50 characters, no control characters), `NameKey` (the name upper-cased invariant; unique, so names are unique ignoring case, archived included), `Color` (`TagColor`: one of a fixed palette, see **Choices to review** 3), `Description` (optional, up to 200), `CreatedAt`, `CreatedBy`, `ArchivedAt` (null when active).
   - `DocumentType`: the same without `Color`; `Name` up to 80.
   - Validation is pure (`TagRules`, `DocumentTypeRules`; copy `UploadValidator`'s shape) and returns a message for a 400.
4. **Repositories** (copy `OutboxRepository`): `ITagRepository`, `IDocumentTypeRepository`: list (with or without archived), get, add, update, archive, restore, delete, and `CountUsesAsync` (documents carrying it, whatever the caller may see; see **Choices to review** 6).
5. **API:**
   - `GET /api/tags` and `GET /api/document-types` (any signed-in user; `includeArchived=true` adds archived ones, marked): `id`, `name`, `color` (tags), `description`, `archived`. Small and cacheable: send an `ETag` from the list's latest change and answer `304` to `If-None-Match`.
   - `GET /api/admin/tags`, `GET /api/admin/document-types` (`metadata.manage`): the same plus `documents` (the use count) and created by and at.
   - `POST /api/admin/tags` and `/document-types` (create), `PATCH …/{id}` (name, colour, description), `POST …/{id}/archive`, `POST …/{id}/restore`, `DELETE …/{id}` (409 "Used by 12 documents; archive it instead" while in use). A duplicate name is 409. All need `metadata.manage`.
   - Renaming or recolouring re-indexes nothing: the index holds ids (slice 2).
   - Events, each in the same transaction as its change, through AUDIT-0's origin: `TagDefinitionChanged` and `DocumentTypeDefinitionChanged`, payload with the id, the action (`Created`, `Changed`, `Archived`, `Restored`, `Deleted`) and the old and new values. `OutboxSubscriptions` entries with no consumers (AUDIT-1 adds one).

**Done when (slice 1):**
- Pure tests: name, colour and description rules; every palette colour's chip and text contrast at least 4.5:1, light and dark (normal, blank, too long, control characters, trimming); `DefaultRoles.RecordsManager` holds `metadata.manage`, and no other role does.
- Repository tests on SQLite (names unique ignoring case, archived included; list without and with archived; use counts; delete refused while used).
- Endpoint tests: lists for any signed-in user, archived only on request, `304` on a matching `If-None-Match`; admin endpoints 403 without `metadata.manage`; create, rename, archive, restore, delete (and 409 while used, 409 on a duplicate name), each writing its event with the actor.
- A container test for the unique name key and the restrict-delete foreign keys on PostgreSQL.
- Docs updated as in step 1. Definition of done passes, container tests included.

## Slice 2: Properties on the bundle

1. **Bundle** (same model, one migration):
   - `Title` (null when not set; trimmed, 1 to 200 characters, no control characters; an empty value clears it), `DocumentTypeId` (null or a `DocumentType`, restrict delete);
   - `PropertiesVersion` (a `long`, starts at 1, bumped by every title or type change; an EF concurrency token), `PropertiesChangedAt`, `PropertiesChangedBy` (principal, null until the first change);
   - `BundleTags (BundleId, TagId, AddedAt, AddedBy)`, key on both ids, restrict delete on the tag, cascade on the bundle. Loaded by the repository like the ACL.
2. **Display title:** `BundleTitle.Display` and `DocumentTitle.ForResult` / `ForTab` take the stored title first: title, else the file's own title, else "Document 10423 · Invoice.pdf". The tab shows `10423 · <title>`. Update their XML comments (no longer "until titles can be set").
3. **Editing service** (`IBundlePropertiesService`, Infrastructure, shape of `BundleAccessService`; one transaction and `LockAsync` per call; the caller needs **Write** on the bundle, checked with `AccessDecision`; not visible → not found; visible without Write → forbidden; `access.manage-any` and `metadata.manage` don't grant it):
   - `UpdateAsync(bundleId, caller, expectedVersion, BundlePropertiesChange change, ct)`: `change` holds only the fields to set (title and/or type). A version other than the stored one → `Conflict` with the current properties. Setting an archived or unknown type → refused. Setting a field to its current value changes nothing, bumps nothing and writes no event. Otherwise bump the version, set changed at and by, and write `BundlePropertiesChanged` (payload: bundle id, version, the changed fields with old and new values) plus `BundleIndexed`.
   - `AddTagAsync` / `RemoveTagAsync(bundleId, caller, tagId, ct)`: idempotent (adding a tag already there, or removing one that's gone, succeeds and writes nothing). Adding an archived tag is refused; removing one is allowed. Writes `BundleTagged` / `BundleUntagged` (bundle id, tag id) plus `BundleIndexed`. Doesn't touch the version.
   - Whether the caller may make a tag change comes from one pure method, `TagChangePolicy.Allows(Tag tag, TagChange change, AccessLevel? callerLevel, IReadOnlyCollection<string> callerTokens)` → `TagChangeDecision` (allowed, or the reason refused), with `TagChange` being `Add` or `Remove`. In POC-5 it allows both for Write or above and refuses otherwise. POC-5b (decision 9) adds per-tag delegation there (e.g. Intake may add "Coding", Coding may remove it), and SEC-5 the Manage rule for restricting tags, so the rule has one home. The service refuses a change the policy refuses (forbidden, with the reason).
4. **Promote and move** (the UI revamp decision): `PromoteAsync` copies the source bundle's tags and type onto the new bundle, not its title (a new document). A sheet moved into another bundle takes that bundle's properties without extra code; add a test that says so.
5. **API** (`BundleEndpoints`):
   - `GET /api/bundles/{id}` (`BundleDetailsResponse`) adds `title`, `documentType` (`id`, `name`, `archived`, or null), `tags` (`id`, `name`, `color`, `archived`, `canRemove` from `TagChangePolicy`, by name), `propertiesVersion`, `propertiesChangedAt`, `propertiesChangedBy` (the person's display name, `You`, or null) and `canEdit` (Write). The response carries `ETag: "<propertiesVersion>"`.
   - `PATCH /api/bundles/{id}/properties` with `If-Match: "<version>"` and a body holding only the fields to change (`title`: string or null to clear; `documentTypeId`: id or null). Missing `If-Match` → 428; a stale version → **412** with the current properties in the body (`BundlePropertiesResponse`: version, title, documentType, changed at, changed by); invalid title, unknown or archived type → 400. Success → 200 with the new properties and `ETag`. Read the body so that a field left out and a field set to null are told apart.
   - `PUT /api/bundles/{id}/tags/{tagId}` and `DELETE /api/bundles/{id}/tags/{tagId}` → 204; unknown tag 404; archived tag on add 400; refused by `TagChangePolicy` 403 with its reason.
   - `GET /api/bundles/{id}/tags/addable` → the active tags not on the document that `TagChangePolicy` lets the caller add (in POC-5: all of them with Write, none without), and when the list is empty, why: `NoTags` (the list is empty), `AllApplied`, or `NotAllowed`. The inspector's "+ Add" list and its tooltip come from it.
6. **Index** (the indexer reads current state, so `BundleIndexed` is enough):
   - `SheetIndexEntry` gets `Title`, `DocumentTypeId`, `TagIds`; `SearchIndexConsumer` loads them with the bundle.
   - Fields: `title` (text, the `page_text_english` analyzer, plus a `keyword` subfield for later sorting), `document_type` (keyword, the type's id), `tags` (keyword, the tags' ids). Ids, not names (see **Choices to review** 1). POC-4's `EnsureSchemaAsync` adds them to the live index; they need no rebuild.
   - `OpenSearchMainQuery` searches `title` too, weighted above page text (`title^3`; see **Choices to review** 4).
7. **Search hits** (`SearchHitResponse`) add `title`, `documentType` (`id`, `name`) and `tags` (`id`, `name`, `color`): the API resolves names from a small in-memory cache of both lists, dropped when a definition changes in this process and at most 30 s old otherwise. The `displayTitle` uses the stored title first.

**Done when (slice 2):**
- Pure tests: title rules; `TagChangePolicy` (add and remove allowed from Write up, refused for Read and none, with the reason); the display title fallback (title, file title, number and file name, number alone; blank title ignored).
- Service tests on SQLite (copy `DocumentIngestionIntegrationTests`): update with the right version (bumped, changed by and at, events with the actor and old and new values); stale version → conflict with the current values; same value → nothing changes, no event; archived type refused; Write needed (Read → forbidden, nothing → not found); tags add and remove idempotent with events, archived tag refused on add and allowed on remove; promote copies tags and type but not the title; a moved sheet's bundle properties are the target's.
- Endpoint tests: the details fields and `ETag`; `PATCH` 200, 412 with the current body, 428 without `If-Match`, 400s, and a left-out field versus `null`; tag `PUT`/`DELETE` 204 and the error codes; `canRemove` on each tag; `tags/addable` (all active tags not on the document with Write; empty with `NotAllowed` for Read, `NoTags` with no tags, `AllApplied` when every tag is on).
- Index tests: `OpenSearchSheetDocument` writes `title`, `document_type`, `tags`, and leaves out what's empty. Container tests: a title word finds the document and ranks a title match above a page-text match; the new fields exist in the mapping after `EnsureSchemaAsync`.
- Dev stack reset noted. Definition of done passes, container tests included.

## Slice 3: Search filters

1. **API:** `GET /api/search` takes `documentType` (repeatable, ids, or `none` for documents without a type) and `tag` (repeatable, ids). Within one parameter the values are OR'd; different parameters are AND'd (POC-6's facet model; see **Choices to review** 5). Unknown ids aren't errors (an archived or deleted id simply matches what it matches). Limits as for the other repeatable filters (`MaxValuesPerParameter`).
2. **Client:** `SearchFilters` gets `DocumentTypes` and `Tags`; the filter chips name them ("Type: Contract", "Tag: Finance").
3. **Filter panel:** enable the Document type section (a check box per active type, plus "No type"; archived types appear only when selected through a chip or a link) and the Tags section, labelled "Any of these tags" (toggle chips in each tag's colour). A "Show archived" switch adds archived types and tags, marked. No counts (POC-6). The lists come from `GET /api/tags` and `/api/document-types`, loaded at sign-in and reloaded with `If-None-Match` when the panel opens, at most once a minute.
4. **Result rows and the preview header:** the stored title as the row's title; the type in the facts line; tag chips on the right, as in the concept. Clicking a chip adds that tag to the filter (it doesn't open the document).
5. Remove the `DocumentType` and `TagsFilter` planned parts.

**Done when (slice 3):** parser tests (`documentType`, `none`, `tag`, repeats, limits); container tests for the filters (OR within, AND across, `none`); view model tests for the panel, chips and rows, "Show archived", and a chip click adding its filter (Moq `IScriniumApiClient`); headless tests with real clicks and screenshots of the panel and rows, light and dark; Definition of done passes, container tests included.

## Slice 4: Inspector editing

1. **Title** (enable `EditTitle`): the inspector header's pencil, or F2 while the inspector has focus, turns the title into a text box with the current title (empty when only the fallback shows; the fallback stays as the placeholder). Clicking the title only selects it. Enter or leaving the field saves; Esc cancels; an empty box clears the title. Without Write the pencil is disabled, with "You can view this document but not change it".
2. **Classification section** (enable `Classification`), as in the concept:
   - **Document type:** a picker of active types (search as you type), plus "No type". An archived current type shows with "(archived)". With no types yet, the picker is disabled with "No document types yet; a Records manager adds them in Settings → Document types".
   - **Correspondent:** stays a planned row naming REC-1 (new `PlannedFeatures.Correspondent`).
   - **Tags:** chips in their colours with a remove ✕ only where `canRemove`, and "+ Add" opening a searchable list from `tags/addable`. When it's empty, "+ Add" is disabled with a tooltip from the reason (`NoTags`: who adds tags; `NotAllowed`: "You can view this document but not change it"; `AllApplied`: "Every tag is already on this document"). Clicking a chip (not its ✕) opens Search filtered by that tag.
   - No document date row (decision 1).
3. **Properties view model** (`DocumentPropertiesViewModel`, owned by `InspectorViewModel`; copy the shape of `AccessListViewModel`):
   - Keeps the last values loaded from the server (the base) and the version.
   - Reloads `GET /api/bundles/{id}` when the document's tab is opened or activated and when an edit starts; nothing polls.
   - On **412**: compares the server's current values with the base. If the field being saved is unchanged on the server, it saves again once against the new version and then shows `<who> also changed <field> at <time>` under the title. If the same field changed, it shows the conflict notice (decision 8) with **Use mine** and **Keep theirs**. A second 412 in a row always shows the notice.
   - On **404/403**: "You can no longer change this document", fields read-only. On other errors: the user's text stays, with Retry.
   - `Last changed by <who>, <time>` under the title when `propertiesChangedBy` is set.
   - After each successful save, "Saved · Undo" beside the field for 5 s. Undo saves the value from before (title or type: a `PATCH` with the new version; a tag: the opposite tag call), and a conflict on Undo is handled like any other save.
   - Notices set the control's live-region property so screen readers announce them.
4. Remove the `EditTitle` and `Classification` planned parts.

**Done when (slice 4):** view model tests (Moq `IScriniumApiClient`): save on Enter and on focus loss, Esc cancels, clearing; type picked and cleared; tag added and removed; ✕ hidden where `canRemove` is false; "+ Add" and the pencil disabled with the right tooltip for each reason; "Saved · Undo" after each save and Undo restoring the old value (title, type, tag); F2 starts editing and clicking the title doesn't; a chip click opens Search with the tag filter; reload on activation and on edit start and not otherwise; 412 with the same field (notice; Use mine sends the new version; Keep theirs drops the text), 412 with another field (silent resave, note), a second 412 (notice), 404, 403 and a network error; read-only without Write. Headless `MainWindowTests`-style tests with real clicks and keys and screenshots (editing, the conflict notice, read-only), light and dark. Definition of done passes.

## Slice 5: Type and tags at upload, bulk tagging, and creating tags

0. **Docs first** (decision 11):
   - In `docs/ARCHITECTURE.md`:
     - Add to D7 that a tag's kind is fixed at creation, that rules and retention attach only to Access tags, and that Tags never affect access.
     - Reword the row "Tags on the bundle; changing access-relevant tags needs more than Write" to: Tags need Write; Access tags need Manage or that tag's delegation.
     - Reword "Lists kept by Records managers" so that Tags are created by anyone with Write and curated by a Records manager.
     - Make the reason "because tags can grant access" (source metadata row) about Access tags.
     - Reword the Tag glossary entry (created by anyone with Write, curated by a Records manager, never affects access) and add an Access tag entry beside it.
   - Make sure `PLAN.md` already says the same in SEC-5a, SEC-5, RET-1 and IMPORT-1 (updated at the review).
1. **At upload (API):** the upload form (`DocumentEndpoints`) takes optional `documentTypeId` and repeated `tag` fields.
   - Only for a new document: with `bundleId` (appending to a document) they're refused with 400. An Import service caller sending them gets 403 (IMPORT-1, was IMPORT-2).
   - Checked before the file is stored: unknown or archived ids → 400; each tag through `TagChangePolicy` with the level the uploader gets on the new bundle (Manage for a person), refused → 403 with the reason.
   - Set on the bundle in the transaction that creates it (`DocumentIngestionService`), with `PropertiesChangedBy` the uploader, writing `BundlePropertiesChanged` and `BundleTagged` with the uploader's actor. No `BundleIndexed`: the bundle has no sheets yet, and the indexer reads its properties when the sheets arrive. A retried failed upload keeps them.
2. **At upload (desktop):** under the Processing screen's drop zone, a strip "These uploads get": a type picker and tag chips with "+ Add" (same pickers as the inspector, from the lists; disabled with the same tooltips when empty). The choice applies to every file dropped or picked while it is set, stays until cleared (✕ on each, and "Clear"), and is shown on the drop zone so nobody uploads with a forgotten tag (see **Choices to review** 10). Each upload row and its timeline show the type and tags it was given. SEC-5's planned "New uploads get" and "Applied at upload" parts stay (they're about access from tag rules).
3. **Selection (UI-26, enable `SelectResult`):** a check box on each result row and, with any selected, the concept's selection bar: "N selected", **Tag**, **Set type**, **Clear selection**. Other actions in the concept's bar show as planned only where an open PLAN item is behind them (e.g. Merge → API-1); the rest are left out. The selection covers loaded results, at most 100, and is cleared when the query, filters or sort change. Space toggles the focused row; Shift+click selects a range.
4. **Bulk API** (each document in its own transaction through `IBundlePropertiesService`, so one refusal doesn't block the rest; each change writes the same events as a single edit):
   - `POST /api/bundles/tags` with `bundleIds` (1 to 100), `add` and `remove` (tag ids) → per document: `changed` (the tags actually added and removed), `unchanged`, `forbidden` (with the reason) or `notFound` (missing or not visible, the same answer as for one document).
   - `POST /api/bundles/document-type` with `bundleIds` and `documentTypeId` (or null) → per document: `changed` (with the old type), `unchanged`, `forbidden`, `notFound`. No `If-Match`: choosing a type for a selection is an explicit choice for all of them (see **Choices to review** 11). It bumps each version, so an inspector open on one of them gets a 412 on its next type save and shows who changed it.
5. **Bulk in the desktop:** **Tag** opens the tag list with add and remove (a tag already on some selected documents shows as partly applied); **Set type** opens the type picker. The result shows in the selection bar: "Tagged 38 documents · 2 couldn't be changed · Undo". Clicking "2 couldn't be changed" lists them by title with the reason. Undo reverses exactly what changed (the tags in `changed`; each document back to its old type, grouped by type). The result rows update in place.
6. **Creating Tags while tagging** (decision 11):
   - **API:** `POST /api/tags` (name and colour; description optional) for any signed-in person. An Import service caller gets 403.
     - Same validation as the admin create (400). A duplicate name is 409, with the existing tag (id, name, colour, archived) in the body.
     - Writes `TagDefinitionChanged` (`Created`) with the actor and drops the name cache, like the admin writes.
     - It doesn't check Write on a document, because the upload strip has none yet. A Tag nobody applies changes nothing, and a Records manager can delete unused ones.
   - **`tags/addable`** adds `canCreate`: Write on the document, and the caller isn't an Import service. When it is true, `NoTags` no longer disables "+ Add"; the picker opens with only the create entry. `NotAllowed` stays as it is.
   - **The picker** (inspector, upload strip, bulk Tag):
     - Matches names as you type, ignoring case.
     - Its last entry is **Create "<text>"**, offered only when no tag has that exact name ignoring case. Enter on a match adds the match and never creates.
     - Creating offers the palette as swatches, with the colour that the fewest active tags use chosen by default, and shows the line "Tag names are visible to everyone".
     - The new tag is then applied: added in the inspector, kept in the upload strip, put in the add list for bulk. `MetadataLists` refreshes.
     - A 409 with an active tag adds that tag. With an archived one, it says "A tag with this name is archived; a Records manager can restore it in Settings → Tags".

**Done when (slice 5):**
- Service and endpoint tests: upload with type and tags (set on the new bundle with events and the uploader's actor; refused when appending, from an Import service, with unknown or archived ids, or refused by the policy; nothing stored on a refusal); bulk tags and bulk type (per-document results for changed, unchanged, forbidden and not found; one event set per changed document; limits 1 to 100; a document not visible answers `notFound`, never `forbidden`).
- A container test that an upload with a type and tags is indexed with them once its sheets arrive.
- View model tests: the upload strip (applies to dropped and picked files, stays until cleared, shown on rows and in the timeline); selection (toggle, range, the 100 limit, cleared on a new query); bulk Tag and Set type with partial results, the failure list and Undo.
- Headless tests with real clicks and keys and screenshots (the upload strip, the selection bar with a partial result), light and dark.
- Creating tags:
  - Endpoint tests: a person creates a tag (201, event with the actor); an Import service gets 403; validation errors give 400; a duplicate name gives 409 with the existing tag; `canCreate` on `tags/addable`.
  - View model tests: Create is offered last and never first; an exact name match hides it; Enter adds the match; the default colour; a 409 with an active or an archived tag; not offered with `NotAllowed`.
  - A headless screenshot of the picker showing the create entry.
- `docs/ARCHITECTURE.md` updated as in step 0.
- `SelectResult` planned part removed. Definition of done passes, container tests included.

## Slice 6: Settings pages and live check

1. **Admin rail:** enabled for callers with `system.health` **or** `metadata.manage`; the Settings navigation enables each page for its own permission (System status and Search index for `system.health`, Tags and Document types for `metadata.manage`); the rest stay planned.
2. **Tags page** (`TagListViewModel`, `Views/Settings/TagsView.axaml`), as in the concept but with only what POC-5 builds:
   - The list: tag chip, description, documents (the use count), created by (people create tags as they tag, decision 11), archived shown as such (a "Show archived" switch, off by default).
   - **New tag** and a side panel: name, colour (the palette as swatches), description, Save and Cancel; Archive or Restore; Delete (only with no documents; otherwise disabled with "Used by 12 documents; archive it instead").
   - **Merge** is a planned button naming TAG-1.
   - The concept's Access rules and Retention sections are left off this page. They belong to Access tags (decision 11), which POC-5b adds with their own page.
   - The concept's "Add automatically" is left out. Tag suggestions are TAG-2, after the POC.
3. **Document types page** (`DocumentTypeListViewModel`, `Views/Settings/DocumentTypesView.axaml`): the same without colour.
4. Retarget planned parts: the rail's `Tags` names only UI-22 (see **Choices to review** 7); Settings Tags and Document types entries are enabled; callers with neither permission have no Admin entry on the rail (hidden, not planned; decided by the user 2026-12-23).
5. **Live check `document-properties`** (copy `ThumbnailStripCheck`; register in `Program.Checks`):
   - `admin` (Records manager in dev) opens Admin → Tags and creates a tag named with the run's id, then a document type the same way.
   - Chooses the type and the tag in the upload strip and uploads two documents: both rows show them. Clears the strip and uploads a third.
   - Opens the third, sets a title, the type and the tag in the inspector; "Saved · Undo" shows; Undo on the title restores the fallback, and the title is set again.
   - Creates a second tag from the inspector's "+ Add" by typing a new name and choosing **Create "…"**. The tag is on the document and appears in Settings → Tags with its creator. Typing the first tag's name in a different case offers no Create entry.
   - Searches for a word of the title: the document is found and shows the title, type and tag on its row; clicking the tag chip filters by it, and all three documents are found; filters by another type: none found.
   - Selects the three results and removes the tag with **Tag**: "Untagged 3 documents"; Undo puts it back.
   - Changes the title through the API with the current version (a second writer), then edits the title in the UI: the conflict notice shows; **Keep theirs** shows the other title.
   - `user` (Read through the default group) opens the same document: the pencil and "+ Add" are disabled with "You can view this document but not change it"; selecting it and choosing **Tag** reports it as couldn't be changed; Admin disabled.
   - At the end it archives its tags and type, so repeated runs don't fill the pickers.
   - Screenshots of the inspector (editing, "Saved · Undo", conflict, read-only), the result row, the upload strip, the selection bar and both Settings pages, looked at.

**Done when (slice 6):** view model tests for both pages (create, rename, archive, restore, delete disabled while used, duplicate name error); headless tests with real clicks and screenshots, light and dark; the live check passes on the dev stack with its screenshots looked at; the planned parts of ING-2, TITLE-1, LATER-1 and UI-26 enabled or retargeted and their `PlannedFeatures` entries removed (the live-check script fails otherwise); Definition of done passes, container tests included.

## Out of scope

- A document date (decision 1); typed fields (FIELD-1); correspondent and records (REC-1).
- Facet counts (POC-6); a tags browser on the rail (UI-22).
- Hierarchical types or tags; merging tags (TAG-1).
- Access tags (decision 11): the kind, tag rules, per-tag delegation and their admin page (POC-5b, SEC-5a; only `TagChangePolicy`'s hook is built); restricting tags and the rest of SEC-5; retention by Access tag (RET-1).
- Personal tags (TAG-3); "All of these" and "None of these" tag filters and "No tags" (SEARCH-23); tagging from the keyboard in the result list (UI-31); "pick one" tag groups (TAG-4).
- Edit locks, check-out, presence and pushed updates (NOTIFY-1).
- Type or tags from Import services (IMPORT-1, was IMPORT-2); selecting every result of a search beyond the loaded ones; UI-21's other bulk actions (change access, download, merge and move); tag suggestions (the concept's "Suggested: tag Finance", TAG-2 after the POC).
- The rest of the Settings area (UI-22); a web client view.

## Choices to review

Made by this spec without asking. **Reviewed by the user 2026-12-23:** all accepted, with choice 3 changed from eight colours to twelve.

1. **The index holds tag and type ids, not names.** A rename or recolour then re-indexes nothing (as principals in D20), and the API resolves names for hits. Cost: a small cached lookup per search response.
2. **The version covers title and type only**; tags have none. Otherwise a colleague adding a tag would refuse your title save for no reason.
3. **A fixed palette of twelve tag colours** (blue, indigo, purple, pink, red, orange, amber, lime, green, teal, cyan, slate), each with a light and a dark chip brush and text brush from the theme, instead of any colour: every tag stays readable in both themes, and organizations with many departments still have enough to tell them apart. Each pair's text meets WCAG AA contrast (4.5:1) on its chip in both themes, checked by a unit test over the palette.
4. **Title search weight `^3`** over page text, so a title match ranks first; no snippet from the title (snippets stay page text).
5. **Tag filter values are OR'd**, like every multi-select facet in POC-6. "All of these tags" can come later with a `tagMode` parameter.
6. **Admin use counts cover all documents**, including ones the Records manager can't see. They're numbers, not content, and deleting needs them.
7. **The rail's Tags stays planned (UI-22)** instead of becoming a tags browser: the filter panel's tag chips cover finding documents by tag in the POC.
8. **Event payloads carry old and new titles** (document data) for AUDIT-1. They sit in the outbox under its 7-day retention; the admin outbox view lists errors, not payloads.
9. **A setting to the current value is a no-op** (no version bump, no event), so a resave after a silent merge can't create noise.
10. **The upload strip's choice stays until cleared**, rather than resetting after each batch: intake often uploads several batches of the same kind. The risk (a forgotten tag) is handled by showing the choice on the drop zone and on every row.
11. **Bulk type changes skip the version check** (last write wins for that action only): the person chose one type for every selected document. Each change is still audited and bumps the version, so an open inspector notices.
12. **Bulk: one transaction per document**, results per document, at most 100 per request: one document without Write doesn't undo the other 99, and the person sees exactly which ones failed.
13. **Undo is a new change, not a rollback:** it writes its own events, so the audit shows both.

## Decided during build

**Slice 1 (lists and permissions):**

1. **The palette lives in `Scrinium.Client`** (`Metadata/TagPalette`, `TagSwatch`), not Core: the client doesn't reference Core. The API sends the colour as its lower-case name (`teal`); `TagRules.TryParseColor` takes letters only, so `"Blue, Red"` isn't read as a flags value.
2. **Slice 1 already adds `BundleTags` and `Bundles.DocumentTypeId`**, so "used by N documents" counts and the refusal to delete a used entry (409, restrict foreign keys) are real from the start. The old unused `Tags` table (Id, Label, CreatedBy) was replaced: `Label` became `NameKey`.
3. **One generic `ListDefinitionRepository<T>`** behind `ITagRepository` and `IDocumentTypeRepository`. The repositories write the definition events (`TagDefinitionChanged`, `DocumentTypeDefinitionChanged`) in the same save as the change. A save that changes nothing returns `Unchanged` and writes no event.
4. **List ETag = SHA-256 of the list's content**, so a delete or a rename changes it too (not a max timestamp).
5. **Admin `PATCH` on a list entry:** a field left out or `null` stays as it is; an empty description clears it. The colour is required on create.
6. **Admin list responses carry `createdBy` as a display name** (not an id).

**Slice 2 (properties on the bundle):**

7. **`propertiesChangedBy`** is `"You"` when the caller made the last change, else the person's display name, or `null` when nothing was changed yet.
8. **`IBundlePropertiesService.UpdateUncheckedAsync`** (no version check) was added now, for slice 5's bulk "set type".
9. **Promote copies the type and the tag rows, keeping each row's `AddedAt` and `AddedBy`**, but not the title (spec rule). Moving a sheet into another bundle gives it that bundle's properties.
10. **The tag and type name cache** (`ListNameCache`, 30 s) is dropped by an endpoint filter on every admin list write in this API process; another instance sees a change within 30 s.
11. **Search hits carry `title`, `documentType {id, name}` and `tags [{id, name, color}]`**; the client computes the display title (no `displayTitle` on hits). Ids the cache doesn't know (deleted entries) are left out.
12. **Title ranking: `title^3` plus a fixed bonus.** The `^3` weight alone didn't put a title match first (container test): few documents have a title, and each copies it to all its sheets, so a title word's inverse document frequency is tiny. The query now also has a `should` clause, `constant_score` of `OpenSearchMainQuery.TitleMatchBonus` (100), for sheets whose title matches the whole query. Title matches rank first, ordered by their text score among themselves. Decision 4's `^3` stays, so a word only in the title still counts.
13. **`GET .../tags/addable` reasons** come from one pure method, `AddableTagsResponse.ReasonFor`.
14. **Risk to watch:** `Bundles.PropertiesVersion` is an EF concurrency token. A bundle update elsewhere that doesn't take the bundle lock (e.g. a `Touch`) racing a property save could throw `DbUpdateConcurrencyException`. No such path failed in the tests; if one shows up, take the lock there or drop the token (the service already checks the version under the lock).
15. **Spec inconsistency, to follow in slice 6:** its live check says Admin is "disabled" for `user`, but the user decided the rail's Admin is *hidden* without the permission (2026-12-23). Slice 6 follows hidden.

**Slice 3 (search filters):**

16. **A `documentType` or `tag` value that isn't a GUID (or `none` for the type) is a 400**, like the other filters; `documentType=none` and type ids together mean "this type or untyped" (`bool.should`, `minimum_should_match: 1`).
17. **`MetadataLists` is one client singleton** for the tag and type lists, archived entries included (the filter panel's "Show archived" hides or shows them). It sends the stored `ETag` as `If-None-Match`, asks again at most once a minute when the filter panel opens, loads on sign-in and clears on sign-out.
18. **A selected filter entry that was deleted stays in the panel** until it is unselected, so the active filter never silently changes.
19. **Tag toggles in the filter panel show an accent ring and a check icon** when on, so "on" doesn't rely on colour alone. All tag chips draw through one control, `Views/TagChipBorder` (light/dark colours from the palette).
20. **Clicking a tag chip on a result row adds that tag filter and searches again**; in the preview pane it does the same for the current search.

**Slice 4 (inspector editing):**

21. **One `DocumentPropertiesViewModel` per inspector**, also used by the preview's Details tab, so the preview can edit too. It reloads the details when its document tab becomes active and before a title edit starts.
22. **The type picker loads the types with `GetDocumentTypesAsync(null)` when it opens** (not through `MetadataLists`), so it always offers the current list; the tag picker uses `GET .../tags/addable` and shows its reason when nothing can be added.
23. **A 412 where only the other field changed on the server is saved again once without asking**, and an "X also changed the type/title at HH:mm" note is shown; a 412 on the same field shows the conflict notice (Use mine / Keep theirs). While the conflict is shown, losing focus doesn't commit the title box.
24. **"Saved · Undo" shows for 5 seconds** next to the field that saved (`SavedNoticeDuration`); the notices are live regions.
25. **Disabled edit controls keep their tooltip** (`ToolTip.ShowOnDisabled`) with the reason: read-only, no types defined, no tags defined, all tags applied.
26. **The Correspondent row is a planned section (`PlannedFeatures.Correspondent`, REC-1) below Tags**, replacing the old planned "Classification" and "Edit title" entries, which shipped.
27. **A tag chip in a document's inspector opens Search filtered by that tag** (`TagFilterRequested` from the properties, through the workspace, to `MainWindowViewModel.PendingTagSearch`).

**Slice 5 (upload, bulk, creating tags):**

28. **Upload rows and the timeline show what this session gave each upload.** The client remembers the strip's choice by job id (`UploadViewModel.GivenFor`); the server's upload list doesn't carry the type and tags. An upload made from another session or machine shows nothing there; its document shows them as usual. A row listed by a refresh before its upload was accepted picks them up on the next refresh.
29. **The strip's choice is taken when the files arrive**, so changing the strip while a batch uploads doesn't change that batch.
30. **One `TagPickerViewModel` and one `TagPickerPanel` view** serve the inspector's "+ Add", the upload strip's "+ Add" and bulk Tag (bulk shows its tri-state list in the panel's place for matches). The names that count as taken are the active and archived tags plus the document's own; a name only the server knows (a tag created meanwhile) comes back as the 409 answer.
31. **`tags/addable` answers `notAllowed` when there are no tags and the caller can't create** (no Write, or an Import service); `noTags` now means "none yet, but you may create one". The inspector's "No tags yet" tooltip shows only when creating isn't allowed.
32. **The bulk endpoints check the request before touching a document:** an unknown tag, an archived tag to add, a tag both added and removed, or an unknown or archived type is a 400 for the whole request. Removing an archived tag is allowed. A document whose change is refused under its own lock (it lost Write meanwhile) is reported `forbidden` with the reason.
33. **`IBundlePropertiesService.ChangeTagsAsync`** (several tags in one transaction, one `BundleIndexed`) backs both the bulk endpoint and the single add/remove, which now calls it with one tag. Its results carry no properties.
34. **The selection bar's other actions:** Access (UI-21) and Merge (UI-21, API-1) show as planned parts; "Open side by side" and "…" are left out (no open item). The rows' check box isn't a tab stop: Space ticks the focused row, Shift+Space and Shift+click tick the range from the last ticked row. A tick past 100 is refused with "You can select up to 100 documents at once."
35. **Bulk Tag's list** shows each active tag (and an archived one already on a selected document) as ticked, unticked or partly ticked ("on 3 of 5"); a click cycles ticked → unticked → back to partly ticked. Only tags whose state changed are sent. A change that changed nothing says "Nothing changed". Undo sends one request per group of documents that changed the same way (tags) or had the same old type.
36. **Upload properties are checked before the blob is stored;** a person's level on the new bundle for `TagChangePolicy` comes from the ACL entries the new bundle would get. The upload writes `BundlePropertiesChanged` (version 2, changed by the uploader) and one `BundleTagged` per tag next to the existing `BundleIndexed`.

**Slice 6 (Settings pages and live check):**

37. **One base view model for both pages:** `MetadataListPageViewModel` (load when shown, "Show archived", the side panel, every write followed by a reload of the page and of the shared `MetadataLists`), with `TagListViewModel` and `DocumentTypeListViewModel` naming the list. The two views stay separate files (`TagsView`, `DocumentTypesView`) so their control names differ (`Tag…`, `Type…`); the type page has no colour. The client calls are one set with a `MetadataListKind` (`GetAdminListAsync`, `CreateAdminListEntryAsync`, `Change…`, `Archive…`, `Restore…`, `Delete…`); a document type's body leaves the colour out.
38. **Clicking a row opens the side panel** for it; there is no separate Edit button. Archive and Restore keep the panel open on the entry; Save and Delete close it. Delete has no confirmation: it is only enabled while no document uses the entry. A new tag gets the least used colour (`TagPickerViewModel.DefaultColor`).
39. **Each Settings page is enabled for its own permission** (`SettingsViewModel.CanViewSystem`, `CanManageMetadata`), disabled with "Needs the System administrator role." or "Needs the Records manager role." otherwise; `Select` ignores a page the caller may not use, and the area opens on System status, else on Tags. The problems badge and the status bar's System status link need `system.health` alone.
40. **Settings → Tags' Merge is a planned part, `PlannedFeatures.MergeTags` (TAG-1).** The rail's Tags now names only UI-22; the Settings Tags and Document types entries were removed from the catalog.
41. **"+ Add" stays enabled when every tag is already on the document but the user may create one** (`AllApplied` with `canCreate`): the picker opens with only Create "…". Slice 5 had lifted the block only for `NoTags`, so a person whose document already carried every tag couldn't create a new one; the live check found it. Without `canCreate` the tooltip still says "Every tag is already on this document".
42. **The live check runs as `user` with `admin` as the witness**, as `system-health` does: the admin's window does the Records manager's work, the user's window checks read-only, bulk "couldn't be changed" and no Admin. The second writer is the admin's own API client, so the conflict notice says "You changed the title…". The user's lists are reloaded before bulk Tag, because they were loaded at sign-in, before the run's tag existed. The run's tags and type are archived in a `finally`.
43. **Live-check fixes found on the way:** `LiveSession.DoubleClick` now clicks 80 px into a row (the thumbnail), because its first 40 px are the UI-26 check box; `LiveSession.InPopup` returns only controls of an open popup, and `ClickInPopup`/`TypeInPopup` send input to the popup's own top level. In the real-window `docking-webview` check, Escape is now a real system key (`NativeDesktop.PressEscape`): the headless key input has no compositor on the real platform and had crashed the check since POC-2. That check then reached its end over its 2.5 GB memory budget (ISSUE-16); the user raised the limit to 3 GB, and both real-window checks passed (2,812 MB with 10 documents).

**Dev stack:** reset after slice 2 (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`): migrations `TagsAndDocumentTypes` and `BundleProperties` and the new index fields need fresh data. Slices 5 and 6 add no migration and no index field: no reset needed.