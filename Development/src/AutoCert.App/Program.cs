using System.Text.Json;
using System.Text.Json.Serialization;

using AutoCert.App.Extensions;
using AutoCert.App.Infrastructure;
using AutoCert.App.Services;
using AutoCert.Distribution;

using Azure.Functions.Worker.Extensions.HttpApi.Config;
using Azure.Monitor.OpenTelemetry.Exporter;

using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication()
       .AddHttpApi();

// Populates HttpContext.User from Easy Auth's X-MS-CLIENT-PRINCIPAL header (Enterprise mode
// only sets that header; a no-op otherwise). Registered after AddHttpApi() so the HttpContext it
// reads from already exists by the time this runs — see EasyAuthClaimsPrincipalMiddleware.
builder.UseMiddleware<EasyAuthClaimsPrincipalMiddleware>();

builder.Services.AddOpenTelemetry()
       .WithMetrics(metrics => metrics.AddHttpClientInstrumentation())
       .WithTracing(tracing => tracing.AddHttpClientInstrumentation())
       .UseFunctionsWorkerDefaults()
       .UseAzureMonitorExporter();

builder.Services.Configure<JsonSerializerOptions>(options =>
{
    options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.IncludeFields = true;
    options.Converters.Add(new JsonStringEnumConverter());
});

// Configuration, in binding order: the app's own options first, since almost everything below
// resolves something out of them.
builder.Services.AddAutoCertOptions(builder.Configuration);

// Shared Azure SDK clients (credential, Key Vault, ARM, storage, DNS resolver).
builder.Services.AddAzureClients();

// Certificate distribution (registry + every target-specific distributor).
builder.Services.AddDistribution(builder.Configuration);

// Entra ID (Azure AD) app registration / enterprise application credential rotation.
builder.Services.AddEntraCredentials(builder.Configuration);

// Lets AzureAppServiceDistributor auto-bind a certificate's DNS name as an App Service custom
// domain via the bot's own DNS zone access, without the Distribution project referencing this one.
builder.Services.AddSingleton<IHostNameDnsProvisioner, AzureHostNameDnsProvisioner>();
builder.Services.AddSingleton<DistributionAutoStartService>();

builder.Services.AddHttpClient();
builder.Services.AddSingleton<AppRoleService>();
builder.Services.AddSingleton<AppSettingsService>();
builder.Services.AddSingleton<AzureResourceQueryService>();
builder.Services.AddSingleton<CertificateQueryService>();
builder.Services.AddSingleton<CertificateOperationService>();
builder.Services.AddSingleton<ComplianceReportingService>();
builder.Services.AddSingleton<DnsZoneQueryService>();
builder.Services.AddSingleton<UpdateCheckService>();

builder.Services.AddAcmeStateStore();
builder.Services.AddNotifications();
builder.Services.AddDnsProviders();

builder.Build().Run();
