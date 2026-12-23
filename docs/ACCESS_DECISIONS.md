# Access token decisions (pending merge)

Decided with the user on 2026-12-22, in a session held apart from the repository while POC-2 was in progress. **Everything in this file counts as decided** (the user, 2026-12-22): decisions 1 to 8, and in P1 to P3 the recommended option of each point. Only the questions listed under "Still open" have no decision yet. This file only keeps the decisions until they are merged, once the POC-2 session has finished. **To merge:** apply the "What it changes" lists to `docs/ARCHITECTURE.md`, `PLAN.md` and the POC-3 spec (`docs/tasks/POC-3.md`, not written yet), then delete this file. Nothing in the code has been changed yet.

**Background.** Today the API builds principal tokens from JWT claims (`AccessTokens.FromClaims`: `user_<sub>`, `role_<role>`, `dept_<department claim>`). These tokens are stored in `Acls` and copied onto every sheet as `access_tokens`. The dev realm issues access tokens that last 3600 s. Scrinium will need to work with other OIDC identity providers besides Keycloak, such as Entra ID and Okta (ARCH-4).

## Decisions

### 1. The API trusts a list of OIDC issuers

The API accepts tokens from a configured list of OIDC issuers. Keycloak is one entry in that list, not a requirement. A customer can still put Keycloak in front of their own provider as a broker; then Keycloak is the only issuer the API sees.

- **Why:** customers on Entra ID, Okta and similar can sign in directly, without running Keycloak just for Scrinium (avoids lock-in, ARCH-4). Each Keycloak deployment is also one more internet-facing system holding credentials. Brokering still works, so no option is lost.
- A token whose `iss` is not configured is refused with 401. Each issuer's signing keys come from its own OIDC discovery document and JWKS.

### 2. ACLs and the index store internal principal ids

A `Principals` table maps each external identity to an internal Scrinium GUID: users by (issuer, subject), groups by (issuer, group id). ACL rows and `access_tokens` hold only internal tokens, e.g. `u_<guid>`, `g_<guid>`, `r_<guid>`. The exact token format is settled in the POC-3 spec.

- **Why:** this is the one choice here that changes stored data, so it is the expensive one to change later.
  - Ids from different providers can't collide.
  - A renamed group or a change of provider updates only the mapping. No ACL row changes and nothing is re-indexed. This covers D20 (stable group ids) and ARCH-4.
  - The index holds GUIDs, not user or group names.
- When the same person exists in two providers, an admin links both identities to one principal. Nothing links them automatically.

### 3. A user's identity is (issuer, subject); claims are set per provider

Each provider has a configuration entry:
- issuer and discovery URL;
- audience;
- the subject claim(s): `sub` for most providers, `tid` + `oid` for Entra, whose `sub` differs per application;
- the display name and email claims, used for display only;
- the allowed signing algorithms;
- the membership source (decision 4);
- for Entra multi-tenant apps, the allowed tenant ids.

Rules:
- **Never use email as an identity**, and never link accounts by matching email. Email changes, gets reassigned, and in some providers is unverified or editable by the user. The "nOAuth" account takeovers with Entra multi-tenant apps came from exactly this.
- **Validate tokens strictly** (RFC 8725, RFC 9068):
  - only RS256 or ES256 (`ValidAlgorithms`), never `none` or HS*;
  - `exp` is required;
  - `ClockSkew` is about 30 s (the .NET default is 5 min);
  - each API has its own audience;
  - check `typ: at+jwt` where the provider sets it.
- The Worker and the processing worker sign in as separate client-credentials clients with only the scopes they need.

### 4. Group membership: claims now, SCIM before the first real deployment, adapters only when needed

Scrinium keeps its own memberships table. Each source of membership writes to that table, and authorization reads only the table. Each provider entry names its source:

1. **Claims (now, POC-3).** On each new token, the API writes the token's groups into the memberships table. This works with any OIDC provider.
2. **SCIM 2.0 (RFC 7643/7644), before the first real deployment.** The provider pushes users and groups to a Scrinium SCIM endpoint. Entra ID, Okta, OneLogin and Ping offer this as a standard feature. When someone is removed from a group, Scrinium learns within seconds to minutes. The endpoint accepts writes from outside, so it needs its own credential per provider, rate limits, audit and tests.
3. **Adapters (future, only when a specific provider needs one).** Scrinium pulls membership from a provider's own API, for providers that send no SCIM. Today that would mean Keycloak's admin API. There is no Microsoft Graph adapter, because Entra sends SCIM.

Conditions on using claims, to go into the POC-3 spec:
- Authorization reads the memberships table, never the claims directly. That way SCIM can be added later without changing anything downstream.
- Access tokens last about 5 minutes. A user removed from a group then loses access within about that time; Keycloak and Entra re-read membership when a token is refreshed.
- Tokens carry group **ids**, not names (D20). Entra puts object ids in tokens by default. Keycloak's built-in group mapper emits names or paths; SEC-3 checks whether ids are possible without a custom mapper. If they are not, the POC needs a small custom mapper.
- Each new token **replaces** the user's memberships; it never only adds to them. An earlier sign-in's list must never stay in effect.
- An Entra group overage (`hasgroups` or `_claim_names` in place of the group list) is detected and refused with a clear error. It is never read as "member of no groups".

Known limits while only claims exist:
- Removing someone from a group takes effect only when their token is refreshed.
- Scrinium learns that a group exists only after one of its members signs in, so admins can't choose a group nobody has used yet. For the POC, admins enter the group id by hand, or groups are seeded from the dev realm.
- People who stop signing in keep stale membership rows. These grant nothing, but member lists can be out of date.

**Keycloak and SCIM today** (searched 2026-12-22):
- Keycloak can **receive** SCIM: the SCIM API arrived as a preview in 26.7 (July 2026) and became supported in 26.8; one source says it is on by default from 26.8.
- Keycloak has **no built-in outbound SCIM client**, which is what Scrinium needs. Pushing users and groups out today needs a third-party plugin inside Keycloak; the Keycloak team says an outbound client is in progress.
- So Keycloak deployments use claims. If Keycloak ships the outbound client before a real deployment uses Keycloak for membership, Keycloak moves to SCIM and no adapter is needed. Otherwise the adapter is built then.
- Sources: [SCIM as an experimental feature](https://www.keycloak.org/2026/04/scim-as-experimental-feature), [SCIM survey feedback](https://www.keycloak.org/2026/02/scim-support-survey-feedback), [26.7.0 released](https://www.keycloak.org/2026/07/keycloak-2670-released), [26.8.0 release notes](https://github.com/keycloak/keycloak/blob/main/docs/documentation/release_notes/topics/26_8_0.adoc).

### 5. Roles are defined in Scrinium and mapped from provider groups

Scrinium defines its own roles, e.g. Reader, Editor, Records admin, Auditor; defaults come pre-made. Admins map provider groups onto these roles in Scrinium's settings. SEC-1's permission levels are granted to Scrinium roles and groups.

- **Why:** providers disagree on what a role is. Keycloak has realm and client roles, Entra has app roles and groups, Okta mostly has groups. This also follows the existing decision "Scrinium manages permissions, not users", and lets the whole access model be audited in one place.

### 6. Client sign-in and token handling

- **Lifetimes:** access tokens last about 5 minutes. Refresh tokens rotate on every use, with an idle timeout of about 15 to 30 minutes (HIPAA automatic logoff, §164.312(a)(2)(iii)).
- **Desktop:** authorization code + PKCE (S256) through the system browser (RFC 8252). The refresh token is kept in OS secure storage: DPAPI on Windows, Keychain on macOS, libsecret on Linux. Never in a settings file.
- **Web (WASM):** a backend-for-frontend (BFF) holds the tokens, and the browser gets an HttpOnly, Secure, SameSite cookie with CSRF protection. No token ever reaches the WASM code (IETF *OAuth 2.0 for Browser-Based Apps*).
- **Sign-in settings:** clients read them from the API, e.g. an unauthenticated `GET /api/auth/providers` returning issuer, client id and scopes. None are built into the clients. With several providers, the sign-in screen offers a choice or picks one from the email domain.
- **Password grant:** dev only (forbidden by RFC 9700). The `scrinium-dev` client keeps it for scripts.
- **Logout and revocation:** accept OIDC Back-Channel Logout and Shared Signals (CAEP) where a provider offers them, as extras on top of short-lived tokens, not as requirements.

### 7. DPoP later, before the first real deployment

Sender-constrained tokens (DPoP, RFC 9449) are a hardening item. Providers support DPoP unevenly; Entra mostly does not for this case. Short lifetimes plus the BFF already cover most of the risk. Accepting DPoP-bound tokens is additive, so no stored data depends on it.

### 8. Other decisions

- **No hidden admin bypass.** Admin access is an explicit ACL entry like any other. A break-glass path, if added, is time-limited, needs a stated reason and is always audited (AUDIT-1).
- **Restrictions ("only the licensed group", SEC-5)** are computed into each bundle's effective Read tokens in PostgreSQL, so the search keeps a single `terms` filter. The fallback, if computing them proves awkward, is a separate `required_tokens` field. The POC-3 or SEC-5 spec decides.
- **The `department` claim goes away:** departments become provider groups (decision 4). Until then, confirm that users can't edit it in their Keycloak account console. A value a user can edit must never become a token.
- **Keycloak's inbound SCIM API:** turn it off unless Scrinium uses it, since one source says it is on by default from 26.8. When pinning the dev stack's Keycloak version, check CVE-2026-116470, reported as SCIM user listing returning every user's personal data without a per-user permission check.

## Decided from the recommendations (P1 to P3)

These started as recommendations; the user accepted them on 2026-12-22. In each point, the option marked "Recommended" is the decision, and the other options are kept as rejected alternatives with their reasons.

### P1. System roles

**Document permissions and system roles are different things:**
- **Document permissions** (SEC-1: Read / Write / Delete / Manage) are granted per bundle on its ACL. They answer "may this person see or change this document?"
- **System roles** (decision 5) say what someone may do in Scrinium as a whole.

A role never grants access to document content by itself (decision 8). Even a Records manager sees a document only through an ACL entry.

Default roles:

| Role | Can | Can't | Comes from |
|---|---|---|---|
| **User** | Sign in, search and view what their ACLs allow, see their own uploads, set personal preferences | Anything below | Baseline |
| **Contributor** | Upload documents; becomes Manage on each new upload | — | Today any signed-in user can upload; some staff (read-only clerks, external reviewers) shouldn't |
| **Import service** (machines only) | Upload documents; read the status of its own uploads; later, set allowlisted tags and types and submit source metadata | Get any access to what it uploads; search, view or edit | Decided 2026-12-22, P3 point 11 |
| **Records manager** | Document types, record types, fields, tags; retention policies; legal holds; approve purges | Change who has access; read the audit log | POC-5, POC-7, RET-1, LATER-1 |
| **Access administrator** | Map provider groups to roles; tag access rules (SEC-5); grant time-limited emergency access | Change retention; erase audit entries | Decision 5, SEC-1, SEC-5, UI-22 |
| **System administrator** | System health, index rebuild, outbox dead letters, import sources; see and retry everyone's uploads | Read document content; change access or retention | ADMIN-1, API-2, ING-8 |
| **Auditor** | Search and export the audit log | Change anything; open documents (sees who opened which document, not its pages) | AUDIT-1, AUDIT-2 |
| **Exporter** | Export search results as CSV | — | EXPORT-1 |
| **Workflow designer** | Create and edit workflow rules | — | LATER-2; later, since rules can change access |

Also needed:
- **Service roles** for machines, never people: ingestion worker, search indexer, processing worker, and one SCIM provisioner per provider.
- **Scoped administration** (D7): rights attached to one tag, e.g. "may apply or remove the Cardiology tag". These belong to a tag, not to the whole system, so they are not in the role list.

Design recommendations:
- **The code checks permissions, not role names.** A role is a named set of fine-grained permissions (`settings.tags.edit`, `audit.read`, `retention.hold`, …). Customers can build their own roles without a code change, and renaming a role breaks nothing. The roles above are pre-made defaults.
- **Keep duties separate (HIPAA, SOC 2):**
  - the person who runs the system can't read documents;
  - the person who manages access can't change retention or hide audit entries;
  - the auditor can't change anything;
  - nobody can edit or delete audit entries.

  A small customer may give one person several roles, but that is then a deliberate choice.

Still open (no recommendation was made, so no decision yet):
- ~~Is **Contributor** a separate role?~~ **Decided 2026-12-22: yes, a separate role.** The user also expects future services (daemons that watch a source and push new documents) to get service accounts that may do nothing but upload. See P3 point 11.
- Is **legal hold** part of Records manager, or a separate role for legal or compliance staff?
- Does **emergency access** exist? If so, who may grant it, and does it need a second person's approval?
- Does the **Auditor** see document titles and numbers in the log? That's metadata, which can itself be sensitive, e.g. a patient name in a title.

### P2. Tag rules for documents tagged before the rule existed

**Example:** an access administrator adds the rule "a bundle tagged FakeTag grants **Read** to the group Compliance Reviewers", and Maria is a member. The flow:

1. A bundle gets FakeTag, which records a `TagAdded` event.
2. The rule adds the ACL entry (bundle, `g_<group guid>`, Read, source: the rule).
3. PostgreSQL recomputes the bundle's effective tokens, and `BundleIndexed` re-indexes its sheets.
4. Maria's search filter includes the group token, so she finds the bundle.

On `TagRemoved`, only the entries whose source is that rule are removed; entries added by hand stay. The identity mappings never mention a tag: a new tag needs only a new rule.

**The problem:** D7 says rules fire only on tag events, never retroactively. If FakeTag is already on 5,000 bundles when the rule is created, Maria sees none of them, only bundles tagged after the rule existed. Admins will likely find this surprising.

Options:
1. **Keep it as is.** Rules apply only from now on. Clear and cheap, but surprising.
2. **Recommended: an explicit "apply to existing documents" action** when a rule is saved.
   - It shows how many bundles it affects, runs in the background through the outbox, and is audited as one bulk ACL change.
   - The same action applies when a rule is removed or narrowed: offer to take away the access it granted on existing bundles.
   - The cost is a bulk re-index (D8's reason for making rules not retroactive). At 1 to 10 sheets per bundle, 5,000 bundles is roughly 25,000 index documents, minutes at most.
   - D7's default stays: nothing changes silently.
3. **Check tag grants at search time** ("or tagged FakeTag" in the filter) instead of copying them into ACLs.
   - Old bundles are covered instantly, without re-indexing.
   - But it changes D7 and D8, every access check then has two mechanisms (ACLs and tags), and "who can see bundle 1042?" becomes harder to answer for audits and for viewing pages. Not recommended.

**Who may do what:**
- Creating or changing a tag rule, and running "apply to existing", needs the Access administrator role.
- Adding or removing an access-granting tag on a document needs Manage or that tag's own right, not just Write (the existing tag decision). Otherwise anyone with Write could show a document to a group, or hide it from one, just by tagging it.

### P3. Decisions for the POC-3 spec

POC-3 contains SEC-3 (group ids), SEC-1 (permission levels and ACL sources) and AUDIT-0 (who did it on every event). Decisions 1 to 8 cover who someone is and which groups they belong to. The points below cover what they may do. In each point the recommended option is the decision.

**0. The first admin of a new deployment.** Signing in is already solved: the provider comes from the deployment's configuration, not the UI, and on a first visit the API creates the user's principal and writes their groups. What's missing is the first admin. Roles come from mappings, only an Access administrator can create mappings, and a fresh deployment has none. The same lock-out happens if the last admin mapping is deleted.
- **Recommended: a bootstrap admin group in the deployment configuration**, named by issuer and group id. It always has Access administrator and System administrator.
  - The UI shows this mapping as read-only ("set by configuration"), and nobody can delete it there, so admins can never be locked out. Changing it needs access to the deployment itself.
  - It names a group, not a person, so the customer's IT decides who is in it.
  - The bootstrap admin still can't read documents (decision 8), and changes to role mappings are audited.
  - In dev, the realm imports a group `scrinium-admins` with a fixed id (Keycloak's realm import keeps ids given in the JSON). Its member is the dev user `admin`, and the dev configuration points at that id.
- Rejected:
  - **A one-time setup code written to the log** (as Jenkins and Grafana do): the code sits in logs, and it doesn't solve later lock-outs.
  - **The first person to sign in becomes admin:** whoever reaches a new deployment first would own it.

**1. Keycloak group ids.** SEC-3 checks whether Keycloak's built-in mappers can put group ids in the token. As far as we know, the group mapper emits only names or paths. If so, an adapter is needed now, because Keycloak is the dev provider.
- **Recommended: a small Keycloak admin-API adapter now.** It's C# in this repo, cached, and the same adapter Keycloak would need later anyway.
- Alternatives:
  - a custom protocol mapper: Java code built and deployed into Keycloak;
  - group paths in dev only, which breaks a group's grants when it is renamed. D20 forbids that.

**2. Who gets access to a new upload.** Today the new bundle's ACL gets all the uploader's tokens: their user, every role and their department (`DocumentIngestionService.cs`, where it calls `SetAllowedAccessTokens` and `_aclRepository.AddAsync`). Every dev user has role `user`, so every upload is effectively visible to everyone.
- **Recommended:**
  - the uploader gets Manage;
  - one configurable default group (e.g. "All staff") gets Read; without one, the bundle stays private to the uploader;
  - roles are never copied onto an ACL;
  - SEC-5 later replaces the default group with the default tag.

**3. How the levels relate.**
- **Recommended:** cumulative, Read < Write < Delete < Manage; each level includes the ones below it.
- There is one entry per principal per bundle, which fits the planned unique index on (`ResourceId`, `PrincipalToken`).
- Every entry then includes Read, so every ACL token is indexed. That replaces "only Read tokens are indexed".

**4. Delete in POC-3.** The POC finish line names Read / Write / Manage; D6 has four levels.
- **Recommended:** Delete goes into the model and the checks now, because adding a level later would migrate every ACL row. There is no delete endpoint until RET-1.

**5. Roles in POC-3.** API-2 (being built in POC-2) shows admins everyone's uploads, probably by checking a role name today.
- **Recommended:**
  - build the role and permission model (P1: code checks permissions, roles are named sets);
  - ship the defaults needed now: User, Contributor (if it's a separate role, P1's open question), System administrator (everyone's uploads, retry) and Access administrator (ACLs on any bundle, role mappings);
  - convert API-2's check to a permission;
  - add other roles with their features.

**6. A UI for editing access in POC-3.** The POC finish line includes "control who may see and change each one", but POC-3 lists no UI item.
- **Recommended:** POC-3 ships the API and an access section in the inspector: list the entries, add or remove a person or group, set the level.
- The person or group picker reads the `Principals` table. With claims, it lists only people and groups seen at sign-in; typing a group id covers the rest until SCIM.

**7. What AUDIT-0 records.**
- **The actor:** the principal GUID, not `sub` (decision 2). Machines get service principals.
- **"From where":** the client id (`azp`) and the IP address. Behind a reverse proxy, trust `X-Forwarded-For` only from known proxies. An IP address is personal data, so store it with the audit log's retention in mind.

**8. The last Manage entry.**
- **Recommended:** refuse removing the last Manage entry of a bundle. An Access administrator can always repair a bundle's ACL.

**9. ACL entry sources.** The values: set by a person, by an upload default, by a tag rule (with the rule's id), or by the system.

**10. What from decisions 1 to 8 lands in POC-3.**
- **Recommended for POC-3:**
  - the `Principals` and memberships tables;
  - per-provider configuration, with one Keycloak entry;
  - the bootstrap admin group (point 0);
  - strict JWT validation;
  - removing `dept_` and the `department` attribute;
  - access tokens of about 5 minutes.

  All of these change stored data or the token shape, so they're cheapest now.
- **Later:** the web BFF, DPoP, SCIM and `GET /api/auth/providers`.

**11. Contributor and upload-only services** (decided 2026-12-22). The user expects future services (daemons that watch a source, such as a fax line, and push what arrives) to have service accounts that may do nothing but upload. Point 2 gives the uploader Manage, which would give such a service Manage on everything it has ever imported. So:
- **Two roles:**
  - **Contributor** (people): upload; the uploader gets Manage on the new document (point 2).
  - **Import service** (machines, client-credentials accounts): upload only. No ACL entry for itself, no search, no viewing, no editing.
- **Access to what a service uploads:** each service account has its own configured default group (e.g. fax monitor → Front desk), falling back to the system default group. SEC-5's tag rules replace this later. The ACL entry's source is the upload default (point 9).
- **Status:** a service may read the status of its own uploads (stages, failure reasons), never their content, pages or thumbnails. Then it can report failures or retry.
- **Tags and document type:** not in POC-3. Later, each service account gets an allowlist of the tags and types it may set, because tags can grant access (SEC-5).
- **Source metadata (the user's addition):** a service may also submit facts about where a document came from, e.g. the sending party's fax number, the receiving line, or the time received. These may be the only record of those facts, so they must be kept.
  - They are stored with the upload as **provenance**: recorded as received, attributed to the service account, not editable afterwards (a correction is added beside them, never written over them).
  - They grant no access and never feed access decisions. Who may see them follows the document's ACL, because values such as a fax number can be personal data.
  - They can be searchable. Whether they live as LATER-4 key/value pairs, FIELD-1 typed fields or a provenance record of their own is for that item's spec.
  - Not in POC-3; a new PLAN item.
- **In POC-3:**
  - the Import service role;
  - no ACL entry for a service uploader;
  - the per-service default group;
  - reading the status of its own uploads;
  - a dev service account (client-credentials client) so a test can show it can upload but not search or view.

**12. Dev realm groups** (decided 2026-12-22):
- a new group `scrinium-users` holds both dev users and is the dev default upload group (point 2), so `user` and `admin` see each other's uploads;
- `engineering` and `finance` stay as test groups for access checks;
- every group gets a fixed id in the realm JSON. A live check can remove `scrinium-users` from a document and confirm `user` no longer finds it.

**13. Session lengths** (decided 2026-12-22):
- access token **5 minutes**;
- idle timeout **30 minutes** (signed out after 30 minutes without activity);
- maximum session **10 hours** (one working shift, then sign in again).

In the dev realm: `accessTokenLifespan` 300, `ssoSessionIdleTimeout` 1800, `ssoSessionMaxLifespan` 36000, with refresh token rotation.

**Affects UI-29 (POC-2):** the status bar's "Session renews in …" is computed from the access token's expiry. With 5-minute tokens it would always read under 5 minutes. It should show when the session ends (idle or maximum time, from the refresh token), or just "Signed in". If POC-2 ships it unchanged, POC-3 fixes it.

**Not needed for POC-3:** P2 waits for SEC-5. The emergency-access, legal-hold and Auditor questions from P1 wait for their features.

## Also to do on merge: rename the dev users to `admin` and `user`

Today the dev realm has two users, `devadmin` / `devpass` and `devuser` / `devpass`. The user decided (2026-12-22) to rename both:

| Today | Becomes | Role in dev |
|---|---|---|
| `devadmin` / `devpass` | **`admin` / `password`** | Member of the bootstrap group `scrinium-admins` (fixed id, P3 point 0), so it gets admin rights through that group, not through a Keycloak role |
| `devuser` / `devpass` | **`user` / `password`** | The ordinary, non-admin test user |

Details:
- **Both users share the password `password`**, so `SCRINIUM_DEV_PASSWORD` in `.env.example` (and the local `.env`) stays one variable; only its value changes from `devpass` to `password`.
- **The Keycloak admin console login also becomes `admin` / `password`** (the user, 2026-12-22), so one credential opens the dev systems. It's a different account in Keycloak's `master` realm and is already named `admin`; only its password changes from `scrinium-dev-only` to `password`:
  - `.env.example`: `KEYCLOAK_ADMIN_PASSWORD=password`. The local `.env` needs the same change; it isn't tracked, so it's edited by hand.
  - `docker/README.md`: the Keycloak row of the services table, and the `kcadm.sh config credentials` example.
  - Keycloak creates this account (`KC_BOOTSTRAP_ADMIN_*`) only when the `master` realm is first created, so the new password applies only after a dev stack reset (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`). That reset is needed for the realm changes anyway.
  - `POSTGRES_PASSWORD` and `PGADMIN_DEFAULT_PASSWORD` stay `scrinium-dev-only` (decided 2026-12-22). PostgreSQL's user is `scrinium`, not `admin`, and the same password is also Keycloak's database password (`KC_DB_PASSWORD`). pgAdmin has no login screen (desktop mode), and OpenSearch has no login in dev.
- **Safety.** These are dev-only defaults, which AGENTS.md allows in `.env.example`, `docker/` and the dev realm. They must never be copied into `appsettings*.json`. Production realms must not import them; a deployment's admin is created by the customer.

Files that mention the dev users or password (from a search on 2026-12-22; check again on merge):
- `docker/keycloak/import/scrinium-realm.json` (the users)
- `.env.example` (`SCRINIUM_DEV_PASSWORD`) and the local `.env`
- `docker/get-dev-token.ps1`, `docker/e2e-smoke.ps1`, `docker/seed-sample-data.ps1`, `docker/ui-live-check.ps1`
- `docker/README.md` (dev users table), `AGENTS.md`, `docs/SAMPLE_DATA.md`
- `src/Scrinium.Client/ViewModels/MainWindowViewModel.cs`
- `src/Scrinium.DocumentGenerator/Samples/SampleUploader.cs`
- Tests:
  - `tests/Scrinium.API.Tests/TestTokens.cs` and `JwtAuthenticationSetupTests.cs`
  - `tests/Scrinium.Client.Tests/` (Authentication tests, `MainWindowViewModelTests.cs`)
  - `tests/Scrinium.Desktop.Tests/MainWindowTests*.cs`
- Leave unchanged, because they record history: `docs/HISTORY.md` and the finished task specs (`docs/tasks/UI-2.md`, `UI-4.md`, `UI-12.md`, `TEST-5.md`, `docs/benchmarks/TEST-5.md`).

After the change, reset the dev stack so the realm is re-imported: `.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`.

## What it changes

### `docs/ARCHITECTURE.md`

- **Glossary, "Principal token":** tokens become internal (`u_` / `g_` / `r_` + GUID) from the `Principals` table, no longer `user_<sub>`, `role_<role>`, `dept_<group>`. `AccessTokens.FromClaims` is replaced by: resolve (issuer, subject), then read memberships from the table.
- **Glossary, new entries:** "Principal" (internal id for a user, group or role); "Identity provider entry" (per-provider configuration); "Memberships table".
- **Glossary, "Fail closed":** add the new cases:
  - an unknown issuer gets 401;
  - an Entra group overage is refused;
  - if membership can't be determined, access is denied.
- **Planned decisions, D7 row ("No containers; access and retention come from tags"):** record the "apply to existing documents" action next to "never retroactively".
- **Planned decisions, new row (P1):** system roles versus document permissions; default roles; permission-based checks; separation of duties.
- **Decisions, "Keycloak (OIDC)" row:** replace it with "Any OIDC provider from a configured issuer list (decision 1)". Keycloak becomes the dev default and an optional broker. The "realm roles and groups map directly onto `role_` and `dept_`" text goes; roles are Scrinium-defined and mapped from groups (decision 5).
- **Planned decisions, D20 row ("Group tokens use stable ids"):** settled by decision 2 (internal GUIDs keyed on the provider's group id) and decision 4 (claims now, SCIM before deployment, adapters when needed).
- **Planned decisions, "Scrinium manages permissions, not users" row:** add the role mapping (decision 5) and SCIM as how the user and group lists are read.
- **Planned decisions, new rows:**
  - decision 1;
  - decision 6 (token lifetimes, desktop secure storage, web BFF);
  - decision 7 (DPoP);
  - decision 8's "no hidden admin bypass".
- **Request flow diagram:** `AccessTokens.FromClaims` becomes "resolve principal + memberships".

### `PLAN.md`

- **SEC-3:** spell out the approach:
  - `Principals` and memberships tables;
  - per-provider configuration;
  - claims as the first membership source, under the conditions in decision 4;
  - keep the existing "check whether Keycloak can put group ids in the token".
- **SEC-1:** permission levels are granted to Scrinium roles and groups, which provider groups map onto (decision 5).
- **SEC-5:**
  - restrictions are computed into effective tokens, with `required_tokens` as the fallback (decision 8);
  - add the "apply to existing documents" action (P2) (and its reverse when a rule is removed);
  - rule editing needs the Access administrator role (P1).
- **POC-3 spec:** build in P3 points 0 to 10 as decided; they add slices (bootstrap admin, Keycloak adapter, access section in the inspector) or items.
- **SEC-1, also:** list the default roles and their fine-grained permissions, and check permissions in code, never role names.
- **UI-22:** the role mapping screen, and the custom roles screen if customers can build their own (P1).
- **ARCH-4:** the identity part of the review is answered by decisions 1 to 5. What remains per provider is a configuration entry, and at most an adapter.
- **New items, all before the first real deployment** (with AUDIT-1, SEC-4, RET-1):
  - **SCIM 2.0 membership provisioning** (decision 4);
  - **token hardening:** strict JWT validation, about 5 min access tokens, refresh rotation and idle timeout (decisions 3 and 6);
  - **DPoP** (decision 7).
- **New item, source metadata on upload** (P3 point 11): services (and later people) submit provenance facts such as the sender's fax number; recorded as received, attributed to the submitter, not editable, searchable, readable under the document's ACL. Its storage is decided with LATER-4 or FIELD-1.
- **New item, later:** per-service allowlists of tags and document types a service account may set at upload (P3 point 11; needs LATER-1 and SEC-5).
- **New items, later:**
  - **membership adapter**, only when a provider without SCIM needs one;
  - **web BFF**, with the WASM client;
  - **`GET /api/auth/providers`**, with the second provider.
- **New item:** rename the dev users: `devadmin` → `admin`, `devuser` → `user`, both with password `password`; the Keycloak admin console login becomes `admin` / `password` too (above).

### Code (POC-3 and the items above; nothing changed yet)

- `src/Scrinium.Core/Security/AccessTokens.cs`: replaced by principal and membership resolution.
- `src/Scrinium.API/Authentication/JwtAuthenticationSetup.cs`:
  - several issuers;
  - `ValidAlgorithms`, issuer validation, `ClockSkew`;
  - `typ` check where available.
- `docker/keycloak/import/scrinium-realm.json`:
  - `accessTokenLifespan` 3600 → 300, `ssoSessionIdleTimeout` 7200 → 1800, `ssoSessionMaxLifespan` → 36000 (P3 point 13);
  - refresh token rotation;
  - a `scrinium-users` group with both dev users, and fixed ids for all groups (P3 point 12);
  - a dev client-credentials client for a test import service (P3 point 11);
  - a group mapper that emits group ids;
  - the `department` attribute removed;
  - a `scrinium-admins` group with a fixed id, `admin` as its member (P3 point 0);
  - dev users renamed: `devadmin` → `admin`, `devuser` → `user` (above).
- New EF entities and migration for `Principals` and memberships. Changing the tokens changes stored data: reset the dev stack (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`).