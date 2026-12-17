# DOC-1: Sheet and SourceFile domain entities

**PLAN item:** Roadmap §1 "Sheets, bundles and source files", slice 1 of 5. **Status:** done (2026-12-16, see docs/HISTORY.md). Kept as the reference for the domain rules.

**Goal:** The flat-table domain model from INGESTION.md §3–4 in Scrinium.Core: every page is a `Sheet`; a root sheet plus its children is a bundle; sheets point into a stored `SourceFile`.

**Done when:**
- `src/Scrinium.Core/Models/Sheet.cs`: `sealed`, private setters, private parameterless constructor for EF. `Id`, `ParentSheetId` (`Identity?`, null = root), `SequenceNumber` (0 for roots, 1.. for children), `SourceFileId`, `SourceIndex` (0-based), `Name` (roots only), `AllowedAccessTokens` (not persisted; the root's ACL rows), `IsRoot`, `IsChild`, `RootId`.
- `Sheet.CreateRoot(id, name, sourceFileId, sourceIndex)` and `Sheet.CreateChild(id, root, sequenceNumber, sourceFileId, sourceIndex)`; `CreateChild` throws `ArgumentException` if `root` is not a root.
- `Promote(name)`: child -> root; clears `ParentSheetId`, sequence 0, sets `Name`. `InvalidOperationException` if already a root.
- `Demote(newRoot, sequenceNumber)`: root -> child of `newRoot`; clears `Name` and tokens. `InvalidOperationException` if already a child; `ArgumentException` if `newRoot` is itself or not a root.
- `MoveTo(sequenceNumber)`: re-positions a child; `InvalidOperationException` on a root.
- Guards: `ArgumentNullException` for nulls, `ArgumentException` for a blank or over-long (> 255) name, `ArgumentOutOfRangeException` for `sequenceNumber < 1` or `sourceIndex < 0`.
- `src/Scrinium.Core/Models/SourceFile.cs`: `CreateOriginal(...)` (nullable `PageCount` for formats without fixed pages) and `CreateConversion(id, original, ...)` (PDF, `ConvertedFromId = original.Id`, rejects a conversion of a conversion). `ContentHash` must be 64 lowercase hex chars.
- `RenditionKeys.For(sourceFileId, sourceIndex, kind)` builds `<guid N>-<index>-<thumbnail|preview>`.
- Tests: `SheetTests`, `SourceFileTests`, `RenditionKeysTests` in `tests/Scrinium.Core.Tests/`.

**Decisions already made (don't revisit):** roots have `SequenceNumber` 0 and children start at 1; `SourceIndex` is 0-based; hierarchy is one level deep; only root sheets carry ACL rows and a name; a demoted root must have no children (enforced by `SheetHierarchyService`, which needs the database).