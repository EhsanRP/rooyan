# RooyanEventHandler Backend (central server)

ASP.NET Core 10 API + worker host. One deployment serves ALL tenants.

## Projects
| Project | Role |
|---|---|
| `src/RooyanEventHandler.Domain` | Entities, enums, value objects (`PhoneNumber`), pure rules (`CapacityRules`, `DiscountRules`, `InvoiceRules`, `RevenueRules`). No EF/HTTP/Telegram references. |
| `src/RooyanEventHandler.Contracts` | DTOs shared with both bot solutions (error envelope, paged results, event/registration/payment/platform models). |
| `src/RooyanEventHandler.Application` | CQRS features under `Features/*`, FluentValidation validators, pipeline behaviors (validation → logging → transaction), `FeatureKeys` constants. |
| `src/RooyanEventHandler.Infrastructure` | `AppDbContext` (all schema/index/constraint config per spec §5–7), DataProtection secret storage, Identity password hasher, credential issuer, plan-limit service, Telegram sender, fa/ notification templates. |
| `src/RooyanEventHandler.Api` | Controllers, JWT + bot-credential auth, error-envelope middleware, Swagger. |
| `src/RooyanEventHandler.Worker` | Invoice expiry / warning / event reminder / notification delivery / broadcast delivery workers. |

## Restore & run
```bash
dotnet restore
# connection string: src/RooyanEventHandler.Api/appsettings.json → ConnectionStrings:Default

cd src/RooyanEventHandler.Api
dotnet ef migrations add Initial -p ../RooyanEventHandler.Infrastructure -o Persistence/Migrations
dotnet ef database update   -p ../RooyanEventHandler.Infrastructure
dotnet run                  # http://localhost:5000 — Swagger at /swagger (Development)

# second console:
dotnet run --project src/RooyanEventHandler.Worker
```

## Settings to check before launch
| Where | Key | Purpose |
|---|---|---|
| Api appsettings.json | `ConnectionStrings:Default` | PostgreSQL |
| Api appsettings.json | `Auth:Jwt:Key` | **Change in production** (32+ bytes) |
| Worker appsettings.json | `ConnectionStrings:Default` | Same DB |
| Infrastructure | `Resources/Messages/fa/*.json` | Notification templates (`{ "text": "..." }`) |

## Files developers should read first
1. `Infrastructure/Persistence/AppDbContext.cs` — every table, unique constraint and index; soft-delete + timestamps conventions.
2. `Domain/Rules/*.cs` — the business math (capacity latch, discount caps, invoice warnings).
3. `Application/Common/AdminGuard.cs` + `Api/Security/Security.cs` — how tenant/admin identity is resolved server-side.
4. `Application/Features/Payments/PaymentReview.cs` — the idempotent approve/reject chain.
5. `Worker/Program.cs` — all five background jobs and their cadence.

## Authentication model
- **Platform scope**: `POST /api/auth/login` (PlatformAdminUser) → JWT → `Authorization: Bearer`.
- **Bot scope**: headers `X-Client-Id` / `X-Client-Secret` (issued at provisioning; secret shown ONCE) plus acting identity `X-Actor-Telegram-Id` / `X-Actor-Type`. Admin claims are verified against active `BotAdmin` rows server-side.
