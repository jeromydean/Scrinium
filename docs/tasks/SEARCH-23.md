# SEARCH-23: Tag filter modes (Any / All), excluded tags and "No tags"

**PLAN item:** Backlog §1 "Features": SEARCH-23. **Status:** on hold since 2026-12-26: rewrite after SEARCH-24, don't build as it stands. Written 2026-12-24. The user's answers are in **Decisions already made**. One session, no slices. Anything still unclear during the build is decided the way that best fits those decisions and noted under **Decided during build** at the end of this file.

**On hold (the user, 2026-12-26).** SEARCH-24 makes searches match whole bundles, which removes the reason for decision 3. When rewriting:
- **Keep:** the Any / All switch, excluding single tags, "No tags", and what each count means (decisions 1, 2, 4 to 8).
- **Change decision 3:** document types, file types and uploaders can be excluded too. Any / All stays for tags, unless the rewrite finds a use for it elsewhere.
- **Change the counting:** no anchor sheets and no `cardinality`, if SEARCH-24 is built.
- **If SEARCH-24 is not built,** this spec is valid as written, for tags only.

**Goal:** In the search filter panel, the picked tags match documents with **any** or **all** of them, single tags can be **excluded** ("Invoice, not Paid"), and **No tags** finds documents nobody has tagged. Every count beside an option still says how many documents picking it would show.

**What exists (read before writing code):**
- API: `SearchRequestParser.TryParse` reads the filters for both `GET /api/search` and `GET /api/search/facets`. `tag` is repeatable (ids only, at most 20). `documentType` also takes `none`.
- Core: `SheetSearchFilters.TagIds` ("any of which matches"), `SheetFacetRequest`, `SheetFacetResult`.
- Infrastructure:
  - `OpenSearchSearchService.BuildKeyedFilters` makes one clause per filter, each with a `SearchFilterKey`. `DocumentTypeFilter` already builds "these ids or missing".
  - `OpenSearchFacetsQuery.Facet` leaves out the clauses whose key is the facet's own. `CountsAnchors` decides between the anchor sheet's `doc_count` and the bundle `cardinality`.
- Client: `SearchFilters`, `ScriniumApiClient.AddFilterParameters`, `SearchFiltersViewModel`, `MetadataFilterOption`, `FacetOptions.Tags`, `SearchFilterChips`. `SearchViewModel` debounces `AppliesAtOnceChanged` and compares `FacetsKey` (the serialized `SearchFilters`), so new `SearchFilters` properties are picked up without a change there.
- Desktop: `Views/Search/FilterPanel.axaml` (`FilterTags`, `ToggleButton.tagToggle` in `Styles/Controls.axaml`), the `RadioButton.viewToggle` segmented look in `SearchView.axaml` and `PreferencesView.axaml`.

## Decisions already made (don't revisit)

By the user, 2026-12-24:

1. **Any / All is a switch over the picked tags; excluding is per tag.** This replaces the "Any / All / None" mode in the PLAN item: one mode for the whole filter can't express "Invoice but not Paid".
2. **Excluding is in the chip's context menu** (right-click, or the keyboard's menu key or Shift+F10), with Alt+click as a shortcut. The chip's tooltip mentions the right-click. A normal click still picks a tag.
3. **Tags only.** No modes for file metadata pairs (they have no control in the panel) and no exclusion for document types. Exclusion must not be copied to file type, uploader, dates or file metadata without a new design: those belong to each sheet's own file, so "not PDF" would still return a bundle holding a PDF and a Word file.
4. **"No tags" means no tags of any kind.** A document carrying only an Access tag is not listed. No index change.

Settled while writing the spec:

5. **"Routed to me" keeps "any"** and stays AND'd with everything else (POC-5b).
6. **What each count means:** the number of documents shown if you pick that option now.
   - **Any:** as in POC-6, the tag facet leaves the picked tags out, so other tags keep their counts.
   - **All:** the tag facet **keeps** the picked tags, so a tag's count is how many documents have it as well. Tags that never occur together with the picked ones drop off the list.
   - **Excluded tags** always narrow the tag facet, in both modes. An excluded chip shows no count.
   - **No tags** is counted without the picked and excluded tags, because picking it replaces them.
7. **"No tags" is exclusive in the panel.** Ticking it clears the picked and excluded tags; picking or excluding a tag unticks it. ("Untagged or Urgent" isn't a useful search, and in All mode the combination can never match.) The API is a little wider: with `tagMode=any`, `tag=none` is OR'd with other `tag` values, like `documentType=none`.
8. **Mode is not remembered.** It starts at Any, and "Clear all" and sign-out set it back to Any. Removing the tag chip above the results keeps it. No new preference.
9. **No new packages, no mapping change, no index rebuild, no EF migration.**

## API contract

Both `GET /api/search` and `GET /api/search/facets`:

| Parameter | Values | Rules |
|---|---|---|
| `tag` | tag id, or `none` (case ignored); repeatable, at most 20 | `none` matches documents without tags |
| `tagMode` | `any` (default) or `all` (case ignored); once | Applies to `tag` only |
| `excludeTag` | tag id; repeatable, at most 20 | Leaves out documents carrying any of them |

400 answers, as constants on `SearchRequestParser`:
- Bad mode: `tagMode must be any or all.`
- `tag=none` with other `tag` values and `tagMode=all`: `tag=none can't be combined with other tags when tagMode is all.`
- The same id in both lists: `The same tag can't be in both tag and excludeTag.`
- `excludeTag=none` or not an id: the existing `excludeTag values must be ids.`
- A `tag` that is neither: `tag values must be ids or 'none'.`

`tag=none` alone with `tagMode=all` is valid and means "no tags". An unknown id is not an error: excluded, it changes nothing; picked in All mode, it matches nothing.

The facets answer gains `untagged` (a number). `tags` keeps its shape and never holds an entry without an id.

**Security:** the access filter stays the outer `filter` of every request and is not touched. The new clauses only narrow it, so excluding a tag can never reveal a document. Tag names are already listed for every signed-in user (`GET /api/tags`).

## Build steps

### 1. Core and API
- New `Scrinium.Core.Models.TagMatchMode` (`Any`, `All`).
- `SheetSearchFilters`: `TagMode` (default `Any`), `IncludeUntagged`, `ExcludedTagIds`. Correct the summaries that say the values of one filter are always alternatives.
- `SheetFacetResult`: `long Untagged { get; init; }`, 0 in `Empty`. Keep it an `init` property, so existing constructor calls and assertions stay as they are.
- `SearchRequestParser`: the contract above. Move `none` handling into one helper shared by `documentType` and `tag`.
- `SearchFacetsResponse`: `long Untagged { get; init; }`, set in `ToFacetsResponse`.
- `SearchEndpoints.Description` and `FacetsDescription`: document the three parameters, the count rules of decision 6 and `untagged`.

### 2. OpenSearch
- `SearchFilterKey`: add `RequiredTags` (picked tags in All mode) and `ExcludedTags`. Both are bundle-level in `SearchFilterKeys.IsBundleLevel`, so the anchor-sheet fast path keeps working.
- `BuildKeyedFilters`, in place of today's tag clause:
  - **Any** (key `Tags`): `terms` on `tags`; with `IncludeUntagged`, the same "ids or missing" shape as document types. Turn `DocumentTypeFilter` into a helper that takes the field name and use it for both.
  - **All** (key `RequiredTags`): one `{"bool":{"filter":[{"term":…},…]}}` with a `term` per distinct tag. Not `terms_set`: it needs a script or a count field.
  - **All with only `IncludeUntagged`:** the missing clause, key `Tags`.
  - **Excluded** (key `ExcludedTags`): `{"bool":{"must_not":[{"terms":{"tags":[…]}}]}}`.
- `OpenSearchFacetsQuery`:
  - The tags facet still leaves out only `Tags`, which gives decision 6 for both modes with no special case.
  - New aggregation `untagged` (`UntaggedAggregation`): a `Facet` that leaves out `Tags`, `RequiredTags` and `ExcludedTags`, with "`tags` doesn't exist" as its extra clause. It is counted like "Routed to me": the plain `doc_count` on anchors, otherwise `BundleCount()`. `Facet` therefore takes the set of keys to leave out instead of one key.
  - `Parse` reads it into `Untagged`; missing reads as 0.
  - Update the class's remarks for the two modes and the new aggregation.

### 3. Client
- New `Scrinium.Client.Api.TagMatchMode`. `SearchFilters`: `TagMode`, `IncludeUntagged`, `ExcludedTagIds`.
- `ScriniumApiClient.AddFilterParameters` sends `tag=none`, one `excludeTag` per id, and `tagMode=all` only when the mode is All and at least one tag id is picked. It never sends `tagMode=any`.
- `SearchFacets`: `long? Untagged { get; init; }` (`null` when the answer lacks it).
- `MetadataFilterOption`: `IsExcluded`, `ToggleExcludedCommand`, `ExcludeMenuText` ("Exclude this tag" / "Stop excluding"). `IsSelected` and `IsExcluded` are never both true: setting one clears the other. While excluded, `HasCount` is false, `CountText` is empty and the accessible label is "Paid, excluded". `TipText` for a tag gets a second line, "Right-click to exclude" (or "Excluded. Click to clear").
- `SearchFiltersViewModel`:
  - `TagMode`, `IsTagModeAny`, `IsTagModeAll`, `SetTagModeCommand`. Changing the mode applies at once only when a tag is picked.
  - `UntaggedOption`: one `MetadataFilterOption` with a null id and the name "No tags" (new constant `UntaggedName`; `NoTagsText` is already the empty-list message). It is not in `TagOptions` or `SelectedTags`. Its count comes from `SearchFacets.Untagged`.
  - `ExcludedTags`: the excluded options, in the panel's order.
  - Decision 7's rules. One user action raises `AppliesAtOnceChanged` once: guard the follow-up changes the way `_rebuildingOptions` does.
  - `ActiveCount`: picked tags or "No tags" count as one filter, excluded tags as another.
  - `CarrySelection` keeps exclusions when the lists reload, as it keeps selections.
  - `AddTagFilter` (a tag chip clicked on a result, the preview or the inspector) picks the tag, which clears its exclusion and "No tags".
  - `Remove(Tag)` clears picked tags and "No tags"; new `SearchFilterKind.ExcludedTag` clears exclusions; `Clear()` also resets the mode.
- `FacetOptions`: an excluded tag is listed like a selected one, also when it is archived or outside the top 10. Excluded tags come after the counted ones and don't use up the top-10 limit.
- `SearchFilterChips`:

  | State | Chip | Kind |
  |---|---|---|
  | One tag, or several with Any | `Tag: Finance, Legal` (unchanged) | `Tag` |
  | Several tags with All | `All tags: Finance, Legal` | `Tag` |
  | "No tags" | `No tags` | `Tag` |
  | Excluded tags | `Not tagged: Paid, Draft` | `ExcludedTag` |

### 4. Desktop
- `FilterPanel.axaml`, tag section:
  - The heading "ANY OF THESE TAGS" becomes "TAGS" with a two-part switch on its right: `TagModeAny` ("Any") and `TagModeAll` ("All"). They are `RadioButton.viewToggle` in their own `GroupName`, bound one-way with a command, like `ListViewButton`. Tooltips: "Documents with any of the picked tags" and "Documents with every picked tag". The switch shows whenever tags exist, so the panel doesn't jump.
  - Below the chips and "Show all": a `CheckBox.counted` named `FilterUntagged`, "No tags" with its count, laid out like the document type rows. It is hidden while no tags exist. (`FilterNoTags` is already the empty-list text.)
- The `RadioButton.viewToggle` styles exist twice today, in identical copies (`SearchView.axaml`, `PreferencesView.axaml`). Move them to `Styles/Controls.axaml` and remove both copies, so the panel isn't a third.
- New control `Views/Search/TagFilterToggle.cs`, a `ToggleButton` with `StyleKeyOverride => typeof(ToggleButton)`, so `ToggleButton.tagToggle` styles and the tests' `OfType<ToggleButton>()` still match:
  - A two-way `IsExcluded` styled property and an `excluded` class or pseudo-class.
  - It overrides `Toggle()`: on an excluded chip, a click or Space clears the exclusion and picks nothing. With Alt held during the mouse click, it toggles the exclusion instead of the selection.
  - A plain `ToggleButton` can't do this: it flips its own `IsChecked` before the view model can answer.
- The chip gets a `ContextMenu` with one entry, `ExcludeTagMenuItem`, bound to `ExcludeMenuText` and `ToggleExcludedCommand`. Avalonia opens it on right-click, the menu key and Shift+F10.
- An excluded chip shows a `Minus` icon where a picked one shows `Check`, its name struck through, and a ring in `ScErrorBrush`. The icon and strike-through carry the meaning, so it doesn't depend on colour. Check light and dark.
- Some Linux window managers use Alt+click to move windows. That is why it is only a shortcut and the tooltip names the right-click.

### 5. UI live check
New `Checks/TagModesCheck.cs`, name `tag-modes`, registered in `Program.Checks`. Copy the frame of `FacetsCheck.cs`: a witness admin window, fresh lists, archiving in `finally`.
- Create a document type and tags A and B. Upload three documents of that type: one with A and B, one with A, one with no tags. Tick the type first, so only the run's documents count on a shared stack.
- With real clicks, check results and counts:

  | Step | Results | Counts |
  |---|---|---|
  | Pick A and B, Any | 2 | A 2, B 1, No tags 1 |
  | Switch to All | 1 | A 1, B 1 |
  | Unpick B, still All | 2 | A 2, B 1 |
  | Exclude B through the chip's menu | 1 (A only) | A 1, B none |
  | Tick "No tags" | 1 (untagged) | No tags 1; A not picked, B not excluded |

- Screenshots, light and dark: All mode, an excluded chip, "No tags".

## Done when

Each line is covered by the named tests.

- **Parser** (`SearchRequestParserTests`): `tagMode` any, all, mixed case and default; `tag=none` alone, with ids in Any mode, and alone in All mode; `excludeTag` ids; each 400 of the contract; more than 20 `excludeTag` values.
  - The existing case `[InlineData("tag", "none")]` in `TryParse_FilterIdNotAGuid_ReturnsAnError` is now valid input. Replace it with `[InlineData("excludeTag", "none")]`. This is the only existing assertion this task may change, apart from tests that name the old heading text.
- **Endpoints** (`SearchEndpointTests`, `SearchFacetsEndpointTests`): the new filters reach `ISearchService` from both endpoints; `untagged` is in the facets answer, and is 0 in the empty "Routed to me" answer.
- **Query building** (`OpenSearchSearchServiceTests`, `OpenSearchFacetsQueryTests`): the clause for each mode, for untagged and for exclusions; the tags facet keeps the picked tags in All, leaves them out in Any and keeps exclusions in both; `untagged` leaves out all three tag clauses; a blank query with only tag filters still counts anchors, and words still count bundles; `Parse` reads `untagged` in both shapes.
- **Real OpenSearch** (`OpenSearchSearchTests`, `OpenSearchFacetsTests`, own token per test):
  - All finds only bundles with every tag; an excluded tag removes a bundle even when another picked tag matches; No tags finds only untagged bundles.
  - The counts of decision 6 are right for multi-page bundles, both with a blank query and with words, where the two counting paths must agree.
  - A bundle the caller can't read never appears or counts under an exclusion or "No tags".
- **Client** (`SearchFiltersMetadataTests`, `FacetOptionsTests`, `SearchFilterChipsTests`, `ScriniumApiClientTests`, `SearchViewModelFacetsTests`): every rule in step 3, including one `AppliesAtOnceChanged` per action, a mode change without picked tags not searching, exclusions kept when the lists reload, and `Clear` resetting the mode.
- **Desktop** (`MainWindowTests.Facets.cs`, real clicks): the switch; excluding through the context menu; Alt+click; clicking an excluded chip clears it without picking it; "No tags" clears the chips; opening the menu from the keyboard. Screenshots in light and dark.
- **UI live check:** `.\docker\ui-live-check.ps1 -Only tag-modes` and `-Only facets` pass, and the screenshots were looked at. Then one full run.
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1` (search queries change).
- **Docs:**
  - `docs/ARCHITECTURE.md`: the "Facets" bullet (All keeps its own picks, exclusions narrow, `untagged`), and a decision row "Any/All switch plus per-tag exclusion instead of an Any/All/None mode" with the reasons in decisions 1 and 3.
  - `PLAN.md` and `docs/HISTORY.md`: move SEARCH-23 out, worded as built, and update Current focus. In the history entry, say that modes for file metadata pairs were dropped by the user on 2026-12-24.

**Performance:** no benchmark run is required. The new filters are plain `term`, `terms` and `exists` clauses on a keyword field. The one added cost is the `untagged` count, which has the same shape as "No type": a plain `doc_count` on a blank search, and one more `cardinality` when there are search words. POC-6 measured the whole blank-search facets request at 76 ms p95 for 1M sheets, against its 150 ms gate. The added count itself is not measured.

**Files:**
- Core: `Models/TagMatchMode.cs` (new), `SheetSearchFilters.cs`, `SheetFacetResult.cs`.
- API: `Endpoints/SearchRequestParser.cs`, `SearchEndpoints.cs`, `SearchFacetsResponse.cs`.
- Infrastructure: `Search/OpenSearch/SearchFilterKey.cs`, `SearchFilterKeys.cs`, `OpenSearchSearchService.cs`, `OpenSearchFacetsQuery.cs`.
- Client: `Api/TagMatchMode.cs` (new), `Api/SearchFilters.cs`, `Api/SearchFacets.cs`, `ScriniumApiClient.cs`; `ViewModels/`: `MetadataFilterOption.cs`, `SearchFiltersViewModel.cs`, `FacetOptions.cs`, `SearchFilterChips.cs`, `SearchFilterKind.cs`.
- Desktop: `Views/Search/TagFilterToggle.cs` (new), `FilterPanel.axaml`, `SearchView.axaml`, `Views/Preferences/PreferencesView.axaml`, `Styles/Controls.axaml`.
- LiveCheck: `Checks/TagModesCheck.cs` (new), `Program.cs`.
- Tests: those named above. Docs: as listed.

More than the usual 5 files: one feature from the API to the panel, in one session as the user asked. ADMIN-4 also edits `SearchEndpoints.cs` and `OpenSearchSearchService.cs`, so don't build the two at the same time in one working tree.

**Out of scope:**
- Modes or exclusion for any other filter (decision 3). FIELD-1 decides for its own fields and can reuse `TagMatchMode`'s pattern.
- Ignoring Access tags in "No tags"; a filing queue (INBOX-1) can revisit it with its own index field.
- Saved searches (SEARCH-18), which will store these filters like any other.
- Excluding from tag chips on result rows, the preview or the inspector: a click there still picks the tag.
- Stopping the user at 20 tags in the panel: the API's 400 message is shown, as today.
- Index mapping, indexing and the benchmark project.

## Decided during build

_Filled in by the implementing session._
