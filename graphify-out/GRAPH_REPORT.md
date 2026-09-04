# Graph Report - EventManager  (2026-09-01)

## Corpus Check
- 222 files · ~81,971 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 1853 nodes · 4662 edges · 92 communities (88 shown, 4 thin omitted)
- Extraction: 95% EXTRACTED · 5% INFERRED · 0% AMBIGUOUS · INFERRED: 212 edges (avg confidence: 0.83)
- Token cost: 0 input · 0 output

## Graph Freshness
- Built from commit: `1744dd21`
- Run `git rev-parse HEAD` and compare to check if the graph is stale.
- Run `graphify update .` after code changes (no API cost).

## Community Hubs (Navigation)
- AdminDispatcher
- EventsController
- UpdateDispatcher
- CancellationToken
- TenantIsolationTests
- RegistrationEditRequest
- OwnerMenuHandler
- Queries.cs
- BaseEntity
- RooyanEventHandler.Domain.Enums
- RooyanEventHandler.Application.Common
- IDateTime
- AddAdminBotInstanceId
- IFeatureLimitService
- CancellationToken
- ICurrentContext
- Bots.cs
- .Add
- List
- IRequestHandler
- PublicInfo.cs
- DiscountDto
- RooyanEventHandler.Contracts.Common
- PagedResult
- Discount
- ICommand
- BroadcastHandlers
- Payment
- .CanAccept
- RooyanEventHandler.Bot.csproj
- CreateEventCommand
- List
- AdminAndPublicQueriesTests
- AdminApi
- http
- ITenantScoped
- RooyanEventHandler.Bot.Admin.csproj
- AppDbContext
- RooyanEventHandler.Application.Abstractions
- RooyanEventHandler.slnx
- RooyanEventHandler.Api.csproj
- DetailedRequestLoggingMiddleware
- AppException
- RooyanEventHandler.ServiceOwnerBot.csproj
- ListPaymentReceipts.cs
- BotCredentialAuthenticationHandler
- MemoryAppCache
- JsonNotificationTemplateRenderer
- TransactionBehavior
- RooyanEventHandler — Ubuntu Deployment & Continuous Deployment Guide
- .Handle
- IDomainEvent
- RooyanEventHandler.Infrastructure.csproj
- BackendApiHeaderTests
- SettingsCrudTests
- RooyanEventHandler.Infrastructure.Persistence.Migrations
- SubmitReceipt.cs
- RooyanEventHandler.Application.csproj
- .AddStructuredLogging
- Initial
- AddPosterFileContent
- @fixed
- AddDualFileIdFields
- RooyanEventHandler.Application.Tests.csproj
- ErrorEnvelopeMiddleware
- ListPaymentHistoryHandler
- PaymentReviewHandlers
- RooyanEventHandler Backend (central server)
- SearchParticipantsHandler
- RooyanEventHandler.Api/Program.cs
- RooyanEventHandler Bot (customer bot adapter)
- RooyanEventHandler ServiceOwnerBot (platform admin adapter)
- RooyanEventHandler — Multi-Tenant Telegram Event Management Platform
- AppDbContextModelSnapshot.cs
- BotStrings
- .GetClientBotIds
- BotAdmin
- SecurityRequirementsOperationFilter
- PaymentHistoryDto
- IQuery
- CancelInvoiceHandler
- IAppDbContext
- Registration
- EditRequestReviewHandlers
- CacheKeys
- RooyanEventHandler.Domain.Tests/UnitTest1.cs
- RooyanEventHandler.Worker.csproj
- RooyanEventHandler.Integration.Tests/UnitTest1.cs
- RooyanEventHandler.ServiceOwnerBot.Tests/UnitTest1.cs
- DeepLink.cs
- FeatureKeys.cs

## God Nodes (most connected - your core abstractions)
1. `IAppDbContext` - 114 edges
2. `RooyanEventHandler.Domain.Enums` - 80 edges
3. `AdminDispatcher` - 77 edges
4. `ICurrentContext` - 76 edges
5. `RooyanEventHandler.Domain.Entities` - 70 edges
6. `RooyanEventHandler.Application.Abstractions` - 63 edges
7. `IDateTime` - 47 edges
8. `AppDbContext` - 46 edges
9. `RooyanEventHandler.Application.Common` - 45 edges
10. `ICommand` - 44 edges

## Surprising Connections (you probably didn't know these)
- `AdminConversation` --references--> `PendingPaymentDto`  [EXTRACTED]
  client-bot-admin/src/RooyanEventHandler.Bot.Admin/State/AdminConversation.cs → backend/src/RooyanEventHandler.Contracts/Admin.cs
- `AdminConversation` --references--> `PendingEditRequestDto`  [EXTRACTED]
  client-bot-admin/src/RooyanEventHandler.Bot.Admin/State/AdminConversation.cs → backend/src/RooyanEventHandler.Contracts/Admin.cs
- `AdminConversation` --references--> `EventParticipantDto`  [EXTRACTED]
  client-bot-admin/src/RooyanEventHandler.Bot.Admin/State/AdminConversation.cs → backend/src/RooyanEventHandler.Contracts/Admin.cs
- `AdminConversation` --references--> `ChannelAdminDto`  [EXTRACTED]
  client-bot-admin/src/RooyanEventHandler.Bot.Admin/State/AdminConversation.cs → backend/src/RooyanEventHandler.Contracts/Admin.cs
- `AdminConversation` --references--> `PaymentMethodAdminDto`  [EXTRACTED]
  client-bot-admin/src/RooyanEventHandler.Bot.Admin/State/AdminConversation.cs → backend/src/RooyanEventHandler.Contracts/Admin.cs

## Import Cycles
- None detected.

## Communities (92 total, 4 thin omitted)

### Community 0 - "AdminDispatcher"
Cohesion: 0.06
Nodes (39): CancellationToken, ConcurrentDictionary, Guid, HashSet, List, Task, AdminConversation, AdminConversationStore (+31 more)

### Community 1 - "EventsController"
Cohesion: 0.14
Nodes (22): CancellationToken, EventStatus, Guid, HttpGet, HttpPatch, HttpPost, IActionResult, IMediator (+14 more)

### Community 2 - "UpdateDispatcher"
Cohesion: 0.09
Nodes (27): ConcurrentDictionary, Guid, List, Conversation, ConversationStore, FlowStep, Ui, CallbackQuery (+19 more)

### Community 3 - "CancellationToken"
Cohesion: 0.13
Nodes (25): CancellationToken, Guid, HttpDelete, HttpGet, HttpPatch, HttpPost, IActionResult, IMediator (+17 more)

### Community 4 - "TenantIsolationTests"
Cohesion: 0.09
Nodes (19): Guid, HttpContext, HttpContextCurrentContext, FeatureLimit, ActorType, CancellationToken, Guid, Task (+11 more)

### Community 5 - "RegistrationEditRequest"
Cohesion: 0.20
Nodes (9): DateTimeOffset, Guid, AuditLog, DateTimeOffset, Guid, RegistrationEditRequest, AuditStatus, RegistrationEditRequestStatus (+1 more)

### Community 6 - "OwnerMenuHandler"
Cohesion: 0.06
Nodes (44): BotUserId, CancellationToken, Guid, ILogger, IServiceCollection, List, Task, TelegramUserId (+36 more)

### Community 7 - "Queries.cs"
Cohesion: 0.07
Nodes (48): AllowAnonymous, CancellationToken, Guid, HttpGet, HttpPatch, HttpPost, IActionResult, IMediator (+40 more)

### Community 8 - "BaseEntity"
Cohesion: 0.11
Nodes (20): SetBotStatusRequest, DateTimeOffset, Guid, BaseEntity, DateTimeOffset, Guid, BotCredential, Guid (+12 more)

### Community 9 - "RooyanEventHandler.Domain.Enums"
Cohesion: 0.10
Nodes (5): AuditWriter, RooyanEventHandler.Domain.Enums, RooyanEventHandler.Domain.Common, RooyanEventHandler.Application.Features.Invoices, RooyanEventHandler.Domain.Entities

### Community 10 - "RooyanEventHandler.Application.Common"
Cohesion: 0.12
Nodes (12): RooyanEventHandler.Application.Features.Settings, RooyanEventHandler.Application.Features.Discounts, RooyanEventHandler.Domain.ValueObjects, RooyanEventHandler.Application.Features.Participants, RooyanEventHandler.Application.Features.Registrations, RooyanEventHandler.Application.Features.Admin, RooyanEventHandler.Application.Features.Payments, RooyanEventHandler.Contracts.Settings (+4 more)

### Community 11 - "IDateTime"
Cohesion: 0.13
Nodes (29): AbstractValidator, DateTimeOffset, IDateTime, BroadcastValidator, CreatePersonalDiscountValidator, CreateDiscountValidator, UpdateEventValidator, StartRegistrationValidator (+21 more)

### Community 12 - "AddAdminBotInstanceId"
Cohesion: 0.25
Nodes (4): MigrationBuilder, ModelBuilder, AddAdminBotInstanceId, Migration

### Community 13 - "IFeatureLimitService"
Cohesion: 0.18
Nodes (12): CancellationToken, Guid, Task, IFeatureLimitService, CancellationToken, Guid, Task, CreatePersonalDiscountCommand (+4 more)

### Community 14 - "CancellationToken"
Cohesion: 0.22
Nodes (13): CancellationToken, Guid, HttpDelete, HttpGet, HttpPatch, HttpPost, IActionResult, IMediator (+5 more)

### Community 15 - "ICurrentContext"
Cohesion: 0.26
Nodes (9): Guid, ICurrentContext, CancellationToken, Task, GetSettingsHandler, GetSettingsQuery, UpdateSettingsCommand, UpdateSettingsHandler (+1 more)

### Community 16 - "Bots.cs"
Cohesion: 0.19
Nodes (17): CancellationToken, Guid, Task, ClientBotDto, GetClientBotHandler, GetClientBotQuery, ProvisionAdminBotCommand, ProvisionAdminBotHandler (+9 more)

### Community 17 - ".Add"
Cohesion: 0.16
Nodes (19): DateTimeOffset, Guid, CancellationToken, DateTimeOffset, Guid, Task, CreatePlanCommand, CreatePlanHandler (+11 more)

### Community 18 - "List"
Cohesion: 0.21
Nodes (16): CancellationToken, List, Task, ListActivePaymentMethodsHandler, ListActivePaymentMethodsQuery, ListPendingEditRequestsHandler, ListPendingEditRequestsQuery, ListPendingPaymentsHandler (+8 more)

### Community 19 - "IRequestHandler"
Cohesion: 0.16
Nodes (19): CancellationToken, Guid, Task, RemoveParticipantCommand, RemoveParticipantHandler, CancellationToken, Guid, List (+11 more)

### Community 21 - "DiscountDto"
Cohesion: 0.27
Nodes (10): List, CreateDiscountHandler, ListDiscountsHandler, ListDiscountsQuery, DateTimeOffset, DiscountApplicabilityType, DiscountScopeType, DiscountValueType (+2 more)

### Community 22 - "RooyanEventHandler.Contracts.Common"
Cohesion: 0.14
Nodes (18): AdminApiException, ClientBotDto, ReceiptFileInfo, BackendApiException, RooyanEventHandler.Contracts.Events, RooyanEventHandler.Contracts.Registrations, RooyanEventHandler.Contracts.Admin, RooyanEventHandler.Bot.UpdateHandlers (+10 more)

### Community 23 - "PagedResult"
Cohesion: 0.31
Nodes (10): ListEventParticipantsHandler, ListEventParticipantsQuery, ListBotsHandler, ListBotsQuery, EventParticipantDto, IReadOnlyList, ErrorEnvelope, PagedRequest (+2 more)

### Community 24 - "Discount"
Cohesion: 0.16
Nodes (15): DateTimeOffset, CreateDiscountCommand, Guid, ContactMethod, DateTimeOffset, Guid, List, Discount (+7 more)

### Community 25 - "ICommand"
Cohesion: 0.18
Nodes (15): IAdminRequest, ICommand, CancellationToken, Guid, Task, DeleteDiscountCommand, DeleteDiscountHandler, DisableDiscountCommand (+7 more)

### Community 26 - "BroadcastHandlers"
Cohesion: 0.07
Nodes (41): AdminMeDto, BotUserId, CancellationToken, Guid, List, Task, TelegramUserId, BroadcastHandlers (+33 more)

### Community 27 - "Payment"
Cohesion: 0.09
Nodes (21): DateTimeOffset, Guid, Invoice, DateTimeOffset, Guid, List, Payment, Guid (+13 more)

### Community 28 - ".CanAccept"
Cohesion: 0.05
Nodes (42): CancellationToken, Guid, Task, ApplyDiscountCommand, ApplyDiscountHandler, CancellationToken, Guid, Task (+34 more)

### Community 29 - "RooyanEventHandler.Bot.csproj"
Cohesion: 0.12
Nodes (15): net10.0, Microsoft.Extensions.Hosting (10.0.11), Serilog (4.4.0), Serilog.AspNetCore (10.0.0), Serilog.Extensions.Hosting (10.0.0), Serilog.Settings.Configuration (10.0.1), Telegram.Bot (22.10.2.1), Microsoft.NET.Sdk (+7 more)

### Community 30 - "CreateEventCommand"
Cohesion: 0.12
Nodes (26): DateTimeOffset, List, CreateEventCommand, CreateEventValidator, CancellationToken, Guid, Task, GetEventHandler (+18 more)

### Community 31 - "List"
Cohesion: 0.31
Nodes (11): List, ListAllChannelsHandler, ListAllChannelsQuery, ListAllContactMethodsHandler, ListAllContactMethodsQuery, ListAllPaymentMethodsHandler, ListAllPaymentMethodsQuery, ContactMethodType (+3 more)

### Community 32 - "AdminAndPublicQueriesTests"
Cohesion: 0.24
Nodes (7): CancellationToken, Task, Event, Fact, Guid, Task, AdminAndPublicQueriesTests

### Community 33 - "AdminApi"
Cohesion: 0.07
Nodes (26): Func, HttpClient, HttpMethod, HttpRequestMessage, IConfiguration, Task, AdminApi, ConfigHolder (+18 more)

### Community 34 - "http"
Cohesion: 0.13
Nodes (15): ASPNETCORE_ENVIRONMENT, applicationUrl, commandName, dotnetRunMessages, environmentVariables, launchBrowser, applicationUrl, commandName (+7 more)

### Community 35 - "ITenantScoped"
Cohesion: 0.12
Nodes (14): Guid, ITenantScoped, DateTimeOffset, Guid, BlockedUser, Guid, BotSetting, Guid (+6 more)

### Community 36 - "RooyanEventHandler.Bot.Admin.csproj"
Cohesion: 0.13
Nodes (13): net10.0, Microsoft.Extensions.Hosting (10.0.11), Serilog (4.4.0), Serilog.AspNetCore (10.0.0), Serilog.Settings.Configuration (10.0.1), Telegram.Bot (22.10.2.1), Microsoft.NET.Sdk, net10.0 (+5 more)

### Community 37 - "AppDbContext"
Cohesion: 0.13
Nodes (15): DateTimeOffset, Guid, Notification, Guid, Person, DateTimeOffset, Guid, RefreshToken (+7 more)

### Community 38 - "RooyanEventHandler.Application.Abstractions"
Cohesion: 0.09
Nodes (14): AdminGuard, IConfiguration, IServiceCollection, DependencyInjection, Fact, UnitTest1, RooyanEventHandler.Infrastructure.Telegram, RooyanEventHandler.Infrastructure.Caching (+6 more)

### Community 39 - "RooyanEventHandler.slnx"
Cohesion: 0.16
Nodes (10): net10.0, Microsoft.NET.Sdk, net10.0, Microsoft.NET.Sdk, net10.0, coverlet.collector (10.0.1), Microsoft.NET.Test.Sdk (18.9.0), xunit (2.9.3) (+2 more)

### Community 40 - "RooyanEventHandler.Api.csproj"
Cohesion: 0.13
Nodes (13): net10.0, Microsoft.EntityFrameworkCore.Design (10.0.11), Serilog.AspNetCore (10.0.0), net10.0, coverlet.collector (10.0.1), Microsoft.NET.Test.Sdk (18.9.0), xunit (2.9.3), xunit.runner.visualstudio (4.0.0) (+5 more)

### Community 41 - "DetailedRequestLoggingMiddleware"
Cohesion: 0.18
Nodes (11): DateTimeOffset, HttpContext, IConfiguration, ILogger, RequestDelegate, Task, DetailedRequestLoggingMiddleware, HttpRequest (+3 more)

### Community 42 - "AppException"
Cohesion: 0.22
Nodes (6): AppException, BusinessRuleException, ConflictException, ForbiddenException, NotFoundException, UnauthorizedException

### Community 43 - "RooyanEventHandler.ServiceOwnerBot.csproj"
Cohesion: 0.15
Nodes (11): net10.0, Microsoft.Extensions.Hosting (10.0.11), Serilog.AspNetCore (10.0.0), Telegram.Bot (22.10.2.1), Microsoft.NET.Sdk, net10.0, coverlet.collector (6.0.4), Microsoft.NET.Test.Sdk (17.14.1) (+3 more)

### Community 44 - "ListPaymentReceipts.cs"
Cohesion: 0.30
Nodes (12): CancellationToken, Guid, List, Task, GetReceiptFileContentHandler, GetReceiptFileContentQuery, ListPaymentReceiptsHandler, ListPaymentReceiptsQuery (+4 more)

### Community 45 - "BotCredentialAuthenticationHandler"
Cohesion: 0.06
Nodes (33): AuthenticateResult, AuthenticationHandler, AuthenticationSchemeOptions, ILogger, string, Task, BotCredentialAuthenticationHandler, BotCredentialClaims (+25 more)

### Community 46 - "MemoryAppCache"
Cohesion: 0.17
Nodes (5): TimeSpan, IAppCache, TimeSpan, MemoryAppCache, IMemoryCache

### Community 47 - "JsonNotificationTemplateRenderer"
Cohesion: 0.17
Nodes (8): IReadOnlyDictionary, INotificationTemplateRenderer, ConcurrentDictionary, IReadOnlyDictionary, string, JsonNotificationTemplateRenderer, Key, Locale

### Community 48 - "TransactionBehavior"
Cohesion: 0.06
Nodes (24): CancellationToken, ILogger, RequestHandlerDelegate, Task, LoggingBehavior, CancellationToken, RequestHandlerDelegate, Task (+16 more)

### Community 49 - "RooyanEventHandler — Ubuntu Deployment & Continuous Deployment Guide"
Cohesion: 0.20
Nodes (9): 1. Server preparation (one-time), 2. Get the code onto the server, 3. Production configuration, 4. Publish + systemd services, 5. Nginx + HTTPS, 6. Continuous deployment — merging changes, 7. First-deployment checklist, PostgreSQL via Docker (matches your dev setup) (+1 more)

### Community 50 - ".Handle"
Cohesion: 0.23
Nodes (8): CancellationToken, Task, GetStatisticsHandler, GetStatisticsQuery, DiscountUsageSummaryDto, StatisticsDto, RevenueRules, RooyanEventHandler.Contracts.Statistics

### Community 51 - "IDomainEvent"
Cohesion: 0.32
Nodes (10): DateTimeOffset, Guid, EventCancelled, EventCapacityReopened, EventUpdated, RegistrationConfirmed, DateTimeOffset, Guid (+2 more)

### Community 52 - "RooyanEventHandler.Infrastructure.csproj"
Cohesion: 0.15
Nodes (12): net10.0, Microsoft.EntityFrameworkCore.Design (10.0.11), Serilog.AspNetCore (10.0.0), Telegram.Bot (22.10.2.1), Microsoft.NET.Sdk, Microsoft.AspNetCore.Authentication.JwtBearer (10.0.11), Microsoft.AspNetCore.DataProtection.Extensions (10.0.11), Microsoft.EntityFrameworkCore.Relational (10.0.11) (+4 more)

### Community 53 - "BackendApiHeaderTests"
Cohesion: 0.10
Nodes (21): Func, HttpClient, HttpMethod, HttpRequestMessage, IConfiguration, Task, BackendApi, ConfigHolder (+13 more)

### Community 54 - "SettingsCrudTests"
Cohesion: 0.06
Nodes (28): CancellationToken, HttpPost, IActionResult, IMediator, ProducesResponseType, Task, UsersController, CancellationToken (+20 more)

### Community 55 - "RooyanEventHandler.Infrastructure.Persistence.Migrations"
Cohesion: 0.28
Nodes (4): MigrationBuilder, ModelBuilder, DualImageFieldsFixed, RooyanEventHandler.Infrastructure.Persistence.Migrations

### Community 56 - "SubmitReceipt.cs"
Cohesion: 0.07
Nodes (29): ISecretProtector, CancellationToken, Guid, Task, ITelegramFileSender, CancellationToken, Task, UploadPhotoForClientBotCommand (+21 more)

### Community 57 - "RooyanEventHandler.Application.csproj"
Cohesion: 0.18
Nodes (10): net10.0, Microsoft.NET.Sdk, FluentValidation.DependencyInjectionExtensions (12.1.1), Mapster (10.0.12), Mapster.DependencyInjection (10.0.12), MediatR (14.2.0), Microsoft.EntityFrameworkCore (10.0.11), Microsoft.Extensions.Configuration.Abstractions (10.0.11) (+2 more)

### Community 58 - ".AddStructuredLogging"
Cohesion: 0.32
Nodes (5): Action, IConfiguration, StructuredLogging, IHostBuilder, LoggerConfiguration

### Community 59 - "Initial"
Cohesion: 0.29
Nodes (3): MigrationBuilder, ModelBuilder, Initial

### Community 60 - "AddPosterFileContent"
Cohesion: 0.29
Nodes (3): MigrationBuilder, ModelBuilder, AddPosterFileContent

### Community 61 - "@fixed"
Cohesion: 0.29
Nodes (3): MigrationBuilder, ModelBuilder, @fixed

### Community 62 - "AddDualFileIdFields"
Cohesion: 0.29
Nodes (3): MigrationBuilder, ModelBuilder, AddDualFileIdFields

### Community 63 - "RooyanEventHandler.Application.Tests.csproj"
Cohesion: 0.20
Nodes (9): net10.0, coverlet.collector (10.0.1), Microsoft.NET.Test.Sdk (18.9.0), xunit (2.9.3), xunit.runner.visualstudio (4.0.0), Microsoft.NET.Sdk, FluentAssertions (8.10.0), Microsoft.EntityFrameworkCore.InMemory (10.0.11) (+1 more)

### Community 64 - "ErrorEnvelopeMiddleware"
Cohesion: 0.43
Nodes (5): HttpContext, ILogger, RequestDelegate, Task, ErrorEnvelopeMiddleware

### Community 65 - "ListPaymentHistoryHandler"
Cohesion: 0.39
Nodes (8): CancellationToken, DateTimeOffset, Guid, List, Task, ListPaymentHistoryHandler, ListPaymentHistoryQuery, PaymentHistoryDto

### Community 66 - "PaymentReviewHandlers"
Cohesion: 0.56
Nodes (7): CancellationToken, Guid, Task, ApprovePaymentCommand, PaymentReviewHandlers, PaymentReviewResult, RejectPaymentCommand

### Community 67 - "RooyanEventHandler Backend (central server)"
Cohesion: 0.29
Nodes (6): Authentication model, Files developers should read first, Projects, Restore & run, RooyanEventHandler Backend (central server), Settings to check before launch

### Community 68 - "SearchParticipantsHandler"
Cohesion: 0.48
Nodes (6): CancellationToken, Guid, Task, ParticipantSearchItemDto, SearchParticipantsHandler, SearchParticipantsQuery

### Community 69 - "RooyanEventHandler.Api/Program.cs"
Cohesion: 0.20
Nodes (6): Program, DateTimeOffset, UtcClock, RooyanEventHandler.Infrastructure.Jobs, RooyanEventHandler.Infrastructure, RooyanEventHandler.Api.Middleware

### Community 70 - "RooyanEventHandler Bot (customer bot adapter)"
Cohesion: 0.29
Nodes (6): Files developers should read first, Flows implemented, Restore & run, RooyanEventHandler Bot (customer bot adapter), Settings (`src/RooyanEventHandler.Bot/appsettings.json`), Tests

### Community 71 - "RooyanEventHandler ServiceOwnerBot (platform admin adapter)"
Cohesion: 0.33
Nodes (5): Files developers should read first, Restore & run, RooyanEventHandler ServiceOwnerBot (platform admin adapter), Settings (`src/RooyanEventHandler.ServiceOwnerBot/appsettings.json`), Tests

### Community 72 - "RooyanEventHandler — Multi-Tenant Telegram Event Management Platform"
Cohesion: 0.33
Nodes (5): Decisions locked with product owner, Key conventions (enforced by code), Quick start (development), RooyanEventHandler — Multi-Tenant Telegram Event Management Platform, Tests

### Community 73 - "AppDbContextModelSnapshot.cs"
Cohesion: 0.40
Nodes (3): ModelBuilder, AppDbContextModelSnapshot, ModelSnapshot

### Community 74 - "BotStrings"
Cohesion: 0.40
Nodes (3): Dictionary, Lazy, BotStrings

### Community 75 - ".GetClientBotIds"
Cohesion: 0.50
Nodes (3): Guid, ClientBotResolver, IQueryable

### Community 76 - "BotAdmin"
Cohesion: 0.50
Nodes (4): TenantAdminDto, Guid, BotAdmin, BotAdminRole

### Community 77 - "SecurityRequirementsOperationFilter"
Cohesion: 0.29
Nodes (5): SecurityRequirementsOperationFilter, RooyanEventHandler.Api.Swagger, IOperationFilter, OpenApiOperation, OperationFilterContext

### Community 78 - "PaymentHistoryDto"
Cohesion: 0.67
Nodes (3): DateTimeOffset, Guid, PaymentHistoryDto

### Community 80 - "IQuery"
Cohesion: 0.36
Nodes (8): IQuery, CancellationToken, List, Task, ListMyEventsHandler, ListMyEventsQuery, IRequest, MyEventDto

### Community 81 - "CancelInvoiceHandler"
Cohesion: 0.52
Nodes (5): CancellationToken, Guid, Task, CancelInvoiceCommand, CancelInvoiceHandler

### Community 82 - "IAppDbContext"
Cohesion: 0.13
Nodes (18): CancellationToken, DbSet, Task, IAppDbContext, CancellationToken, Guid, Task, CancelEventCommand (+10 more)

### Community 83 - "Registration"
Cohesion: 0.15
Nodes (13): DateTimeOffset, Guid, BotUser, DateTimeOffset, Guid, List, Event, Guid (+5 more)

### Community 84 - "EditRequestReviewHandlers"
Cohesion: 0.23
Nodes (7): CancellationToken, Guid, Task, ApproveEditRequestCommand, EditRequestReviewHandlers, RejectEditRequestCommand, PhoneNumber

### Community 87 - "RooyanEventHandler.Domain.Tests/UnitTest1.cs"
Cohesion: 0.40
Nodes (3): Fact, UnitTest1, RooyanEventHandler.Domain.Tests

### Community 91 - "RooyanEventHandler.Worker.csproj"
Cohesion: 0.40
Nodes (4): net10.0, Microsoft.Extensions.Hosting (10.0.11), Serilog.Extensions.Hosting (10.0.0), Microsoft.NET.Sdk

### Community 92 - "RooyanEventHandler.Integration.Tests/UnitTest1.cs"
Cohesion: 0.40
Nodes (3): Fact, UnitTest1, RooyanEventHandler.Integration.Tests

### Community 93 - "RooyanEventHandler.ServiceOwnerBot.Tests/UnitTest1.cs"
Cohesion: 0.40
Nodes (3): RooyanEventHandler.ServiceOwnerBot.Tests, Fact, UnitTest1

## Knowledge Gaps
- **145 isolated node(s):** `Program`, `$schema`, `commandName`, `dotnetRunMessages`, `launchBrowser` (+140 more)
  These have ≤1 connection - possible missing edges or undocumented components.
- **4 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `RooyanEventHandler.Domain.Enums` connect `RooyanEventHandler.Domain.Enums` to `RegistrationEditRequest`, `OwnerMenuHandler`, `Queries.cs`, `RooyanEventHandler.Application.Common`, `IDateTime`, `CancellationToken`, `Bots.cs`, `.Add`, `List`, `PublicInfo.cs`, `RooyanEventHandler.Contracts.Common`, `PagedResult`, `Discount`, `BroadcastHandlers`, `Payment`, `.CanAccept`, `CreateEventCommand`, `RooyanEventHandler.Application.Abstractions`, `BotCredentialAuthenticationHandler`, `SubmitReceipt.cs`?**
  _High betweenness centrality (0.191) - this node is a cross-community bridge._
- **Why does `RooyanEventHandler.Application.Abstractions` connect `RooyanEventHandler.Application.Abstractions` to `TenantIsolationTests`, `RooyanEventHandler.Api/Program.cs`, `OwnerMenuHandler`, `Queries.cs`, `RooyanEventHandler.Domain.Enums`, `RooyanEventHandler.Application.Common`, `IDateTime`, `ListPaymentReceipts.cs`, `BotCredentialAuthenticationHandler`, `MemoryAppCache`, `JsonNotificationTemplateRenderer`, `Bots.cs`, `.Add`, `PublicInfo.cs`, `RooyanEventHandler.Contracts.Common`, `SettingsCrudTests`, `SubmitReceipt.cs`?**
  _High betweenness centrality (0.116) - this node is a cross-community bridge._
- **Why does `IAppDbContext` connect `IAppDbContext` to `EventsController`, `TenantIsolationTests`, `RegistrationEditRequest`, `OwnerMenuHandler`, `Queries.cs`, `BaseEntity`, `IDateTime`, `IFeatureLimitService`, `ICurrentContext`, `Bots.cs`, `.Add`, `List`, `IRequestHandler`, `DiscountDto`, `PagedResult`, `Discount`, `ICommand`, `BroadcastHandlers`, `Payment`, `.CanAccept`, `CreateEventCommand`, `List`, `ITenantScoped`, `AppDbContext`, `RooyanEventHandler.Application.Abstractions`, `ListPaymentReceipts.cs`, `BotCredentialAuthenticationHandler`, `TransactionBehavior`, `.Handle`, `SettingsCrudTests`, `SubmitReceipt.cs`, `ListPaymentHistoryHandler`, `PaymentReviewHandlers`, `SearchParticipantsHandler`, `.GetClientBotIds`, `BotAdmin`, `IQuery`, `CancelInvoiceHandler`, `Registration`, `EditRequestReviewHandlers`?**
  _High betweenness centrality (0.090) - this node is a cross-community bridge._
- **What connects `Program`, `$schema`, `commandName` to the rest of the system?**
  _145 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `AdminDispatcher` be split into smaller, more focused modules?**
  _Cohesion score 0.05901696088611977 - nodes in this community are weakly interconnected._
- **Should `EventsController` be split into smaller, more focused modules?**
  _Cohesion score 0.13513513513513514 - nodes in this community are weakly interconnected._
- **Should `UpdateDispatcher` be split into smaller, more focused modules?**
  _Cohesion score 0.088841882601798 - nodes in this community are weakly interconnected._