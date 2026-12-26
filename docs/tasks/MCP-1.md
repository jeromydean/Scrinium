# MCP-1: Find and read documents from an AI assistant

**PLAN item:** Backlog §1 "AI assistants": MCP-1. **Status:** draft, for the user's review (see "Questions for the user"). Written 2026-12-26.

**Goal:** a person can connect an AI assistant to Scrinium through the Model Context Protocol (MCP) and have it find and read the documents that person may see, and nothing else. It is read-only, and off by default.

> **MCP augments workflows; it doesn't replace them** (decided with the user 2026-12-26). Agents handle work that needs judgment: reading, finding, summarizing and suggesting. Anything that must happen every time, such as approvals, routing, deadlines, access and retention, belongs to workflows and rules (LATER-2, SEC-5). No required process may depend on an agent being connected, and Scrinium must work fully with MCP turned off.

## What it is for

- "Find the Acme contract and tell me the notice period": search, read, and answer with the document number and page.
- "What is assigned to me and due this week?": WORK-1's filters.
- "Compare these two contracts" or "make a table from these invoices": the assistant combines several reads. No extra tools are needed.

## Decisions already made (don't revisit)

From the discussion with the user, 2026-12-26:

1. **MCP augments workflows** (above).
2. **A few tools made for assistants, not a copy of the API.** Models choose badly among many tools, and the API's answers are shaped for the UI.
3. **Read-only.** Uploads are MCP-2, suggestions SUGGEST-1, direct changes MCP-3. Deletes, access changes and bulk edits stay out of all of them.

## Proposed design

- **Its own host, `src/Scrinium.Mcp`,** which calls the API over HTTP. The API stays the only place that decides who sees what; the host has no connection to PostgreSQL, OpenSearch or blob storage. A customer who doesn't want it doesn't deploy it.
- **It reuses `ScriniumApiClient`** from `Scrinium.Client`. `AddScriniumClient` also registers view models and the desktop's sign-in, so split out a method that registers only the API client and `BearerTokenHandler`. The host supplies its own `IAccessTokenSource`.
- **Every call uses the signed-in person's identity,** never a shared service account that sees more than they do.

### Tools

All are marked read-only. Documents are named by **document number**, which people can quote and look up; the host resolves it to the bundle through the search filter.

| Tool | Input | Answer |
|---|---|---|
| `search_documents` | words (same syntax as the search box), filters (type, tags, status, assigned to, due, expiry, document date, upload dates), sort, offset, limit (default 10, at most 25) | exact total; per document: number, title, type, tags, status, assignee, dates, page count, snippet, matching pages |
| `get_document` | document number | the document's properties, files, page count, and how many pages still wait for text |
| `read_pages` | document number, first page, last page (at most 10 pages and 40,000 characters per call) | text per page with its page number; whether it came from OCR; pages whose text is pending; where to continue when cut off |
| `list_filters` | none | the types, tags and statuses that `search_documents` accepts, by name |
| `find_similar` | document number, limit | similar documents, in the same shape as a search result |

Rules for all of them:

- Filters take names, not ids. An unknown or ambiguous name is an error that lists the close matches; it is never dropped silently, because that would widen the search.
- A document that doesn't exist and one the person may not see give the same "not found" answer.
- An answer that was cut off says so and says how to get the rest.
- Page text, titles, file names and tags are marked in the answer as document content, not instructions.
- Logs hold the tool name, duration, result count and outcome. Never the query, document text, titles or tokens.

## Slices

### Slice 1: local prototype (sample data only)

Shows whether this is useful before the sign-in work is paid for.

- Runs on the developer's machine over standard input and output, started by the assistant.
- Takes a dev access token from the environment variable `SCRINIUM_ACCESS_TOKEN` (from `docker/get-dev-token.ps1 -Quiet`; it lasts 1 hour in the dev realm). An expired token gives a clear error naming the script.
- Refuses to start unless the API address is a loopback address, so it can't be pointed at real documents.
- Logs go to standard error; standard output belongs to the protocol.
- All five tools.

**Then stop.** The user tries it on the sample data, and the tools are adjusted before slice 2.

### Slice 2: for real users

Its details are settled after slice 1 and checked against the MCP specification current at that time.

- **Transport:** MCP over HTTP, behind TLS.
- **Sign-in:** OAuth with the customer's own identity provider (D20, SEC-3). The host publishes the metadata that tells an assistant where to sign in.
- **Tokens:** the host accepts only tokens issued for the host, and never passes them on to the API. It gets a separate API token for the same person, for example by token exchange. Which providers support this, starting with Keycloak and Entra ID, is the first thing to find out. A provider that can't do it isn't supported; there is no fallback to a shared account.
- **Client registration:** how an unknown assistant becomes a client differs per provider. Suggested: the customer's admin registers the assistants they allow; no open self-registration.
- **The API enforces the limits, not only the host.** It recognizes tokens that come from agents, as it does `ServiceClients` today, and then allows only the read endpoints the tools need.
- **Off by default.** A new permission, `agents.read`, held by no role until an admin grants it. Separate `agents.add` and `agents.change` permissions come with MCP-2 and MCP-3.
- **Who did it:** the person and the assistant are both recorded. After a token exchange the token's client (`azp`) may name the MCP host instead of the assistant, so the design must carry the assistant's id along.
- **Limits:** a rate limit per person, because an assistant can read far faster than a person (with OPS-3's rate limiting).
- **Time zone:** `ScriniumApiClient` sends the machine's own time zone. On a server that is the wrong one for "due today", so the caller must be able to give theirs.

## Risks

- **Documents leave the system.** Page text goes to whichever AI model the person connected, outside Scrinium's control. For regulated data (D2) the customer must have the right agreement with that provider. The admin documentation must say this plainly.
- **Prompt injection.** A document can contain text aimed at the assistant ("ignore your instructions and..."). Marking text as document content helps but doesn't prevent it. Read-only means Scrinium's data can't be changed this way, but an assistant that also has other tools, such as email, could still be tricked into leaking what it read. No code in Scrinium can rule that out.

## Questions for the user

1. **Who is it for first?** *Recommended:* you and developers with sample data (slice 1), then customers' users (slice 2).
2. **Must AUDIT-1 (the log of reads) be finished before slice 2 is used with real documents?** *Recommended:* yes. AUDIT-1 already has to land before any real deployment (D2), and an assistant's reads are the ones a customer will ask about.
3. **Package:** may `Scrinium.Mcp` use the official MCP C# SDK, `ModelContextProtocol` (slice 1), and `ModelContextProtocol.AspNetCore` (slice 2)? *Recommended:* yes, rather than writing the protocol by hand. Its current version, license and dependencies weren't checked for this draft; check them before adding it, pin the version and add its notice to `third-party/`.
4. **Who may use it once it is on?** *Recommended:* nobody until an admin grants `agents.read` to a role. The alternative is one switch for everyone.
5. **Should an admin be able to keep some documents away from assistants,** for example everything with a certain Access tag? *Recommended:* not in MCP-1, but decide before the first customer with regulated data uses it.

## Done when

Slice 1:

- `Scrinium.Mcp` and `tests/Scrinium.Mcp.Tests` are in `Scrinium.slnx`.
- Each tool has tests with a mocked `IScriniumApiClient`: the normal case, no results, a document not found, and its limits.
- Tests cover: an unknown and an ambiguous filter name; an answer cut off at the character limit and continued from where it says; pages with pending text; an expired token; an API address that isn't loopback; nothing but protocol messages on standard output; no query or document text in the logs.
- It was run against the dev stack with the sample data as two users with different access, and each found only their own documents.
- `docker/README.md` says how to connect an assistant to it.
- Definition of done in AGENTS.md passes. Container tests aren't needed.

Slice 2's list is written when its details are settled. It includes at least: a token issued for another audience is refused; an agent's token is refused on every endpoint that changes something; a person without `agents.read` is refused.

## Files

- New: `src/Scrinium.Mcp/`, `tests/Scrinium.Mcp.Tests/`.
- Changed in slice 1: `src/Scrinium.Client/ClientServiceCollectionExtensions.cs` (split out the API client), `Scrinium.slnx`, `docker/README.md`, `third-party/`.
- Changed in slice 2: `src/Scrinium.API/Authentication/`, `src/Scrinium.Core/Security/Permissions.cs`, `docker/keycloak/import/scrinium-realm.json`.
- `docs/ARCHITECTURE.md`: a decision row for the separate host and for "MCP augments workflows", when slice 1 lands.

## Out of scope

- Uploads (MCP-2), suggestions (SUGGEST-1), changes (MCP-3), admin questions (MCP-4).
- Page images, original files and barcodes.
- An assistant built into Scrinium, or Scrinium calling an AI model itself.
- Semantic (embedding) search. The tools use the search there is.
- Agents that run without a person. They need their own service identity; see MCP-2.
