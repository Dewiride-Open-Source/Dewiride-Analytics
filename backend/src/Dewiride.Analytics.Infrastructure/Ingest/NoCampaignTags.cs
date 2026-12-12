using Dewiride.Analytics.Application.Ingest;
using Dewiride.Analytics.Domain.Telemetry;

namespace Dewiride.Analytics.Infrastructure.Ingest;

/// <summary>
/// Reads no campaign from any address.
/// </summary>
/// <remarks>
/// The open-source edition's answer, and a real one rather than a stand-in: the report campaigns
/// are counted for is part of the hosted service, and a name read and kept for a report nobody can
/// open is a name kept for nothing. Every page view this edition stores carries no campaign, in the
/// same columns the hosted service fills, because both editions run one schema.
/// </remarks>
public sealed class NoCampaignTags : ICampaignTags
{
    /// <inheritdoc />
    public Campaign? NamedBy(Uri page) => null;
}
