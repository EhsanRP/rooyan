# RooyanEventHandler Bot (customer bot adapter)

Thin Telegram transport for ONE tenant (one deployment per customer bot).
Contains zero business rules — every decision comes from the central API.

## Restore & run
```bash
dotnet restore
dotnet run --project src/RooyanEventHandler.Bot
```

## Settings (`src/RooyanEventHandler.Bot/appsettings.json`)
| Key | Purpose |
|---|---|
| `Telegram:BotToken` | Token from BotFather for THIS tenant's bot |
| `Backend:BaseUrl` | Central API root |
| `Backend:ClientId` / `ClientSecret` | Credential pair from provisioning (`POST /api/platform/bots`) — secret shown once |
| `Bot:Mode` | `Polling` (development) or `Webhook` (production) |
| `Bot:BaseUrl` | Public HTTPS URL used to register the webhook in Webhook mode |

## Files developers should read first
1. `UpdateHandlers/UpdateDispatcher.cs` — full conversation state machine (`State/FlowStep`): start → event detail → participants → confirm → discount → receipt.
2. `ApiClient/BackendApi.cs` — how tenant + acting-user headers are attached to every call.
3. `State/Conversation.cs` — per-chat state store, cancel semantics, Persian UI strings.

## Flows implemented
- `/start` (+ deep link `/start event_<token>` opens event directly)
- Event list/detail; Register button hidden with exact reason when closed
- Registration: main participant → companions → amounts → confirm → optional discount
- Receipt upload (single photo or album merged into ONE backend submission)
- Cancel at every step (releases invoice/reservation server-side)

## Tests
```bash
dotnet test
```
