# POC-5b: Access tags and routing

**PLAN item:** Roadmap §0, milestone POC-5b: SEC-5a (one spec for the milestone). **Status:** draft, written 2026-12-23. The user answered the PLAN item's open questions and the pushback questions the same day (**Decided at review**). Choices this spec makes on its own are in **Choices to review**. Anything settled during the build goes in **Decided during build**.

**Goal:** Departments hand a document to each other by tagging it. An Access administrator creates **Access tags**, each with grants ("Coding gets Write while this tag is on") and with delegation (Intake may add it, Coding may remove it). Adding one grants exactly that, and removing it takes back exactly that, at once. Before an Access tag is added or removed, people are told what will change. Every change is audited. A department finds its work with a "Routed to me" filter. When an admin changes a tag's grants, the documents that already carry the tag are brought in line in the background.

**Needs:** POC-3 (ACL levels and sources, `AccessDecision`, principals and groups, AUDIT-0) and POC-5 (tags, `TagChangePolicy`, `IBundlePropertiesService.ChangeTagsAsync`, the tag picker, the upload strip, bulk tagging, the Settings area). If POC-5 changed a name this spec uses, follow the code and note it in **Decided during build**.

**How to build it:** five slices, in this order, run the way POC-5 ran (decided by the user 2026-12-23):

- **While building a slice:** run only the test projects it touches, with `--filter`.
- **At the end of each slice (the slice check):** `dotnet format`, `dotnet build`, the full `dotnet test`, and `.\docker\container-tests.ps1 -Filter <Class>` for each container test class the slice adds or changes. Pipe test output through a filter that keeps only summary lines and failures.
- **After slice 5 (the full Definition of done):** the whole sequence from `AGENTS.md`, including the full `.\docker\container-tests.ps1` and the `access-tags` live check. Copy the command summary lines into the final reply only.

Slice 1 changes the ACL table and the tags table. Reset the dev stack after it (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`) and say so in the task notes.

1. **ACL rows per source and the tag kind:** the storage change everything else stands on.
2. **Access tags admin:** grants, delegation, the Access tags page and the routing map.
3. **Tagging with Access tags:** policy, grant and take-back, hand-off Read, the "what changes" answer, upload and bulk.
4. **Re-apply in the background** when a tag's grants change.
5. **Desktop:** shield chips, the notices, the access section's sources, "Routed to me", and the live check.

## What exists (read before writing code)

- **ACL:** `Core/Models/Acl.cs` has `Level`, `Source` (`AclSource`: `Person`, `UploadDefault`, `Rule`, where `Rule` is unused) and `SourceRuleId` (unused). It has a unique index on (`ResourceId`, `PrincipalToken`) in `ScriniumDbContext`, so a token has **one** entry per bundle today. The pure rules are `Core/Security/AccessDecision.LevelFor` (the highest level any caller token holds) and `AclEdit.Apply` (the `PUT /api/bundles/{id}/access` rule: person entries replaced, other sources kept unless removed by token, last Manage kept). `Bundle.AllowedAccessTokens` comes from the entries and goes to the index as `access_tokens`.
- **ACL edits:** `Infrastructure/Services/BundleAccessService` (transaction, `IBundleRepository.LockAsync`, `BundleAccessChanged` plus `BundleIndexed`, AUDIT-0 actor). Endpoints are in `API/Endpoints/AccessEndpoints.cs`. The inspector's access section is `Client/ViewModels/AccessListViewModel.cs`.
- **Tags:** `Core/Models/Tag.cs` (no kind), `Core/Metadata/TagRules`, `TagChangePolicy` (Write allows add and remove; the hook POC-5 built for this milestone), `TagChange`, `TagChangeDecision`. Tag changes go through `IBundlePropertiesService.ChangeTagsAsync` (several tags in one transaction, `BundleTagged` / `BundleUntagged`, one `BundleIndexed`). Lists come from `ListDefinitionRepository<T>`. `GET /api/bundles/{id}/tags/addable` reports `canCreate` and the reasons.
- **Roles:** `Core/Security/Permissions`, `DefaultRoles` (Access administrator: `access.manage-any`, `roles.manage`; Records manager: `metadata.manage`). Dev mappings are in `src/Scrinium.API/appsettings.Development.json`. The bootstrap group `scrinium-admins` holds Access administrator.
- **Desktop:** `TagChipBorder` (every chip), `TagPickerViewModel` / `TagPickerPanel` (inspector, upload strip, bulk), `MetadataLists`, `MetadataListPageViewModel` (Settings → Tags and Document types), `SettingsViewModel` (a page per permission), `SearchFiltersViewModel`. POC-3's group picker is `AccessDirectory`.
- **Outbox:** `OutboxMessageTypes`, `OutboxSubscriptions`. The consumer to copy is `Worker/Handlers/SearchIndexConsumer.cs`.
- **Planned parts:** SEC-5's `SettingsAccessRules`, `UploadDefaults` and `AppliedAtUpload` stay planned. They belong to the SEC-5 work that is still open.

## Decided at review (the user, 2026-12-23; don't revisit)

1. **ACL rows per source.** A principal may have several ACL rows on one bundle, one per source: one direct row (person, upload default or system) plus one row per tag grant. Its level is the highest of its rows. Removing a tag deletes only that tag's rows, so a person's entry is never touched. This changes POC-3 decision 11 ("one entry per principal per bundle"). Why: in the example, invoice 10423 has "Coding: Read" set by Alice, and tag "Coding" grants Coding Write. With one entry, removing the tag either loses Alice's Read or has to guess it back. Two tags granting the same group would collide.
2. **Hand-off keeps Read only where the tag says so.** Each grant has a "keep Read after hand-off" setting, off by default. When it is on, removing the tag leaves its group Read.
3. **Changing a tag's grants re-applies them** to every document carrying the tag, in the background through the outbox, audited, after the admin has seen how many documents it affects. "While the tag is on" always means the tag's grants as they are now.
4. **Tags grant at most Write.** A grant is Read or Write; Manage and Delete stay with people and the upload default. Why: delegation lets someone without Manage add the tag, so a Manage grant would let them hand out control of the document's access, and taking a tag off could leave a document with no Manage.
5. **Take-back happens at once.** Removing the tag is the hand-off. "Done" states belong to workflows (LATER-2).
6. **A "Routed to me" filter**: documents carrying an Access tag that the caller's groups may remove. A real inbox stays INBOX-1.
7. **Delegation and grants name groups only**, never people or roles. Departments are provider groups (D8: tags grant to groups and never mint a token per tag).
8. **Adding or removing an Access tag needs Read on the document plus the tag's delegation for that change, or Manage.** Without Read, bulk tagging or the API would route documents the person can't see.
9. **Admins see routing on the Access tags page:** each tag's grants and delegation, plus a **Routing map**, a table of groups × Access tags (adds / removes / gets Read or Write). No graph package.
10. **Access tags at upload and in bulk**, through the same `TagChangePolicy`, with a "what changes" notice for the strip and for each bulk batch.
11. **From POC-5 decision 11 (still holds):**
    - A tag's kind is fixed at creation and never converted.
    - Only Access tags grant access.
    - Access administrators create them.
    - Access tags show with a shield wherever tags show.
    - Adding or removing one first says what it changes.

## Slice 1: ACL rows per source and the tag kind

1. **Docs first** (the decisions above):
   - In `docs/ARCHITECTURE.md`:
     - In "Decided changes (access design)", change POC-3's one-entry rule to rows per source, with the effective level being the highest.
     - Add to D7: grants are Read or Write only; take-back is at once; rule changes re-apply in the background.
     - Update the Access tag glossary entry with grants, delegation, "Read + delegation or Manage", and hand-off Read.
     - Add glossary entries for Grant, Delegation and Hand-off Read.
   - In `PLAN.md`:
     - Replace SEC-5a's open questions with the answers.
     - Note in SEC-5 that the background re-apply machinery and rows per source come from SEC-5a.
     - Add to INBOX-1 that "Routed to me" (SEC-5a) is the first queue.
2. **`AclSource`:** rename `Rule` to `TagGrant` and add `TagHandOff`. Breaking changes are allowed; renumber freely.
   - `TagGrant` rows carry `SourceRuleId` = the grant's id (slice 2) and `SourceTagId`.
   - `TagHandOff` rows carry the same ids, for display ("kept after hand-off from Coding").
   - Add `Acl.SourceTagId` (null for direct rows).
3. **Uniqueness**, as two filtered unique indexes:
   - at most one **direct** row (`Person`, `UploadDefault`) per (`ResourceId`, `PrincipalToken`), filtered on `SourceRuleId IS NULL`;
   - at most one row per (`ResourceId`, `PrincipalToken`, `Source`, `SourceRuleId`) where `SourceRuleId IS NOT NULL`.

   Both work on SQLite and PostgreSQL. One migration.
4. **Pure rules:**
   - `AccessEntry` gets the rule and tag ids.
   - `AccessDecision.LevelFor` needs no change (it already takes the highest), but add tests with several rows for one token.
   - `AclEdit.Apply` works on direct rows only.
     - Listed tokens set the token's direct row.
     - `removed` names direct rows by token and `TagHandOff` rows by row id.
     - `TagGrant` rows are never changed or removed by an ACL edit (refused with a new `AclEditError.FromTag`, "Remove the tag 'Coding' instead").
     - The last-Manage check counts every row. Tag rows are never Manage, so this changes nothing in practice.
   - `Bundle.AllowedAccessTokens` lists each token once.
5. **Tag kind:** add `TagKind { Tag = 1, Access = 2 }` and `Tag.Kind`, set by `Tag.Create` with no setter afterwards.
   - Names stay unique across both kinds (see **Choices to review** 2).
   - `POST /api/tags` (anyone) and the Records manager's `POST /api/admin/tags` create Tags only.
   - The Records manager's admin list and its writes cover Tags only. An Access tag id there answers 404.
6. **API responses** carry `kind` wherever a tag goes out: `GET /api/tags`, bundle details tags, search hit tags, `tags/addable`.
7. **Access list API** (`GET /api/bundles/{id}/access`): each row has `source`, the tag's id and name for tag rows, and `editable` (direct and hand-off rows yes, tag grant rows no). `PUT` follows the new `AclEdit`.

**Done when (slice 1):**
- Pure tests:
  - `AclEdit` with tag rows: kept, not editable, `FromTag` on an attempt, hand-off rows removable by id, last-Manage unchanged.
  - `LevelFor` with a direct Read and a tag Write (Write), and with two tag rows for one token.
  - Distinct `AllowedAccessTokens`.
  - `Tag.Create` with each kind.
- Repository tests on SQLite: both uniqueness rules, and rows per source loaded with the bundle.
- Endpoint tests:
  - Access rows carry `source`, the tag name and `editable`.
  - A `PUT` that touches a tag row is refused.
  - `kind` appears on every tag response.
  - The Records manager's endpoints don't see Access tags.
- Container test: both filtered unique indexes on PostgreSQL.
- Docs updated as in step 1. Dev stack reset noted. The slice check passes.

## Slice 2: Access tags admin

1. **Permission:** add `Permissions.AccessTagsManage = "access-tags.manage"` (XML: create Access tags and set their grants and delegation; grants no document content). Add it to `DefaultRoles.AccessAdministrator` only. Records managers don't get it, and Access administrators don't get `metadata.manage` (separation of duties; see **Choices to review** 11).
2. **Model** (Core, EF, one migration):
   - `AccessTagGrant`: `Id` (GUID v7, this is `SourceRuleId`), `TagId`, `GroupToken` (a `g_` principal token), `Level` (`Read` or `Write`; anything else is refused), `KeepReadAfterHandOff`, `Version` (bumped on change), `CreatedAt`, `CreatedBy`, `ChangedAt`, `ChangedBy`. Unique on (`TagId`, `GroupToken`). Between 1 and 5 grants per Access tag (see **Choices to review** 1).
   - `AccessTagDelegate`: (`TagId`, `GroupToken`, `Right`: `Add` or `Remove`), key on all three. An empty set for a right means only people with Manage on the document may make that change.
   - Pure validation (`AccessTagRules`, copying `TagRules`' shape): group tokens only, at least one grant, at most five, no duplicate group, level Read or Write.
3. **API** (all need `access-tags.manage`, except where marked):
   - `GET /api/admin/access-tags` (`includeArchived`): each tag with colour, description, grants (group display name, level, keep Read), delegates per right (display names), use count, `pendingDocuments` (slice 4; 0 until then), created by and at.
   - `POST /api/admin/access-tags` creates a tag with `Kind = Access`, its grants and its delegates in one transaction. `PATCH …/{id}` changes the name, colour or description. `PUT …/{id}/grants` and `PUT …/{id}/delegates` replace those lists. `POST …/{id}/archive` and `…/restore`; `DELETE …/{id}` only when unused (409 otherwise). A duplicate name, across both kinds, is 409.
   - `GET /api/admin/access-tags/{id}/impact` returns the number of documents carrying the tag, shown before a grant change is saved ("Changing this affects 500 documents").
   - `GET /api/admin/access-tags/routing-map` returns the groups named in any grant or delegation × the active Access tags, with for each cell `adds`, `removes`, `gets` (Read, Write or none) and `keepsRead`.
   - `GET /api/access-tags` (any signed-in user; ETag and 304 like `GET /api/tags`): each active Access tag with its grants as display text parts (group name, level, keep Read) and the caller's `mayAdd` / `mayRemove` **by delegation** (the per-document answer stays in `TagChangePolicy`). The upload strip's notice, the picker and "Routed to me" use it. See **Choices to review** 3.
   - Events, each in the same transaction as its change and through AUDIT-0's origin:
     - `TagDefinitionChanged` for the tag itself;
     - a new `AccessTagRuleChanged` (tag id; old and new grants and delegates) for grants and delegates. Its consumer is slice 4's re-apply; until then its `OutboxSubscriptions` entry has no consumer.
4. **Desktop, Settings → Access tags** (`AccessTagListViewModel`, `Views/Settings/AccessTagsView.axaml`; copy `MetadataListPageViewModel` and `TagsView`):
   - **The list:** shield chip, grants ("Coding · Write · keeps Read"), "Added by" and "Removed by" (group names), documents, and "Updating N" while `pendingDocuments` > 0. "Show archived" switch.
   - **New Access tag** side panel: name, colour, description; grants (group picker from `AccessDirectory`, groups only; level Read or Write; keep Read); "Who may add" and "Who may remove" (group pickers, with "Only people with Manage" shown when empty). Saving a grant change on a used tag first shows the impact count and asks to confirm.
   - **Routing map:** a second view switched from the page header, shown as a grid of groups × tags. Each cell shows icons with text ("adds", "removes", "gets Write"), never colour alone.
   - **Navigation:** the Admin rail is shown for `access-tags.manage` too. The Settings page "Access tags" is enabled for it and disabled with "Needs the Access administrator role." otherwise.
   - Settings → Tags (Records manager) lists Tags only, with no shield.

**Done when (slice 2):**
- Pure tests: `AccessTagRules`, covering normal, no grants, six grants, a duplicate group, Manage or Delete refused, and a user token refused.
- Repository tests: grants and delegates saved and replaced, uniqueness, use count.
- Endpoint tests:
  - 403 without `access-tags.manage`.
  - Create, change, replace grants and delegates, archive, restore, delete (409 while used), and a duplicate name across kinds (409), each writing its event with the actor.
  - The impact count.
  - The routing map cells.
  - `GET /api/access-tags` for an ordinary user, with `mayAdd` / `mayRemove` from their groups and 304 on a matching ETag.
- View model tests for the page, the side panel, the impact confirmation and the routing map (Moq `IScriniumApiClient`).
- Headless tests with real clicks and screenshots of the list, the panel and the map, light and dark.
- The slice check passes.

## Slice 3: Tagging with Access tags

1. **Policy:** `TagChangePolicy.Allows(Tag tag, AccessTagRule? rule, TagChange change, AccessLevel? callerLevel, IReadOnlyCollection<string> callerTokens)`. `AccessTagRule` is a pure record of the tag's grants and delegates, with display names.
   - **Tag:** Write allows, as before.
   - **Access tag:** Manage allows. Otherwise Read **and** a caller token among the delegates for that change allows. Otherwise it refuses with a reason naming who may: "Only Intake may add this tag." or "Only people with Manage on this document may remove this tag." Without Read it gives the read-only reason.
   - Every caller of the policy (bundle details `canRemove`, `tags/addable`, upload, bulk, `ChangeTagsAsync`) passes the rule. The repository loads rules with the tags.
2. **Grant and take-back** in `IBundlePropertiesService.ChangeTagsAsync`, in the same transaction as the tag change:
   - **Adding** an Access tag adds one `TagGrant` row per grant (token, level, `SourceRuleId`, `SourceTagId`). If a `TagHandOff` row exists for the same grant, it is deleted, because the grant covers it.
   - **Removing** one deletes its `TagGrant` rows. For each grant with `KeepReadAfterHandOff`, it adds a `TagHandOff` Read row, but only when the group then has no other row at Read or above on the bundle.
   - Whenever rows changed, it writes `BundleAccessChanged` (payload: bundle id, the rows added and removed with their sources, the tag id, and `cause: TagAdded | TagRemoved`) next to `BundleTagged` / `BundleUntagged`, with the same actor. The tag change and the access change it causes are both audited. `BundleIndexed` stays one per call.
   - Archived Access tags: adding is refused (as for Tags). Removing is allowed and takes back.
3. **What changes** (pure `AccessTagEffect.Describe(rule, change, currentRows, callerTokens)` returns a list of effect lines):
   - "Coding gets Write while this tag is on"
   - "Coding already has Write" (the grant changes nothing for that group)
   - "Coding loses Write" / "Coding keeps Read"
   - "You will lose Write on this document" / "You will no longer see this document" (from the caller's level before and after, via `LevelFor`)

   `GET /api/bundles/{id}/tags/{tagId}/effect?change=add|remove` returns the lines for one document (404 if not visible). For bulk, `POST /api/bundles/tags/effect` with `bundleIds`, `add` and `remove` returns the lines summed over the documents ("Coding gets Write on 38 documents · You will lose Write on 3").
4. **Upload:** Access tags are allowed in the upload form, checked by the policy with the uploader's level on the new bundle (Manage for a person, so always allowed). Their grant rows are written in the bundle's creating transaction. Import services still get 403 (IMPORT-1).
5. **Bulk:** `POST /api/bundles/tags` applies the policy per document. A refusal is `forbidden` with the reason, as in POC-5.
6. **After removal, the caller may lose access.** The single tag `DELETE` response (today 204) becomes 200 with `callerLevel` (the caller's level afterwards, or null) and `canUndo` (whether the policy would let them add it back).
7. **"Routed to me":** `GET /api/search?routedToMe=true` keeps documents carrying any active or archived Access tag whose **Remove** delegates include one of the caller's tokens. It is a server-computed `tags` terms filter, AND'd with the other parameters. If the caller has no such tag, it is an empty result, not an error.

**Done when (slice 3):**
- Pure tests:
  - The policy covers: Tag with Write and Read; Access tag with Manage; Read + delegate for add and for remove; Read without delegate (reason names the groups); delegate without Read (read-only reason); an empty delegate set (Manage only).
  - `AccessTagEffect` covers every line kind, including "already has" and "You will no longer see".
- Service tests on SQLite:
  - Add writes the grant rows, the audit events and one `BundleIndexed`.
  - Remove takes back exactly the tag's rows and leaves a person's Read for the same group in place.
  - Two tags granting one group: removing one keeps the other's row.
  - Keep Read adds a hand-off row only when nothing else gives Read, and re-adding the tag replaces it.
  - An archived tag is refused on add and allowed on remove.
  - Upload with an Access tag writes the grant rows at creation.
- Endpoint tests:
  - `effect` for one document and for bulk.
  - The `DELETE` body (`callerLevel`, `canUndo`).
  - 403 with the policy's reason.
  - `routedToMe` with and without delegated tags.
  - `canRemove` and `tags/addable` follow delegation.
- Container tests:
  - Once indexed, a grant's group finds the document and loses it after removal (unless another row gives Read).
  - `routedToMe` filters correctly.
- The slice check passes.

## Slice 4: Re-apply in the background

1. **`AccessTagReapplyConsumer`** (Worker; copy `SearchIndexConsumer`) on `AccessTagRuleChanged`:
   - Pages through the bundles carrying the tag, 100 at a time. Each bundle gets its own transaction under `LockAsync`.
   - **Recompute** the tag's rows from the tag's **current** grants. It doesn't apply the event's diff, so retries and two quick edits converge.
     - Add missing grant rows, change levels, remove the rows of grants that no longer exist.
     - A grant that was deleted leaves no hand-off Read: it isn't a hand-off (see **Choices to review** 10).
     - Hand-off rows of grants that still exist stay.
   - On a bundle whose rows changed, it writes `BundleAccessChanged` (`cause: RuleChanged`, the rule's change id, the admin's actor from the triggering event) and `BundleIndexed`. Unchanged bundles write nothing.
   - Delegation changes need no re-apply. The consumer skips them, and the event stays for audit.
2. **Pending count:** a repository query counts the bundles carrying the tag whose tag rows don't match the current grants. It is `pendingDocuments` on the admin list and shows as "Updating N" on the page.
3. **New tagging during a re-apply** uses the current grants straight away. The consumer only brings older documents in line.

**Done when (slice 4):**
- Consumer tests (copy `SearchIndexConsumerTests`):
  - Level raised, level lowered, grant added, grant removed (no hand-off Read), and a group changed.
  - Unchanged bundles write nothing.
  - Running twice changes nothing the second time.
  - Two edits in a row converge to the last one.
  - Events carry the admin's actor.
- Container tests: the pending-count SQL on PostgreSQL, and an end-to-end rule change re-indexing a tagged document so its group's search results change.
- The slice check passes.

## Slice 5: Desktop and live check

1. **Shield chips:** `TagChipBorder` draws a shield icon before the name for `kind = Access`, everywhere: result rows, preview, inspector, filter panel, upload strip, pickers, bulk list, Settings. The tooltip shows the grants ("Coding gets Write while this tag is on"). The icon has an accessible name ("Access tag").
2. **Picker:** Access tags the caller may add are listed with their shield, under a separator after the Tags. **Create "…"** never makes an Access tag.
3. **"What changes" notice** before every add or remove of an Access tag (inspector, upload strip, bulk). It is a small confirm panel anchored to the control, listing the `effect` lines with **Add tag** / **Remove tag** and **Cancel**. Enter confirms and Esc cancels. Lines about the caller ("You will lose Write") are shown first and emphasised. The notice is announced to screen readers.
   - In the upload strip, the lines come from `GET /api/access-tags` (there is no document yet).
   - In bulk, they come from the bulk `effect` call.
4. **After the change:**
   - "Saved · Undo" as in POC-5, but Undo shows only when `canUndo`.
   - When `callerLevel` is null, the document's tab closes and the status bar says "You handed '`<title>`' on; you can no longer see it" (see **Choices to review** 9).
   - When the level dropped below Write, the inspector reloads and turns read-only.
5. **Access section** (`AccessListViewModel`):
   - Tag grant rows show "from tag `<shield>` Coding", greyed out and read-only, with the tooltip "Remove the tag to take this back".
   - Hand-off rows show "kept after hand-off from Coding" and can be removed like a person's row.
   - A group with several rows shows each row, with its effective level in bold on the first.
6. **"Routed to me":** a toggle at the top of the filter panel's Tags section. When the caller has no Access tag they may remove, it is disabled with "No Access tag is routed to your groups".
7. **Live check `access-tags`** (copy `DocumentPropertiesCheck`; register in `Program.Checks`). It runs as `user` with `admin` as witness, as `document-properties` does. The build picks dev groups so that `user` is in the granted group and not in the "add" group, and notes the choice in **Decided during build**.
   - `admin` opens Admin → Access tags and creates an Access tag named with the run's id:
     - grant: the group gets Write, with keep Read on;
     - "Who may add": `scrinium-admins`;
     - "Who may remove": the granted group.
   - The routing map shows the row.
   - `admin` uploads a document, adds the Access tag in the inspector, sees the notice ("`<group>` gets Write while this tag is on") and confirms. The shield chip shows on the row and in the inspector, and the access section shows the read-only "from tag" row.
   - `user` turns on "Routed to me" and finds the document.
     - The pencil is enabled (Write through the tag).
     - "+ Add" doesn't offer the tag (only `scrinium-admins` may add it).
     - Removing it shows "You will lose Write on this document" and "`<group>` keeps Read". After confirming, the inspector is read-only and the hand-off row shows.
   - `admin` adds the tag again (the hand-off row goes), then changes the grant to Read with the impact confirmation ("affects 1 document"). The page shows "Updating" until the count reaches 0. After a reload, `user`'s pencil is disabled.
   - `user` can't open Admin → Access tags (no Admin rail).
   - At the end it removes the tag from its documents and archives it.
   - Screenshots, all looked at: the Access tags page, the side panel, the routing map, the notice in the inspector and in bulk, the access section with tag and hand-off rows, and the "Routed to me" toggle.

**Done when (slice 5):**
- View model tests:
  - The notice for add and remove (single, upload strip, bulk), with Cancel changing nothing.
  - Undo hidden without `canUndo`.
  - The tab closing on `callerLevel` null.
  - The inspector read-only after losing Write.
  - Access section rows by source (tag rows not editable, hand-off rows removable).
  - "Routed to me" enabled and disabled.
  - Access tags in the picker and Create never making one.
- Headless tests with real clicks and keys, and screenshots of the chips, the notice and the access section, light and dark.
- The live check passes on the dev stack, with its screenshots looked at.
- The full Definition of done passes, container tests included.

## Out of scope

- The rest of SEC-5: default access at upload from Access tags (the planned "New uploads get" / "Applied at upload" parts stay), applying a new Access tag to the documents that carry a Tag, restricting tags, precedence, and customer-defined rules on other events.
- Grants above Write (decision 4); grants or delegation to people or roles (decision 7).
- "Done" states, assignments to a person, due dates and an inbox (LATER-2, INBOX-1); notifications when something is routed to me (NOTIFY-1).
- Retention by Access tag (RET-1); Import service allowlists (IMPORT-1).
- An audit screen (AUDIT-2). Events are written; nothing shows them yet beyond the access section and the notices.
- A drawn routing diagram, and any new package.

## Choices to review

Made by this spec without asking:

1. **An Access tag has 1 to 5 grants**, each a group and a level, instead of exactly one. One tag can then give Coding Write and Audit Read. Five keeps the routing map readable.
2. **Tag names are unique across both kinds**, so "Coding" can't be both a Tag and an Access tag and look the same apart from the shield.
3. **Every signed-in user sees the Access tags' names and grants** (`GET /api/access-tags`). Tag names are already visible to everyone, and people need the grants to understand the notice and the shield's tooltip. The routing map stays admin-only.
4. **A confirm step every time** an Access tag is added or removed, not an inline note that can be missed. A wrong hand-off changes who can see a document.
5. **A hand-off Read row only appears when nothing else gives the group Read**, and re-adding the tag removes it. People with Manage can remove it like a person's entry.
6. **Delegation changes need no re-apply:** they affect future tag changes, not existing access.
7. **Archived Access tags keep granting** on the documents that carry them. They can't be added, but removing still takes back, so archiving never silently changes access.
8. **Tag grant rows can't be edited in the access section.** The only way to take that access back is to remove the tag (people with Manage, or `access.manage-any`, always may). The tag and the access then never disagree.
9. **Handing a document on so that you can no longer see it closes its tab**, with a status-bar note, and Undo isn't offered.
10. **A grant deleted by an admin leaves no hand-off Read** on the documents carrying the tag: an admin narrowing a rule isn't a department handing work on.
11. **Separate duties:** Records managers curate Tags and can't see Access tags in their admin list. Access administrators manage Access tags and don't get `metadata.manage`. Both lists keep one shared name space (choice 2).
12. **`AclSource.Rule` is renamed `TagGrant`**, and `TagHandOff` is added, rather than keeping a generic `Rule` for SEC-5. SEC-5 adds its own sources when it needs them.

## Decided during build

- **Slice checks (the user, 2026-12-23):** after each slice, run the tests of what the slice built: the test projects it touches and the container test classes it adds or changes. The full Definition of done (format, build, all tests, all container tests, live check) runs once, after slice 5. This replaces the per-slice full `dotnet test` above.
- **Slice 1:**
  - `AccessEntry` carries `RuleId` and `TagId` (null for direct rows, `IsDirect`). `Acl` gets a constructor from an `AccessEntry` that refuses a tag row without both ids, or a direct row with one.
  - `AclEdit.Apply(current, requested, removed, removedHandOffs)`: hand-off rows are removed by their grant id. `PUT /api/bundles/{id}/access` takes `removeRows` (row ids); `BundleAccessService` turns a hand-off row into its grant id, a direct row into its token, and passes a tag grant row's grant id so `AclEdit` refuses it. Removing by principal a token that only tag grant rows give is also `FromTag`.
  - `FromTag` answers 409 with "This access comes from the tag 'Coding'. Remove the tag 'Coding' instead."
  - Access rows carry `id`, `source` (`person`, `upload_default`, `tag_grant`, `tag_hand_off`), `tagId`, `tagName` and `editable`.
  - Tag `kind` is sent as `tag` or `access` (`TagRules.KindName`). `Tag.Create` takes the kind as an optional last argument (default Tag).
  - The Records manager's admin endpoints answer 404 for an Access tag id, before changing anything.
  - Index names: `IX_Acls_Direct` and `IX_Acls_FromTag`, plus a filtered index on `SourceTagId` for slice 4's queries. The migration `AclRowsPerSource` gives existing tags `Kind = 1` (Tag).
  - Dev stack: the migration applies cleanly to existing rows (the old unique pair is a subset of the new direct-row index, and existing tags become Tags), so a reset isn't strictly needed. It is done once before the live check in slice 5, after slice 2's migration.
- **Slice 2:**
  - The delegate entity is `AccessTagDelegationEntry` (table `AccessTagDelegations`): a type name ending in "Delegate" breaks CA1711. Its key is (`TagId`, `GroupToken`, `Right`), as the spec says.
  - The tag's own fields (name, colour, description, archive, restore, delete) change through `ITagRepository`, so they write `TagDefinitionChanged` as Tags do. Grants and delegation go through the new `IAccessTagRepository`: creating writes `TagDefinitionChanged` (created) and `AccessTagRuleChanged`, and a replace that changes nothing writes no event.
  - `pendingDocuments` is 0 until slice 4.
  - `GET /api/access-tags` lists active Access tags only, with each grant's group id and name, and `mayAdd` / `mayRemove` by delegation.
  - The desktop's group search is `GET /api/principals?kinds=group` (`SearchGroupsAsync`). A found group can be granted (Write, without keep Read, at most five), allowed to add, or allowed to remove. The level and keep Read are set on the grant row.
  - Saving asks `…/impact` only when the grants differ from the saved ones, and the confirmation shows only when the count is above 0. Name, colour and description, grants and delegation are each sent only when they changed.
  - Settings selects Access tags first for a caller who has only `access-tags.manage`. The list has no "Created by" column (the spec lists none); the row's accessible name is "Edit Access tag `<name>`, `<n>` documents[, archived]".
- **Slice 3:**
  - Pure rules in `Core/Security`: `AccessTagRule` (grants and delegates with group names, built by `IAccessTagRepository.GetRulesAsync`, which reads names from the principals table and falls back to the token), `AccessTagRows` (`ForAdd`, `ForRemove`, and `Reconcile` for slice 4, each returning an `AccessRowChange` with the rows added and removed) and `AccessTagEffect` (`Describe` for one change or several in order, `Sum` for bulk). `TagChangePolicy.Allows` now takes the rule after the tag; a missing rule for an Access tag means no delegation (Manage only). Several delegates read "Only A, B or C may add this tag."
  - Effect lines: adding gives "gets" or "already has" (with the level the group already holds); removing gives "loses" when the group's level drops and "keeps" for whatever it still holds (so a hand-off shows "Coding loses Write" and "Coding keeps Read", and a group that keeps Write from another row shows "Coding keeps Write"). The caller line ("You will lose Write on this document" / "You will no longer see this document") is computed once from the caller's level before and after all the changes, and comes first. JSON `kind`: `caller_loses_sight`, `caller_loses`, `gets`, `already_has`, `loses`, `keeps`; each line also carries `text`, `aboutCaller`, `groupName`, `level` and `documents` (1 for one document).
  - The tag-caused `BundleAccessChanged` payload is `BundleAccessChange` (bundle id, tag id, `cause`: `tag_added`, `tag_removed` or `rule_changed`, rows added and removed as `AclRowValues`, and `ruleChangeId` for slice 4). There is one event per tag that changed rows, written after the `BundleTagged` / `BundleUntagged` events. A person's edit in the access section keeps POC-3's entity-id payload.
  - `GET …/effect` with an Access tag already on (for add) or already off (for remove), or with a Tag, returns no lines. A missing or unknown `change` is 400. The bulk `effect` leaves out documents the caller can't see and documents where the policy would refuse any of the requested changes, as `POST /api/bundles/tags` would.
  - Upload: the Access tags' grant rows are added to the creating `AclRepository.AddAsync` call, with one `BundleAccessChanged` per tag (`tag_added`). A service gets the read-only reason (403), as for Tags.
  - "Routed to me": `routedToMe=true|false` is parsed into `SheetSearchFilters.RoutedToMe`. The endpoint fills `RoutedTagIds` from `IAccessTagRepository.ListRemovableByAsync` (active and archived tags), and OpenSearch gets a second `terms` clause on `tags`, AND'd with the `tag` filter. With no routed tag, the endpoint answers an empty page without searching.
  - The existing endpoint test for `DELETE …/tags/{tagId}` now expects 200 with `callerLevel` and `canUndo` (the spec's change). The desktop client ignores the body until slice 5.
  - **Not yet done (left for the end-of-POC run):** slice 3's two container tests (a grant's group finds the document once indexed and loses it after removal; `routedToMe` on real OpenSearch). *(Written in slice 5: `AccessTagRoutingTests`.)*
- **Slice 4:**
  - `IAccessTagReapplyService` (Infrastructure `AccessTagReapplyService`) does the work and `Worker/Handlers/AccessTagReapplyConsumer` (consumer `access-tag-reapply`, subscribed to `AccessTagRuleChanged`) calls it. Delegation-only events succeed without re-applying. Messages are handled in order, and a failure fails only its own message.
  - Paging: the ids of the bundles carrying the tag are read once (`ListBundlesCarryingAsync`), then handled 100 at a time, each bundle in its own transaction under `LockAsync`. The rule is read inside each transaction, so a bundle always gets the current grants. A bundle that lost the tag meanwhile is skipped.
  - Events carry the triggering event's actor (`OutboxMessage.ToActor()`), and `BundleAccessChanged` carries `ruleChangeId` = the `AccessTagRuleChanged` message id.
  - `IAccessTagRepository.CountPendingAsync` is one LINQ query (bundles carrying the tag where a current grant has no matching row, or a tag grant row matches no current grant at its level). It feeds `pendingDocuments` on the admin list and the single tag. It is tested on SQLite; **its PostgreSQL container test and slice 4's end-to-end re-index container test are left for the end-of-POC run.** *(Written in slice 5: `AccessTagRoutingTests`.)*
  - The admin queue endpoints and System status now list two outbox consumers. Three tests that pinned the single search indexer now expect both by name.
- **Slice 5:**
  - Live check groups: `engineering` gets the grant (Write, keep Read on) and is "Who may remove"; `scrinium-admins` is "Who may add". In the dev realm `user` is in `scrinium-users` and `engineering`, and `admin` is in `scrinium-admins`, `scrinium-users` and `finance` (the user, 2026-12-23). The dev stack was reset (`.\docker\down.ps1 -Volumes`, `.\docker\up.ps1`) before the run, for slice 2's migration.
  - The notice is `AccessTagNoticeViewModel` (one per place that asks: inspector, upload strip, bulk) with `AccessTagNoticePanel` in a popup anchored to the control. `AskAsync` returns a task that Confirm or Cancel completes. Its continuations run inline, so the change is sent before the click returns, and asking again answers the earlier question with No. Lines about the caller go first, in SemiBold. The inspector and the upload strip confirm with **Add tag** / **Remove tag**; bulk says "This change affects access" and confirms with **Apply**. Bulk skips the notice when the `effect` call returns no lines, and stops when the call fails.
  - The upload strip asks only when an Access tag is added to the strip. Taking it off the strip changes no document, so it doesn't ask. Its lines are one "gets" line per grant, from `GET /api/access-tags`.
  - `RemoveBundleTagAsync` returns `TagRemoval?` (`callerLevel`, `canUndo`); a 204 or an empty body is `null` and is treated as before. Undo after a remove shows only with `canUndo`. When `callerLevel` is null, the properties lock, the tab closes and the status bar shows "You handed ‘<title>’ on; you can no longer see it" (`MainWindowViewModel.StatusNote`, cleared at sign-out). When the level drops below Write, the inspector reloads read-only.
  - Removing a hand-off row uses a new `UpdateBundleAccessAsync` overload that sends `removeRows` with the row id; the access section sends only direct rows as entries. Several rows for one principal each show, the first with "Effective: <level>" in bold; the summary counts principals, not rows.
  - The inspector always asks for `tags/addable`, not only with Write: a Read holder may be a delegate who adds an Access tag. The ✕ on a chip follows `CanChangeTags` (not locked); the server's `canRemove` still decides each chip.
  - Shield tooltips list the grants ("Access tag: Coding gets Write while this tag is on"). Search rows, filters and the picker read them from `MetadataLists.AccessTip`, filled from `GET /api/access-tags` (ETag). The inspector fetches the same list itself when the document carries an Access tag.
  - Found by the live check: `AddableTagsResponse.ReasonFor` answered `NotAllowed` to a writer when the only active tags were Access tags they may not add. "+ Add" was then disabled with the read-only reason even though they may create a Tag. It now answers `NoTags` when the caller may create (as with an empty list). The notice's heading didn't wrap (a horizontal stack panel); it is a grid now.
  - The deferred container tests are `AccessTagRoutingTests` (PostgreSQL and OpenSearch together): removal with and without keep Read through the real index, `RoutedTagIds` AND'd with the tag filter, `CountPendingAsync` on PostgreSQL, and a grant moved to another group re-applied and re-indexed.