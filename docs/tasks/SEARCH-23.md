# SEARCH-23: Leave values out of a search, Any / All for tags, and "No tags"

**PLAN item:** Backlog §1 "Finding documents": SEARCH-23. **Status:** built 2026-12-30. Rewritten 2026-12-30 for the bundle entries (SEARCH-24), the quick filter row (UI-46) and the work filters (WORK-1); the scope and the main choices were decided by the user the same day. It replaces the version of 2026-12-24. Three slices, in order.

**Goal:** In every filter list a value can be left out as easily as picked ("Invoice, not Paid"), also straight from a result. Picked tags narrow the results, and "No tags" finds documents nobody has tagged. Every count still says how many documents picking that option would show.

**What exists (read before writing code):**
- API: `SearchRequestParser` reads the filters for both `GET /api/search` and `GET /api/search/facets`. `documentType`, `status` and `assignedTo` also take `none`; `tag` doesn't yet.
- Infrastructure: `OpenSearchSearchService.BuildKeyedFilters` makes one clause per filter with a `SearchFilterKey`. `OpenSearchFacetsQuery.Facet` repeats, in every facet, all clauses except the facet's own. `OpenSearchWorkFilters.AnyOf` builds "these ids or missing".
- Client: `SearchFiltersViewModel`, `StatusFilterViewModel`, `StatusCategoryOption`, `AssigneeFilterViewModel`, `FacetOptions`, `SearchFilterChips`, `QuickFiltersViewModel`. Each option class declares its own `IsSelected`. `SearchViewModel` compares the serialized `SearchFilters`, so new properties there are picked up by themselves.
- Clickable values: `FilterLink` travels through `FilterByCommand` and the `FilterRequested` events. Tags have a second, parallel path (`TagChipItem`, `FilterByTagCommand`, `TagFilterRequested`).
- Desktop: one view per list in `Views/Search/` (`TagFilter.axaml`, `StatusFilter.axaml`, …), used by both the filter overlay and the quick filter row. File type and Author are written out in `FilterPanel.axaml`.

## Decisions already made (don't revisit)

By the user, 2026-12-30:

1. **All seven lists can leave values out:** tags, document type, file type, uploader, status, assigned to and author. Dates, text filters and "Routed to me" can't. This includes the "none" rows: leaving out "Unassigned" finds documents assigned to someone.
2. **A visible "Leave out" button** shows when the pointer is on an option or the option has the keyboard focus. The minus key does the same, like `-word` in the search box. No Alt+click, and no right-click menu in the lists.
3. **Picked tags start at All:** a document needs every picked tag. The Any / All switch stays, for tags only. *Changes today's behavior, where a second tag widens the results.*
4. **Values in the results can be left out too:** a right-click on a clickable value offers "Show only" and "Leave out". A plain click still adds the value (UI-46).

Kept from 2026-12-24:

5. **"No tags" means no tags of any kind,** Access tags included. No index change.
6. **"Routed to me" keeps "any"** and stays AND'd with everything else.
7. **The Any / All choice isn't remembered.** "Clear filters" and sign-out set it back to All.
8. **No new packages, mapping change, index rebuild or EF migration.** No reset of the dev stack.

Settled while writing the spec:

9. **Leaving out judges the whole document.** "Not PDF" leaves out a document with any PDF file, and "not Dana" one with any upload by Dana, as `-word` leaves out a document with that word on any page.
10. **An option is off, picked or left out,** never two at once. Clicking its box or chip when it is left out turns it off; it doesn't pick it.
11. **Left-out values narrow every count,** those of their own list too. A left-out option stays listed and shows no count.
12. **One chip and one button per filter,** as today: "Type: Invoice, not Receipt". The × clears picked and left-out values together.
13. **Picking "No tags" unpicks the tags, and picking a tag unpicks "No tags"**, because the two together match nothing under All. Left-out tags stay as they are.
14. **Contradictions in the API aren't errors.** The same value picked and left out matches nothing, which is the correct answer.

## API contract

Both `GET /api/search` and `GET /api/search/facets`. The new parameters are repeatable, at most 20 values each, with the same value rules and 400 texts as their positive twins:

| Parameter | Values |
|---|---|
| `excludeTag`, `excludeDocumentType`, `excludeStatus`, `excludeAssignedTo` | id or `none` |
| `excludeStatusCategory` | `new`, `in_progress`, `done`, `canceled` |
| `excludeContentType`, `excludeUploadedBy`, `excludeAuthorName` | as `contentType`, `uploadedBy`, `authorName` |
| `tag` | now also takes `none`: documents without tags |
| `tagMode` | `any` (default) or `all`, once; applies to `tag` |

- The API's default stays `any`, like every other repeatable parameter. The app sends `tagMode=all`.
- New 400s: `tagMode must be any or all.`, and `tag=none can't be combined with other tags when tagMode is all.`
- `tag` and `excludeTag` errors now read `… values must be ids or 'none'.`
- An unknown id isn't an error: left out, it changes nothing.
- The facets answer gains `untagged` (a number). `tags` keeps its shape.

**Security:** the access filter stays the outer `filter` of every request and isn't touched. The new clauses only narrow it, so leaving a value out can never reveal a document.

## What each count means

| List | Counted with |
|---|---|
| Tags, Any | every filter except the picked tags (as today) |
| Tags, All | every filter, the picked tags included: a tag's count is how many documents have it as well, and tags that never occur with the picked ones drop off the list |
| "No tags" | every filter except the picked tags, in both modes, because picking it replaces them |
| Every other list | every filter except its own picked values (as today) |

Left-out values count as filters in every row of this table.

## Slices

Each ends with a passing build and tests.

### 1. Server
- Core: `TagMatchMode` (`Any`, `All`); `SheetSearchFilters.TagMode`, `IncludeUntagged` and `Excluded`, a new record `SheetSearchExclusions` holding the same value lists and "none" flags as the seven filters. `SheetFacetResult.Untagged` as an `init` property.
- `SearchRequestParser`: parse the picked and the left-out values with the same helpers.
- `BuildKeyedFilters`:
  - **Left out:** build the positive clause of the left-out values with the builder the filter already uses, and wrap it in `must_not`. One clause per filter, key `Excluded`. A category without statuses must leave nothing out.
  - **Tags, All:** one `term` per distinct tag in a `bool.filter`, key `RequiredTags`. Not `terms_set`, which needs a script or a count field.
  - **Tags, Any, or only `none`:** key `Tags`. Replace the private `DocumentTypeFilter` with `OpenSearchWorkFilters.AnyOf`, which has the same shape, and use it for tags too.
- `OpenSearchFacetsQuery`:
  - New `untagged` aggregation: a `Facet` that leaves out `Tags` and `RequiredTags`, plus "no `tags` value". `Facet` therefore takes a set of keys.
  - **Less work per request:** clauses that every facet keeps (`Excluded` and `Other`) move into the main query's `filter`. They then run once instead of once in each of about 15 aggregations, and the aggregations visit only the documents left. No count changes.
- `SearchEndpoints` descriptions: the parameters, `untagged` and the count rules.
- Measure the blank search's facets at 1M sheets before and after, the way WORK-1 did ("Decided during build" in `WORK-1.md`): without filters, and with a file name filter and three left-out values. Above 150 ms p95 (POC-6's gate), stop and report.

### 2. Filter lists
- New `SelectableFilterOption : CountedFilterOption`, the base of the seven lists' five option classes (`MetadataFilterOption`, `SearchFileTypeOption`, `UploaderFilterOption`, `AuthorFilterOption`, `AssigneeFilterOption`; not `DayChoiceOption`). It holds one `State` (off, picked, left out); `IsSelected` and `IsExcluded` derive from it, and `IsSelected` stays settable. Listeners watch `State`, so one user action starts one search. Commands: `ToggleCommand` and `ToggleExcludedCommand`.
- **Groups** (file type groups, status categories): leaving out a group leaves out all its types or the whole category (`excludeStatusCategory`, so a status added later is covered). Leaving out one status of a picked category unticks it, and the others stay picked one by one. A partly left-out group shows the same mixed box as a partly picked one.
- `SearchFiltersViewModel`: the tag mode, a "No tags" option outside `TagOptions`, decision 13, and left-out values in `TryBuild`, `ActiveCount`, `Remove`, `Clear`, `CarrySelection` and `IsVisible`. A filter that only leaves something out counts as set.
- `SearchFilters` and `AddFilterParameters`: `tagMode=all` is sent whenever at least one tag is picked under All, also with only one, because the counts depend on it.
- `FacetOptions`, status and assignees: a left-out option is listed like a selected one (also when archived or outside the top 10), has no count, comes after the counted ones in lists ordered by count, and doesn't use up the top 10.
- Texts:

  | State | Chip | Quick filter button |
  |---|---|---|
  | One value left out | `Type: not Receipt` | `Type: not Receipt` |
  | Picked and left out | `Type: Invoice, not Receipt` | `Type: 2` |
  | Several tags, All / Any | `All tags: Finance, Legal` / `Any tag: Finance, Legal` | `Tags: 2` |
  | "No tags" | `Tag: No tags` | `Tags: No tags` |
  | A "none" row left out | `Tag: has a tag`, `Type: has a type`, `Status: has a status`, `Assigned to: anyone` | the same words |

- Desktop:
  - One shared row control for all check box rows (box, label, count, "Leave out" button), used by all seven lists where they have rows. It replaces the copied `Grid` in each view.
  - Tag chips keep their look. The button lies over the chip's count while it shows, so chips never move.
  - A left-out option has a struck-through label and a cross in its box or chip. Not a minus: a mixed check box already shows one. It must be readable without colour, in light and dark.
  - The button isn't a tab stop. The option's accessible name says "Receipt, left out", and its help text names the minus key (main keyboard and number pad).
  - The Any / All switch sits at the top of `TagFilter.axaml`, so the quick list has it too, and shows whenever tags exist. Use the existing `RadioButton.dateChoice` style. Tooltips: "Documents with every picked tag" and "Documents with any of the picked tags". The overlay's heading "ANY OF THESE TAGS" becomes "TAGS".
  - "No tags" is a check box row under the tags, hidden while no tags exist.
  - The minus key goes into `KeyboardShortcuts`.
- **Watch out:** a `ToggleButton` flips its own `IsChecked` before the view model answers, so clicking a left-out option could show it as picked. Override `Toggle()` in a small subclass (with `StyleKeyOverride`) and let the command decide.

### 3. From the results, live check, docs
- `FilterLink` gains `Action` (`Add` by default, `Only`, `LeaveOut`) and covers tags, so `FilterByTagCommand` and the `TagFilterRequested` events go away and every value takes one path.
- **"Show only Receipt"** makes it the only value of that filter, and other filters stay. **"Leave out Receipt"** adds it to the left-out values. Either is one search.
- The menu works wherever a plain click filters: result rows, table, tiles, preview and Details. From an open document it shows the search and keeps the document open, like a click.
- It opens on right-click, and on the menu key or Shift+F10 when the value has the focus. The right-click must not select or open the row.
- **Create the menu when it is asked for,** from one handler, not one `ContextMenu` per value: rows are recycled while scrolling (`MainWindowTests.ScrollCost.cs` guards this).
- New live check `filter-exclude` (`Checks/FilterExcludeCheck.cs`), in the shape of `WorkPropertiesCheck.cs`. It creates a type and tags A and B, uploads three documents of the type (A and B; A; no tags), and picks the type first, so other documents on a shared stack don't count:

  | Step | Results | Counts |
  |---|---|---|
  | Pick A | 2 | A 2, B 1, No tags 1 |
  | Pick B | 1 | A 1, B 1, No tags 1 |
  | Switch to Any | 2 | A 2, B 1, No tags 1 |
  | Leave out B with its button | 1 | A 1, B none, No tags 1 |
  | Clear Tags, pick "No tags" | 1 | No tags 1 |
  | Clear Tags, leave out "No tags" with the minus key | 2 | A 2, B 1 |
  | Clear Tags, right-click B on a row, "Leave out" | 2 | A 1, No tags 1 |

## Done when

- **Parser and endpoints:** every new parameter, alone and with its twin; `none`; mixed case; each 400; more than 20 values; both endpoints pass them on; `untagged` is in the answer, and 0 in the empty "Routed to me" answer.
- **Query building:** the clause of each left-out filter; All, Any and "No tags"; which facets keep which clauses; shared clauses appear once in the main query and in no facet.
- **Real OpenSearch** (own token per test): each of the seven filters leaves out the right documents, also with several files or uploaders on one document; All needs every tag; a category without statuses leaves out nothing; every count equals the total of the search it predicts, with and without words; a document the caller can't read never appears or counts.
- **View models:** the three states, groups, texts, decision 13, one search per action, left-out values kept when lists reload, `Clear` back to All.
- **Desktop (headless, real clicks and keys):** the button and the minus key in every list, in the overlay and a quick list; clicking a left-out option turns it off; the switch; the menu in every place slice 3 names, by mouse and keyboard, without selecting the row. Screenshots in light and dark, looked at.
- **UI live check:** `filter-exclude`, `facets`, `quick-filters` and `work-properties` pass, then one full run.
- **The user checks once** that the right-click menu opens over the page preview (the web view can't be checked headless).
- **Docs:** in `docs/ARCHITECTURE.md` the "Facets" bullet, the UI-46 decision row, and a new row for decisions 1 to 4 with their reasons. Move SEARCH-23 to `docs/HISTORY.md` and update Current focus.
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1`.

**Existing tests that may change,** because the behavior they describe changes. No other assertion may be weakened:
- `SearchRequestParserTests`: `[InlineData("tag", "none")]` in the test for ids that aren't ids is now valid input; use another bad value.
- `OpenSearchFacetsQueryTests`: tests that expect `Other` clauses inside a facet, or only two filters in the main query, look in the new place. They still check that every filter applies to every facet.
- Client and desktop tests that pick two tags and expect Any, that use the removed tag path, or that name the old heading or the `Tag: A, B` chip.

**Files:** `src/Scrinium.Core/Models/`, `src/Scrinium.API/Endpoints/`, `src/Scrinium.Infrastructure/Search/OpenSearch/`, `src/Scrinium.Client/Api/`, `src/Scrinium.Client/ViewModels/`, `src/Scrinium.Client/Help/KeyboardShortcuts.cs`, `src/Scrinium.Desktop/Views/Search/`, `Views/Documents/InspectorDetailsView.axaml`, `Views/DetailPartsPanel.cs`, `Styles/Controls.axaml`, `src/Scrinium.Desktop.LiveCheck/Checks/`, and their tests.

**Out of scope:**
- Any / All for other lists. Type, status and assignee have one value per document, so All could never match two; for the others nobody has asked.
- Leaving out dates or file metadata pairs; fields (FIELD-1) decide for themselves.
- Typed shortcuts such as `-tag:paid` (SEARCH-25), the "Needs attention" group (SEARCH-27, which reuses "No tags"), saved searches (SEARCH-18).
- Remembering the Any / All choice; index mapping; new packages.

## Decided during build

Server:
- The clause of a left-out filter is the positive filter's clause inside `must_not`, from the same builder, so the two can't drift apart.
- With `scope=page` a left-out value applies to the sheet, as every other filter does there.
- `tag=none` together with tag ids is refused only with `tagMode=all`; with `any` it means "one of these, or none".
- Measured at 1M sheets (facets request, p50/p95): blank 31/34 ms (30/34 before), a file name filter 10/12 ms (14/17 before), three left-out values 24/30 ms. The limit is 150 ms.

Filter lists:
- Clicking the box of a file type group or status category with any left-out member turns the whole group off.
- An option that stops being left out stays listed without a count until the next counts arrive.
- The button of a left-out option says "Put back" (an undo icon on a tag). Screen readers hear "<name>, left out".
- "No tags" takes part in the Find box of the tags. A quick list's first focus goes to its options, not to the All / Any switch.

From the results:
- One handler on `Button` (`FilterLinkMenu`) serves every control whose command parameter is a `FilterLink`, so a new clickable value gets the menu by itself.
- Sign-out puts the switch back to All. It doesn't clear the search's other filters, and didn't before (ISSUE-20).
