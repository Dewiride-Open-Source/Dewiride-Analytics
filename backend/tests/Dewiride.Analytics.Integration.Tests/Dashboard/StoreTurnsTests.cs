using System.Net;
using System.Reflection;
using System.Text.Json.Nodes;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Domain.Sites;
using Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;
using Dewiride.Analytics.Integration.Tests.Fixtures;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Dewiride.Analytics.Integration.Tests.Dashboard;

/// <summary>
/// Proves what the running engine does about the dashboard's turns at the telemetry store: what a reader
/// is told when the store has no room for a question, and the settings it will not start on.
/// </summary>
/// <param name="stack">The running stack.</param>
[Collection(SharedStackDefinition.Name)]
public sealed class StoreTurnsTests(AnalyticsStackFixture stack)
{
    /// <summary>
    /// A store with no room is no fault of the request or of the engine, so the reader is asked to come
    /// back shortly, which the dashboard waits out before asking again.
    /// </summary>
    [Fact]
    public async Task A_Question_The_Store_Has_No_Room_For_Is_Answered_With_When_To_Ask_Again()
    {
        var site = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"turns-{Guid.NewGuid():n}.example");
        var busy = DispatchProxy.Create<ITelemetryQueries, BusyTelemetry>();

        using var host = stack.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton(busy)));
        using var browser = await SignedIn.AsAsync(stack, host, SiteRole.Viewer, site.Id);

        using var response = await browser.GetAsync($"/api/sites/{site.Id}/overview");
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation.Token))!;

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(5));
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        problem["status"]!.GetValue<int>().Should().Be(503);
        problem["title"]!.GetValue<string>().Should().Be("Busy");
        problem["detail"]!.GetValue<string>().Should().NotContain("telemetry store");
    }

    /// <summary>
    /// Turns that could never be given, a line nobody could join, and a wait that would outlast the
    /// dashboard's own are each a mistake in the settings, and an installation that started on one would
    /// turn every reader away or keep every reader waiting.
    /// </summary>
    /// <param name="setting">The setting.</param>
    /// <param name="value">A value it cannot take.</param>
    [Theory]
    [InlineData(nameof(TelemetryReadOptions.MostAtOnce), "0")]
    [InlineData(nameof(TelemetryReadOptions.MostAtOnce), "65")]
    [InlineData(nameof(TelemetryReadOptions.MostAtOncePerAccount), "0")]
    [InlineData(nameof(TelemetryReadOptions.MostAtOncePerAccount), "4")]
    [InlineData(nameof(TelemetryReadOptions.MostWaiting), "0")]
    [InlineData(nameof(TelemetryReadOptions.MostWaiting), "10001")]
    [InlineData(nameof(TelemetryReadOptions.MostWait), "00:00:00.500")]
    [InlineData(nameof(TelemetryReadOptions.MostWait), "00:01:01")]
    public void An_Installation_Does_Not_Start_On_Turns_That_Could_Not_Work(string setting, string value)
    {
        var key = $"{TelemetryReadOptions.SectionName}:{setting}";

        HostRefusal.Of(() => stack.WithWebHostBuilder(builder => builder.UseSetting(key, value)))
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain(key);
    }

    /// <summary>
    /// What an installation's dashboard is given at the store as it ships, which suits the memory the
    /// shipped configuration gives the store. Changing one is a decision about that memory.
    /// </summary>
    [Fact]
    public void An_Installation_Gives_These_Turns_As_It_Ships()
    {
        var settings = new TelemetryReadOptions();

        settings.MostAtOnce.Should().Be(3);
        settings.MostAtOncePerAccount.Should().BeNull();
        settings.MostWaiting.Should().Be(256);
        settings.MostWait.Should().Be(TimeSpan.FromSeconds(30));
    }
}
