# DOC-1: Document domain entity

**PLAN item:** Roadmap §1 "Single document table", slice 1 of 5. **Status:** ready.

**Goal:** Add the single-table `Document` domain entity from INGESTION.md §4 to Scrinium.Core, with promotion/demotion rules. Domain only: nothing uses it yet.

**Done when:**
- `src/Scrinium.Core/Models/Document.cs`: a `sealed` class with private setters for `Id`, `BundleId` (`Identity?`, null means bundle), `OriginalBundleId`, `Name`, `SequenceNumber` (0 for bundles), `SizeBytes`, `BlobKey`, `PreviewBlobKey`, `ThumbnailBlobKey`, `AllowedAccessTokens`; plus `IsBundle => BundleId is null` and `IsSheet`. Use a `private` parameterless constructor for EF (not `protected`: the class is sealed, and a protected member in a sealed class is a build error here).
- `Document.CreateBundle(Identity id, string name)` and `Document.CreateSheet(Identity id, Document bundle, int sequenceNumber, long sizeBytes)`. `CreateSheet` sets `OriginalBundleId = bundle.Id` and throws `ArgumentException` if `bundle` is not a bundle.
- `Promote(string name)`: sheet -> bundle. Clears `BundleId`, sets `Name`, sets `SequenceNumber` to 0, keeps `OriginalBundleId`. Throws `InvalidOperationException` if already a bundle.
- `Demote(Document newParent, int sequenceNumber)`: bundle -> sheet under `newParent`. Throws `InvalidOperationException` if already a sheet; `ArgumentException` if `newParent` is this document or is not a bundle.
- Guards: `ArgumentNullException` for null arguments, `ArgumentException` for a blank name, `ArgumentOutOfRangeException` for `sequenceNumber < 1`.
- `tests/Scrinium.Core.Tests/DocumentTests.cs` covers every method: normal case, edge case, each error. One test asserts `OriginalBundleId` never changes through promote and demote.
- Definition of done in AGENTS.md passes.

**Files:** new `src/Scrinium.Core/Models/Document.cs` and `tests/Scrinium.Core.Tests/DocumentTests.cs` only. Copy the test style of `tests/Scrinium.Core.Tests/UploadValidatorTests.cs`; follow `src/Scrinium.Core/Models/Sheet.cs` for property style.

**Out of scope:** don't change or delete `Bundle.cs` or `Sheet.cs`; no changes to the DbContext, repositories, ingestion, Solr or endpoints; no new packages. Demotion's "bundle has no child sheets" rule needs the database and belongs to DOC-2/DOC-3. Don't enforce it here.

**Decisions already made (don't revisit):** bundles have `SequenceNumber` 0; the field is `SequenceNumber` (INGESTION.md calls it `SheetOrder`); hierarchy is one level deep.

**When finished:** leave the PLAN item unchecked (slices remain); set Current focus "Next" to DOC-2.
