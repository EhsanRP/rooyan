# RooyanEventHandler ServiceOwnerBot (platform admin adapter)

Telegram client for the platform owner: manage customer bots, plans, features,
subscriptions (spec §16). One deployment serves the whole platform.

## Restore & run
```bash
dotnet restore
dotnet run --project src/RooyanEventHandler.ServiceOwnerBot
```

## Settings (`src/RooyanEventHandler.ServiceOwnerBot/appsettings.json`)
| Key | Purpose |
|---|---|
| `Telegram:BotToken` | Owner bot token from BotFather |
| `Backend:BaseUrl` | Central API root |
| `Auth:Username` / `Password` | PlatformAdminUser credentials — used once at startup to fetch a JWT (`POST /api/auth/login`) |

> Create the first platform admin by inserting a `PlatformAdminUser` row (hash via ASP.NET Identity PasswordHasher) or expose an admin-seeding endpoint before first run.

## Files developers should read first
1. `Program.cs` → `OwnerMenuHandler` — menus, bot list with activate/deactivate toggles, plan surfaces.
2. `LoginAndPollingService` — startup login/retry and long-polling loop.

## Tests
```bash
dotnet test
```
