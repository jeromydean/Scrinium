# POC-3: Access (principals, roles, permission levels, who did it)

**PLAN item:** Roadmap §0, milestone POC-3: SEC-3, SEC-1, AUDIT-0 (one spec for the milestone). **Status:** ready. Written 2026-12-22 from the access design session; the user accepted the design ([ARCHITECTURE.md](../ARCHITECTURE.md) "Decided changes (access design, 2026-12-22)") and every choice in **Decided at review**. Anything settled during the build goes in **Decided during build** for review afterwards.

**Goal:** Every request is tied to an internal principal from a configured OIDC provider. What someone may do comes from Scrinium roles mapped from provider groups. What they may do with each document comes from Read / Write / Delete / Manage entries on its ACL, which people with Manage edit in the inspector. Every outbox event records who did it, when and from where. A fresh deployment has a working first admin, and a service account can upload but do nothing else.

**How to build it:** four slices, in this order. Each passes the Definition of done on its own. Slice 1 changes stored tokens: reset the dev stack after it (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`) and say so in the task notes.

1. **SEC-3, identity:** providers, strict token validation, principals, memberships, internal tokens, the dev realm.
2. **Roles and permissions:** the permission catalog, default roles, role mappings, the bootstrap admin, the Import service rules.
3. **SEC-1, permission levels:** levels and sources on ACL entries, write and Manage checks, upload defaults, the ACL API and the inspector's access section.
4. **AUDIT-0, who did it:** actor, time and origin on every outbox event.

## What exists (read before writing code)

- **Tokens today:** `AccessTokens` (`Scrinium.Core/Security`) builds `user_<sub>`, `role_<role>` and `dept_<group name>` from claims (`FromClaims`), checks them (`Grants`, `Normalize`) and finds the subject (`FindSubject`). Called from `BundleEndpoints`, `DocumentEndpoints`, `SearchEndpoints`, `UploadEndpoints`, `UploadStatus`, `BundleReader`, `SheetRepository`, `DocumentIngestionService`, `SheetHierarchyService`, `AccessSummary`.
- **ACLs:** `Acl` (`Id`, `ResourceId` = bundle id, `PrincipalToken`), `IAclRepository`, `Bundle.AllowedAccessTokens`. A new upload's ACL is **all** the caller's tokens (`DocumentIngestionService`: `SetAllowedAccessTokens` and `_aclRepository.AddAsync`). `SearchIndexConsumer` copies the bundle's tokens onto each sheet (`access_tokens`). `AccessSummary` counts entries by prefix for the inspector (UI-14).
- **Uploaders:** `IngestionJob.UploadedBy` and `Sheet.UploadedBy` hold the JWT subject (max 255). `UploadStatus.From` and `PersonRelation` ("you" or "someone else") compare subjects. POC-2 lets only the uploader retry; admins come with SEC-1 (POC-2 spec, out of scope).
- **Authentication:** `JwtAuthenticationSetup` (one authority and audience, `MapInboundClaims = false`, name claim `preferred_username`, role claim `role`), `JwtAuthenticationOptions`, `JwtAuthenticationServiceCollectionExtensions`.
- **Users table:** `User` (`Id`, `Username`, `Email`) and `DbSet<User> Users` exist but nothing uses them.
- **Outbox:** `OutboxMessage` (`Id`, `Type`, `Payload`, `CreatedAt`, deliveries), `OutboxMessageTypes`.
- **Dev realm** (`docker/keycloak/import/scrinium-realm.json`):
  - lifetimes: `accessTokenLifespan` 3600, `ssoSessionIdleTimeout` 7200, `ssoSessionMaxLifespan` 36000;
  - realm roles `admin`, `user`, `document:read|write|delete`;
  - groups `engineering`, `finance`;
  - users `devuser` / `devadmin` (password `devpass`);
  - the `department` claim comes from the built-in group membership mapper (`oidc-group-membership-mapper`) and holds group **names**;
  - clients `scrinium-api`, `scrinium-dev` (password grant), `scrinium-desktop` (code + PKCE).
- **Inspector:** `InspectorPanel.axaml` shows `AccessListSection` as a planned part (`PlannedFeatures.AccessList`, SEC-1).
- **Client authentication:** `Scrinium.Client/Authentication` (`AuthenticationService`, `OidcTokenClient`, `TokenSession`, `InMemoryTokenStore`, `ISignInFlow`).

## Decisions already made (don't revisit)

The access design is decided (the user, 2026-12-22; reasons in `docs/ARCHITECTURE.md` "Decided changes (access design, 2026-12-22)"). The parts this spec builds:

1. **Providers:** the API trusts a configured list of OIDC issuers; Keycloak is one entry. Unknown `iss` → 401.
2. **Internal principals:** a `Principals` table maps (issuer, subject) and (issuer, group id) to GUIDs. ACLs and `access_tokens` store only internal tokens.
3. **Identity** is (issuer, subject claim), the claim set per provider; never email. Validation: only RS256 or ES256, `exp` required, 30 s clock skew, own audience.
4. **Membership:** one memberships table, filled from token claims in POC-3. Authorization reads only the table. Each new token replaces the user's memberships, never adds to them. Group ids, never names. An Entra group overage (`hasgroups` or `_claim_names`) is refused.
5. **Roles** are Scrinium's, mapped from provider groups. The code checks permissions, never role names.
6. **Sessions:** access token 5 min, idle timeout 30 min, maximum 10 h, refresh token rotation.
7. **No hidden admin bypass:** roles never grant document content.
8. **Bootstrap admin:** a provider group named in the deployment configuration always has Access administrator and System administrator. It is shown read-only and can't be removed in the app. Dev: group `scrinium-admins` with a fixed id, member `admin`.
9. **Keycloak group ids:** if Keycloak's built-in mappers can't put group ids in the token, a small Keycloak admin-API adapter supplies membership; no custom Java mapper, no group names.
10. **New uploads:** a person who uploads gets Manage; the configured default group gets Read; no default group → private to the uploader. Roles are never copied onto an ACL.
11. **Levels are cumulative:** Read < Write < Delete < Manage, one entry per principal per bundle, unique on (`ResourceId`, `PrincipalToken`). Every entry is indexed. Delete is in the model now, with no delete endpoint until RET-1.
12. **Roles in POC-3:** User, Contributor, System administrator, Access administrator, Import service.
13. **Access UI:** an access section in the inspector lists entries and lets someone with Manage add or remove a person or group and set the level. The picker reads `Principals`; typing a group id covers groups nobody has signed in with yet.
14. **AUDIT-0:** the actor is the principal GUID (machines are service principals); "from where" is the client id (`azp`) and the IP address, with `X-Forwarded-For` trusted only from configured proxies.
15. **The last Manage entry** of a bundle can't be removed; an Access administrator can always repair a bundle's ACL.
16. **ACL entry sources:** `Person`, `UploadDefault`, `TagRule` (with the rule id; unused until SEC-5) and `System`.
17. **Import service:** upload only; no ACL entry for itself; its documents get its own configured default group, falling back to the system default; it reads the status of its own uploads, never their content.
18. **Dev realm:** `devadmin` → `admin` / `password`, `devuser` → `user` / `password`, Keycloak console `admin` / `password`. A `scrinium-users` group holds both users and is the default upload group. `engineering` and `finance` stay as test groups. Every group has a fixed id.
19. Breaking changes are allowed: no data migration; reset the dev stack.

## Slice 1: SEC-3, identity

1. **Check Keycloak first.** Find out whether Keycloak's built-in mappers can put group **ids** in the access token, without a custom mapper. Write the answer, with what was tried, in **Decided during build**.
   - **If they can't** (expected): `KeycloakMembershipSource` (Infrastructure, typed `HttpClient`) reads a user's groups from the admin API (`GET /admin/realms/{realm}/users/{id}/groups`), cached for 60 s per user. It signs in as a client-credentials client `scrinium-membership` with only the `view-users` role of `realm-management`. Its secret comes from user-secrets or the environment; the dev default sits only in the realm JSON and `.env.example`.
   - **If they can:** read the ids from the claim; no adapter.
2. **Provider configuration** (`IdentityProviderOptions`, a list under `Authentication:Providers`):
   - `Name`, `Issuer`, `Audience`;
   - `SubjectClaims` (default `["sub"]`; Entra `["tid","oid"]`), `DisplayNameClaim`, `EmailClaim`;
   - `GroupsClaim` (default `groups`), `MembershipSource` (`Claims` or `Keycloak`);
   - `AllowedTenants` (Entra only);
   - `ServiceClients`: client ids that are machines (Import service and workers).

   Validated at startup (an invalid list stops the API). This replaces `JwtAuthenticationOptions`.
3. **Token validation** (replaces `JwtAuthenticationSetup`):
   - one JWT bearer scheme per provider, plus a policy scheme that picks the provider by the token's `iss` (read without validating), and 401 for an unknown issuer;
   - each scheme: `ValidAlgorithms` RS256 and ES256, `ValidateIssuer`, `RequireExpirationTime`, `ClockSkew` 30 s, the provider's audience, `MapInboundClaims = false`, HTTPS metadata outside development;
   - a pure `TokenRules` class (Core or API) for the checks that aren't in the handler (tenant allowlist, overage), tested without a host.
4. **Principals and memberships** (Core models, EF, one migration; replace the unused `User` entity and `Users` table):
   - `Principal`: `Id` (GUID), `Kind` (`User`, `Group`, `Role`, `Service`), `Issuer` (null for roles), `ExternalId` (the subject, group id or client id; the role's key for roles), `DisplayName`, `Email` (users, display only), `CreatedAt`, `LastSeenAt`. Unique on (`Kind`, `Issuer`, `ExternalId`).
   - `Membership`: `PrincipalId` (user), `GroupId` (principal), `Source` (`Claims`, `Keycloak`, later `Scim`), `UpdatedAt`. Primary key (`PrincipalId`, `GroupId`).
   - `IPrincipalRepository` (copy `OutboxRepository`'s shape):
     - `ResolveUserAsync(issuer, subject, displayName, email, ct)` creates the principal on a first visit and updates `DisplayName`, `Email` and `LastSeenAt`;
     - `ReplaceMembershipsAsync(userId, source, groups, ct)` resolves or creates each group principal, then deletes and inserts in one transaction;
     - `SearchAsync(query, kinds, limit, ct)` for the picker.
5. **Resolving the caller** (`ICurrentPrincipal`, scoped, filled by a small middleware after authentication):
   - From the validated token: provider, subject (from `SubjectClaims`), the user or service principal.
   - Memberships: on a token not seen before (cache key `iss` + `jti`, or `iss` + `sub` + `iat` when there is no `jti`), replace them from the membership source. Otherwise read the cached result for the token's lifetime. If the membership source fails, deny with 503 and `Retry-After`, never act on stale memberships (fail closed).
   - Exposes `PrincipalId`, `Kind`, `Tokens` (the user's own token plus each group's and each role's, see slice 2), `Permissions` (slice 2) and `ClientId` (`azp`).
6. **Internal tokens** (`PrincipalTokens` replaces `AccessTokens`):
   - `u_<guid:N>`, `g_<guid:N>`, `r_<guid:N>`; `Grants` and `Normalize` keep their meaning;
   - `AccessSummary` counts people, groups and roles by prefix (drop departments);
   - every caller of `AccessTokens.FromClaims` uses `ICurrentPrincipal.Tokens`;
   - `UploadedBy` on jobs and sheets stores the principal GUID, and `UploadStatus` and `PersonRelation` compare GUIDs.
7. **Dev realm and stack:**
   - the users, passwords and groups of decision 18; `scrinium-admins` with fixed id and member `admin`;
   - remove the `department` mappers and realm roles `document:*` (roles now live in Scrinium); keep realm role `user` only if something still needs it, otherwise remove;
   - a groups claim with ids if step 1 allows it; otherwise the `scrinium-membership` client;
   - lifetimes 300 / 1800 / 36000, refresh token rotation (`revokeRefreshToken` true, reuse 0);
   - a client-credentials client `scrinium-import-dev` for the Import service test (slice 2);
   - `KEYCLOAK_ADMIN_PASSWORD=password` and `SCRINIUM_DEV_PASSWORD=password` in `.env.example` (one shared password, so it stays one variable). The local `.env` isn't tracked: tell the user to change it by hand. The Keycloak console password takes effect only after the dev stack reset, because Keycloak creates that account with the `master` realm. `POSTGRES_PASSWORD` and `PGADMIN_DEFAULT_PASSWORD` stay `scrinium-dev-only`. These are dev-only defaults; never copy them into `appsettings*.json`.
   - Update every place that names the dev users or their password to `admin` and `user` (search again for `devuser`, `devadmin`, `devpass` and `SCRINIUM_DEV_PASSWORD`). On 2026-12-22 that was:
     - `docker/`: `get-dev-token.ps1`, `e2e-smoke.ps1`, `seed-sample-data.ps1`, `ui-live-check.ps1`, `README.md` (dev users table, the Keycloak row and the `kcadm.sh` example);
     - `AGENTS.md`, `docs/SAMPLE_DATA.md`;
     - `src/Scrinium.Client/ViewModels/MainWindowViewModel.cs`, `src/Scrinium.DocumentGenerator/Samples/SampleUploader.cs`;
     - tests: `Scrinium.API.Tests` (`TestTokens.cs`, `JwtAuthenticationSetupTests.cs`), `Scrinium.Client.Tests` (Authentication tests, `MainWindowViewModelTests.cs`), `Scrinium.Desktop.Tests` (`MainWindowTests*.cs`).

     Leave history alone: `docs/HISTORY.md`, finished specs and benchmarks.
   - Make sure Keycloak's inbound SCIM API is off in the dev stack. When the Keycloak version is next pinned, check CVE-2026-116470 (SCIM user listing without per-user checks, 26.8.x).

**Done when (slice 1):**
- Unit tests: provider options validation; issuer selection, including an unknown issuer (401); algorithm, expiry and audience rules; the tenant allowlist; overage refused; subject from one claim and from two (`tid` + `oid`); memberships replaced on a new token and kept for a seen one; fail closed when the membership source fails; `PrincipalTokens` and `AccessSummary`.
- Repository tests on SQLite. Container tests cover the migration, the unique keys and `ReplaceMembershipsAsync` on PostgreSQL.
- If the adapter is built, its tests use the fake `RecordingHttpMessageHandler` (copy `OpenSearchSearchServiceTests`).
- The live checks still pass after the realm change, with `user` / `password`.
- Definition of done passes, container tests included.

## Slice 2: Roles and permissions

1. **Permission catalog** (`Permissions`, Core, constants): `documents.upload`, `uploads.view-all`, `uploads.retry-all`, `access.manage-any`, `roles.manage`, `system.health` (reserved for POC-4), `uploads.service` (the Import service's upload). Each has an XML comment saying what it allows.
2. **Default roles** (`DefaultRoles`, Core, pure; stored as role principals, `Kind = Role`, created at startup if missing):
   - **User:** no extra permission. Searching and viewing follow ACLs only.
   - **Contributor:** `documents.upload`.
   - **System administrator:** `uploads.view-all`, `uploads.retry-all`, `system.health`.
   - **Access administrator:** `access.manage-any`, `roles.manage`.
   - **Import service:** `uploads.service`.
3. **Role mappings** (`RoleMapping`: `RoleId`, target `GroupId` or `ServicePrincipalId`, `Source` = `Configuration` or `Admin`, `CreatedAt`, `CreatedBy`):
   - **From configuration** (`Authentication:RoleMappings`: provider, group id or client id, role names), applied at startup and read-only in the API. The bootstrap admin group is one of these entries.
   - **From admins:** `GET /api/admin/role-mappings`, `POST` and `DELETE` need `roles.manage`; configuration entries answer 409 on delete. A mapping change writes an outbox event (`RoleMappingChanged`), so AUDIT-1 sees it later.
   - **Every signed-in person has User.** A person without a mapping can still search what ACLs give them; services never get User.
   - **Dev configuration:**
     - `scrinium-users` → User, Contributor;
     - `scrinium-admins` → System administrator, Access administrator, plus Contributor;
     - client `scrinium-import-dev` → Import service.
4. **Checks:** `ICurrentPrincipal.Permissions` is the union of the caller's roles' permissions. Endpoints use ASP.NET authorization policies named after permissions (`RequirePermission("documents.upload")`), never `IsInRole`.
   - Upload needs `documents.upload` or `uploads.service`.
   - The uploads list shows everyone's with `uploads.view-all`. Without Read on the bundle, an item's **file name is hidden** ("No access to this document"); see **Decided at review**.
   - Retry is allowed to the uploader or with `uploads.retry-all`.
5. **Import service:**
   - Uploads with `uploads.service` get no ACL entry for the service.
   - Their bundle gets the service's own default group (`Authentication:ServiceDefaults`: client id → group id) with Read, or else the system default group. If there is neither, the upload is refused with 409 "No default access is configured for this service", so a document nobody can see is never created.
   - Searching, viewing, bundle and rendition endpoints answer 403 for services.
   - The uploads list and status endpoints show a service only its own uploads, without file names of bundles it can't read (it can read none).

**Done when (slice 2):**
- Pure tests: `DefaultRoles` and permission unions.
- API tests (`ScriniumApiFactory`):
  - a configuration mapping can't be deleted;
  - `roles.manage` is required to change mappings;
  - an admin sees and retries everyone's uploads, without file names where they have no Read;
  - a person without Contributor can't upload;
  - the Import service can upload and read its own job's status, gets 403 on search, viewing and renditions, and gets no ACL entry;
  - an upload from a service without a default answers 409.
- A container test covers the role mapping tables.
- Definition of done passes, container tests included.

## Slice 3: SEC-1, permission levels

1. **Model:**
   - `Acl` gets `Level` (`AccessLevel`: Read = 1, Write = 2, Delete = 3, Manage = 4), `Source` (`AclSource`), `SourceRuleId` (null until SEC-5), `CreatedAt` and `CreatedBy` (principal).
   - Unique index on (`ResourceId`, `PrincipalToken`); one migration.
   - Pure `AccessDecision` (Core): `LevelFor(entries, callerTokens)` gives the highest level the caller holds, or none; `Allows(level, required)`. Tested without mocks.
2. **Checks:**
   - Reading (search filter, `BundleReader`, renditions): any entry (Read or more). Not visible still answers 404, never 403.
   - Uploading into an existing bundle (`DocumentIngestionService`, the `bundleId` form field): Write.
   - `SheetHierarchyService` promote and move: Write on every bundle involved.
   - ACL changes: Manage on the bundle, or `access.manage-any`.
3. **Upload defaults** (decision 10, slice 2 for services): the uploading person → Manage (`UploadDefault`); the system default group (`Access:DefaultGroup`, provider + group id) → Read (`UploadDefault`). Dev default: `scrinium-users`.
4. **ACL API** (`AccessEndpoints`):
   - `GET /api/bundles/{id}/access` → entries (`principalId`, `kind`, `displayName`, `level`, `source`, `createdAt`). Needs Manage or `access.manage-any`. Others keep the summary counts (UI-14).
   - `PUT /api/bundles/{id}/access` with the full list → replaces the entries whose source is `Person`. Other sources are kept unless listed explicitly with a new level or removed by `principalId`. Refuses removing the last Manage entry (409) and principals that don't exist (400).
   - The change, its `BundleIndexed` and its audit event commit in one transaction.
   - `GET /api/principals?query=&kinds=user,group&limit=20` → the picker. Needs Manage on some bundle or `access.manage-any`.
   - `POST /api/principals/groups` with provider and group id → registers a group nobody has signed in with yet. Needs the same permission.
5. **Index:** `access_tokens` holds every entry's token. Every entry includes Read, so the mapping doesn't change; only the values do.
6. **Inspector access section** (`Scrinium.Client` view model and `Scrinium.Desktop` view; copy the inspector's existing sections):
   - People with Manage see the list (name, kind, level, source) and can add a person or group (picker with search, or "Add group by id"), change a level and remove an entry. Entries from `UploadDefault` show their source; the last Manage entry can't be removed (button disabled, tooltip says why).
   - Others see the summary, as today.
   - Enable `AccessListSection` and remove `PlannedFeatures.AccessList`.

**Done when (slice 3):**
- Pure tests for `AccessDecision`.
- Service and API tests:
  - Write needed to upload into a bundle and to promote or move;
  - Manage needed to read or change the ACL;
  - the last Manage entry can't be removed;
  - an ACL change sends `BundleIndexed` in the same transaction;
  - the upload defaults for a person and for the default group;
  - entries with other sources are kept on `PUT`.
- Container tests: the unique index, the migration, and a search before and after an ACL change on OpenSearch (`user` loses a document when `scrinium-users` is removed).
- View model tests and `MainWindowTests` for the access section with real clicks.
- A live check `access` (new; copy `ThumbnailStripCheck`): `admin` uploads, removes `scrinium-users`, signs in as `user`, and confirms the document is gone from search and its page answers 404. Then `admin` adds `user` with Read and `user` finds it again. Screenshots looked at.
- Definition of done passes, container tests included.

## Slice 4: AUDIT-0, who did it

1. **Model:** `OutboxMessage` gets:
   - `ActorPrincipalId` (GUID; the service principal for machines);
   - `ActorKind` (`User`, `Service`, `System`);
   - `OccurredAt` (from `TimeProvider`; `CreatedAt` stays the enqueue time);
   - `ClientId` (`azp`, null for system work);
   - `IpAddress` (null for system work).

   One migration.
2. **Origin** (`IRequestOrigin`, scoped): built from `ICurrentPrincipal` and `HttpContext`. ASP.NET's forwarded headers trust `X-Forwarded-For` only from `Network:KnownProxies` (empty in dev). Background work (Worker, processing worker, startup tasks) uses a `SystemActor` with its own service principal per process (`System`).
3. **Every write path** passes the origin into the message it enqueues, in the same transaction:
   - uploads, retries, attaching sheets;
   - promote and move;
   - ACL changes and role mapping changes;
   - everything the processing worker writes.

   Constructing an `OutboxMessage` without an actor no longer compiles: the constructor requires it.

**Done when (slice 4):** repository and service tests show the actor, kind, time, client id and IP on each kind of event; the forwarded-headers test shows an untrusted `X-Forwarded-For` is ignored; container tests cover the migration; the Definition of done passes, container tests included.

## Out of scope

- SCIM (SEC-7), DPoP (SEC-9), a membership adapter other than Keycloak's (SEC-10), the web BFF (SEC-11), `GET /api/auth/providers` and a second provider in dev (SEC-12).
- Desktop sign-in through the system browser (SEC-8) and keeping the session across restarts (UI-8). The desktop keeps its current sign-in dialog and in-memory tokens in POC-3.
- Tag rules and "apply to existing documents" (SEC-5); tags at upload (IMPORT-2); source metadata on upload (ING-9).
- The role mapping and custom roles screens (UI-22): POC-3 has the API only.
- Delete endpoints (RET-1), the audit log and its screen (AUDIT-1, AUDIT-2), emergency access, legal hold.
- `Scrinium.SearchBenchmark`: its synthetic tokens are unaffected.

## Decided at review (the user, 2026-12-22)

Choices this spec made beyond the access design; the user accepted all of them. Don't revisit:

1. **Every signed-in person has User** without a mapping, so anyone the provider lets in can search what ACLs give them, and nothing more. The alternative is requiring a mapping even for User: stricter, but a forgotten mapping locks people out.
2. **Role mappings from configuration and from admins.** Configuration entries (the bootstrap admin, dev defaults, service accounts) are read-only; admins add the rest through the API, and UI-22 later gives that a screen.
3. **Admins see everyone's uploads but not file names** of documents they can't read. File names often contain names or other personal data, and the System administrator role must not read content.
4. **A service upload without any default group is refused** (409) rather than creating a document nobody can see.
5. **Fail closed when the membership source is down:** 503 with `Retry-After`, never stale memberships.
6. **Token format** `u_` / `g_` / `r_` + GUID, so the summary can count kinds without a database lookup.
7. **Keycloak realm roles `document:*` are removed;** Scrinium's own roles replace them.
8. **The desktop's system-browser sign-in is a later item** (SEC-8), not POC-3. The user replaced the 2026-12-17 in-app dialog decision with it; see Out of scope.

## Decided during build

### Slice 1 (2026-12-22)

1. **Keycloak can't put group ids in the token** (checked on the running Keycloak 26.8.3 through `/admin/serverinfo`). The Group Membership mapper (`oidc-group-membership-mapper`) offers only `claim.name` and `full.path`: it writes group names or paths, never ids. The User Attribute mapper's `aggregate.attrs` option copies group *attributes*, so ids would have to be typed by hand into each group as an attribute, which is a second copy of the id, not Keycloak's own. Decision 9 applies: `KeycloakMembershipSource` reads `GET /admin/realms/{realm}/users/{id}/groups?briefRepresentation=true` (pages of 100) as the `scrinium-membership` client, caches groups for 60 s per user and its own token until 30 s before expiry, signs in again once on a 401, treats 404 as no groups, and turns any other failure into `MembershipUnavailableException` (503 with `Retry-After: 30`). Keycloak 26.8 accepts a token on its admin API only when the token's audience holds that realm's admin API URL (debug log: "Expected audience not available in the token"); the client gets it from Keycloak's built-in `kc-admin-api` client scope, which the realm file lists among its default scopes. Without it every admin call answers 401, even with `view-users`.
2. **Uploaders are `Identity` GUIDs** (`IngestionJob.UploadedBy`, `Sheet.UploadedBy`, `Bundle.CreatedBy`), with no foreign key to `Principals`, so a document never blocks removing a principal. The migration changes the old `varchar` columns with `USING` the empty GUID: no data is kept.
3. **The uploader always sees their own upload** in the Processing list and its status, even without a token on the bundle (`UploadViewer`); that replaces "bundle gone → uploader only". The file name is shown only when the caller can read the bundle (`UploadListEntry.CallerCanRead`); hiding it is wired in slice 2.
4. **A token without its subject claim doesn't authenticate (401)**, instead of the old 403: without a subject it names nobody. Services (a client id in `ServiceClients`) need no user subject; they resolve to a `Service` principal by `azp` and hold no tokens, so they get 403 on reading endpoints.
5. **The principal cache keeps its own expiry**, checked against `TimeProvider` (the memory cache has its own clock), so a token's cached result ends at its `exp` (fallback 5 min).
6. **The document generator acts with the `scrinium-users` group token** (fixed id `…a02`): it is a dev tool writing straight to the database as the service principal `scrinium-document-generator`, and services hold no tokens of their own.
7. **Until slice 3, a new bundle's ACL is all of the uploader's tokens** (`u_` and each `g_`), as before with the old tokens; slice 3 replaces this with the upload defaults (decision 10). *Superseded in slice 2, item 1.*
8. **The membership client secret** is a dev default in the realm file, `.env.example` and `.env` (`SCRINIUM_MEMBERSHIP_CLIENT_SECRET`); `up.ps1` stores it as the API's user-secret `Authentication:Providers:0:Keycloak:ClientSecret`. Startup validation stops the API when it is missing.
9. **Realm:** realm roles are removed entirely (nothing reads them); the `role` and `department` mappers are gone; tokens keep only the audience mapper. `scrinium-import-dev` (secret `scrinium-import-dev-only`) is in place for slice 2. Inbound SCIM is a Keycloak feature flag that the dev stack doesn't enable (`docker-compose.yml` sets no `KC_FEATURES`).
10. **Open for slice 4:** retrying an upload and uploading into an existing bundle enqueue no outbox event today, so AUDIT-0 has no actor to record for them without new event types.


### Slice 2 (2026-12-22)

1. **Upload defaults came forward from slice 3** (decision 10's tokens, not yet its levels): the Import service rules need a default group, so a person's upload already grants only `u_<uploader>` and the system default group (`Access:DefaultGroup`, `UploadDefaults.For`), and a service's grants only its own default group (`Authentication:ServiceDefaults`) or else the system default. Slice 3 adds the levels (Manage for the uploader, Read for the group). With no default group at all, a person's upload is private to them and a service's is refused (409).
2. **`AccessSetupService`** (hosted service) creates the five role principals if missing, resolves each configured target (group by provider group id, service by client id), makes the `Configuration` mappings match `Authentication:RoleMappings` (`SyncConfigurationAsync`), and fills `AccessDirectory` (role principal ids, default groups). An admin mapping that the configuration later lists becomes a configuration one; configuration rows no longer listed are removed; admin rows are kept.
3. **Validation** (`ScriniumAuthenticationValidation`) stops the API when a role mapping or service default names an unknown provider, a client id outside the provider's `ServiceClients`, an unknown role, the User role, or neither/both of `GroupId` and `ClientId`.
4. **Role tokens:** a caller's tokens include `r_<role principal>` for each of their roles (User included for people), as slice 1 planned; roles are never written onto an ACL.
5. **`RoleMappingChanged` has no consumer yet** (`OutboxSubscriptions` maps it to none), so it is delivered to nobody and retention deletes it like any finished message; AUDIT-1 subscribes later.
6. **The admin API** answers 400 for an unknown role, for User, and for a principal that is missing, unknown or not a group or service; 409 when the pair exists; 201 with the mapping. A new role takes effect at the member's next token (the principal cache keys on the token).
7. **Unreadable uploads:** the API sends `fileName: null` and `canRead: false`; the desktop shows "No access to this document" and the timeline's Open is off for them.
8. **SQLite can't order by `DateTimeOffset`**, so `RoleMappingRepository.ListAsync` orders its few rows in memory (found by the API tests).

### Slice 3 (2026-12-22)

1. **Uploading into a bundle the caller can't see answers 404** (`KeyNotFoundException`), as reading does; a bundle they see with Read only answers 403. Before slice 3 both answered 403.
2. **"Last Manage" applies only to a bundle that has a Manage entry.** A bundle with none (e.g. one given only Read to a group by `access.manage-any`) can still be edited by someone with `access.manage-any`; the edit is refused only when it would remove the last Manage entry that exists.
3. **The audit event is `BundleAccessChanged`**, written with `BundleIndexed` in the change's transaction, only when the list really changed. Like `RoleMappingChanged` it has no consumer yet (AUDIT-1 subscribes).
4. **The change takes the bundle's row lock** (`BundleRepository.LockAsync`), so two edits can't both remove "the other" Manage entry; a container test runs two at once.
5. **`PUT` semantics in the client:** every change (level, add, remove) is saved at once by sending the whole list; removing an `UploadDefault` entry names it in `remove`, a `Person` entry is just left out. A refused change shows the API's message and reloads the list, so a refused level springs back. The Access tab's summary sentence follows each saved change.
6. **Group registration takes the provider as optional**; without one it is the only configured provider (400 when there are several).
7. **Promote copies the source bundle's entries** with their levels and sources, created now with no creator (it is a system copy, not a person's choice).
8. **The sample document generator** gives the users group Write, so the generated set stays editable by its users.
9. **The live check runs as the window's user with a second dev user as the witness** (`SCRINIUM_LIVE_WITNESS_TOKEN`, set by `ui-live-check.ps1`: `admin` for a run as `user`, `user` for `-User admin`). The window's user uploads, removes `scrinium-users`, and the witness loses the document (search, details and page 404); adding the witness with Read through the picker brings it back. `admin` holds `access-admin`, so it may manage any document's access but still sees only what its tokens allow.

### Slice 4 (2026-12-22)

1. **The actor is fetched, not passed:** services and repositories that queue events take an `IRequestOrigin` (`GetActorAsync`) in their constructor, so method signatures stay as they were. The API registers `HttpRequestOrigin` (scoped); the Worker, the processing worker and the document generator register `SystemRequestOrigin` (`AddSystemRequestOrigin`). Only `AddIndexMessagesForAllAsync` (the rebuild) takes the `Actor` as an argument, from `SearchIndexRebuilder`'s origin.
2. **System principals** are service principals with no issuer and the process's client id (`SystemProcesses`: `scrinium-system-api`, `-worker`, `-processing`; the generator keeps its own client id). `SystemRequestOrigin` resolves the row the first time it is needed and keeps it; a failed lookup is tried again. The API outside a request (startup tasks) and before a principal is resolved uses its own.
3. **No foreign key** from `OutboxMessages.ActorPrincipalId` to `Principals`: the record outlives the principal (AUDIT-1 copies it into the audit log).
4. **`OccurredAt` vs `CreatedAt`:** `OccurredAt` is when the actor did it, from its `TimeProvider`; `CreatedAt` keeps its meaning as the queue time that deliveries are claimed by. They differ only for sheet events: queued at the upload's instant (as before) but attached later by the processing worker, which is their actor.
5. **Forwarded headers:** ASP.NET trusts every proxy when both of its trust lists are empty, so with no `Network:KnownProxies` (dev) the API reads no forwarded header at all, and otherwise only `X-Forwarded-For` from the listed addresses (loopback is no longer trusted by default). `ForwardedHeadersTests` shows both, found by its first run.
6. **`Actor` rules:** system work has no client id or address (the constructor refuses them); a client id is cut to 255 characters; an address longer than 64 is refused. A request from a principal that is neither a person nor a machine is an error.
7. **No new events:** uploads through the job queue and retries still queue no outbox event (their sheets' events come from the processing worker, as the system actor). The uploader is on the job and the sheets; AUDIT-1 decides whether uploads get an event of their own.
