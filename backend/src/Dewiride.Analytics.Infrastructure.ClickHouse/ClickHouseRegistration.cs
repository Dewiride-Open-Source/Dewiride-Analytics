using ClickHouse.Driver;
using ClickHouse.Driver.ADO;
using Dewiride.Analytics.Application.Abstractions;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Consolidation;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Telemetry;
using Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;
using Dewiride.Analytics.Infrastructure.ClickHouse.Health;
using Dewiride.Analytics.Infrastructure.ClickHouse.Migrations;
using Dewiride.Analytics.Infrastructure.ClickHouse.Sessions;
using Dewiride.Analytics.Infrastructure.ClickHouse.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dewiride.Analytics.Infrastructure.ClickHouse;

/// <summary>
/// Registers the telemetry store and the services that read and write it.
/// </summary>
public static class ClickHouseRegistration
{
    /// <summary>
    /// Configuration key holding the telemetry store connection string.
    /// </summary>
    public const string TelemetryConnectionName = "Telemetry";

    /// <summary>
    /// Name of the pooled HTTP client every request runs over, but for the schema migrations and the
    /// counting of a finished month, which have their own.
    /// </summary>
    private const string HttpClientName = "dewiride-telemetry";

    /// <summary>
    /// Name of the HTTP client the schema migrations run over.
    /// </summary>
    internal const string SchemaHttpClientName = "dewiride-telemetry-schema";

    /// <summary>
    /// Key the telemetry client the schema migrations run through is registered under.
    /// </summary>
    internal const string SchemaClientKey = "telemetry-schema";

    /// <summary>
    /// How long one statement of a schema migration may run before the engine gives up on it.
    /// </summary>
    /// <remarks>
    /// What a screen asks, and the engine's ordinary work, is held to <see cref="LongestStatement"/>,
    /// a hundred seconds, which is generous for a question asked by a screen. A migration that rewrites or
    /// copies data reads a whole table instead, and a script is recorded as applied only once all
    /// of it has finished — so a client that gave up sooner would fail every start-up of an
    /// installation large enough, each attempt beginning the same statement again. An hour bounds
    /// a statement that has stuck without failing one that is merely large.
    /// </remarks>
    internal static readonly TimeSpan LongestSchemaStatement = TimeSpan.FromHours(1);

    /// <summary>
    /// Name of the HTTP client a finished month is counted over.
    /// </summary>
    internal const string ConsolidationHttpClientName = "dewiride-telemetry-consolidation";

    /// <summary>
    /// Key the telemetry client a finished month is counted through is registered under.
    /// </summary>
    internal const string ConsolidationClientKey = "telemetry-consolidation";

    /// <summary>
    /// How long one statement a screen asks, or the engine's ordinary work, may run before the engine
    /// gives up on it.
    /// </summary>
    /// <remarks>
    /// The dashboard forwards a reader's request to the engine and waits a little longer than this for
    /// the answer, so that a statement taking too long is ended here, where the log says which, and not
    /// by the dashboard hanging up on an engine still at work. That holds for one statement: a reading
    /// that asks several, one after another, can outlast the dashboard's wait between them.
    /// </remarks>
    internal static readonly TimeSpan LongestStatement = TimeSpan.FromSeconds(100);

    /// <summary>
    /// How long one statement counting a month may run before the engine gives up on it.
    /// </summary>
    /// <remarks>
    /// A month of a busy website is a month of reports read on the one thread the statement asks
    /// for, and the store is told to stop at ten minutes; the client waits a little longer than that,
    /// so it is the store that ends a statement and says why, rather than the client hanging up on it.
    /// </remarks>
    internal static readonly TimeSpan LongestConsolidationStatement = TimeSpan.FromMinutes(15);

    /// <summary>The most turns the settings may give the dashboard's questions at once.</summary>
    private const int MostTurns = 64;

    /// <summary>The most questions the settings may let wait for a turn.</summary>
    private const int MostWaitingAtAll = 10_000;

    /// <summary>
    /// Adds the telemetry store client, the migration runner, the event sink and the query reader.
    /// </summary>
    /// <param name="builder">The host application builder.</param>
    /// <returns>The builder, for chaining.</returns>
    /// <exception cref="InvalidOperationException">The connection string is not configured.</exception>
    public static IHostApplicationBuilder AddTelemetryStore(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var connectionString = builder.Configuration.GetConnectionString(TelemetryConnectionName)
            ?? throw new InvalidOperationException(
                $"Connection string '{TelemetryConnectionName}' is not configured. "
                + "Set ConnectionStrings__Telemetry in the environment.");

        AddStoreHttpClient(builder.Services, HttpClientName)
            .ConfigureHttpClient(http => http.Timeout = LongestStatement);
        AddStoreHttpClient(builder.Services, SchemaHttpClientName)
            .ConfigureHttpClient(http => http.Timeout = LongestSchemaStatement);
        AddStoreHttpClient(builder.Services, ConsolidationHttpClientName)
            .ConfigureHttpClient(http => http.Timeout = LongestConsolidationStatement);

        // Registered by whichever component needs it first, so that each is self-sufficient and
        // a test can still substitute a controlled clock for the whole host.
        builder.Services.TryAddSingleton(TimeProvider.System);

        // One client for every question the engine asks outside the schema migrations and the counting
        // of a finished month. It holds a cache of table schemas, which would be wasted if it were
        // rebuilt per request.
        builder.Services.AddSingleton<IClickHouseClient>(
            provider => CreateClient(provider, connectionString, HttpClientName));

        // The migrations have a client of their own, so the time they are allowed is decided for
        // them alone rather than for every question a screen asks.
        builder.Services.AddKeyedSingleton<IClickHouseClient>(
            SchemaClientKey,
            (provider, _) => CreateClient(provider, connectionString, SchemaHttpClientName));

        builder.Services.AddSingleton(provider => new ClickHouseMigrationRunner(
            provider.GetRequiredKeyedService<IClickHouseClient>(SchemaClientKey),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<ClickHouseMigrationRunner>>()));
        builder.Services.AddSingleton<IEventSink, ClickHouseEventSink>();
        builder.Services.AddSingleton<KeepingOrigin>();
        AddReadTurns(builder);
        builder.Services.AddSingleton<ITelemetryQueries, ClickHouseTelemetryQueries>();
        builder.Services.AddSingleton<ITelemetryPurge, ClickHouseTelemetryPurge>();
        builder.Services.AddSingleton<ISiteVolume, ClickHouseSiteVolume>();

        // Counting a month gets a client of its own for the same reason the migrations do: what it
        // is allowed is decided for it alone rather than for every question a screen asks.
        builder.Services.AddKeyedSingleton<IClickHouseClient>(
            ConsolidationClientKey,
            (provider, _) => CreateClient(provider, connectionString, ConsolidationHttpClientName));
        builder.Services.AddSingleton<IMonthConsolidation>(provider => new ClickHouseMonthConsolidation(
            provider.GetRequiredKeyedService<IClickHouseClient>(ConsolidationClientKey),
            provider.GetRequiredService<KeepingOrigin>()));

        // Keeping days worked out shares that client: both read a long stretch of reports in the
        // background, one thread at a time, and are allowed the same quarter of an hour a statement.
        builder.Services.AddSingleton<IActivityKeeper>(provider => new ClickHouseActivityKeeper(
            provider.GetRequiredKeyedService<IClickHouseClient>(ConsolidationClientKey),
            provider.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton<ISessionSource, ClickHouseSessionSource>();
        builder.Services.AddSingleton<IClassificationStore, ClickHouseClassificationStore>();
        builder.Services.AddSingleton<INameConfirmationStore, ClickHouseNameConfirmationStore>();

        builder.Services.AddHealthChecks()
            .AddCheck<TelemetryStoreHealthCheck>(
                TelemetryStoreHealthCheck.Name,
                tags: [HealthCheckTags.Readiness]);

        return builder;
    }

    /// <summary>
    /// Adds the turns the dashboard's questions take at the store, and the settings saying how many
    /// there are.
    /// </summary>
    /// <remarks>
    /// Checked when the host starts, so a mistyped setting is a refusal to start with a sentence
    /// explaining it rather than a dashboard whose every question waits behind a turn that never
    /// comes.
    /// </remarks>
    /// <param name="builder">The host application builder.</param>
    private static void AddReadTurns(IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<TelemetryReadOptions>()
            .Bind(builder.Configuration.GetSection(TelemetryReadOptions.SectionName))
            .Validate(
                reads => reads.MostAtOnce is >= 1 and <= MostTurns,
                $"{TelemetryReadOptions.SectionName}:MostAtOnce must be between 1 and {MostTurns}.")
            .Validate(
                reads => reads.MostAtOncePerAccount is null || (reads.MostAtOncePerAccount >= 1
                    && reads.MostAtOncePerAccount <= reads.MostAtOnce),
                $"{TelemetryReadOptions.SectionName}:MostAtOncePerAccount must be between 1 and MostAtOnce, "
                + "or left unset to let one account have every turn.")
            .Validate(
                reads => reads.MostWaiting is >= 1 and <= MostWaitingAtAll,
                $"{TelemetryReadOptions.SectionName}:MostWaiting must be between 1 and {MostWaitingAtAll}.")
            .Validate(
                reads => reads.MostWait >= TimeSpan.FromSeconds(1) && reads.MostWait <= TimeSpan.FromMinutes(1),
                $"{TelemetryReadOptions.SectionName}:MostWait must be between one second and one minute, so a "
                + "reader is told the store is busy well before the dashboard stops waiting for an answer.")
            .ValidateOnStart();

        builder.Services.AddSingleton<TelemetryReadGate>();
    }

    /// <summary>
    /// Adds one named HTTP client the store is reached over.
    /// </summary>
    /// <remarks>
    /// The client asks the store for compressed result sets, which is worth having on an analytical
    /// store, and unpacks them itself. The handler is left without automatic decompression on
    /// purpose: a handler that unpacks adds its own codecs to every request's Accept-Encoding,
    /// widening the set the client chose, and does for some encodings what the client already does
    /// for all of them. Connection recycling is left to the handler's own pooled-connection
    /// lifetime, which picks up a changed address without throwing away a warm connection on a
    /// timer.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="name">The client's name.</param>
    /// <returns>The client's builder, for anything only this client needs.</returns>
    private static IHttpClientBuilder AddStoreHttpClient(IServiceCollection services, string name) =>
        services.AddHttpClient(name)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);

    /// <summary>
    /// Creates a client of the store over one of the named HTTP clients.
    /// </summary>
    /// <param name="provider">The service provider.</param>
    /// <param name="connectionString">The store's connection string.</param>
    /// <param name="httpClientName">Which HTTP client its traffic runs over.</param>
    /// <returns>The client.</returns>
    private static ClickHouseClient CreateClient(
        IServiceProvider provider,
        string connectionString,
        string httpClientName) =>
        new(new ClickHouseClientSettings(connectionString)
        {
            HttpClientFactory = provider.GetRequiredService<IHttpClientFactory>(),
            HttpClientName = httpClientName,
            LoggerFactory = new StoreDriverLogging(provider.GetRequiredService<ILoggerFactory>()),
        });
}
