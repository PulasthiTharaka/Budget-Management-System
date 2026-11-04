# Flutter offline sync strategy

The Flutter app keeps a full local copy of the user's events in SQLite (e.g. `drift` or `sqflite`) so it works in a
bus with no signal halfway to Matara. It syncs with the API using **pull (delta) + push (outbox replay)**.

```
┌──────────── Flutter app ────────────┐                 ┌──────────── API ────────────┐
│ UI ──► Repository ──► SQLite tables │                 │                              │
│              │                      │  GET /sync/pull │  rowversion > since          │
│              ├── sync_state(token) ─┼────────────────►│  AND < MIN_ACTIVE_ROWVERSION │
│              │                      │◄────────────────┤  rows + tombstones + token   │
│              └── outbox (pending) ──┼── POST/PUT/DEL ►│  idempotent ids, rowVersion  │
└─────────────────────────────────────┘                 └──────────────────────────────┘
```

## 1. Server guarantees (already implemented)

| Guarantee | How |
|---|---|
| Client-generated ids | Every entity id is a GUID. Creates accept an optional `id`; re-sending the same create returns the existing row (idempotent). |
| Monotonic change cursor | SQL Server `rowversion` on every table (database-wide counter, no clock skew). |
| No skipped rows | A page's upper bound is `MIN_ACTIVE_ROWVERSION()`, so rows from still-open transactions are picked up next time. |
| Deletes propagate | Soft deletes: rows come back with `isDeleted: true` (tombstones). |
| Lost updates are detected | Updates carry `rowVersion`; a stale value returns **409 Conflict**. |
| Access changes propagate | Losing membership returns the event id in `revokedEventIds`; joining an event downloads that event in full. |
| Expense splits stay consistent | Splits travel inside their expense (`splits[]`). Editing any split rewrites the expense row, so its `rowVersion` changes. |

## 2. Local SQLite schema

Mirror the sync DTOs one-to-one, plus three local columns on every table:

```sql
CREATE TABLE expenses (
  id              TEXT PRIMARY KEY,          -- GUID (generated on the phone for new rows)
  event_id        TEXT NOT NULL,
  payer_member_id TEXT NOT NULL,
  category_id     TEXT NOT NULL,
  title           TEXT NOT NULL,
  total_amount    TEXT NOT NULL,             -- store money as TEXT/integer cents, never double
  expense_date    TEXT NOT NULL,             -- yyyy-MM-dd
  notes           TEXT,
  split_type      TEXT NOT NULL,             -- Equal | Exact | Percentage | Shares
  is_deleted      INTEGER NOT NULL DEFAULT 0,
  row_version     INTEGER,                   -- server version; NULL = never synced
  sync_status     TEXT NOT NULL DEFAULT 'synced',  -- synced | pending | conflict
  local_updated_at TEXT NOT NULL
);
CREATE TABLE expense_splits (expense_id TEXT, member_id TEXT, share_amount TEXT, percentage TEXT, units TEXT, notes TEXT,
                             PRIMARY KEY (expense_id, member_id));
-- events, event_members, advances, settlements, receipts, categories: same pattern.

CREATE TABLE outbox (
  seq         INTEGER PRIMARY KEY AUTOINCREMENT,
  entity      TEXT NOT NULL,     -- 'expense', 'advance', ...
  entity_id   TEXT NOT NULL,
  operation   TEXT NOT NULL,     -- create | update | delete | upload_receipt
  payload     TEXT NOT NULL,     -- JSON request body (or local file path for receipts)
  attempts    INTEGER NOT NULL DEFAULT 0,
  last_error  TEXT
);
CREATE TABLE sync_state (key TEXT PRIMARY KEY, value TEXT);   -- 'pull_token' → 'v1.123456'
```

## 3. Writing offline

1. Generate the id on the device (`Uuid().v7()`).
2. Write the row to SQLite with `sync_status = 'pending'` **and** append an outbox entry in the same SQLite transaction.
3. The UI reads only from SQLite, so it updates instantly. Balances can be computed locally with the same rules as
   `BalanceCalculator` / `SettlementOptimizer` (port the ~100 lines to Dart) and are marked "provisional" until synced.

## 4. Sync cycle

Run on app start, on connectivity regained (`connectivity_plus`), after a local write (debounced), and periodically
in the background (`workmanager`).

```dart
Future<void> sync() async {
  await pushOutbox();   // 1. push first, so the pull returns our own writes with server rowVersions
  await pull();         // 2. then pull everything that changed
}

Future<void> pushOutbox() async {
  for (final op in await db.outbox.orderBy('seq')) {
    try {
      final res = await api.send(op);                   // POST/PUT/DELETE with the stored payload
      await db.applyServerRow(op.entity, res.body);     // store returned rowVersion, sync_status = synced
      await db.outbox.delete(op.seq);
    } on ApiException catch (e) {
      if (e.status == 409) {                            // someone else edited it first
        await db.markConflict(op.entityId);             // keep local copy, show "resolve" UI
        await db.outbox.delete(op.seq);
      } else if (e.status == 422 || e.status == 400 || e.status == 403) {
        await db.markRejected(op, e.problem.detail);    // business rule; surface to the user
        await db.outbox.delete(op.seq);
      } else {
        await db.outbox.incrementAttempts(op.seq);      // network / 5xx: retry later with backoff
        break;                                          // keep ordering: stop at the first transient failure
      }
    }
  }
}

Future<void> pull() async {
  final since = await db.syncState.get('pull_token');   // null on first run → full download
  final page = await api.get('/api/sync/pull', query: {'since': since});
  await db.transaction(() async {
    for (final id in page.revokedEventIds) await db.purgeEvent(id);
    for (final row in page.events)   await db.upsertOrDelete('events', row);
    for (final row in page.members)  await db.upsertOrDelete('event_members', row);
    // ... advances, expenses (replace splits), settlements, receipts, categories
    await db.syncState.set('pull_token', page.nextToken);
  });
}
```

`upsertOrDelete` rules:

* `isDeleted == true` → delete the local row (and its splits / cached receipt file).
* Local row has `sync_status = 'pending'` → **do not overwrite**; the outbox still owns it. The next push will either
  succeed or produce a 409 that goes to conflict resolution.
* Otherwise upsert and store `row_version`.

## 5. Conflict resolution

The server never silently overwrites. When an update returns 409:

1. Fetch the current server version (`GET /api/events/{id}/expenses/{expenseId}`).
2. Show both versions ("Yours: LKR 12,000 · Server: LKR 11,500 edited by Kasun").
3. *Keep mine* → re-send the update with the **server's** `rowVersion`. *Keep theirs* → drop the local edit.

Creates never conflict (unique client ids). Deletes of an already-deleted row succeed or 404 (treat both as done).

## 6. Receipts

* Metadata syncs like any other row (`receipts[]` in the pull).
* Binaries are fetched lazily: `GET /api/events/{eventId}/receipts/{id}` with the bearer token, cached on disk by id.
* Offline uploads: save the photo locally, queue an `upload_receipt` outbox entry (multipart with the client `id`), and
  run it **after** the parent expense/advance create has been pushed.

## 7. Authentication on the device

* Store `refreshToken` in `flutter_secure_storage`; keep the access token in memory.
* On 401, call `POST /api/auth/refresh` once (with a mutex so parallel requests don't race), then retry.
* Refresh tokens rotate. If a refresh returns 401, the session has been revoked (or the token reused): sign the user out.

## 8. Scaling notes

* The pull endpoint returns all changes in one response. That is fine for trips (hundreds of rows). If events get very
  large, add `limit` and return `hasMore`. The rowversion cursor already supports paging.
* Pulls hit the `(EventId, RowVersion)` index on every table.
