# OpenSearch instead of Solr: first look

Started 2026-12-21. This first look covers code, docs and a web check of the main facts (sources at the end). The SEARCH-12 spike that followed (prototype and benchmark) is reported further down, before the recommendation. It belongs with ARCH-4, the search part of the portability review. Points still marked *verify* weren't confirmed by a source. The first look itself measured nothing. Current versions: OpenSearch 3.10.1 and 2.19.8 (2026-11-24); 3.6 is the first long-term-support release.

> **Decided: go (the user, 2026-12-21). Switched in SEARCH-14** ([spec](tasks/SEARCH-14.md)): Scrinium searches with OpenSearch 3.10.1 only, Solr is gone from the code, the dev stack, the tests and the benchmark, and SEC-2 was finished with the switch (sheets carry their bundle's tokens, no bundle document). This page is kept as the record of the evaluation; where it says "today" or "the code", it means the Solr code before SEARCH-14. How each condition below was handled is listed under "Outcome".

## Short answer

A switch is feasible and smaller than it first looks. The Solr code sits behind two interfaces (`ISearchService`, `ISearchSchemaInitializer`) in one folder, and the indexer, outbox, API and clients don't know Solr exists. Two features matter for the decision. Both are about counting **bundles**, not sheets:

1. **`total` = number of matching bundles.** Solr's `collapse` filter makes `numFound` count bundles exactly. OpenSearch's `collapse` deduplicates the hits but still reports the total in **sheets**. OpenSearch's docs say so: the total counts every matching document before collapsing, and the number of groups isn't reported. A bundle count needs a `cardinality` aggregation on `bundle_id`. That is HyperLogLog++: close to exact below `precision_threshold` (default 3,000, at most 40,000), and "within 6% of the true count in most other cases". There is no exact distinct count built in (confirmed on the OpenSearch forum).
2. **Facet counts in distinct bundles** (SEARCH-4, decided: `unique(bundle_id)` in the JSON Facet API, exact on one core). OpenSearch would need a `cardinality` sub-aggregation for each facet value, so the counts are approximate when they are large.

If approximate counts above a few tens of thousands are acceptable ("about 560,000 documents"), the rest maps cleanly. That also fits SEARCH-8, which already asks whether the landing page needs an exact count. If exact bundle counts are a requirement, OpenSearch would need workarounds such as a bundle-level document or counting in PostgreSQL. That needs a decision from you before any prototype.

## Why look at OpenSearch (the user's reasons, 2026-12-21)

1. **Managed hosting:** customers who don't want to run their own search can buy it from a cloud provider.
2. **Sharding:** the index must grow past one machine.

**Managed hosting.** OpenSearch has clearly more managed offerings: Amazon OpenSearch Service (domains, and a serverless version), Aiven (on AWS, Azure and GCP), NetApp Instaclustr, Oracle OCI Search with OpenSearch, Bonsai and others. Azure and GCP have no first-party service of their own; there it is Aiven, Instaclustr or the marketplace. Managed Solr is rare; SearchStax is the main one. Scrinium uses only built-in analyzers and plain REST, which managed services allow.

**HIPAA (D2) matters more than the provider count.** Regulated customers need a provider that signs a business associate agreement (BAA):
- **AWS** lists Amazon OpenSearch Service as HIPAA-eligible under its BAA, with PHI encrypted at rest and sent over HTTPS only.
- **Bonsai** says it signs BAAs on its Business tier (from an old pricing page).
- **Instaclustr** lists HIPAA compliance; whether it signs a BAA isn't stated.
- **Aiven:** sources disagree.
- **Oracle OCI:** HIPAA isn't listed.
- On the Solr side, **SearchStax** has a HIPAA attestation (2022) as a paid add-on; no source says it signs a BAA.

So for PHI, "managed" in practice means AWS first, and the others only after asking them.

**Serverless is not a fit as it stands.** Amazon OpenSearch Serverless sets the refresh interval itself at about 10 seconds for search collections, not adjustable. A new upload would become searchable after ~10 s instead of ~1 s. Shard count isn't adjustable either, and support for `routing` and `collapse` there isn't documented (*verify* before promising it). The target is managed **domains** (provisioned clusters), not serverless.

Managed services pick the version (AWS trails upstream), so we'd test against a version range, not one image. Elastic Cloud runs Elasticsearch, not OpenSearch; they split at 7.10 and have drifted apart, so a customer's existing Elasticsearch isn't a target without its own work.

**Sharding.** Solr can shard too (SolrCloud), and D9's `bundleId!sheetId` ids were chosen for that. The difference is how much work it is to run:

| | SolrCloud | OpenSearch |
|---|---|---|
| Coordination | ZooKeeper, run separately or embedded | built in (cluster manager nodes) |
| Placing and moving shards | mostly manual; autoscaling was removed in Solr 9, placement plugins remain | automatic allocation and rebalancing when nodes join or leave |
| Replicas, failover | yes | yes, automatic |
| More shards later | `SPLITSHARD` on a live collection | primary count fixed at creation; `_split` (index read-only for a while) or a reindex. Fine here: the index is rebuilt from PostgreSQL |
| Keep a bundle on one shard | compositeId (built, D9) | `routing=bundleId` on every write (same idea) |
| Managed | rare | common |

**Self-hosted, day to day.** The difference is mostly in day-2 work, not in setup. OpenSearch: the same image on every node, a seed list, and shard and replica counts per index; when a node dies, replicas take over and lost copies are rebuilt on the other nodes; a new node gets shards without anyone acting. SolrCloud: a ZooKeeper ensemble of at least 3 nodes to run and upgrade as well. Solr's guide says embedded ZooKeeper "is not supported in production", and Solr 10 still needs ZooKeeper (from a secondary source; the Solr 10 guide wasn't found). When a node dies, replicas take over, but the lost copies stay missing until someone runs `ADDREPLICA`/`REPLACENODE`/`MIGRATEREPLICAS`: Solr 9 removed the autoscaling framework with `autoAddReplicas`, and placement plugins only decide where *new* replicas go. A new node stays empty until replicas are moved to it. The Solr Operator automates part of this on Kubernetes. What stays the same in both: picking shard counts and sizes, heap and disk sizing, rolling upgrades, backups. Many customers may never need sharding: one shard held SEARCH-7's 10M sheets (17 GiB). The reasons to shard here would be more data and spreading the cost of broad users' searches across machines (SEARCH-8), which both engines do the same way.

**How sharding affects the bundle counts.** With a bundle's sheets on one shard, Solr's collapse and `unique(bundle_id)` stay **exact** when sharded, because each shard counts its own bundles and the sums are right. OpenSearch's bundle count is approximate (`cardinality`) whether sharded or not. Top-N facet values are slightly approximate across shards in **both** engines (Solr's `refine`, OpenSearch's `shard_size`/`doc_count_error_upper_bound`). So the decision is still decision 1 below: are approximate bundle counts OK? With sharding and managed hosting as the goals, the trade becomes **easier operations and hosting against exact large counts**.

## What depends on Solr today

| Area | Where | Solr feature |
|---|---|---|
| Search request | `SolrSearchService.SearchSheetsAsync` | `fq` filters, `{!collapse}` per bundle, sort `score desc, bundle_id asc`, `start`/`rows` |
| Access filter | `SolrQuery.BuildBundleAccessFilter` | `{!join from=bundle_id to=bundle_id}` on the bundle document. **Being replaced** by tokens on every sheet (D8, SEC-2): a plain `access_tokens:(...)` filter |
| Search box | `SolrMainQuery` (SEARCH-9) | edismax: `qf`, `uf=-*`, `q.op=AND`, `lowercaseOperators=false`, `tie=0.1`; `doc_number` added when the query is one whole number |
| Filters | `SolrSearchService.BuildFilterQueries`, `SolrQuery` | quoted term lists, number lists, day ranges with date math (`+1DAY}`), `{!tag=…}` for later facets |
| Snippets | `HighlightParameters`, `SearchSnippet` | unified highlighter, private-use markers, 1 snippet of 160 characters |
| Writes | `SolrSearchService.UpdateAsync` | JSON update, `commitWithin=1000`, delete by id |
| Document ids | `SolrDocumentIds` (D9) | `bundleId!sheetId` for compositeId routing |
| Schema | `SolrSchema`, `SolrSchemaModel`, `SolrSchemaPlan`, `SolrSchemaInitializer` | Schema API: add fields and types, plan a rebuild; `text_en`, `text_general`, custom `text_filename` |
| Rebuild | `SearchIndexRebuilder` → `ISearchSchemaInitializer.ResetAsync` | delete all, commit, re-plan schema |
| Registration | `API/Program.cs`, `Worker/Program.cs` | `Search:Solr:BaseUrl` |
| Leaks past the interface | `SearchEndpoints.cs:33` (OpenAPI text says "Solr's edismax parser", so **the syntax is part of the API contract**); `SearchRequestParser.cs:23,31` (offset limit and 64-word limit justified by Solr's 1,024 clauses) | |
| Planned, not built | SEARCH-4 (JSON facets, `{!ex}`, `unique(bundle_id)`), SEARCH-8, SEARCH-10 (`timeAllowed`, `ReversedWildcardFilterFactory`), SEC-2/SEC-5 (1,024-clause rule) | |

Size: about 1,500 lines in `src/Scrinium.Infrastructure/Search/Solr/`. Tests: about 135 unit tests in 9 Solr test classes in `Scrinium.Infrastructure.Tests`, and 28 container tests (`SolrSearchTests`, `SolrSchemaTests`). The benchmark (`Scrinium.SearchBenchmark`, about 2,900 lines) is all Solr.

## Feature by feature

| Need | Solr today | OpenSearch | Fit |
|---|---|---|---|
| Access filter after SEC-2 | `fq=allowed_access_tokens:("a" OR "b")`, cached in `filterCache` as a bitset over the whole index | `terms` query in `bool.filter`. Its cache (the node query cache) works per segment and caches only filters that are used often on large segments (*verify* the rules), so a new user's first search is uncached, as in SEARCH-7's "distinct users" runs | Good, but **performance unknown**. SEARCH-7's numbers don't carry over; rerun the variant C shape |
| 1,024-clause limit | `maxBooleanClauses`, which drives the token rules in D8/SEC-5 and the 64-word limit | A `terms` query isn't a boolean of clauses: limit `index.max_terms_count`, default 65,536, adjustable per index. `indices.query.bool.max_clause_count` (default 1,024) still applies to the parsed search text and to the number of fields searched | Better: the "few tokens per user" rule would be a performance choice, not a hard limit |
| Search box syntax | edismax: `AND`/`OR`/`NOT`, `-word`, `"phrase"`, `word*`, `( )`, no field syntax (`uf=-*`), lenient | `simple_query_string`: lenient, has no field syntax, and `flags` (e.g. `OR\|AND\|PREFIX`) turn the other operators off, **but its operators are `+` `\|` `-`, not the words `AND`/`OR`/`NOT`**. `query_string` takes Lucene syntax with words, but can't turn off `field:` syntax and fails on broken syntax unless `lenient` | **Mismatch.** SEARCH-9's documented syntax would change, or the API would rewrite `OR`→`\|` and `AND`→`+` before sending (a small parser, against SEARCH-9's "no own parser"). SEARCH-11's dangling-operator quirk differs too |
| Fields and weights | `qf` over 7 fields, `tie=0.1` | `fields` on `simple_query_string`/`multi_match`; `tie_breaker` on `multi_match` (`best_fields`) and `query_string` (*verify* for `simple_query_string`) | Good |
| Document number | `doc_number` added to `qf` when the query is a number | a `bool.should` with a `term` on `doc_number` added in that case | Good |
| One hit per bundle | `{!collapse field=bundle_id sort='score desc,position asc'}`; `numFound` = bundles | `collapse: { field: bundle_id }` picks the top hit by the request's sort. A different order inside a group (lowest position on a tie) needs `inner_hits` with its own sort. `hits.total` = sheets | Partly: see "Short answer" 1 |
| Total count | exact bundle count | `cardinality` on `bundle_id` (approximate); `track_total_hits` caps the sheet count at 10,000 by default | Approximate. Might help SEARCH-8 (a cheap landing page) |
| Paging | `start`/`rows`, offset limit in the API | `from`/`size`, `index.max_result_window` 10,000 by default (*verify*). Collapse can't be combined with scroll or rescore; the docs point to `search_after` for paging | Good with today's offset limit |
| Facets | JSON Facet API, `{!tag}`/`{!ex}`, `unique(bundle_id)` exact | `post_filter` plus `filter` aggregations for multi-select (a common pattern); `terms` + `cardinality` sub-aggregation for bundle counts | Multi-select good; bundle counts approximate (see "Short answer" 2) |
| Snippets | unified highlighter, `hl.tag.pre/post`, `fragsize` | unified highlighter, `pre_tags`/`post_tags`, `fragment_size`, `number_of_fragments: 1` | Good; `SearchSnippet` unchanged |
| Near-real-time | `commitWithin=1000` | `refresh_interval: 1s` (the default) | Good |
| Writes | JSON update, delete by id | `_bulk` (NDJSON), index/delete by id with `routing` | Good |
| Keep a bundle together | compositeId `bundleId!…` | `routing=bundleId` on every write and delete | Good; collapse and cardinality don't need it on one shard, but facets and joins would |
| Schema changes | Schema API: add fields to a live core; the rebuild replaces types | Mappings: fields can be added, **types can't be changed**; the usual pattern is a new index plus an alias switch, then a reindex | Good: the index is rebuilt from PostgreSQL anyway (D5) and breaking changes are allowed now. `SolrSchemaModel`/`SolrSchemaPlan` become a fixed mapping plus "create or replace the index" |
| Analyzers | `text_en` (Porter, stop words, possessives), `text_general`, `text_filename` (pattern tokenizer, lowercase, ASCII folding) | built-in `english` and `standard` analyzers; `pattern` tokenizer + `lowercase` + `asciifolding` filters | Good, with small stemming differences (`text_en` ≠ `english`); the container tests would catch them |
| Expensive queries (SEARCH-10) | `timeAllowed`, reversed wildcards | `timeout` per search, `allow_leading_wildcard: false` (`query_string`), `simple_query_string` flags, `search.allow_expensive_queries` | Good, arguably better |
| Join (today's ACL) | `{!join}` | `join` field (parent/child) with `has_parent`; needs the same routing | Possible, but not needed after SEC-2 |

## What changes outside the code

- **.NET client:** none needed. The Solr code uses `HttpClient` and `System.Text.Json` directly, and OpenSearch's REST/JSON API works the same way, so no package approval is needed. The official `OpenSearch.Client` is Apache 2.0 but would need your approval.
- **License and governance:** both are Apache 2.0. OpenSearch is run by the OpenSearch Software Foundation under the Linux Foundation, which started a long-term-support program in April 2026 (3.6 is the first LTS release); Solr is an Apache Software Foundation project.
- **Dev stack:** one container replaces another. Gotchas from OpenSearch's Docker docs: `vm.max_map_count=262144` must be set on the host, which here means inside the Podman machine; the node won't start below it. Since 2.12 the demo security setup needs `OPENSEARCH_INITIAL_ADMIN_PASSWORD` (a weak one is refused), or the single dev node runs with `DISABLE_SECURITY_PLUGIN=true`. The heap is larger than Solr's 384 MiB (512 MiB to 1 GiB is realistic, *verify*).
- **Deployment (OPS-7, ARCH-4):** OpenSearch has more managed offerings and a Kubernetes operator; Solr has the Solr Operator and fewer managed hosts. For "no lock-in" this favors OpenSearch.
- **Security:** the bundled security plugin gives TLS, authentication and index-level permissions; Solr has basic/JWT auth and TLS. That matters for SEC-4 (TLS between services).
- **Design records that would change:** `docs/ARCHITECTURE.md` "Solr for search" (reasons: team familiarity, Apache 2.0, cached `fq`), D8's 1,024-clause rule, D9's compositeId wording, the facet decision (`unique(bundle_id)` exact), SEARCH-9's syntax decision. Changing them needs your agreement.

## Other pros and cons for this project

Not asked about, but relevant to Scrinium.

**Pros of OpenSearch**
- **HIPAA through AWS.** A documented BAA route for managed search (see above). With Solr, regulated customers would have to run their own search or depend on a small provider.
- **No hard token limit.** A `terms` filter takes 65,536 values, so D8/SEC-5's "users hold few tokens because Solr refuses more than 1,024 clauses" becomes a performance guideline instead of a hard failure. That gives SEC-5 (tag-driven ACL rules) more room.
- **The engine can reject stale writes.** Index and delete requests take an external version (`version_type=external`, *verify* the details): a write carrying an older version than the stored document is refused. Sending the outbox sequence or a row version with each sheet would let OpenSearch, not only `IIndexWriteLock`, guarantee that old state never overwrites new. Solr can do this too, but only with an update processor in the configset, which our Schema-API-only setup avoids.
- **Security plugin for SEC-4.** TLS between nodes, authentication and an audit log are built in (the audit log is for operators; AUDIT-1 stays in the application).
- **Expensive queries are easier to limit** (SEARCH-10): per-request `timeout`, `simple_query_string` flags, `search.allow_expensive_queries`.
- **Cheaper landing page** (SEARCH-8): `track_total_hits` can stop counting at a limit, and an approximate count is the normal pattern rather than a workaround.
- **Backups to S3** with snapshots, which fits STOR-1's S3 storage. Solr has an S3 backup repository too, so this is a small point.
- **Bigger ecosystem:** more hosting, more people who know it, the LTS program. Vector and hybrid search exist in both engines, so they aren't a reason either way.

**Cons and traps**
- **The timing cost grows every week.** SEC-2 (tokens on sheets), SEARCH-4 (facets), SEARCH-8, SEARCH-10 and SEARCH-11 are all next on the roadmap, and each would be built and benchmarked on Solr-specific features (`unique(bundle_id)`, `timeAllowed`, edismax quirks). Deciding **before** SEARCH-4 and SEARCH-8 avoids building them twice. SEC-2's indexing change carries over to either engine.
- **`_bulk` reports failures inside a 200 response.** Each item has its own status, and the response has `"errors": true`. `SearchIndexConsumer` relies on an exception to retry documents one at a time, so an OpenSearch `UpdateAsync` must read every item's result and throw. Otherwise a rejected document is silently lost and its outbox message marked delivered.
- **Dynamic mapping guesses types**, the same trap as schemaless Solr that caused the `root_id` bug ("Explicit Solr fields" in `docs/ARCHITECTURE.md`). The index must be created with `"dynamic": "strict"` so an unknown field is an error.
- **Counting cost on `bundle_id`.** `cardinality`, `terms` and `collapse` on a field with ~1M distinct values build global ordinals, which can be rebuilt after each refresh (every second). How that affects search latency while indexing runs is unknown (*verify*; options are `eager_global_ordinals` or a longer refresh interval).
- **Collapse and paging rules:** no scroll or rescore with collapse. Fine for today's offset paging; it limits later "export all results" features.
- **More memory and setup** for the dev stack and small customers: a larger heap, the kernel setting, the security plugin. Solr runs in 384 MiB today.
- **Team familiarity** was the first reason recorded for choosing Solr. The benchmark tool and SEARCH-7's numbers (which D8 was decided from) are Solr-only.
- **Two engines is the expensive middle.** Supporting both behind `ISearchService` doubles the container tests, the benchmark and every search feature. Picking one is cheaper than keeping both "for portability".

**What Solr keeps**
- Exact bundle counts, sharded or not (D9 routing).
- `SPLITSHARD` on a live collection.
- Everything built and measured so far.
- The SEARCH-9 syntax as documented.

## Rough cost of a switch

Code: rewrite the Solr folder as `Search/OpenSearch/` (query JSON instead of URL parameters, the mapping instead of the Schema API plan, `_bulk` writes), update the two `Program.cs` files and the OpenAPI text. Tests: about 135 unit tests and 28 container tests to port. The container tests are the part that proves behavior (syntax quirks, stemming, highlighting, collapse). The benchmark is a separate, large port. Best done **after SEC-2**, because the join goes away then and the access filter becomes a plain term filter in both engines.

A cheaper middle step for ARCH-4: keep Solr, but take the Solr wording out of the API contract (`SearchEndpoints.cs:33`) and the API validation (`SearchRequestParser.cs`), and describe the search syntax in Scrinium's own terms. Then a later switch doesn't change the API.

## Decisions (the user, 2026-12-21)

1. **Approximate bundle counts are acceptable** for `total` and facets.
2. **Syntax:** fine as long as OpenSearch can do about the same as SEARCH-9's syntax; a small rewrite step is allowed.
3. **Its own spike, next:** SEARCH-12, spec [docs/tasks/SEARCH-12.md](tasks/SEARCH-12.md) (ready).
4. (2026-12-22) Access filter: tokens on every sheet, by building SEC-2's indexing half first. Benchmark at 1M sheets on one shard, no sharding test. OpenSearch 3.10.1, the newest release.

## SEARCH-12a: what the prototype showed (2026-12-21)

Built: `src/Scrinium.Infrastructure/Search/OpenSearch/` (`OpenSearchSearchService`, `OpenSearchIndexInitializer`, `OpenSearchMapping`, `OpenSearchMainQuery`, `OpenSearchBulk`), on OpenSearch **3.10.1** (`opensearchproject/opensearch:3.10.1`, the newest 3.10.x on 2026-12-21). It writes the Solr documents unchanged (`SolrSheetDocument`, `SolrBundleDocument`), routed by bundle, into a `"dynamic": "strict"` index that requires routing. No new packages. Tests: 85 unit tests (`OpenSearch*Tests` in `Scrinium.Infrastructure.Tests`), 41 container tests (`OpenSearchSearchTests`, `OpenSearchIndexTests`) and 3 benchmark-engine container tests (`SearchBenchmarkOpenSearchTests`).

**What maps cleanly** (same result as Solr, with a test each): access through a `terms` filter on the sheets' `access_tokens`, failing closed without tokens; one hit per bundle, its best sheet with the lowest position on a tie (`collapse` plus the sort `_score desc, bundle_id asc, position asc`, no `inner_hits` needed); snippets with the `SearchSnippet` markers (unified highlighter); moves, sheet deletes and the reset; `OR`, `-word`, `NOT`, `"phrase"`, `word*`, `(a OR b)`, words found in different fields, lowercase operators not acting as operators, broken quotes and parentheses searched as text, no field syntax or parser switch (`allowed_access_tokens:*` and `{!lucene}*:*` find nothing), the document number for a whole number, English stemming, the eight API filters, the `text_filename` analyzer (same tokens as Solr's).

**How the search box text is handled:** `simple_query_string` over the seven fields, `default_operator: and`, flags `AND|OR|NOT|PREFIX|PHRASE|PRECEDENCE|WHITESPACE|ESCAPE` (no fuzzy, slop or near), `lenient: true`. `OpenSearchMainQuery.Rewrite` turns the uppercase words `OR`, `AND`, `NOT` outside quotes into `|`, `+` and a `-` on the next word; that is the whole rewrite (14 unit cases).

**Cases whose result differs from Solr** (each has a container test asserting OpenSearch's result):

| Case | Solr (SEARCH-9) | OpenSearch | Why |
|---|---|---|---|
| `acme invoice OR receipt` | acme required, invoice and receipt optional: finds acme invoice, acme receipt, acme memo | `(acme invoice) OR receipt`: acme invoice and acme receipt, not acme memo | `simple_query_string` reads left to right without precedence. Arguably closer to what people mean; parentheses behave the same in both |
| Dangling operator: `invoice OR`, `AND acme` | finds nothing (SEARCH-11) | the operator is ignored; finds the page | lenient parser. Fixes SEARCH-11 for free |
| `*:*` | matches everything the user may see | searched as text, finds nothing | no match-all syntax. Harmless: the empty box lists everything |
| `black or white` (lowercase) | "or" is a word that must match (finds only `black-or-white.pdf`) | "or" is an ignored stop word: finds `black-or-white.pdf` and `black-and-white.pdf` | see the next row; still not an operator |
| `the invoice` (a stop word) | finds "the invoice is attached" | same, **but only because** every text field drops English stop words from query text (`standard_search`, `text_filename_search` search analyzers) | without that, `simple_query_string` required "the" in some field other than `page_text` (whose `english` analyzer drops it) and found nothing. Cost: a stop word alone can't find a file name, and "or"/"and"/"not" in lowercase are ignored |
| Bundle document deleted, sheets not | sheets hidden at once (the join finds no bundle) | sheets stay found until their own deletes arrive | tokens live on the sheets (D8). The indexer already deletes every sheet that leaves; RET-1 must delete a bundle's sheets with it |
| ACL changed, only the bundle re-indexed | new tokens apply at once | old tokens stay until the sheets are re-indexed | the known gap of step 0; SEC-2's "re-index the bundle" message closes it in both engines. A test shows that re-indexing the sheets makes them follow the new tokens together |

**Bundle count (`cardinality` on `bundle_id`, `precision_threshold` 40,000)**, from `OpenSearchIndexTests` over two runs (random bundle ids each run): 1,000 bundles counted exactly; 50,000 within 0.06% (49,987 and 50,029); 200,000 within 0.53% (198,958 and 200,129). OpenSearch documents no hard bound; the tests allow 0.1% below the threshold and 6% above.

**Other findings**
- `_bulk` answers 200 with `"errors": true` when an item fails; `OpenSearchBulk.ThrowIfAnyItemFailed` reads every item and throws (a delete of a missing document, 404, is not a failure), so `SearchIndexConsumer`'s one-at-a-time retry works unchanged. Tested against a real strict index that refuses one of two documents.
- Analyzers are fixed when an index is created. `EnsureSchemaAsync` can add a missing field, but not one whose analyzer the index lacks: that needs `ResetAsync` (delete and recreate). Fine while the index is rebuilt from PostgreSQL (D5).
- `index.max_result_window` must be raised to 10,100 (the API's largest offset plus limit); the default 10,000 would refuse the last page.
- The node starts in about 15 s in the container tests with a 512 MiB heap. `vm.max_map_count` was already 1,048,576 in the Podman machine.

## SEARCH-12b: the benchmark (2026-12-21)

Full numbers: [docs/benchmarks/SEARCH-12.md](benchmarks/SEARCH-12.md). This was the SEARCH-7 variant C benchmark at 1M sheets. Both engines had one shard and a 2 GiB heap, and each ran alone on the same machine. OpenSearch used the production request shape from 12a.

- **Both are fast enough.** Every p95 for a new user is under 80 ms, and most are under 15 ms.
- **Narrow and medium users (the common case): Solr is about twice as fast.** An empty search takes 4–6 ms against 7 ms. Under load Solr serves 2,603 req/s against 1,276 for narrow users and 1,292 against 773 for medium users.
- **Broad and everything users: OpenSearch is about twice as fast.** An empty search takes 14–17 ms against 27–45 ms, and a facet 25–35 ms against 47–68 ms. Under load OpenSearch is 5–15% ahead.
- **Repeated searches:** Solr answers the same user's empty search from its query result cache in 0 ms. OpenSearch recomputes it every time: its request cache only caches `size: 0` requests.
- **Size and indexing:** OpenSearch takes 2.2 GiB of disk against Solr's 1.4 GiB. It used less heap after the queries, and indexed at about the same speed (25 s against 28 s).
- **Cost of an ACL change:** the largest container takes 7.6 s on OpenSearch and 5.9 s on Solr. Both are fine.
- **Counts:** OpenSearch's bundle counts were at most 0.247% off across 64,035 checks. Solr's were exact.

The speed difference points both ways and doesn't decide the question on its own.

## Recommendation: go, with conditions (for the user to decide)

**Go.** The prototype answered the two questions that could have stopped a switch:
- The bundle count is within 0.25% at 100,000 bundles and 0.53% at 200,000. Decision 1 accepted approximate counts.
- The search syntax maps with one small rewrite step. The cases that differ are listed above. Two of them are arguably improvements: dangling operators are ignored, which fixes SEARCH-11, and `a b OR c` reads left to right.

The benchmark shows no performance reason against OpenSearch at 1M sheets. The narrow-user throughput is lower, but 1,276 req/s on one node is far beyond Scrinium's load. The user's two reasons, managed hosting (with a BAA route through AWS) and sharding with far less operations work, still hold, and nothing in the spike weakens them.

**Conditions:**
1. **Decide before SEARCH-4 and SEARCH-8.** Both would otherwise be built and measured on Solr-only features (`unique(bundle_id)`, the query result cache) and then built again.
2. **One engine, not both.** Replace `Search/Solr/` with `Search/OpenSearch/` and retire Solr: the dev stack, the container tests, the benchmark's Solr engine, the OpenAPI wording. Keeping both doubles every search feature and its tests.
3. **Finish SEC-2 first, or as part of the switch.** OpenSearch has no join, so it needs what step 0 started:
   - the "re-index the bundle's sheets" message on an ACL change;
   - the search filter on `access_tokens`.

   **RET-1 must delete a bundle's sheets with the bundle**, because on OpenSearch a deleted bundle document no longer hides its sheets.
4. **Accept the stop-word rule.** Stop words are dropped from the query text in every field. So a stop word alone (`the`, lowercase `or`/`and`/`not`) matches nothing and doesn't narrow a search. Then describe the syntax in Scrinium's own terms in the API contract (ARCH-4's middle step), not as edismax or `simple_query_string`.
5. **Set a version range and test against it.** Managed services lag upstream. A container test run against the oldest version allowed (for example the 3.6 LTS line, or whatever Amazon OpenSearch Service offers) belongs in the switch.
6. **Size disk at about 1.6 times Solr's,** and set `max_result_window` to 10,100. Keep `"dynamic": "strict"`, and keep the `_bulk` per-item error check (both are in the prototype).
7. **Watch repeated searches.** Paging and refreshing cost full price on OpenSearch. If that matters later, add a short-lived application cache keyed by user and query. The benchmark gives no reason to build it now.

**No-go would be right if** exact bundle counts became a requirement again, or if managed hosting and sharding stopped being goals. Then Solr is the simpler choice: it is already built, it is faster for the common narrow user, and its counts are exact.

## Outcome (SEARCH-14, 2026-12-21)

1. Decided before SEARCH-4 and SEARCH-8; both are now OpenSearch items in `PLAN.md`.
2. One engine: `Search/Solr/`, the Solr service, its container tests and the benchmark's Solr engine were removed.
3. SEC-2 finished: every search filters on `access_tokens`; `BundleIndexed` re-indexes all the bundle's sheets; a bundle that no longer exists has its sheets removed by `_delete_by_query` on `bundle_id`. There is no bundle document: RET-1 must send `BundleIndexed` when it deletes a bundle, as deleting an emptied bundle already does.
4. Stop-word rule accepted; the API description states the rules in Scrinium's own terms and names no engine.
5. Only 3.10.1 is tested (the user's choice); a container run against the oldest version a deployment may use is a `PLAN.md` item.
6. `max_result_window` 10,100, `"dynamic": "strict"` and the `_bulk` per-item check are in production.
7. No application cache.

The 10M run (check 2 below) was deferred to a `PLAN.md` item by the user.

## Hands-on checks still open

1. The points still marked *verify*: query cache rules, `tie_breaker` (`simple_query_string` has none, so scores for words in several fields differ from edismax's `tie=0.1`), `routing`/`collapse` on Serverless, external versioning, and the cost of global ordinals while indexing.
2. A 10M run, if the decision is go: before the switch is finished, on the real index.
3. Concurrent segment search was off (the 3.x default). It is worth one run on the broad profiles if they ever become slow.

## Sources (checked 2026-12-21)

- OpenSearch collapse: https://docs.opensearch.org/latest/search-plugins/searching-data/collapse-search/
- OpenSearch cardinality: https://docs.opensearch.org/3.8/aggregations/metric/cardinality/ and https://forum.opensearch.org/t/exact-accuracy-cardinality-calculations/27924
- OpenSearch terms query limit: https://docs.opensearch.org/3.6/query-dsl/term/terms/
- OpenSearch simple_query_string: https://docs.opensearch.org/3.6/query-dsl/full-text/simple-query-string/
- OpenSearch Docker setup: https://opensearch.org/docs/install-and-configure/install-opensearch/docker/ and https://docs.opensearch.org/3.6/getting-started/quickstart/
- OpenSearch releases and LTS: https://opensearch.org/releases/ and https://versionlog.com/opensearch/
- Amazon OpenSearch Serverless limits: https://docs.aws.amazon.com/opensearch-service/latest/developerguide/serverless-genref.html and https://docs.aws.amazon.com/opensearch-service/latest/developerguide/serverless-overview.html
- AWS HIPAA-eligible services: https://aws.amazon.com/compliance/services-in-scope/HIPAA_BAA/ and https://docs.aws.amazon.com/whitepapers/latest/architecting-hipaa-security-and-compliance-on-aws/amazon-elasticsearch-service.html
- Managed OpenSearch providers: https://opensearch.org/solutions-providers/, https://bigdataboutique.com/blog/best-managed-opensearch-services-compared, https://bonsai.io/pricing, https://www.instaclustr.com/platform/managed-opensearch/
- SearchStax HIPAA: https://www.searchstax.com/news/searchstax-achieves-hipaa-compliance-for-solr-search-platform/ and https://www.searchstax.com/docs/hc/what-is-the-searchstax-security-pack/
- Solr in production (ZooKeeper): https://solr.apache.org/guide/solr/latest/deployment-guide/taking-solr-to-production.html and https://www.osseva.io/zookeeper/solr
- Solr 9 autoscaling removal and placement plugins: https://sematext.com/solr-replica-placement-plugins/ and https://solr.apache.org/guide/solr/9_5/configuration-guide/replica-placement-plugins.html
