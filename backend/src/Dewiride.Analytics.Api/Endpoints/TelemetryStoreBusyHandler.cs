using Dewiride.Analytics.Application.Analytics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Dewiride.Analytics.Api.Endpoints;

/// <summary>
/// Answers a question the telemetry store had no room for with a request to ask again shortly.
/// </summary>
/// <remarks>
/// <para>
/// A busy store is no fault of the request or of the engine, so it is not answered as one: the answer
/// is <c>503</c> with a <c>Retry-After</c> the dashboard waits out before asking again, which is what
/// lets a screen opening a long range keep its cards loading rather than turning them red.
/// </para>
/// <para>
/// The framework writes no error record for an exception a handler has dealt with. The turns at the
/// store have already recorded which question was turned away and why, as a warning, and nothing about
/// the store being busy is worth an error.
/// </para>
/// </remarks>
/// <param name="problems">Writes the problem document.</param>
internal sealed class TelemetryStoreBusyHandler(IProblemDetailsService problems) : IExceptionHandler
{
    /// <summary>How long the reader is asked to wait before asking again.</summary>
    internal static readonly TimeSpan AskAgainIn = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (exception is not TelemetryStoreBusyException)
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        httpContext.Response.Headers.RetryAfter = RetryAfter.Seconds(AskAgainIn);

        // A caller that accepts no problem document still has the status and the wait, which is all a
        // retry needs, so the answer stands whether or not a body could be written.
        await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Busy",
                Detail = "The question could not be answered just now. Ask again once Retry-After has passed.",
            },
        });

        return true;
    }
}
