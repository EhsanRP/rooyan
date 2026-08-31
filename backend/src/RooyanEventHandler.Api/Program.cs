using Microsoft.Extensions.Configuration;
using System.Reflection;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using RooyanEventHandler.Api.Middleware;
using RooyanEventHandler.Api.Security;
using RooyanEventHandler.Api.Swagger;
using RooyanEventHandler.Application;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Infrastructure;
using RooyanEventHandler.Infrastructure.Jobs;
using RooyanEventHandler.Infrastructure.Logging;
using RooyanEventHandler.Infrastructure.Persistence;
using Serilog;
using Serilog.Formatting.Json;
using Swashbuckle.AspNetCore.SwaggerGen;

// Bootstrap logger for startup failures before DI exists.
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console(new JsonFormatter())
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = args,
        // Load appsettings.json from NEXT TO THE EXE, not the caller's cwd —
        // makes the compiled binary runnable directly (double-click / service).
        ContentRootPath = AppContext.BaseDirectory
    });

    // ---- Structured Logging (spec §22) -------------------------------------------
    builder.Host.AddStructuredLogging("API", (loggerConfig, config) =>
    {
        // Additional API-specific enrichment
        loggerConfig.Enrich.WithProperty("Component", "WebAPI");
    });

    // ---- Layers ------------------------------------------------------------------
    builder.Services.AddApplication();
    builder.Services.AddInfrastructure(builder.Configuration);

    // Single-process mode: run background jobs inside the API host.
    // Set Jobs:RunInApi=false in production and deploy Worker separately instead.
    if (builder.Configuration.GetValue("Jobs:RunInApi", false))
    {
        builder.Services.AddBackgroundJobs();
    }

    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<ICurrentContext, HttpContextCurrentContext>();

    // ---- Authentication / Authorization (spec §23) --------------------------------
    var jwt = builder.Configuration.GetSection("Auth:Jwt");

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwt["Issuer"],
                ValidateAudience = true,
                ValidAudience = jwt["Audience"],
                IssuerSigningKey = new SymmetricSecurityKey(
                    System.Text.Encoding.UTF8.GetBytes(jwt["Key"]!)),
                ValidateIssuerSigningKey = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            };
        })
        .AddScheme<BotCredentialOptions, BotCredentialAuthenticationHandler>(
            BotCredentialAuthenticationHandler.SchemeName, _ => { });

    // Policies PIN their authentication scheme — otherwise the default (JWT)
    // runs and bot-credential requests would always 401.
    builder.Services.AddAuthorizationBuilder()
        .AddPolicy("PlatformScope", p =>
        {
            p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
            p.RequireClaim("scope", "platform");
        })
        .AddPolicy("BotScope", p =>
        {
            p.AddAuthenticationSchemes(BotCredentialAuthenticationHandler.SchemeName);
            p.RequireClaim("scope", "bot");
        });

    // ---- MVC + Swagger (spec §15) ---------------------------------------------------
    builder.Services.AddControllers();
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "RooyanEventHandler API",
            Version = "v1",
            Description = "Central backend for the multi-tenant Telegram event-management platform."
        });

        // Include XML comments so every endpoint/DTO shows developer docs.
        foreach (var xml in Directory.GetFiles(AppContext.BaseDirectory, "*.xml"))
        {
            options.IncludeXmlComments(xml);
        }

        options.TagActionsBy(api =>
            api.ActionDescriptor.RouteValues.TryGetValue("controller", out var controller)
                ? [controller!]
                : ["Other"]);

        // Two auth surfaces documented: platform JWT and bot credential headers.
        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "Platform admin JWT from POST /api/auth/login."
        });
        options.AddSecurityDefinition("BotHeaders", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = "X-Client-Id",
            Description = "Bot process credential pair (X-Client-Id / X-Client-Secret)."
        });

        // Attach the chosen scheme to EVERY operation so Swagger UI actually
        // sends the Authorization/header values after clicking Authorize.
        options.OperationFilter<SecurityRequirementsOperationFilter>();
    });

    var app = builder.Build();

    // Idempotent seeder: first admin + starter plans. Development by default,
    // other environments require Seed:Enabled=true.
    if (app.Environment.IsDevelopment() || builder.Configuration.GetValue("Seed:Enabled", false))
    {
        using (var seedScope = app.Services.CreateScope())
        {
            var seeder = seedScope.ServiceProvider.GetRequiredService<
                RooyanEventHandler.Infrastructure.Persistence.DatabaseSeeder>();
            await seeder.SeedAsync(app.Configuration);
        }
    }

// Error envelope FIRST so everything below is covered (spec §14).
    app.UseMiddleware<ErrorEnvelopeMiddleware>();

    // Detailed structured request/response logging (spec §22)
    app.UseMiddleware<DetailedRequestLoggingMiddleware>();

    // Swagger: always on in Development; other environments require
    // appsettings "Swagger": { "Enabled": true } (spec §15 keeps /swagger for dev).
    var swaggerEnabled =
        app.Environment.IsDevelopment() ||
        builder.Configuration.GetValue("Swagger:Enabled", false);

    if (swaggerEnabled)
    {
        app.UseSwagger();
        app.UseSwaggerUI(); // UI at /swagger
    }

    app.UseAuthentication();
    app.UseAuthorization();
    app.MapControllers();

    app.Run();
}
catch (Exception fatal)
{
    Log.Fatal(fatal, "API host terminated unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>Exposes the implicit Program class for WebApplicationFactory tests.</summary>
public partial class Program;







