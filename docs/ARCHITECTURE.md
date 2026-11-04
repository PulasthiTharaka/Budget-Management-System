# TripFund Pro: architecture

## 1. Solution layout (Clean Architecture, vertical slices in Application)

```
TripFundPro.slnx
├─ src/
│  ├─ TripFundPro.Domain          Entities, enums, business rules, ledger maths. No dependencies.
│  │   ├─ Entities/               Event, EventMember, Advance, ExpenseCategory, Expense, ExpenseSplit,
│  │   │                          Settlement, ReceiptAttachment, AuditLog
│  │   └─ Services/               SplitCalculator, BalanceCalculator, SettlementOptimizer
│  ├─ TripFundPro.Application     Use cases, grouped by feature (vertical slices)
│  │   ├─ Abstractions/           IAppDbContext(+Factory), ICurrentUser, IFileStorage, IUserDirectory
│  │   ├─ Common/                 EventAccess (per-event authorisation), EventLedger, exceptions, paging
│  │   └─ Features/<Feature>/     DTOs + FluentValidation validators + service
│  │        Events · Members · Advances · Expenses · Receipts · Settlements · Reports · Categories · Sync
│  ├─ TripFundPro.Infrastructure  EF Core (SQL Server), Identity, audit interceptor, storage, PDF/Excel
│  │   ├─ Persistence/            AppDbContext, Fluent configurations, migrations, AuditInterceptor
│  │   ├─ Identity/               ApplicationUser, RefreshToken, IdentityConfiguration
│  │   ├─ Storage/                LocalFileStorage, AzureBlobFileStorage
│  │   └─ Reports/                QuestPdfReportRenderer, ClosedXmlReportRenderer
│  ├─ TripFundPro.Api             REST API for Flutter / integrations: Minimal APIs, JWT, OpenAPI + Swagger UI
│  └─ TripFundPro.WebUI           Blazor Web App (Interactive Server), Bootstrap 5, Identity cookie auth
└─ tests/TripFundPro.UnitTests    Split, balance, settlement and report-rendering tests
```

Dependency direction: `Domain ← Application ← Infrastructure ← (Api | WebUI)`.

Both hosts call the same Application services. The web UI runs them in-process (no HTTP hop). The API exposes them
over REST for the mobile app. Business rules and authorisation therefore live in one place.

### Why per-operation DbContexts

Application services use `IAppDbContextFactory` and open a fresh context per call. A scoped context would be fine in
the API, but a Blazor Server circuit lives for minutes and runs event handlers concurrently. Sharing one context there
is a well-known source of "a second operation was started on this context" errors. The factory is registered as
*scoped*, so each context still gets the request's (or circuit's) `AuditInterceptor` and current user.

## 2. Data model

```mermaid
erDiagram
    Event ||--o{ EventMember : has
    Event ||--o{ Advance : collects
    Event ||--o{ Expense : records
    Event ||--o{ Settlement : clears
    EventMember ||--o{ Advance : "pays (MemberId)"
    EventMember ||--o{ Advance : "holds (ReceivedByMemberId)"
    EventMember ||--o{ Expense : "pays (PayerMemberId)"
    ExpenseCategory ||--o{ Expense : classifies
    Expense ||--|{ ExpenseSplit : "split into"
    EventMember ||--o{ ExpenseSplit : owes
    EventMember ||--o{ Settlement : "from / to"
    Expense ||--o{ ReceiptAttachment : proof
    Advance ||--o{ ReceiptAttachment : slip
    Settlement ||--o{ ReceiptAttachment : proof
    AspNetUsers ||--o{ EventMember : "linked account (optional)"
```

Conventions on every `BaseEntity` table:

| Column | Purpose |
|---|---|
| `Id uniqueidentifier` | GUID v7, client-generatable (offline creates, idempotency). |
| `CreatedAt/By`, `UpdatedAt/By` | Set by `AuditInterceptor`. |
| `IsDeleted`, `DeletedAt/By` | Soft delete via a global query filter. Rows double as sync tombstones. |
| `RowVersion rowversion` | Optimistic concurrency token **and** delta-sync cursor. |

Other details:

* Money is `decimal(18,2)`. Percentages and share units are `decimal(9,4)`.
* Enums are stored as strings, which keeps the database readable.
* Check constraints: positive amounts, `From <> To` on settlements, one receipt target per receipt, end date ≥ start date.
* A filtered unique index `(EventId, UserId) WHERE UserId IS NOT NULL AND IsDeleted = 0` stops one account joining an event twice.
* `(EventId, RowVersion)` indexes serve both "list by event" and sync pulls.
* Foreign keys are `Restrict` because nothing is hard-deleted. The exception is `Expense → ExpenseSplit`, which cascades because splits are rewritten on every edit.
* `AuditLogs` stores every create, update and delete with a JSON diff of changed properties, written in the same transaction.

## 3. The ledger

Every member's position is computed from raw rows, never stored:

```
Net = (AdvancesPaid + ExpensesPaid + SettlementsPaid)        money the member put in
    − (FundsHeld    + ExpenseShare + SettlementsReceived)    money the member holds or consumed
```

* **Advances are double-entry.** Each advance records who paid (`MemberId`) and who is holding the cash
  (`ReceivedByMemberId`, usually the treasurer). Expenses paid out of the pool are recorded with the treasurer as
  payer. So if the treasurer collected 40,000 and spent 30,000, the remaining 10,000 shows up as money they must hand back.
* Refund-type advances reverse direction (an adjustment or partial refund).
* Only settlements with `IsSettled = true` count. Pending ones are pledges.
* The nets always sum to exactly zero (asserted by the optimizer).

### Splits (`SplitCalculator`)

| Type | Input per participant | Rule |
|---|---|---|
| Equal | none (ticked members) | Weight 1 each. A selective split means ticking only some members. |
| Shares | `units` > 0 | Weighted (couple = 2, child = 0.5). |
| Percentage | `percentage` | Must total 100 (±0.0001). |
| Exact | `amount` | Must total the expense exactly. |

Weighted splits are allocated in cents with the **largest-remainder method**, so shares always sum to the total
(100 ÷ 3 → 33.34 / 33.33 / 33.33). The web form uses the same calculator for its live preview.

### Debt simplification (`SettlementOptimizer`)

1. Convert nets to cents and drop zero balances.
2. **Exact-match pass**: a debtor who owes exactly what some creditor is owed pays them directly.
3. **Greedy pass**: max-heaps of debtors and creditors. Repeatedly settle `min(largest debt, largest credit)`.

The result is at most `n − 1` transfers, runs in O(n log n), and is deterministic (ties broken by member id). The true
minimum is NP-hard, and the exact-match pass recovers the most common case where plain greedy is sub-optimal.

## 4. Security

* **Authentication.** ASP.NET Core Identity (schema v3, passkey ready). The WebUI uses cookies. The API uses JWT access
  tokens (30 min) plus rotating refresh tokens (30 days, SHA-256 hashed at rest, reuse detection revokes the family).
* **Authorisation.** API endpoints require authentication by default (fallback policy). Event roles are **per event**
  (`EventMember.Role`), enforced in `EventAccess`:
  * Non-members get **404** so event ids cannot be probed.
  * Participants can view everything, record and edit expenses *they paid*, attach receipts to their own entries, and
    record or confirm settlements they are part of.
  * Organizers manage the event, members, advances and all entries. The system `Admin` role bypasses event checks.
  * An event always keeps at least one active organizer with an account.
* **Lifecycle locks.** Planning/Active allow spending. Settling allows settlements only. Closed/Cancelled are read-only.
* **Uploads.** 10 MB max, allow-listed types, magic-byte check, sanitised file names, server-generated storage keys,
  path-traversal guard, private blob container. Files are only served through authorised endpoints.
* **Abuse protection.** Auth endpoints are rate limited (10 requests/min/IP). Lockout applies after 5 failed sign-ins.
* **Errors.** RFC 9457 problem details: 400 validation · 403 · 404 · 409 conflict/concurrency · 422 business rule.

## 5. Reports

* `GET …/reports/summary.pdf`: KPIs, category bar chart, member balances, settlement plan, full ledgers.
* `GET …/reports/summary.xlsx`: one sheet each for Summary, Balances (+ transfers), Expenses, Advances, Settlements and Members, as filterable tables.
* `GET …/reports/members/{id}/statement.pdf`: verdict banner ("You need to pay LKR …"), a line-by-line derivation of
  the balance, what to do next, an itemised share of every expense with how it was split, and the member's advances,
  payments and money collected.

All three come from the same `EventLedger` snapshot as the dashboard, so the numbers always match.
QuestPDF runs under its Community licence (free under USD 1M annual revenue). Change `QuestPDF.Settings.License` if
that does not apply.
