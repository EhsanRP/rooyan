using Serilog;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RooyanEventHandler.Infrastructure;
using RooyanEventHandler.Infrastructure.Jobs;
using Serilog;

// ---------------------------------------------------------------------------
// Dedicated background-jobs host (spec §20).
//
// OPTIONAL in development: the API can run the same jobs in-process when
// appsettings contains  "Jobs": { "RunInApi": true }  — then you do NOT need
// to start this project at all.
//
// In production, run the API with RunInApi=false and deploy THIS project as a
// second process so jobs scale/restart independently of request handling.
// ---------------------------------------------------------------------------
Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddBackgroundJobs();

builder.Services.AddSerilog((services, cfg) => cfg
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .WriteTo.Console());

builder.Build().Run();


