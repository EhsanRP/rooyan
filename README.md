# RooyanEventHandler — Multi-Tenant Telegram Event Management Platform

SaaS platform selling independent Telegram event-management bots. Three deployables,
one shared backend, PostgreSQL storage, .NET 10.

```
EventManager/
├── backend/       → RooyanEventHandler.sln  (central server: Api + Worker + layers)
│   └── src/
│       ├── RooyanEventHandler.Domain            (entities, enums, pure business rules)
│       ├── RooyanEventHandler.Contracts         (wire DTOs shared with both bots)
│       ├── RooyanEventHandler.Application       (CQRS features, validation, behaviors)
│       ├── RooyanEventHandler.Infrastructure    (EF Core/Postgres, security, Telegram, cache)
│       ├── RooyanEventHandler.Api               (REST controllers, auth, Swagger)   [deployable #1a]
│       └── RooyanEventHandler.Worker            (background jobs)                   [deployable #1b]
│   └── tests/
│       ├── RooyanEventHandler.Domain.Tests          (pure rule tests)
│       ├── RooyanEventHandler.Application.Tests     (feature flow tests)
│       └── RooyanEventHandler.Integration.Tests     (API tests; needs Docker for Postgres)
├── client-bot/    → per-tenant Telegram bot adapter                          [deployable #2]
├── owner-bot/     → platform-owner management bot                            [deployable #3]
├── Directory.Build.props                             (shared build settings)
└── README.md                                         (this file)
```

## Decisions locked with product owner
| Topic | Decision |
|---|---|
| Bot topology | **One bot deployment per tenant**, one central server deployment |
| Person duplicates | Reuse + update the existing `Person` on phone match |
| Currency | Rial only (`PriceRial`), no multi-currency |
| Trial / Free | Real Plans (`PlanType` Free/Trial/Paid); owner has FULL feature control; spec's BotTrial/TrialPolicy tables dropped |
| Statistics | Total income, total registrations, avg/event, discount usage public vs private |
| Capacity | Reserved at invoice creation, released at expiry/cancel; removal of confirmed participant frees capacity |
| .NET | 10 (LTS) |
| Stack | MediatR 12.x · FluentValidation · Mapster · Serilog · Swashbuckle |
| Telegram mode | Webhook in production, long polling in development |

## Quick start (development)

Prerequisites: .NET SDK 10, PostgreSQL running locally.

```bash
# 1. Restore everything
dotnet restore backend/RooyanEventHandler.sln
dotnet restore client-bot/RooyanEventHandler.Bot.sln
dotnet restore owner-bot/RooyanEventHandler.ServiceOwnerBot.sln

# 2. Create the database schema (from backend/)
cd backend/src/RooyanEventHandler.Api
dotnet ef migrations add Initial --project ../RooyanEventHandler.Infrastructure -o Persistence/Migrations
dotnet ef database update  --project ../RooyanEventHandler.Infrastructure

# 3. Run the API (Swagger at http://localhost:5000/swagger in Development)
dotnet run --project src/RooyanEventHandler.Api

# 4. Run background workers (separate console)
dotnet run --project src/RooyanEventHandler.Worker

# 5. Configure + run a customer bot and the owner bot (see their READMEs)
```

## Tests
```bash
dotnet test backend/RooyanEventHandler.sln        # unit + application suites
dotnet test client-bot/RooyanEventHandler.Bot.sln
dotnet test owner-bot/RooyanEventHandler.ServiceOwnerBot.sln
```
Integration tests use Testcontainers (Docker required).

## Key conventions (enforced by code)
- Soft delete everywhere; audit log is append-only.
- Tenant isolation by `BotInstanceId` resolved from credentials — never from request bodies.
- All money is integer Rial; all timestamps UTC.
- Every state-changing POST/PATCH writes an AuditLog row (success AND failure).
- Error envelope `{ code, message, details, traceId }`; financial endpoints idempotent via state-machine guards + xmin concurrency tokens.
