using Dewiride.Analytics.Api.Composition;
using Dewiride.Analytics.Api.Endpoints;
using Dewiride.Analytics.Api.Observability;
using Dewiride.Analytics.Api.Startup;
using Dewiride.Analytics.Application;
using Dewiride.Analytics.Infrastructure;
using Dewiride.Analytics.Infrastructure.ClickHouse;

var builder = WebApplication.CreateBuilder(args);

// Before anything reads a setting. Where a vault is named, it is added as the last place
// configuration is read from and therefore wins over the environment — which is what lets a key
// be changed where it is kept rather than on the machine the product runs on.
builder.AddKeyVault();

builder.AddObservability();
builder.AddApiServices();
builder.AddAuthentication();
builder.AddApplicationServices();
builder.AddControlPlane(AuthenticationRegistration.AddSignIn);
builder.AddTelemetryStore();

// Which edition this is was decided by which projects were compiled. The host finds the module
// that came with it rather than naming one, so neither edition's code is present in the other.
var edition = builder.AddEdition();

builder.Services.AddHostedService<SchemaMigrationService>();
builder.Services.AddHostedService<ClassificationWorker>();
builder.Services.AddHostedService<ConsolidationWorker>();
builder.Services.AddHostedService<ActivityKeepingWorker>();
builder.Services.AddHostedService<LiveServerKeysRefresher>();

var app = builder.Build();

// Before anything reads the caller's address. Switched off unless an upstream hop has been
// declared trustworthy, in which case this is where a forwarded address replaces the connection's.
app.UseForwardedHeaders();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.UseCors();
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapCollect();
app.MapNoScriptPixel();
app.MapServerCollect();
app.MapAccount();
app.MapProfile();
app.MapInvitations();
app.MapOrganization();
app.MapClosure();
app.MapSites();
app.MapCampaigns();
app.MapKeptHistory();
app.MapInsightsPosts();
app.MapInsightsPost();
app.MapInsightsPages();
app.MapServerKeys();
app.MapSiteSettings();
app.MapHealth();

// Whatever the compiled edition adds, after the host's own: a route the product already answers
// cannot be taken by an edition, because the framework refuses to map the same one twice.
app.MapEdition();

// The description covers a contract that is published in the open anyway, and a self-hoster
// reaching for it is usually trying to find out why an integration is not reporting.
app.MapOpenApi().AllowAnonymous();

StartupLog.EditionStarting(app.Logger, edition.EditionName);

await app.RunAsync();
