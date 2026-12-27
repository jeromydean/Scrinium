# ADMIN-7: Remove services that aren't running, and refresh System status

**PLAN item:** Backlog §1 "Features": ADMIN-7. **Status:** done 2026-12-27 (approved by the user the same day).

**Goal:** An admin can clear stopped and silent processes from the Services list on System status, and can refresh the whole page at any time.

**Why:** Every process start gets a new instance id, so each restart adds a row. Rows are deleted only after `Health:HeartbeatRetention` (1 day), and until then each silent one also raises a problem.

## Decisions already made (don't revisit)

1. **Manual cleanup only** (the user, 2026-12-27). The 1-day retention and the Worker's pruning stay as they are, so a real crash stays visible for a day unless an admin removes it.
2. **The page refreshes right after a removal, and has a manual Refresh button** (the user, 2026-12-27).

## Approved with the spec

1. **Running processes can't be removed.** The server decides, in the delete itself, with the database's clock and the same rule as `HeartbeatStates`. A process that was only cut off and reports again gets its row back at its next heartbeat.
2. **"Remove all" sends the ids that were on screen when the admin clicked it.** A process that crashes between the click and the confirmation isn't removed unseen.
3. **Both removals ask for confirmation**, in the page, like retrying dead letters.
4. **Each removal is recorded** as an outbox event with the caller as its actor, like retrying dead letters.

## Done when

**API**
- `POST /api/admin/health/instances/remove` with `{ "instanceIds": [...] }` needs `system.maintain` (403 without it). It deletes the listed rows that are stopped or silent and answers `{ "removed": n }`. Running and unknown ids are skipped, not errors. An empty or missing list, a blank id, or more than 500 ids gives 400.
- The delete and its event `ServiceInstancesRemoved` (payload: the ids removed) are one transaction. Nothing removed means no event. The event has no consumers in `OutboxSubscriptions`.

**Services list**
- Stopped and silent rows have a **Remove** button; running rows don't.
- The card's header has **Remove all not running**, shown only when there is such a row.
- Without `system.maintain` both are disabled with the `HealthText.NeedsMaintain` tooltip.
- The confirmation names what goes: the service and host for one row, the count for all. For silent rows it adds that they may have crashed.
- Afterwards the page says how many were removed and refreshes at once, so the rows and their "stopped reporting" problems disappear together. If a process turned out to be running, its row stays and the message says so.
- An answer to a poll that started before the removal is dropped, so removed rows don't flash back.
- An API error is shown and the list stays as it was.

**Refresh**
- A **Refresh** button beside "Checked at" calls `RefreshAsync(all: true)`: the snapshot, the charts by day and the dead letters. It needs only `system.health`, and is disabled while its refresh runs. The automatic refresh (5 s, and 30 s for the slow parts) goes on unchanged.
- The API caches its own dependency checks for 10 s; Refresh doesn't bypass that.

**Problem text**
- `no-instance` says "none has reported since the system was set up" when the service has no rows. That is untrue once rows are removed (and already after a day of pruning). Change it to "none has reported recently". It stays Critical: removing the rows doesn't hide that no Worker is running.

**Tests**
- Repository (SQLite) and container test: stopped and silent rows go; live, unlisted and unknown ones don't; the limit between live and silent matches `HeartbeatStates.Of`.
- Service: the event holds the removed ids and the actor; no event when nothing was removed.
- API: 403, each 400, and a mixed list.
- View model: confirm, cancel, remove one, remove all with the ids from the click, refresh afterwards, late poll dropped, API error, no permission, manual refresh loads the slow parts.
- Desktop (headless): button visibility per state, and clicks through the confirmation.
- UI live check `system-health`: click Refresh; if a row isn't running, remove one and see it gone. The check doesn't stop any process itself, so it notes when there was nothing to remove.
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1`.

## Files

- Core: `IHeartbeatRepository`, `OutboxMessageTypes`, `OutboxSubscriptions`, the event's payload (copy `DeadLettersRetried`), `HealthProblemDetector`.
- Infrastructure: `HeartbeatRepository`, and a removal service copied from `DeadLetterRetryService`.
- API: `AdminHealthEndpoints` (map the new route outside the `system.health` group, as `AdminOutboxEndpoints` does), with request and response records.
- Client: `IScriniumApiClient` and its implementation, `SystemHealthViewModel` (copy the `PendingRetry` flow), `ServiceRowItem`, `PermissionText` (`system.maintain` now also covers this).
- Desktop: `Views/Settings/SystemStatusView.axaml` (copy `RetryConfirm`).

## Out of scope

- Automatic cleanup, a shorter retention, or reusing instance ids between restarts.
- Stopping or restarting processes from the app.
- Database schema changes and new packages: none are needed.
