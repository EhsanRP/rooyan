# Graph Report - EventManager  (2026-08-30)

## Corpus Check
- 206 files · ~72,594 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 1715 nodes · 4422 edges · 99 communities (92 shown, 7 thin omitted)
- Extraction: 96% EXTRACTED · 4% INFERRED · 0% AMBIGUOUS · INFERRED: 162 edges (avg confidence: 0.82)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- Admin Bot Dispatcher
- Client Bot Dispatcher
- Event Commands & Handlers
- Payment & Receipt Handling
- Registration Flow
- Domain Entities - Events & Guides
- Domain Entities - Payments & Invoices
- Domain Entities - Users & Registrations
- Admin Bot State & Conversations
- Admin Bot Update Handlers
- Discount Features
- Abstractions & Settings
- EF Core Migrations
- Validation & Broadcasts
- Settings Controllers
- Event Lifecycle & Admin Guard
- Platform Bots & Provisioning
- Audit Writer & Plans
- Admin Queries & Participants
- DbContext & Tenant Admins
- Public Info & Admin Me
- Discount CRUD
- Owner Bot Program
- Client Bot Resolver & Search
- Domain Entities - Discounts & Contacts
- Markers & Block Handlers
- Broadcast Handlers
- Invoice & Payment Entities
- Capacity Rules & Tests
- Client Bot Project Config
- Event Queries & Contracts
- Settings List Handlers
- AppDbContext & Integration Tests
- Admin Bot Tests
- Launch Settings
- Tenant Scoped & Blocked Users
- Admin Bot Project Config
- Broadcast & Notification Entities
- Infrastructure DI & Caching
- Backend Project Configs
- API & Integration Tests
- Event Queries (incl Poster)
- Update Event Handler
- Owner Bot Project Config
- Payment Receipt Queries
- Security & Auth Handlers
- Caching Abstractions
- Notification Templates
- Application DI & Mapping
- Registration & Domain Rules
- Statistics & Revenue Rules
- Domain Events
- Infrastructure Config
- Client Bot Tests
- Users Controller
- Security Abstractions
- Telegram Sender
- Application Package Config
- Registrations Contracts
- Community 59
- Community 60
- Community 61
- Community 62
- Community 63
- Community 64
- Community 65
- Community 66
- Community 67
- Community 68
- Community 69
- Community 70
- Community 71
- Community 72
- Community 73
- Community 74
- Community 75
- Community 76
- Community 77
- Community 78
- Community 79
- Community 80
- Community 81
- Community 82
- Community 83
- Community 84
- Community 85
- Community 86
- Community 87
- Community 88
- Community 89
- Community 90
- Community 91
- Community 92
- Community 93
- Community 94
- Community 95
- Community 96
- Community 97

## God Nodes (most connected - your core abstractions)
1. `IAppDbContext` - 114 edges
2. `RooyanEventHandler.Domain.Enums` - 77 edges
3. `ICurrentContext` - 76 edges
4. `RooyanEventHandler.Domain.Entities` - 70 edges
5. `AdminDispatcher` - 61 edges
6. `RooyanEventHandler.Application.Abstractions` - 60 edges
7. `IDateTime` - 47 edges
8. `AppDbContext` - 46 edges
9. `RooyanEventHandler.Application.Common` - 44 edges
10. `ICommand` - 43 edges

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

## Communities (99 total, 7 thin omitted)

### Community 0 - "Admin Bot Dispatcher"
Cohesion: 0.06
Nodes (36): Func, HttpClient, HttpMethod, HttpRequestMessage, Task, AdminApi, CancellationToken, ConcurrentDictionary (+28 more)

### Community 1 - "Client Bot Dispatcher"
Cohesion: 0.05
Nodes (51): CancellationToken, EventStatus, Guid, HttpGet, HttpPatch, HttpPost, IActionResult, IMediator (+43 more)

### Community 2 - "Event Commands & Handlers"
Cohesion: 0.07
Nodes (34): Dictionary, Lazy, BotStrings, ConcurrentDictionary, Guid, List, Conversation, ConversationStore (+26 more)

### Community 3 - "Payment & Receipt Handling"
Cohesion: 0.13
Nodes (25): CancellationToken, Guid, HttpDelete, HttpGet, HttpPatch, HttpPost, IActionResult, IMediator (+17 more)

### Community 4 - "Registration Flow"
Cohesion: 0.11
Nodes (14): FeatureLimit, CancellationToken, Guid, Task, FeatureLimitService, CancellationToken, DateTimeOffset, Event (+6 more)

### Community 5 - "Domain Entities - Events & Guides"
Cohesion: 0.08
Nodes (37): Guid, HttpContext, HttpContextCurrentContext, ListBotsQuery, CancellationToken, DateTimeOffset, Guid, IReadOnlyList (+29 more)

### Community 6 - "Domain Entities - Payments & Invoices"
Cohesion: 0.08
Nodes (31): BotUserId, CancellationToken, Guid, ILogger, IServiceCollection, List, Task, TelegramUserId (+23 more)

### Community 7 - "Domain Entities - Users & Registrations"
Cohesion: 0.13
Nodes (25): AllowAnonymous, CancellationToken, Guid, HttpGet, HttpPatch, HttpPost, IActionResult, IMediator (+17 more)

### Community 8 - "Admin Bot State & Conversations"
Cohesion: 0.07
Nodes (36): DateTimeOffset, Guid, BaseEntity, DateTimeOffset, Guid, BotCredential, Guid, List (+28 more)

### Community 10 - "Discount Features"
Cohesion: 0.17
Nodes (10): RooyanEventHandler.Application.Features.Settings, RooyanEventHandler.Domain.Enums, RooyanEventHandler.Application.Features.Discounts, RooyanEventHandler.Application.Features.Participants, RooyanEventHandler.Application.Features.Admin, RooyanEventHandler.Application.Features.Payments, RooyanEventHandler.Application.Features.Events, RooyanEventHandler.Application.Features.Statistics (+2 more)

### Community 11 - "Abstractions & Settings"
Cohesion: 0.17
Nodes (23): CancellationToken, Task, DateTimeOffset, IDateTime, CancellationToken, Guid, Task, CreateChannelCommand (+15 more)

### Community 12 - "EF Core Migrations"
Cohesion: 0.08
Nodes (14): MigrationBuilder, ModelBuilder, Initial, MigrationBuilder, ModelBuilder, AddAdminBotInstanceId, MigrationBuilder, ModelBuilder (+6 more)

### Community 13 - "Validation & Broadcasts"
Cohesion: 0.09
Nodes (26): AbstractValidator, CancellationToken, Guid, Task, IFeatureLimitService, BroadcastValidator, CancellationToken, Guid (+18 more)

### Community 14 - "Settings Controllers"
Cohesion: 0.22
Nodes (13): CancellationToken, Guid, HttpDelete, HttpGet, HttpPatch, HttpPost, IActionResult, IMediator (+5 more)

### Community 15 - "Event Lifecycle & Admin Guard"
Cohesion: 0.12
Nodes (22): Guid, ICurrentContext, AdminGuard, CancellationToken, Guid, Task, CancelEventCommand, CancelEventHandler (+14 more)

### Community 16 - "Platform Bots & Provisioning"
Cohesion: 0.19
Nodes (17): CancellationToken, Guid, Task, ClientBotDto, GetClientBotHandler, GetClientBotQuery, ProvisionAdminBotCommand, ProvisionAdminBotHandler (+9 more)

### Community 17 - "Audit Writer & Plans"
Cohesion: 0.15
Nodes (20): DateTimeOffset, Guid, AuditWriter, CancellationToken, DateTimeOffset, Guid, Task, CreatePlanCommand (+12 more)

### Community 18 - "Admin Queries & Participants"
Cohesion: 0.18
Nodes (19): IQuery, CancellationToken, List, Task, ListActivePaymentMethodsHandler, ListActivePaymentMethodsQuery, ListPendingEditRequestsHandler, ListPendingEditRequestsQuery (+11 more)

### Community 19 - "DbContext & Tenant Admins"
Cohesion: 0.19
Nodes (18): DbSet, IAppDbContext, ListBotsHandler, CancellationToken, Guid, List, Task, AddTenantAdminCommand (+10 more)

### Community 20 - "Public Info & Admin Me"
Cohesion: 0.20
Nodes (16): AdminMeDto, CancellationToken, List, Task, GetAdminMeHandler, GetAdminMeQuery, ListChannelsHandler, ListChannelsQuery (+8 more)

### Community 21 - "Discount CRUD"
Cohesion: 0.17
Nodes (16): CancellationToken, Guid, List, Task, CreateDiscountHandler, DeleteDiscountCommand, DeleteDiscountHandler, DisableDiscountCommand (+8 more)

### Community 22 - "Owner Bot Program"
Cohesion: 0.17
Nodes (13): IServiceProvider, CallbackQuery, CancellationToken, HashSet, HttpClient, IConfiguration, ILogger, ITelegramBotClient (+5 more)

### Community 23 - "Client Bot Resolver & Search"
Cohesion: 0.18
Nodes (16): Guid, ClientBotResolver, ListEventParticipantsHandler, ListEventParticipantsQuery, CancellationToken, Guid, Task, ParticipantSearchItemDto (+8 more)

### Community 24 - "Domain Entities - Discounts & Contacts"
Cohesion: 0.12
Nodes (19): DateTimeOffset, CreateDiscountCommand, TenantAdminDto, Guid, BotAdmin, Guid, ContactMethod, DateTimeOffset (+11 more)

### Community 25 - "Markers & Block Handlers"
Cohesion: 0.22
Nodes (14): IAdminRequest, ICommand, CancellationToken, Guid, Task, BlockBotUserCommand, BlockHandlers, UnblockBotUserCommand (+6 more)

### Community 26 - "Broadcast Handlers"
Cohesion: 0.22
Nodes (14): BotUserId, CancellationToken, Guid, List, Task, TelegramUserId, BroadcastHandlers, PreviewBroadcastCommand (+6 more)

### Community 27 - "Invoice & Payment Entities"
Cohesion: 0.13
Nodes (15): DateTimeOffset, Guid, Invoice, DateTimeOffset, Guid, List, Payment, DateTimeOffset (+7 more)

### Community 28 - "Capacity Rules & Tests"
Cohesion: 0.20
Nodes (6): CapacityDecision, CapacityRules, Fact, InlineData, Theory, CapacityRulesTests

### Community 29 - "Client Bot Project Config"
Cohesion: 0.12
Nodes (15): net10.0, Microsoft.Extensions.Hosting (10.0.11), Serilog (4.4.0), Serilog.AspNetCore (10.0.0), Serilog.Extensions.Hosting (10.0.0), Serilog.Settings.Configuration (10.0.1), Telegram.Bot (22.10.2.1), Microsoft.NET.Sdk (+7 more)

### Community 30 - "Event Queries & Contracts"
Cohesion: 0.20
Nodes (14): ListEventsHandler, ListEventsQuery, Guid, MyEventDto, DateTimeOffset, Guid, IReadOnlyList, EventDetailDto (+6 more)

### Community 31 - "Settings List Handlers"
Cohesion: 0.24
Nodes (14): List, ListAllChannelsHandler, ListAllChannelsQuery, ListAllContactMethodsHandler, ListAllContactMethodsQuery, ListAllPaymentMethodsHandler, ListAllPaymentMethodsQuery, BotAdminRole (+6 more)

### Community 32 - "AppDbContext & Integration Tests"
Cohesion: 0.26
Nodes (7): CancellationToken, Task, Event, Fact, Guid, Task, AdminAndPublicQueriesTests

### Community 33 - "Admin Bot Tests"
Cohesion: 0.15
Nodes (13): Action, CancellationToken, CaptureHandler, Fact, HttpClient, HttpRequestMessage, HttpResponseMessage, string (+5 more)

### Community 34 - "Launch Settings"
Cohesion: 0.13
Nodes (15): ASPNETCORE_ENVIRONMENT, applicationUrl, commandName, dotnetRunMessages, environmentVariables, launchBrowser, applicationUrl, commandName (+7 more)

### Community 35 - "Tenant Scoped & Blocked Users"
Cohesion: 0.12
Nodes (14): Guid, ITenantScoped, DateTimeOffset, Guid, BlockedUser, Guid, BotSetting, Guid (+6 more)

### Community 36 - "Admin Bot Project Config"
Cohesion: 0.13
Nodes (13): net10.0, Microsoft.Extensions.Hosting (10.0.11), Serilog (4.4.0), Serilog.AspNetCore (10.0.0), Serilog.Settings.Configuration (10.0.1), Telegram.Bot (22.10.2.1), Microsoft.NET.Sdk, net10.0 (+5 more)

### Community 37 - "Broadcast & Notification Entities"
Cohesion: 0.15
Nodes (14): DateTimeOffset, Guid, List, Broadcast, DateTimeOffset, Guid, BroadcastRecipient, DateTimeOffset (+6 more)

### Community 38 - "Infrastructure DI & Caching"
Cohesion: 0.13
Nodes (8): IConfiguration, IServiceCollection, DependencyInjection, RooyanEventHandler.Infrastructure.Telegram, RooyanEventHandler.Infrastructure.Caching, RooyanEventHandler.Infrastructure.Notifications, RooyanEventHandler.Infrastructure.Security, RooyanEventHandler.Infrastructure.Limits

### Community 39 - "Backend Project Configs"
Cohesion: 0.16
Nodes (10): net10.0, Microsoft.NET.Sdk, net10.0, Microsoft.NET.Sdk, net10.0, coverlet.collector (10.0.1), Microsoft.NET.Test.Sdk (18.9.0), xunit (2.9.3) (+2 more)

### Community 40 - "API & Integration Tests"
Cohesion: 0.14
Nodes (12): net10.0, Microsoft.EntityFrameworkCore.Design (10.0.11), Serilog.AspNetCore (10.0.0), net10.0, coverlet.collector (10.0.1), Microsoft.NET.Test.Sdk (18.9.0), xunit (2.9.3), xunit.runner.visualstudio (4.0.0) (+4 more)

### Community 41 - "Event Queries (incl Poster)"
Cohesion: 0.36
Nodes (8): CancellationToken, Guid, Task, GetEventHandler, GetEventQuery, GetPosterFileContentHandler, GetPosterFileContentQuery, PosterFileContentResult

### Community 42 - "Update Event Handler"
Cohesion: 0.26
Nodes (9): CancellationToken, DateTimeOffset, Event, Guid, Task, UpdateEventCommand, UpdateEventHandler, Confirmed (+1 more)

### Community 43 - "Owner Bot Project Config"
Cohesion: 0.15
Nodes (11): net10.0, Microsoft.Extensions.Hosting (10.0.11), Serilog.AspNetCore (10.0.0), Telegram.Bot (22.10.2.1), Microsoft.NET.Sdk, net10.0, coverlet.collector (6.0.4), Microsoft.NET.Test.Sdk (17.14.1) (+3 more)

### Community 44 - "Payment Receipt Queries"
Cohesion: 0.31
Nodes (11): CancellationToken, Guid, List, Task, GetReceiptFileContentHandler, GetReceiptFileContentQuery, ListPaymentReceiptsHandler, ListPaymentReceiptsQuery (+3 more)

### Community 45 - "Security & Auth Handlers"
Cohesion: 0.20
Nodes (11): AuthenticationHandler, AuthenticationSchemeOptions, ILogger, string, BotCredentialAuthenticationHandler, BotCredentialClaims, BotCredentialOptions, RooyanEventHandler.Api.Security (+3 more)

### Community 46 - "Caching Abstractions"
Cohesion: 0.17
Nodes (5): TimeSpan, IAppCache, TimeSpan, MemoryAppCache, IMemoryCache

### Community 47 - "Notification Templates"
Cohesion: 0.17
Nodes (8): IReadOnlyDictionary, INotificationTemplateRenderer, ConcurrentDictionary, IReadOnlyDictionary, string, JsonNotificationTemplateRenderer, Key, Locale

### Community 48 - "Application DI & Mapping"
Cohesion: 0.18
Nodes (7): IServiceCollection, DependencyInjection, MappingConfig, RooyanEventHandler.Application, RooyanEventHandler.Application.Mapping, RooyanEventHandler.Application.Behaviors, TypeAdapterConfig

### Community 49 - "Registration & Domain Rules"
Cohesion: 0.27
Nodes (4): RooyanEventHandler.Contracts.Registrations, RooyanEventHandler.Domain.ValueObjects, RooyanEventHandler.Application.Features.Registrations, RooyanEventHandler.Domain.Rules

### Community 50 - "Statistics & Revenue Rules"
Cohesion: 0.23
Nodes (8): CancellationToken, Task, GetStatisticsHandler, GetStatisticsQuery, DiscountUsageSummaryDto, StatisticsDto, RevenueRules, RooyanEventHandler.Contracts.Statistics

### Community 51 - "Domain Events"
Cohesion: 0.32
Nodes (10): DateTimeOffset, Guid, EventCancelled, EventCapacityReopened, EventUpdated, RegistrationConfirmed, DateTimeOffset, Guid (+2 more)

### Community 52 - "Infrastructure Config"
Cohesion: 0.17
Nodes (11): net10.0, Microsoft.EntityFrameworkCore.Design (10.0.11), Serilog.AspNetCore (10.0.0), Telegram.Bot (22.10.2.1), Microsoft.NET.Sdk, Microsoft.AspNetCore.Authentication.JwtBearer (10.0.11), Microsoft.AspNetCore.DataProtection.Extensions (10.0.11), Microsoft.EntityFrameworkCore.Relational (10.0.11) (+3 more)

### Community 53 - "Client Bot Tests"
Cohesion: 0.30
Nodes (6): CaptureHandler, Fact, HttpClient, string, Task, BackendApiHeaderTests

### Community 54 - "Users Controller"
Cohesion: 0.18
Nodes (9): CancellationToken, HttpPost, IActionResult, IMediator, ProducesResponseType, Task, UsersController, RooyanEventHandler.Api.Controllers (+1 more)

### Community 55 - "Security Abstractions"
Cohesion: 0.22
Nodes (8): ICredentialIssuer, IPasswordHasher, CancellationToken, ClientId, Guid, Secret, Task, CredentialIssuer

### Community 56 - "Telegram Sender"
Cohesion: 0.25
Nodes (8): ISecretProtector, CancellationToken, ConcurrentDictionary, Guid, ITelegramBotClient, Task, TenantTelegramSender, ValueTask

### Community 57 - "Application Package Config"
Cohesion: 0.18
Nodes (10): net10.0, Microsoft.NET.Sdk, FluentValidation.DependencyInjectionExtensions (12.1.1), Mapster (10.0.12), Mapster.DependencyInjection (10.0.12), MediatR (14.2.0), Microsoft.EntityFrameworkCore (10.0.11), Microsoft.Extensions.Configuration.Abstractions (10.0.11) (+2 more)

### Community 58 - "Registrations Contracts"
Cohesion: 0.27
Nodes (10): DateTimeOffset, Guid, IReadOnlyList, ApplyDiscountRequest, ConfirmRegistrationRequest, ParticipantInputDto, RegistrationStatusDto, RequestEditRequest (+2 more)

### Community 59 - "Community 59"
Cohesion: 0.44
Nodes (7): CancellationToken, Guid, List, Task, StartRegistrationCommand, StartRegistrationHandler, StartRegistrationResult

### Community 60 - "Community 60"
Cohesion: 0.20
Nodes (10): DateTimeOffset, Guid, List, Event, Guid, EventGuide, DateTimeOffset, Guid (+2 more)

### Community 61 - "Community 61"
Cohesion: 0.27
Nodes (4): DateTimeOffset, Guid, DiscountRules, DiscountRulesTests

### Community 62 - "Community 62"
Cohesion: 0.27
Nodes (4): Fact, UnitTest1, RooyanEventHandler.Application.Tests, RooyanEventHandler.Infrastructure.Persistence

### Community 63 - "Community 63"
Cohesion: 0.20
Nodes (9): net10.0, coverlet.collector (10.0.1), Microsoft.NET.Test.Sdk (18.9.0), xunit (2.9.3), xunit.runner.visualstudio (4.0.0), Microsoft.NET.Sdk, FluentAssertions (8.10.0), Microsoft.EntityFrameworkCore.InMemory (10.0.11) (+1 more)

### Community 64 - "Community 64"
Cohesion: 0.31
Nodes (6): HttpContext, ILogger, Task, ErrorEnvelopeMiddleware, RooyanEventHandler.Api.Middleware, RequestDelegate

### Community 65 - "Community 65"
Cohesion: 0.39
Nodes (8): CancellationToken, DateTimeOffset, Guid, List, Task, ListPaymentHistoryHandler, ListPaymentHistoryQuery, PaymentHistoryDto

### Community 66 - "Community 66"
Cohesion: 0.56
Nodes (7): CancellationToken, Guid, Task, ApprovePaymentCommand, PaymentReviewHandlers, PaymentReviewResult, RejectPaymentCommand

### Community 67 - "Community 67"
Cohesion: 0.33
Nodes (8): CancellationToken, Guid, List, Task, ReceiptFileInput, SubmitReceiptCommand, SubmitReceiptHandler, SubmitReceiptResult

### Community 68 - "Community 68"
Cohesion: 0.39
Nodes (5): IConfiguration, ILogger, string, Task, DatabaseSeeder

### Community 69 - "Community 69"
Cohesion: 0.29
Nodes (5): Program, DateTimeOffset, UtcClock, RooyanEventHandler.Infrastructure.Jobs, RooyanEventHandler.Infrastructure

### Community 70 - "Community 70"
Cohesion: 0.29
Nodes (6): CancellationToken, RequestHandlerDelegate, Task, TransactionBehavior, IPipelineBehavior, Type

### Community 71 - "Community 71"
Cohesion: 0.50
Nodes (6): CancellationToken, Guid, Task, ApplyDiscountCommand, ApplyDiscountHandler, ApplyDiscountResult

### Community 72 - "Community 72"
Cohesion: 0.50
Nodes (6): CancellationToken, Guid, Task, ConfirmRegistrationCommand, ConfirmRegistrationHandler, InvoiceCreatedResult

### Community 73 - "Community 73"
Cohesion: 0.43
Nodes (6): CancellationToken, Guid, Task, UserStartCommand, UserStartHandler, UserStartResult

### Community 74 - "Community 74"
Cohesion: 0.36
Nodes (4): Fact, Guid, Task, EventFlowTests

### Community 75 - "Community 75"
Cohesion: 0.39
Nodes (4): Fact, Guid, Task, SettingsCrudTests

### Community 76 - "Community 76"
Cohesion: 0.32
Nodes (5): Fact, Guid, Task, UserStartTests, IDisposable

### Community 77 - "Community 77"
Cohesion: 0.29
Nodes (5): SecurityRequirementsOperationFilter, RooyanEventHandler.Api.Swagger, IOperationFilter, OpenApiOperation, OperationFilterContext

### Community 78 - "Community 78"
Cohesion: 0.29
Nodes (5): CancellationToken, ILogger, RequestHandlerDelegate, Task, LoggingBehavior

### Community 79 - "Community 79"
Cohesion: 0.29
Nodes (6): CancellationToken, RequestHandlerDelegate, Task, ValidationBehavior, IEnumerable, IValidator

### Community 80 - "Community 80"
Cohesion: 0.52
Nodes (6): CancellationToken, List, Task, ListMyEventsHandler, ListMyEventsQuery, MyEventDto

### Community 81 - "Community 81"
Cohesion: 0.52
Nodes (5): CancellationToken, Guid, Task, CancelInvoiceCommand, CancelInvoiceHandler

### Community 82 - "Community 82"
Cohesion: 0.33
Nodes (6): CancellationToken, Guid, List, Task, RequestRegistrationEditCommand, RequestRegistrationEditHandler

### Community 83 - "Community 83"
Cohesion: 0.29
Nodes (7): DateTimeOffset, Guid, BotUser, DateTimeOffset, Guid, List, Registration

### Community 85 - "Community 85"
Cohesion: 0.33
Nodes (5): CancellationToken, ClientId, Guid, Secret, Task

### Community 87 - "Community 87"
Cohesion: 0.33
Nodes (3): Fact, UnitTest1, RooyanEventHandler.Domain.Tests

### Community 88 - "Community 88"
Cohesion: 0.40
Nodes (5): Action, CancellationToken, HttpRequestMessage, HttpResponseMessage, CaptureHandler

### Community 89 - "Community 89"
Cohesion: 0.40
Nodes (3): InvoiceRules, DiscountAmount, FinalAmount

### Community 90 - "Community 90"
Cohesion: 0.40
Nodes (3): DataProtectionSecretProtector, IDataProtectionProvider, IDataProtector

### Community 91 - "Community 91"
Cohesion: 0.40
Nodes (4): net10.0, Microsoft.Extensions.Hosting (10.0.11), Serilog.Extensions.Hosting (10.0.0), Microsoft.NET.Sdk

### Community 92 - "Community 92"
Cohesion: 0.40
Nodes (3): Fact, UnitTest1, RooyanEventHandler.Integration.Tests

### Community 93 - "Community 93"
Cohesion: 0.40
Nodes (3): RooyanEventHandler.ServiceOwnerBot.Tests, Fact, UnitTest1

## Knowledge Gaps
- **114 isolated node(s):** `Program`, `$schema`, `commandName`, `dotnetRunMessages`, `launchBrowser` (+109 more)
  These have ≤1 connection - possible missing edges or undocumented components.
- **7 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `RooyanEventHandler.Domain.Enums` connect `Discount Features` to `Client Bot Dispatcher`, `Event Commands & Handlers`, `Domain Entities - Events & Guides`, `Domain Entities - Payments & Invoices`, `Domain Entities - Users & Registrations`, `Admin Bot Update Handlers`, `Abstractions & Settings`, `Settings Controllers`, `Platform Bots & Provisioning`, `Audit Writer & Plans`, `Admin Queries & Participants`, `Public Info & Admin Me`, `Owner Bot Program`, `Client Bot Resolver & Search`, `Domain Entities - Discounts & Contacts`, `Broadcast Handlers`, `Invoice & Payment Entities`, `Event Queries & Contracts`, `Broadcast & Notification Entities`, `Event Queries (incl Poster)`, `Security & Auth Handlers`, `Registration & Domain Rules`, `Registrations Contracts`, `Community 62`, `Community 87`?**
  _High betweenness centrality (0.161) - this node is a cross-community bridge._
- **Why does `IAppDbContext` connect `DbContext & Tenant Admins` to `Registration Flow`, `Domain Entities - Events & Guides`, `Domain Entities - Payments & Invoices`, `Domain Entities - Users & Registrations`, `Admin Bot State & Conversations`, `Admin Bot Update Handlers`, `Abstractions & Settings`, `Validation & Broadcasts`, `Event Lifecycle & Admin Guard`, `Platform Bots & Provisioning`, `Audit Writer & Plans`, `Admin Queries & Participants`, `Public Info & Admin Me`, `Discount CRUD`, `Client Bot Resolver & Search`, `Domain Entities - Discounts & Contacts`, `Markers & Block Handlers`, `Broadcast Handlers`, `Invoice & Payment Entities`, `Event Queries & Contracts`, `Settings List Handlers`, `Tenant Scoped & Blocked Users`, `Broadcast & Notification Entities`, `Event Queries (incl Poster)`, `Update Event Handler`, `Payment Receipt Queries`, `Security & Auth Handlers`, `Statistics & Revenue Rules`, `Security Abstractions`, `Telegram Sender`, `Community 59`, `Community 60`, `Community 65`, `Community 66`, `Community 67`, `Community 68`, `Community 70`, `Community 71`, `Community 72`, `Community 73`, `Community 80`, `Community 81`, `Community 82`, `Community 83`?**
  _High betweenness centrality (0.150) - this node is a cross-community bridge._
- **Why does `ICurrentContext` connect `Event Lifecycle & Admin Guard` to `Registration Flow`, `Domain Entities - Events & Guides`, `Discount Features`, `Abstractions & Settings`, `Validation & Broadcasts`, `Platform Bots & Provisioning`, `Audit Writer & Plans`, `Admin Queries & Participants`, `DbContext & Tenant Admins`, `Public Info & Admin Me`, `Discount CRUD`, `Client Bot Resolver & Search`, `Markers & Block Handlers`, `Broadcast Handlers`, `Event Queries & Contracts`, `Settings List Handlers`, `AppDbContext & Integration Tests`, `Event Queries (incl Poster)`, `Update Event Handler`, `Payment Receipt Queries`, `Statistics & Revenue Rules`, `Community 59`, `Community 65`, `Community 66`, `Community 67`, `Community 71`, `Community 72`, `Community 73`, `Community 74`, `Community 75`, `Community 76`, `Community 80`, `Community 81`, `Community 82`?**
  _High betweenness centrality (0.093) - this node is a cross-community bridge._
- **What connects `Program`, `$schema`, `commandName` to the rest of the system?**
  _114 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Admin Bot Dispatcher` be split into smaller, more focused modules?**
  _Cohesion score 0.06263087759375595 - nodes in this community are weakly interconnected._
- **Should `Client Bot Dispatcher` be split into smaller, more focused modules?**
  _Cohesion score 0.05333333333333334 - nodes in this community are weakly interconnected._
- **Should `Event Commands & Handlers` be split into smaller, more focused modules?**
  _Cohesion score 0.0681081081081081 - nodes in this community are weakly interconnected._