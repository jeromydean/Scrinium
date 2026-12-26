# WORK-1: Status, assignee and dates on documents, with their filters

**PLAN item:** Backlog §1 "Finding documents": WORK-1. **Status:** built 2026-12-26, all four slices in one go. The user approved the spec with the five recommendations below.

**Goal:** A document can have a status, someone it is assigned to, and a document, due and expiry date. People set them in Details or on several results at once, and filter by them above the results and in the filter panel.

**Why:** Today's filters describe the file (type, author, uploader, upload date). None answers "what is still open?", "what is on my plate?", "what is late?" or "the March invoice". Without a status, people use tags for it and find "To review" and "Done" on one document (TAG-4).

**Direction (the user, 2026-12-26):** Scrinium helps people work on documents, and stays as good at storing and finding them. Everything here is optional, finished work gets out of the way, and a filter shows only where it applies.

**What exists (read before writing code):**
- Saving: `PATCH /api/bundles/{id}/properties` with `If-Match` (`BundlePropertiesEndpoints`), `BundlePropertiesService.UpdateCoreAsync`, `Bundle.ChangeProperties`, `BundlePropertiesChange`. One save writes `BundlePropertiesChanged` (old and new values) and `BundleIndexed`.
- Lists kept by a Records manager: `ListDefinitionRepository<T>`, `DocumentTypeRepository`, `DocumentTypeEndpoints`, `DocumentTypesView.axaml`, `ListNameCache`.
- Bulk: `BundleBulkEndpoints` (at most 100 documents, one outcome each), `BulkEditViewModel`.
- Search: `OpenSearchMapping`, `OpenSearchBundleDocument`, `BuildKeyedFilters` with `SearchFilterKey`, `OpenSearchFacetsQuery` (`FileTypeGroups` counts named groups, `TopAndSelected` counts people), `SearchRequestParser`.
- Filters in the app (UI-46): `QuickFiltersViewModel`, `QuickFilterRow.axaml`, `FilterPanel.axaml`, `UploadedFilter.axaml`, `FileTypeGroupOption` (three-state groups), `FilterFind`, `SearchFilterChips`.
- People: `GET /api/principals` finds users and groups, but only for callers with Manage on some document.

## Decisions agreed with the user (2026-12-26)

1. **Status is a built-in property**, not a tag or a custom field. A document has at most one.
2. **Each document type has its own statuses**, e.g. Invoice: Received, Approved, Paid. A type may have none.
3. **Every status is in one of four fixed categories:** New, In progress, Done, Canceled. Done and Canceled are *closed*. A document without a status counts as open.
4. **Any status may follow any other.** Enforced steps are left to workflows (LATER-2).
5. **Assigned to** is one person or one group. Assigning never changes access; the app warns and offers to share.
6. **Three separate dates**, days without a time: document date (what the document is dated), due (someone must act by then) and expires (the document stops being valid).
7. **Overdue leaves out closed documents. Expired doesn't:** a signed contract still expires.
8. **Quick filter row:** Type, Status, Assigned to, Tags, Date, Uploaded by, More. One Date button covers all the dates.
9. **A filter is hidden while nothing uses it**, but one that is switched on always shows.

This replaces "no document date" (POC-5 decision 1) and TAG-4's choice between tag groups and pick lists.

## Questions for the review

Each has a recommendation, and the rest of the spec assumes it.

1. **Are statuses one shared list that types pick from?** Recommended: yes. A Records manager creates "Approved" once, and each type picks its statuses and their order. With separate lists, "Approved" would show once per type in the filter.
2. **Who may change these values?** Recommended: anyone with Write, as for title and type.
3. **May someone with Write see whether the assignee can open the document?** Recommended: yes, that single yes or no. The access list itself stays with Manage. Without it there is no warning, and work gets lost.
4. **Can a document whose type has no statuses still be assigned or get a due date?** Recommended: yes ("please find out what this is"). Its empty rows stay behind "Add…" in Details, so an archive looks as it does today. Our conversation had such documents without either.
5. **Do Today, Next 7 days and Next 30 days leave out closed documents, like Overdue?** Recommended: yes, all four ask "what must be done?". "No due date" and a custom range include closed documents.

## Rules

**Status**
- `Status`: name (unique ignoring case, 1 to 80 characters), description, category, archived or not. Kept by a Records manager (`metadata.manage`). At most 100 active ones.
- A type's statuses are an ordered list of at most 20. The first is the starting status.
- Giving a document a type, also at upload, sets the starting status. If the document already has a status the new type also uses, it stays. A type without statuses, or no type, clears it.
- One save may set type and status together; the status must belong to the new type. Undoing a type change brings the old status back.
- Giving a type its first statuses doesn't touch existing documents: they have "No status" until someone sets one.
- A status taken off a type, or archived, stays on the documents that have it but can't be picked again. A status that a document or a type uses can't be deleted (409 with the count, like types).
- The document keeps when its status last changed; Details shows it ("Approved, since 12 Dec").

**Assigned to**
- Only an existing user or group, never a role or a service.
- The warning appears when neither the person nor any of their stored groups is on the access list. Memberships are as of the last sign-in, so it says "may not be able to open".
- With Manage, the warning offers **Give Write access** through the existing access save. Without it, the warning says to ask someone who has Manage.
- An assignee who later loses access stays assigned.

**Dates**
- Stored and indexed as plain days, never shifted by a time zone. The request's `tz` only decides what "today" is.
- Any order is allowed: a due date before the document date is not an error.

## Slices

Each ends with a passing build and tests and a stop, so the user can review and commit. Slices 1 to 3 each change the schema and the mapping: reset the dev stack and say so.

### 1. The three dates
- `Bundle.DocumentDate`, `DueDate`, `ExpiresDate` (`DateOnly?`), a migration, the change record and event, `PATCH` fields `documentDate`, `dueDate`, `expiresDate` (`yyyy-MM-dd` or null).
- Index fields `document_date`, `due_date`, `expires_date` on sheets and bundle entries.
- Filters: `due=overdue|today|next7|next30|none`, `expires=expired|next30|next90|none`, `documentDate=this_month|last_month|this_year|last_year|none`, or a range `dueFrom`/`dueTo`, `expiresFrom`/`expiresTo`, `documentDateFrom`/`documentDateTo`. A named choice together with its own range is a 400. "Next 7 days" is today and the 6 days after, as "7 days" is for Uploaded.
- Facets count every named choice, each date leaving out its own filter.
- Sorts `due_asc`, `due_desc`, `document_date_asc`, `document_date_desc`, documents without the date last, with matching columns in the table view.
- Details: a date picker per row, saved at once with Undo, like the type.
- The Date button and the panel sections below.

### 2. Status
- `Status` and `DocumentTypeStatus` (type, status, position), `Bundle.StatusId` and `StatusChangedAt`, migration, repositories.
- `GET /api/statuses`, `/api/admin/statuses` (like document types); the statuses of a type in the type's answers and in its admin save.
- Settings: a Statuses page, and on Document types a list to add, remove and reorder a type's statuses.
- **The index holds only the status id.** A category is searched as its statuses' ids, so moving a status to another category or renaming it re-indexes nothing.
- Filters: `status=<id>|none` and `statusCategory=new|in_progress|done|canceled`, both repeatable and ORed with each other. Facets count each status, each category and "No status".
- From here on the due choices of question 5 leave out closed documents.
- A status picker in Details and a status label on result rows and in the table. The category sets its colour, and the name is always shown.

### 3. Assigned to
- `Bundle.AssignedToId`, migration, index field `assigned_to` (principal id), `PATCH` field `assignedToId`.
- `GET /api/bundles/{id}/assignees?query=` for callers with Write on that document: users and groups with `mayOpen`. `GET /api/principals` keeps its rule.
- Filter `assignedTo=<principal id>|none`, repeatable. Facets: the top people and groups, the selected ones, the caller, the caller's own groups, and Unassigned.
- Picker in Details with "Assign to me" on top, the warning, and the name on result rows and in the table.

### 4. Several at once, sample data, final checks
- `POST /api/bundles/properties` sets status, assignee or dates on checked results, in the pattern of `document-type`: at most 100, one outcome each. A document whose type doesn't use the chosen status is refused with that reason. For an assignee, the answer counts the documents they may not be able to open.
- The selection bar gains Status, Assign and Due date, with Undo.
- Sample data: statuses for Invoice, Order, Contract and Claim; assignees among the sample users and groups; document dates that match the text; some overdue and some expired. A status never contradicts the Paid and Unpaid tags.
- `docs/ARCHITECTURE.md`: glossary, and the rows on document type and dates. `docs/SAMPLE_DATA.md`.

## The filters

Each is one control used by both the row's list and the panel, over one view model, as in UI-46.

| Filter | Options |
|---|---|
| **Status** | The four categories with three-state check boxes and counts, each opening to its statuses; then "No status". Find with more than 10 statuses. A ticked category sends `statusCategory`, so a status added later is included |
| **Assigned to** | "Me" and "Unassigned", then the caller's groups, then other people and groups by count. Find and "Show more" |
| **Date** (row) | First which date: Uploaded, Document date, Due, Expires. Then its choices with counts, and Range… Uploaded keeps its histogram |
| **Due** | Overdue, Today, Next 7 days, Next 30 days, No due date, Range… |
| **Expires** | Expired, Next 30 days, Next 90 days, No expiry date, Range… |
| **Document date** | This month, Last month, This year, Last year, No document date, Range… |

- **The panel** has a section for Status, Assigned to, Document date, Due and Expires. File created stays where it is.
- **The Date button** names the date in use: "Due: Overdue", "Uploaded: 7 days". With two or more it reads "Date: 2". Its × clears all four dates. It opens on the date in use, else Uploaded.
- **Narrow windows:** buttons go into More from the end, so Type, Status and Assigned to stay longest. A filter without a shown button has a chip.
- **Hidden while unused:** `GET /api/search/used-filters` says which of the five are set on any document the caller can see. It runs inside the access filter, so it reveals nothing else. The app asks at sign-in and with F5, and shows a filter as soon as the user sets its first value.
- **Click to filter:** a status or assignee on a result row, in the table, the preview and Details.

## Done when

- **Core and API tests:** every rule above; days at month and year ends and for users in different time zones; `If-Match` conflicts; Read-only callers refused; a document the caller can't see answers 404 everywhere, `assignees` included.
- **Container tests:** migrations; every filter and count; overdue with open, closed and no status; "none" for each; a category change without re-indexing; assignees and `used-filters` never reveal an unreadable document.
- **View models:** a choice in the row shows in the panel and the other way round; the Date button's text and ×; hidden and shown filters; chips; type change with Undo.
- **Desktop (headless, real clicks and keys):** each list and panel section, both pickers, the warning, the Settings pages, bulk changes, buttons moving into More. Screenshots in light and dark, looked at.
- **UI live check:** new `work-properties` (set, filter, click to filter, clear), extended `quick-filters` and `facets`, then one full run in slice 4.
- **Speed:** measure the blank search's facets at 1M sheets after slice 3. Above 150 ms p95 (POC-6's gate), stop and report.
- A user who sets none of this sees the same Details, results and filters as before, except the Date button's wording and the "Add…" link.
- Definition of done in AGENTS.md passes for each slice, container tests included.

**Files:** `src/Scrinium.Core/Models/`, `src/Scrinium.Core/Metadata/`, `src/Scrinium.Infrastructure/Persistence/`, `src/Scrinium.Infrastructure/Services/`, `src/Scrinium.Infrastructure/Search/OpenSearch/`, `src/Scrinium.API/Endpoints/`, `src/Scrinium.Client/`, `src/Scrinium.Desktop/Views/Search/`, `Views/Documents/`, `Views/Settings/`, `src/Scrinium.Desktop.LiveCheck/Checks/`, `src/Scrinium.DocumentGenerator/Samples/`, and their tests. Copy document types for the status list and UI-46's controls for the filters.

**Out of scope:**
- Workflows, enforced steps and approvals (LATER-2), notifications and reminders (NOTIFY-1), the Inbox screen (INBOX-1).
- Filtering by how long a document has had its status; the date is stored for it.
- Guessing the document date (ING-16), custom fields (FIELD-1), records (REC-1), retention from a status (RET-1).
- Setting status, assignee or dates in the upload strip; excluding values (SEARCH-23). (A keyboard shortcut for status was added during the build, at the user's request.)
- New packages.

## Decided during build

**Asked for by the user during the build:** a shortcut for status (**S**, beside T and Y, in the results, an open document and the page), and work data in the sample set.

**Rules**
- Overdue and Expired mean before today.
- The starting status is the type's first *active* status. A type without an active one gives none.
- A status can be cleared. An archived status may stay on a type but can't be added to one.
- A category without statuses matches nothing. When a category has only one status, ticking it filters by that status, not by the category.
- A sheet split off into its own document starts at its type's first status, without assignee or dates.
- Undoing a type change brings the old status back only while it can still be picked.

**API**
- One migration, `DocumentStatusAssigneeDates`, covers all slices.
- `mayOpen` is null for callers without Write.
- `POST /api/bundles/properties` also takes `documentTypeId`, for Undo, and refuses a title.
- The caller's own groups are counted only when they have documents.

**App**
- Details shows Status and Assigned to for a type with statuses, even when empty. Other empty rows are behind "Add…". Read-only callers see dates as text.
- A filter shows when `used-filters` or the current counts say it is in use. The due and document date sorts, and the new table columns, show only while used.
- Result rows, preview facts and filters follow a change made in Details.
- With several types selected, the Status list offers the statuses of all of them; a document that can't take the chosen one is reported.
- A status label is square and a tag round. Date choices are chips with counts, one at a time.

**Checks**
- `work-properties` covers the shortcut, filters, counts and bulk changes, so the live checks `quick-filters`, `facets` and `keyboard` weren't extended.
- The dev stack must be reset: `.\docker\down.ps1 -Volumes`, `.\docker\up.ps1`, then `.\docker\seed-sample-data.ps1`.
- Speed at 1M sheets (250,000 documents, 70% with a status, 50% assigned, 50% with a due date): the blank search's facets take 50 / 55 ms p50/p95 for users who see everything, against 19 / 22 ms without WORK-1's counts; the gate is 150 ms. Measured with the production mapping and request in a temporary index, because `Scrinium.SearchBenchmark` replays the requests from before SEARCH-24.
- Bug found by the full live check, from UI-46: after the search screen was rebuilt, the old filter buttons still listened for clicks, so the first click in a quick filter list only closed it. Fixed in `QuickFilterButton`.
- The live check now waits until a control has stopped moving and isn't covered by a tooltip before it clicks (`LiveSession.SettledPoint`), and `facets` waits until the histogram is drawn. Both had failed now and then.
