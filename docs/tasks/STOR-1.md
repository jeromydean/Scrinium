# STOR-1: Blob storage through the S3 API

**PLAN item:** Backlog §2, STOR-1 (decision D10). **Status:** done 2026-12-24. Written 2026-12-23. The user's answers are in **Decisions already made**. One session, no slices.

**Goal:** The API, the processing worker and the document generator store and read every blob through the S3 API with `AWSSDK.S3`, so a customer can point Scrinium at any S3-compatible store. SeaweedFS stays the dev and default store, through its S3 gateway, with access keys. Blob keys are grouped per source file under a sharded prefix. The SeaweedFS filer client is gone.

**What exists (read before writing code):**
- `IStorageService` (`src/Scrinium.Core/Interfaces/`): `UploadBlobAsync` (new random key, returns it), `PutBlobAsync`, `OpenBlobAsync` (streams; `null` when missing; documented to throw `HttpRequestException` on other errors), `DeleteBlobAsync`, `BlobExistsAsync`. `StoredBlob(Content, ContentType, Length)` in `Core/Models/`.
- `SeaweedFSStorageService` and `ResponseOwningStream` (`src/Scrinium.Infrastructure/Storage/SeaweedFS/`): a typed `HttpClient` against the filer at `/filer/files/<key>`. `UploadBlobAsync` makes the key with `Guid.NewGuid()` and is never retried (ARCH-3 decision 7: SeaweedFS's assign-then-write). Puts leave the caller's stream open. Unit tests: `tests/Scrinium.Infrastructure.Tests/SeaweedFSStorageServiceTests.cs`. Container tests: `tests/Scrinium.Containers.Tests/SeaweedFsStorageTests.cs` with `SeaweedFsFixture.cs` (image `ContainerImages.SeaweedFs`, `chrislusf/seaweedfs:4.58`).
- Registrations: `src/Scrinium.API/Program.cs` (~79) and `src/Scrinium.Processing/Program.cs` (~67) use `AddHttpClient<IStorageService, SeaweedFSStorageService>` with `Storage:SeaweedFS:BaseUrl` and `AddScriniumResilience(..., HttpResilience.StorageSection)`. `src/Scrinium.DocumentGenerator/Program.cs` (~94) hard-codes `http://localhost:8888/`. The Worker uses no blob storage.
- `HttpResilience` (`src/Scrinium.Infrastructure/Http/`) has `StorageSection`, `StorageTotalTimeout` (120 s) and `StorageAttemptTimeout` (60 s), used only by the storage client. They are covered in `HttpResilienceTests`.
- Blob keys today:
  - originals: `UploadBlobAsync`'s GUID, in `DocumentIngestionService.AcceptSeekableAsync` (~164);
  - conversions: `UploadBlobAsync` in `ConvertStage.RunAsync` (~85), before the conversion's id is made;
  - renditions: `RenditionKeys.For` → `<sourceFileId:N>-<index>-<page|preview|thumbnail>`;
  - OCR words: `OcrWordsKeys.For` → `<sourceFileId:N>-<index>-ocrwords`.

  `SourceFile.BlobKey` stores the key of originals and conversions. Renditions and OCR words are derived and never stored.
- Every stream passed to a put is seekable: `AcceptSeekableAsync`'s content, `ConvertedDocument.Content` (checked in its constructor), `MemoryStream`s in `OcrLayeredPages`, and the splitter's rendition files (`OutOfProcessDocumentSplitter.OpenerFor`, file streams).
- `BlobStorageCheck` (`Infrastructure/Health/Checks/`) calls `BlobExistsAsync("health-check/probe")`. It is the only production caller of `BlobExistsAsync`.
- Errors: no production code catches storage exceptions by type. Everything above the service treats any exception as a failed stage or request. `ExtractStage.IsRetryable` lists `HttpRequestException`, but only around extractor calls.
- Fakes: `InMemoryStorage` in `tests/Scrinium.Ingestion.Tests/` and `tests/Scrinium.Containers.Tests/` (keys `blob-1`, …, and an `Uploads` count), and `Mock<IStorageService>` in `tests/Scrinium.API.Tests/ScriniumApiFactory.cs`.
- Dev stack: `docker-compose.yml` service `seaweedfs` (`server -dir=/data -filer -master.volumeSizeLimitMB=1024`, ports 9333 and 8888). `docker/up.ps1` sets user-secrets for the API, Worker and processing worker from `.env`. `docker/e2e-smoke.ps1` (~204) deletes a thumbnail through the filer to test RENDER-1.
- Copy: the DI extension and `Read` of `Search/OpenSearch/OpenSearchServiceCollectionExtensions.cs`, mocked dependencies as in `OutboxDispatcherTests.cs`, and the container fixture shape of `SeaweedFsFixture.cs`.

**Decisions already made (don't revisit):**
1. **`AWSSDK.S3` is the client** (D10, approved 2026-12-20; Apache-2.0, compatible with MIT). Use the newest stable `4.0.*` on nuget.org when you implement, pinned to that exact version in `Scrinium.Infrastructure.csproj`. `AWSSDK.Core` comes with it. No other package: no `AWSSDK.Extensions.NETCore.Setup` (the client is built in our own extension), and no Polly on S3. Add the notices to `third-party/` (change 11).
2. **Keys are grouped per source file** (user, 2026-12-23). SeaweedFS's S3 gateway stores each key as a filer path, so flat keys would put every blob in one directory, which is the problem D10 meant to remove (F6). A per-file prefix also lets STOR-4 and RET-1 delete a whole source file by listing it. The layout:
   - `files/{shard}/{id}/source`: the source file's own bytes (original or conversion; a conversion has its own id);
   - `files/{shard}/{id}/{index}/page`, `…/preview`, `…/thumbnail` and `…/ocrwords`: one page's renditions and OCR words.

   `{id}` is the source file's id in `N` format (32 lowercase hex digits). `{shard}` is the id's last two hex digits. Those are random bits of the UUIDv7, so the 256 shard directories fill evenly. The UUIDv7's first digits are a timestamp, which would put all new writes in the same place. `{index}` is the 0-based source index in invariant digits.
3. **The source file's id makes its key.** No separate key id. The id comes from `IIdGenerator` (UUIDv7, ISSUE-5), so the `Guid.NewGuid()` key goes away. `SourceFile.BlobKey` stays as a column: callers pass `SourceFileKeys.For(id)` to the existing factories, unchanged. The service no longer invents keys, so **`UploadBlobAsync` is removed** and every write is `PutBlobAsync` with a known key.
4. **Writes of originals are now retried.** A PUT to a key the caller chose is idempotent, so ARCH-3 decision 7 (no retry, because SeaweedFS assigns then writes) no longer applies. The SDK retries every request, uploads included, by rewinding the seekable stream.
5. **Puts need a seekable stream** and store all of it from position 0. S3 needs the length up front, and the SDK can only retry a stream it can rewind. `PutBlobAsync` throws `ArgumentException` for a stream that can't seek, before any request. Every caller passes one today. The caller's stream is left open (`AutoCloseStream = false`).
6. **The SDK's own retries and timeouts, not Polly** (PLAN STOR-1, ARCH-3c):
   - `RetryMode = Standard` (exponential backoff with jitter, plus a retry quota that stops retrying during an outage and so stands in for the circuit breaker);
   - `MaxErrorRetry` from `MaxRetries` (default 3, the same 3 retries as ARCH-3c);
   - `Timeout` from `AttemptTimeout` (default 60 s, ARCH-3c's per-attempt blob timeout). The timeout covers sending a request and receiving its response headers, so a long body read by `OpenBlobAsync`'s reader isn't cut off.

   There is no whole-call timeout: 4 attempts of up to 60 s plus backoff stay inside the processing lease (10 minutes). `HttpResilience.StorageSection`, `StorageTotalTimeout` and `StorageAttemptTimeout` are removed.
7. **Compatibility settings:**
   - `ForcePathStyle` (default `true`);
   - `ServiceURL` when one is configured, otherwise `RegionEndpoint` from `Region`;
   - `AuthenticationRegion = Region` (default `us-east-1`);
   - `RequestChecksumCalculation = WHEN_REQUIRED` and `ResponseChecksumValidation = WHEN_REQUIRED` (the SDK's default flexible checksums are rejected by several S3-compatible stores);
   - `UseChunkEncoding = false` on every `PutObjectRequest`: a plain signed single payload. Streaming chunked signing (`aws-chunked`) is the other common incompatibility. The cost is one extra read of a seekable stream of at most 50 MB to hash it.

   No option turns checksums or chunking back on (see Out of scope).
8. **Credentials:** when `AccessKey` and `SecretKey` are both set, `BasicAWSCredentials`. When both are empty, the SDK's default credential chain (environment variables, profile, container or instance role), so AWS deployments can use IAM roles without keys. Setting only one of the two is a configuration error. Keys never go in `appsettings*.json`: they come from user-secrets or environment variables (`Storage__S3__AccessKey`, `Storage__S3__SecretKey`).
9. **Dev SeaweedFS requires access keys** (user, 2026-12-23), so request signing is tested on every dev run, not first in a customer's store. `docker/seaweedfs/s3.json` defines identity `scrinium` with obvious dev-only keys (`scrinium-dev-only` / `scrinium-dev-only-secret`), limited to `Read:scrinium`, `Write:scrinium` and `List:scrinium`. `up.ps1` reads the keys from that file (the one place they are written) and stores them as user-secrets of the API and processing worker.
10. **The apps never create buckets** (user, 2026-12-23). Their credentials need only object read, write and delete, plus list on the bucket. With AWS IAM that is `s3:GetObject`, `s3:PutObject` and `s3:DeleteObject` on `arn:…:bucket/*`, and `s3:ListBucket` on the bucket. `ListBucket` is required: without it S3 answers 403, not 404, for a missing key, so a missing rendition would look like an error rather than trigger a re-render. Real stores keep their own encryption, versioning and lifecycle setup. `up.ps1` creates the dev bucket with `weed shell`, and the container fixture creates its own.
11. **Missing key vs. missing bucket.**
    - `OpenBlobAsync` uses `GetObject` and returns `null` only for the error code `NoSuchKey`. `NoSuchBucket`, `AccessDenied` and everything else throw.
    - `BlobExistsAsync` is removed: a HEAD request has no body, so it can't tell a missing key from a missing bucket, and its only production caller was the health check.
    - `BlobStorageCheck` calls `OpenBlobAsync(ProbeKey)`, disposing anything returned. So a missing bucket or bad keys now make the check unhealthy, where a HEAD on a missing bucket looked healthy.
12. **Errors keep `IStorageService`'s contract, so no SDK type leaks past Infrastructure:**
    - an `AmazonServiceException` (the store answered with an error) becomes `HttpRequestException(message, inner, statusCode)`;
    - any other `AmazonClientException` (network failure, or a timeout after the retries) becomes `HttpRequestException(message, inner)`;
    - the message names the operation, key, bucket, error code and status, e.g. `S3 GetObject of 'files/…/source' in bucket 'scrinium' failed: NoSuchBucket (404).`;
    - cancellation through the caller's token stays an `OperationCanceledException`.
13. **Deletes of missing keys succeed** (S3's `DeleteObject` is idempotent). The rollback deletes in `DocumentIngestionService` and `ConvertStage` rely on that.
14. **One implementation.** The SeaweedFS filer service and its tests are deleted. SeaweedFS is reached only through S3. The filer port 8888 stays published in dev, for browsing (`/buckets/scrinium/`) and for `e2e-smoke.ps1`.
15. **Breaking changes are fine** (development phase). Old flat-key blobs aren't kept or moved. **Reset the dev stack** (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`), and say so in Current focus.

**Changes:**

1. **Keys** (`src/Scrinium.Core/Ingestion/`).
   - New `BlobKeyPrefix` (public static): `string For(Identity sourceFileId)` returns `files/{shard}/{id}/` as in decision 2. It throws `ArgumentNullException`.
   - New `SourceFileKeys` (public static): `string For(Identity sourceFileId)` returns `BlobKeyPrefix.For(id) + "source"`.
   - `RenditionKeys.For` returns `BlobKeyPrefix.For(id) + index + "/" + kind name`. `TryParseKind` and `KindNames` are unchanged.
   - `OcrWordsKeys.For` returns `BlobKeyPrefix.For(id) + index + "/ocrwords"`.
   - Update the XML examples (`files/7c/0193…7c/0/thumbnail`).

2. **`IStorageService`** becomes three members, each documented:
   ```csharp
   Task PutBlobAsync(string blobKey, Stream stream, string contentType, CancellationToken ct = default);
   Task<StoredBlob?> OpenBlobAsync(string blobKey, CancellationToken ct = default);
   Task DeleteBlobAsync(string blobKey, CancellationToken ct = default);
   ```
   - Put: replaces any blob under the key; stores the whole stream from position 0; leaves it open; throws `ArgumentNullException` (stream) and `ArgumentException` (blank key, blank content type, a stream that can't seek).
   - Open: `null` only when no blob has the key; the reader disposes `Content`.
   - Delete: a missing key is not an error.
   - All three: `HttpRequestException` when the store fails, as in decision 12.

   `UploadBlobAsync` and `BlobExistsAsync` are removed.

3. **Callers.**
   - `DocumentIngestionService.AcceptSeekableAsync`: `Identity id = _idGenerator.NewId()`, then `PutBlobAsync(SourceFileKeys.For(id), content, contentType, ct)`, then `SourceFile.CreateOriginal(id, SourceFileKeys.For(id), …)`. Only for a new file: a duplicate content hash still stores nothing.
   - `ConvertStage.RunAsync`: make the conversion's id first, put under `SourceFileKeys.For(conversionId)`, and pass the same id and key to `SourceFile.CreateConversion`. The rollback delete is unchanged.
   - `BlobStorageCheck`: decision 11.
   - Nothing else changes: renditions and OCR words already go through `RenditionKeys` and `OcrWordsKeys`.

4. **`S3StorageOptions`** (new, `Infrastructure/Storage/S3/`, `sealed record`, `SectionName = "Storage:S3"`):

   | Property | Type | Default |
   |---|---|---|
   | `ServiceUrl` | `string?` | `null` (AWS by region) |
   | `Region` | `string` | `"us-east-1"` |
   | `Bucket` | `string` | `"scrinium"` |
   | `ForcePathStyle` | `bool` | `true` |
   | `AccessKey`, `SecretKey` | `string?` | `null` |
   | `AttemptTimeout` | `TimeSpan` | 60 s |
   | `MaxRetries` | `int` | 3 |

5. **`S3StorageServiceCollectionExtensions`** (new, same folder; copy the OpenSearch extension's shape).
   - `S3StorageOptions Read(IConfiguration configuration)`: reads the section with `section["…"]`, using invariant `TimeSpan`/`int`/`bool` parsing. It throws `InvalidOperationException` naming the setting when:
     - `Bucket` or `Region` is blank;
     - `ServiceUrl` is set but isn't an absolute `http`/`https` URI;
     - only one of the two keys is set;
     - `AttemptTimeout` isn't positive;
     - `MaxRetries` is outside 0–10;
     - a value doesn't parse.
   - `AmazonS3Config CreateConfig(S3StorageOptions options)` (public static, pure): decisions 6 and 7.
   - `IServiceCollection AddS3Storage(this IServiceCollection services, IConfiguration configuration)` and an overload taking `S3StorageOptions` (for the generator).
     - The configuration overload reads and checks the section at registration, so a bad setting stops startup with a clear message.
     - Both register `IAmazonS3` as a singleton (`new AmazonS3Client(credentials, config)`, or `new AmazonS3Client(config)` for the default chain) and `IStorageService` as a singleton `S3StorageService` built with that client and `options.Bucket`.

6. **`S3StorageService`** (new, `sealed`, same folder).
   - Constructor: `(IAmazonS3 s3, string bucketName)`, with `ThrowIfNull` and `ThrowIfNullOrWhiteSpace`.
   - Put: `PutObjectRequest { BucketName, Key, InputStream, ContentType, AutoCloseStream = false, AutoResetStreamPosition = true, UseChunkEncoding = false }`. If 4.0 renamed one of these properties, use its equivalent and note it in the class remark.
   - Open: `GetObjectAsync(bucket, key, ct)`. Returns `StoredBlob(new ResponseOwningStream(response.ResponseStream, response), response.Headers.ContentType, response.ContentLength)`, and disposes the response if anything throws before ownership passes. `NoSuchKey` → `null` (check `AmazonS3Exception.ErrorCode`, which also covers 4.0's `NoSuchKeyException`).
   - Delete: `DeleteObjectAsync`.
   - Each call validates its arguments first, then maps errors as in decision 12. A key that is blank, or longer than 1024 UTF-8 bytes (S3's limit), throws `ArgumentException`.

7. **`ResponseOwningStream`** moves to `Storage/S3/`. It takes `(Stream inner, IDisposable owner)` in place of an `HttpResponseMessage` and disposes both. Its behaviour is otherwise unchanged.

8. **Removed:** the folder `Infrastructure/Storage/SeaweedFS/` (`SeaweedFSStorageService.cs`, and `ResponseOwningStream.cs` after the move) and `tests/Scrinium.Infrastructure.Tests/SeaweedFSStorageServiceTests.cs`. Approving this spec approves these deletions and the move.

9. **Registration and configuration.**
   - `Scrinium.API/Program.cs` and `Scrinium.Processing/Program.cs`: replace the storage `AddHttpClient` with `builder.Services.AddS3Storage(builder.Configuration)` (comment "3. Storage - S3 (D10)").
   - Both `appsettings.json`: replace `Storage:SeaweedFS` with `"Storage": { "S3": { "ServiceUrl": "http://localhost:8333/", "Bucket": "scrinium" } }`. No keys.
   - `HttpResilience`: remove the storage section and timeouts and their mentions in remarks, along with the `HttpResilienceTests` cases for them. Removing tests of code that no longer exists is not weakening a test; every remaining case stays.
   - `Scrinium.DocumentGenerator` (no-command mode): `AddS3Storage(new S3StorageOptions { ServiceUrl = "http://localhost:8333/", AccessKey = …, SecretKey = … })`, with the keys from the environment variables `Storage__S3__AccessKey` and `Storage__S3__SecretKey`. When either is missing, print "Set the Storage__S3__AccessKey and Storage__S3__SecretKey environment variables." and return 1, as is done for the connection string. Update `Usage`.

10. **Dev stack.**
    - New `docker/seaweedfs/s3.json` (dev-only, comment-free JSON):
      ```json
      {
        "identities": [
          {
            "name": "scrinium",
            "credentials": [ { "accessKey": "scrinium-dev-only", "secretKey": "scrinium-dev-only-secret" } ],
            "actions": [ "Read:scrinium", "Write:scrinium", "List:scrinium" ]
          }
        ]
      }
      ```
    - `docker-compose.yml` `seaweedfs`:
      - command `server -dir=/data -filer -s3 -s3.port=8333 -s3.config=/etc/seaweedfs/s3.json -master.volumeSizeLimitMB=1024`;
      - mount the file read-only, the way the Keycloak import folder is mounted;
      - publish `8333:8333`;
      - comment that the apps use S3 on 8333, while 8888 (filer) is for browsing and `e2e-smoke.ps1` only;
      - keep the healthcheck.
    - `docker/up.ps1`, after `--wait`:
      - create the bucket idempotently through the compose service: run `s3.bucket.list` in `weed shell` and `s3.bucket.create -name scrinium` only when it's missing. Fail with a clear message if creation fails;
      - unless `-SkipUserSecrets`, read `docker/seaweedfs/s3.json` with `ConvertFrom-Json` and set `Storage:S3:AccessKey` and `Storage:S3:SecretKey` for `src\Scrinium.API` and `src\Scrinium.Processing` (not the Worker);
      - print `SeaweedFS S3 http://localhost:8333/ bucket scrinium` beside the filer line.
    - `docker/e2e-smoke.ps1` (~204): build the new thumbnail key in SQL (`'files/' || right(n, 2) || '/' || n || '/' || "SourceIndex" || '/thumbnail'`, with `n` the id without hyphens), and delete it through the filer at `$FilerUrl/buckets/scrinium/<key>` (no escaping: the key holds only hex digits, digits and `/`). Update the comment.
    - `docker/README.md`:
      - the services table gets an S3 row and the filer's note becomes "browse only";
      - "App settings already match" names `Storage:S3:ServiceUrl` and `Bucket`, and says the keys come from user-secrets;
      - the retry paragraph (~173) says blob storage uses the AWS SDK's retries (`Storage:S3:MaxRetries`, `AttemptTimeout`);
      - the container-test lines say "blob round trips through SeaweedFS's S3 gateway";
      - add a short "Using another S3 store" note: `ServiceUrl`, `Region`, `ForcePathStyle`, the keys or the default chain, the minimal permissions of decision 10, and that the bucket must exist.

11. **Third-party notices.**
    - `third-party/licenses/aws-sdk-net.txt`: the Apache-2.0 text and the SDK's NOTICE, copied from the package in the NuGet cache (the `.nuspec` license, and `NOTICE`/`LICENSE` if the package ships them).
    - `third-party/README.md`: add rows for `AWSSDK.S3` and `AWSSDK.Core` (exact versions) to the tables of `Scrinium.API` and `Scrinium.Processing`.

12. **Tests.**
    - The fakes:
      - both `InMemoryStorage` lose `UploadBlobAsync`, `Uploads` and `BlobExistsAsync`;
      - tests that asserted an upload count or a `blob-N` key now assert the equivalent `Puts` entry with `SourceFileKeys.For(<the source file's id>)`. Each assertion keeps its strength: it says which blob was written, not less;
      - `ScriniumApiFactory`'s mock setups and its SeaweedFS comment (~188) are updated.
    - `SeaweedFsFixture` keeps its name and file (it is still SeaweedFS). It now:
      - starts the same image with `-s3 -s3.port=8333 -s3.config=…`, writing an inline config through `WithResourceMapping`. The config has two identities: `admin` (action `Admin`, used only to set up) and `app` (`Read:scrinium-tests`, `Write:scrinium-tests` and `List:scrinium-tests`, the actions of decision 9);
      - creates the bucket `scrinium-tests` with the admin client (`PutBucketAsync`);
      - polls until a `PutObject` with the app keys succeeds (the volume server joins late, as today);
      - exposes `Task<S3StorageService> StorageAsync(CancellationToken)` (app keys, built through `AddS3Storage`'s `CreateConfig`) and `Task<IAmazonS3> ClientAsync(string accessKey, string secretKey, CancellationToken)` for the negative cases.
    - `SeaweedFsStorageTests` keeps its file and runs the same cases on `S3StorageService` (round trip with content type and length, 5 MB round trip, OCR words, a key that never existed gives `null`, delete then gone), plus the cases under **Done when**.

13. **Docs.**
    - `docs/ARCHITECTURE.md`:
      - the overview and the Storage line: blobs through the S3 API, SeaweedFS by default;
      - glossary **Blob key**: the layout of decision 2;
      - request-flow item 6: "SeaweedFS: blob storage, accessed through its S3 gateway (D10)";
      - the "SeaweedFS for blobs" row: drop "no S3 SDK" and "Changing (D10, STOR-1)", and say it is reached through S3;
      - the resilience row: blob storage now uses the AWS SDK's standard retries, not `Http:Resilience:Storage`, and originals are retried (decision 4);
      - move the D10 row from the planned table into "Decisions (and why)", built by STOR-1. Add that Azure Blob Storage doesn't speak S3, so it needs an S3 gateway or a second `IStorageService` (input for ARCH-4).
    - `README.md`: the storage rows and lines (S3 API, SeaweedFS default; no longer "planned").
    - `PLAN.md`: move STOR-1 to `docs/HISTORY.md` and update **Current focus** (the stack reset, and the keys in user-secrets).

**Done when:**
- **Core** (`tests/Scrinium.Core.Tests/`):
  - `BlobKeyPrefix.For` gives `files/{last two hex}/{N}/` for a fixed id, and its shard always equals the last two characters;
  - `SourceFileKeys`, `RenditionKeys` and `OcrWordsKeys` give the exact strings of decision 2 for a fixed id, index 0 and index 12;
  - the existing argument checks (null id, negative index, unknown kind) still throw;
  - the existing `RenditionKeys`/`OcrWordsKeys` tests get the new expected strings.
- **Infrastructure** (`S3StorageServiceTests`, Moq `IAmazonS3`):
  - Put sends the bucket, key, content type, `AutoCloseStream = false`, `UseChunkEncoding = false`, and the caller's stream, which is still open afterwards;
  - Put with a stream that can't seek throws `ArgumentException` and calls nothing;
  - a blank key, a blank content type or a key over 1024 bytes throws `ArgumentException`; a null stream throws `ArgumentNullException`;
  - Open returns the content type, length and bytes;
  - `NoSuchKey` (as `AmazonS3Exception` and as `NoSuchKeyException`) gives `null`;
  - `NoSuchBucket` (404) and `AccessDenied` (403) throw `HttpRequestException` with that status and the error code in the message;
  - a network `AmazonClientException` throws `HttpRequestException` without a status;
  - a cancelled token gives `OperationCanceledException`;
  - disposing `Content` disposes the response;
  - Delete sends bucket and key.
- `S3StorageServiceCollectionExtensionsTests`:
  - `Read` gives the defaults from an empty section and reads every setting;
  - each invalid case of change 5 throws `InvalidOperationException` naming the setting;
  - `CreateConfig` sets `ServiceURL`, `ForcePathStyle`, `AuthenticationRegion`, both `WHEN_REQUIRED` values, `RetryMode.Standard`, `MaxErrorRetry` and `Timeout`, and uses `RegionEndpoint` without a `ServiceUrl`;
  - `AddS3Storage` resolves `IStorageService` as a singleton `S3StorageService`, with keys and with none.
- `HealthCheckTests`: healthy when `OpenBlobAsync(ProbeKey)` gives `null` and when it gives a blob (disposed); an `HttpRequestException` makes the check fail.
- **Ingestion:**
  - `DocumentIngestionIntegrationTests`: a new upload puts its original under `SourceFileKeys.For(sourceFile.Id)`, and `SourceFile.BlobKey` equals it; a duplicate stores nothing; a failed commit deletes that key;
  - `ConversionPipelineTests`: the conversion's blob is under `SourceFileKeys.For(conversion.Id)`;
  - all existing tests pass with the updated fakes.
- **Container tests** (`.\docker\container-tests.ps1 -Filter SeaweedFsStorageTests`, then the full run):
  - the five existing cases pass on S3;
  - `OpenBlobAsync` on a bucket that doesn't exist throws `HttpRequestException` (404, `NoSuchBucket`), not `null`;
  - a wrong secret key gives `HttpRequestException` (403);
  - the `app` identity (only Read, Write and List) can put, open and delete. This checks the permission set documented in decision 9;
  - `DeleteBlobAsync` of a key that never existed succeeds;
  - a put under a key with `/` (the real layout) is listed under its prefix (`ListObjectsV2` with the admin client), which shows the grouping works;
  - `BlobStorageCheck` against the fixture is healthy, and against a missing bucket is unhealthy.
- **Against the dev stack** (after the reset):
  - `.\docker\e2e-smoke.ps1` passes, including RENDER-1's deleted-thumbnail check;
  - the full `.\docker\ui-live-check.ps1` passes, with the screenshots looked at (thumbnails, previews and page PDFs all load from S3);
  - in SeaweedFS's filer UI (`http://localhost:8888/buckets/scrinium/files/`), the blobs sit under shard folders.
- No `SeaweedFS` storage code, `Storage:SeaweedFS` setting, `UploadBlobAsync`, `BlobExistsAsync` or `Http:Resilience:Storage` remains (`git grep` is empty, apart from history docs and the SeaweedFS-the-server mentions).
- The definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1` (blob storage).
- `third-party/`, `docs/ARCHITECTURE.md`, `docker/README.md`, `README.md`, `PLAN.md` and `docs/HISTORY.md` are updated as in changes 10, 11 and 13.

**Files:**
- Core: `Interfaces/IStorageService.cs`; `Ingestion/` new `BlobKeyPrefix.cs` and `SourceFileKeys.cs`, plus `RenditionKeys.cs` and `OcrWordsKeys.cs`.
- Infrastructure:
  - new `Storage/S3/` (`S3StorageService.cs`, `S3StorageOptions.cs`, `S3StorageServiceCollectionExtensions.cs`, `ResponseOwningStream.cs`);
  - delete `Storage/SeaweedFS/`;
  - `Http/HttpResilience.cs`, `Health/Checks/BlobStorageCheck.cs`, `Services/DocumentIngestionService.cs`, `Services/Processing/ConvertStage.cs`, and `Scrinium.Infrastructure.csproj` (package).
- Apps: `Scrinium.API` and `Scrinium.Processing` (`Program.cs`, `appsettings.json`), `Scrinium.DocumentGenerator/Program.cs`.
- Tests:
  - new `S3StorageServiceTests.cs` and `S3StorageServiceCollectionExtensionsTests.cs`;
  - delete `SeaweedFSStorageServiceTests.cs`;
  - `HttpResilienceTests.cs`, `HealthCheckTests.cs`, both `InMemoryStorage.cs`, `ScriniumApiFactory.cs`, `SeaweedFsFixture.cs`, `SeaweedFsStorageTests.cs`, and the key and ingestion tests named above.
- Dev stack: new `docker/seaweedfs/s3.json`; `docker-compose.yml`, `docker/up.ps1`, `docker/e2e-smoke.ps1`, `docker/README.md`.
- Docs: `third-party/`, `docs/ARCHITECTURE.md`, `README.md`, `PLAN.md`, `docs/HISTORY.md`.

More than 5 files: one swap of the storage layer across its callers, tests and the dev stack, in one session as the user asked.

**Out of scope:**
- Signed URLs (STOR-2). Note for it: browsers and the desktop may reach the store at a different address than the API does (a container hostname vs. a public name), so STOR-2 will likely need a public endpoint setting beside `ServiceUrl`.
- Multipart and resumable uploads, and the 50 MB limit (STOR-3).
- Cleaning up orphan blobs, and listing or deleting by prefix in `IStorageService` (STOR-4, RET-1; the key layout prepares for them).
- Free space on System status (ADMIN-3). S3 has no free-space call, so ADMIN-3 can only read SeaweedFS's master, and shows nothing for other stores.
- Options for flexible checksums, chunked signing, server-side encryption headers or storage classes. Bucket defaults cover encryption at rest. Add options when a customer's store needs them.
- TLS between services and refusing `http` endpoints outside Development (from the architecture review, still open).
- OpenTelemetry instrumentation of the S3 client (OPS-3).
- A second implementation for Azure Blob Storage (ARCH-4 records it).
- Moving or keeping old flat-key blobs (decision 15).
- Running more than one SeaweedFS filer (its metadata store, F6). It's a deployment matter, unchanged by this task.
- No other new packages.