using System.Reflection;
using Dewiride.Analytics.Application.Analytics;

namespace Dewiride.Analytics.Integration.Tests.Fixtures;

/// <summary>
/// A telemetry store that has no room for any question.
/// </summary>
/// <remarks>
/// Put in place of the real store, it answers every question as the turns at the store do once they
/// have given up on one. Public and unsealed because a proxy is generated as a type derived from it.
/// </remarks>
public class BusyTelemetry : DispatchProxy
{
    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        throw new TelemetryStoreBusyException($"The telemetry store had no room for {targetMethod?.Name}.");
}
