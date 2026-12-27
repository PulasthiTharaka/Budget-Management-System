# TripFund Pro 

[![Tests](https://github.com/PulasthiTharaka/Budget-Management-System/actions/workflows/tests.yml/badge.svg?branch=main)](https://github.com/PulasthiTharaka/Budget-Management-System/actions/workflows/tests.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat&logo=dotnet&logoColor=white)
![Blazor](https://img.shields.io/badge/Blazor-512BD4?style=flat&logo=blazor&logoColor=white)
![EF Core 10](https://img.shields.io/badge/EF%20Core-10-512BD4?style=flat)
![SQL Server](https://img.shields.io/badge/SQL%20Server-2019%2B-CC2927?style=flat)
![Built in 2026](https://img.shields.io/badge/built%20in-2026-lightgrey?style=flat)

Event & trip fund management: collect advances, log shared expenses with receipts, split them fairly (equal, selective,
exact, percentage, weighted), and settle up with the fewest possible transfers. It comes with PDF/Excel reports, a
responsive Blazor web app, and a REST API ready for an offline-first Flutter client.

* **Stack:** .NET 10 (LTS) · ASP.NET Core Blazor (Interactive Server) · Minimal APIs + OpenAPI/Swagger · EF Core 10 +
  SQL Server · ASP.NET Core Identity (cookies + JWT) · QuestPDF · ClosedXML · Local disk / Azure Blob storage.
* **Docs:** [Architecture, data model & algorithms](docs/ARCHITECTURE.md) · [Flutter offline sync](docs/FLUTTER_SYNC.md)

## Features

* **Expenses:** receipts, itemized bills, foreign currencies and five ways to split.
* **Budgets:** an event total and per-category limits, with health indicators and spending trends.
* **Settling up:** suggested transfers, saved payment details with QR codes, and a pay, confirm or dispute flow.
* **Sharing:** read-only public links that can expire or be revoked. Only a hash of each link's token is stored.
* **Activity feed:** readable history of who changed what.
* **Offline sync:** pull and push endpoints for a mobile client, with safe retries and conflict detection.

## Screenshots

The people, places and amounts are sample data.

**Event overview:** totals, budget health, spending pace and where the money went.

<img src="docs/screenshots/web-overview.png" width="820" alt="Event overview with total spent, advances, daily average, own balance, a spending chart and a category chart">

**Settling up:** the fewest transfers that clear every balance.

<img src="docs/screenshots/web-settle-up.png" width="820" alt="Settle up page listing who pays whom next to a balance table for each member">

**Budgets:** a limit for each category, with a warning before it runs out.

<img src="docs/screenshots/web-budgets.png" width="820" alt="Budgets page with spending against the limit for each category and each member's contribution">

## Sample report

The first page of the event summary as exported to PDF, using sample data:

<img src="docs/screenshots/report-summary.png" width="620" alt="Event financial summary with key figures, spending by category, spending over time, category budgets and member contributions">

## Tech stack

| Area | Tools |
|---|---|
| Web app | .NET 10, ASP.NET Core Blazor (Interactive Server) |
| API | Minimal APIs, OpenAPI and Swagger |
| Data | EF Core 10, SQL Server |
| Sign-in | ASP.NET Core Identity with cookies and JWT |
| Reports | QuestPDF, ClosedXML |
| File storage | Local disk or Azure Blob Storage |

## Projects

| Project | What it is | Dev URL |
|---|---|---|
| `src/TripFundPro.WebUI` | Blazor web app (organizers & members) | http://localhost:5025 |
| `src/TripFundPro.Api` | REST API for mobile / integrations, Swagger UI | http://localhost:5186/swagger |
| `src/TripFundPro.Application` | Use cases (services, DTOs, validation, authorisation) | |
| `src/TripFundPro.Domain` | Entities + split/balance/settlement logic | |
| `src/TripFundPro.Infrastructure` | EF Core, Identity, storage, PDF & Excel | |
| `tests/TripFundPro.UnitTests` | xUnit unit tests (domain, formatting, report rendering) | |
| `tests/TripFundPro.IntegrationTests` | The real API against SQL Server, end to end | Docker, or `TRIPFUND_TEST_SQL` |

Both hosts share one database and one receipt folder, so you can run either or both.

## 1. Prerequisites

* [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
* SQL Server 2019+ (Express, Developer, LocalDB, Azure SQL, or the Docker container below). The login needs permission
  to create the database, or a DBA can create an empty `TripFundPro` database and grant you `db_owner`.

## 2. Configure the database

The development settings (`appsettings.Development.json` in both hosts) point to a local SQL Server Express:

```
Server=.\SQLEXPRESS;Database=TripFundPro;Trusted_Connection=True;TrustServerCertificate=True
```

To use something else, override it without editing files:

```bash
dotnet user-secrets set "ConnectionStrings:TripFundDb" "Server=localhost,1433;Database=TripFundPro;User Id=sa;Password=<your password>;TrustServerCertificate=True" --project src/TripFundPro.WebUI
```

```bash
dotnet user-secrets set "ConnectionStrings:TripFundDb" "Server=localhost,1433;Database=TripFundPro;User Id=sa;Password=<your password>;TrustServerCertificate=True" --project src/TripFundPro.Api
```

**Docker option:** copy `.env.example` to `.env` and set a password. Then start SQL Server 2022 with
`docker compose up -d` and use the connection string above with that password.

## 3. Create the schema

In Development, both hosts apply EF Core migrations on startup (`Database:MigrateOnStartup = true`). To do it manually,
or in CI/CD, run:

```bash
dotnet tool restore
```

```bash
dotnet ef database update --project src/TripFundPro.Infrastructure --startup-project src/TripFundPro.Api
```

After changing entities, add a migration:

```bash
dotnet ef migrations add <Name> --project src/TripFundPro.Infrastructure --startup-project src/TripFundPro.Infrastructure --output-dir Persistence/Migrations
```

## 4. Run

```bash
dotnet run --project src/TripFundPro.WebUI --launch-profile https
```

```bash
dotnet run --project src/TripFundPro.Api --launch-profile https
```

Open the web app, register, create an event, add members, then record advances and expenses. The **Overview** tab shows
the balance breakdown and the "who pays whom" plan. Report buttons sit in the event header.

To make yourself a system admin (can open every event), set `Seed:AdminEmail` to your account's email and restart.

## 5. Test

```bash
dotnet test
```

To keep the sample PDFs and Excel workbook generated by the report tests, set `TRIPFUND_REPORT_OUT` to a folder first.

The integration tests host the whole API in memory (auth, validation, EF Core, migrations) and need a SQL Server:

* **Docker running**: Testcontainers starts `mcr.microsoft.com/mssql/server:2022-latest` and removes it afterwards.
* **Or** set `TRIPFUND_TEST_SQL` to a connection string for a server where the login can create databases. Each
  run creates `TripFundIT_*` databases and drops them at the end.

```powershell
$env:TRIPFUND_TEST_SQL = "Server=localhost;User Id=sa;Password=<password>;TrustServerCertificate=True"
dotnet test tests/TripFundPro.IntegrationTests
```

With neither available they are reported as **skipped** (with the reason), not failed, so `dotnet test` stays green
on machines without a database. They cover auth and refresh-token rotation, 404 for non-members, organizer-only
actions, idempotent creates and 409 on stale updates, foreign-currency itemized splits, the confirm/dispute payment
flow, budgets and analytics, the activity feed, payment details and QR access, share links, sync pull/push, report
downloads, and the v1 → v2 migration backfill (and its rollback).

## 6. Configuration reference

| Key | Default | Notes |
|---|---|---|
| `ConnectionStrings:TripFundDb` | (none) | Required. |
| `Database:MigrateOnStartup` | `false` (`true` in Development) | Use a migration step in multi-instance production. |
| `FileStorage:Provider` | `Local` | `Local` or `AzureBlob`. |
| `FileStorage:LocalRootPath` | `App_Data/receipts` | Relative to the content root. Use a persistent volume in containers. |
| `FileStorage:AzureConnectionString` / `AzureContainer` | (none) / `receipts` | Container is created private. |
| `Jwt:SigningKey` | (dev key in Development) | **API only. Required, ≥ 32 chars. Keep it in Key Vault or an env var.** |
| `Jwt:Issuer` / `Audience` / `AccessTokenMinutes` / `RefreshTokenDays` | `TripFundPro` / `TripFundPro.Clients` / 30 / 30 | |
| `Cors:AllowedOrigins` | `[]` | Only needed for browser clients (Flutter Web). |
| `Seed:AdminEmail` | (none) | Grants the `Admin` role on startup. |

Environment variable form: `ConnectionStrings__TripFundDb`, `Jwt__SigningKey`, `FileStorage__Provider`, and so on.

## 7. API at a glance

All routes are under `/api`, need `Authorization: Bearer <token>` unless noted, use string enums, and return RFC 9457
problem details on error.

| Area | Endpoints |
|---|---|
| Auth (anonymous) | `POST auth/register` · `POST auth/login` · `POST auth/refresh` · `POST auth/logout` · `GET auth/me` |
| Events | `GET/POST events` · `GET/PUT/DELETE events/{id}` · `GET events/{id}/dashboard` · `POST events/{id}/status` |
| Members | `GET/POST events/{id}/members` · `PUT/DELETE events/{id}/members/{memberId}` |
| Advances | `GET/POST events/{id}/advances` · `GET/PUT/DELETE events/{id}/advances/{advanceId}` |
| Expenses | `GET events/{id}/expenses?categoryId=&payerMemberId=&participantMemberId=&from=&to=&search=&page=&pageSize=` · `POST` · `GET/PUT/DELETE …/{expenseId}` |
| Receipts | `POST events/{id}/receipts` (multipart: `target`, `targetId`, `file`) · `GET/DELETE …/{receiptId}` |
| Settlements | `GET events/{id}/balances` · `GET events/{id}/settle-up` · `GET/POST events/{id}/settlements` · `POST …/{sid}/mark-paid` · `POST …/{sid}/confirm` · `POST …/{sid}/dispute` · `POST …/{sid}/revoke-confirmation` · `DELETE …/{sid}` |
| Budgets & analytics | `GET events/{id}/budgets` · `PUT/DELETE events/{id}/budgets/{categoryId}` · `GET events/{id}/analytics` |
| Activity | `GET events/{id}/activity?before=&pageSize=` |
| Payment details | `GET/POST me/payment-details` · `PUT/DELETE me/payment-details/{detailId}` · `GET/POST payment-details/{detailId}/qr` · `GET events/{id}/payment-details` · `POST/PUT/DELETE events/{id}/members/{memberId}/payment-details[/{detailId}]` |
| Share links | `GET/POST events/{id}/share-links` · `POST …/{linkId}/revoke` · `GET public/events/{token}` (anonymous, 60/min/IP) |
| Reports | `GET events/{id}/reports/summary.pdf` · `summary.xlsx` · `members/{memberId}/statement.pdf` |
| Reference / sync | `GET categories` · `GET sync/pull?since=<token>` · `POST sync/push` |

Offline-friendly conventions:

* Creates accept a client-generated `id` and are idempotent.
* Updates take `rowVersion` and return **409** if someone else changed the record.

See [docs/FLUTTER_SYNC.md](docs/FLUTTER_SYNC.md).

## 8. Production checklist

* Put the JWT signing key, connection string and storage keys in Azure Key Vault or environment variables.
* Run migrations as a pipeline step (`dotnet ef migrations bundle`) and set `Database:MigrateOnStartup=false`.
* Use `FileStorage:Provider=AzureBlob` (or a persistent volume) so receipts survive redeploys.
* For more than one WebUI instance, enable sticky sessions (Blazor Server circuits) or use Azure SignalR Service,
  and share the Data Protection key ring (`AddDataProtection().PersistKeysTo…`).
* Configure an `IEmailSender` and set `SignIn.RequireConfirmedAccount = true` in `IdentityConfiguration`.
* Confirm the QuestPDF licence tier for your organisation.

## Credits

Designed and developed by [Pulasthi Tharaka](https://github.com/PulasthiTharaka).
