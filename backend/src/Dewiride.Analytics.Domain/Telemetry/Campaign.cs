namespace Dewiride.Analytics.Domain.Telemetry;

/// <summary>
/// The advert or tagged link a page view arrived from, as the address it opened named it.
/// </summary>
/// <remarks>
/// <para>
/// Three names by the convention every analytics tool reads — <c>utm_source</c>, <c>utm_medium</c>
/// and <c>utm_campaign</c> — and the advertising network whose click identifier the address carried.
/// Each name was written by whoever made the link, usually the site's owner and sometimes anybody at
/// all, so it is text to be counted and shown and never acted on, and it has been bounded and cleaned
/// by whatever read it.
/// </para>
/// <para>
/// A page view whose address named none of these carries no campaign rather than an empty one.
/// </para>
/// </remarks>
public sealed record Campaign
{
    /// <summary>Where the link was placed, such as <c>google</c> or <c>newsletter</c>.</summary>
    public string? Source { get; init; }

    /// <summary>What kind of placement it was, such as <c>cpc</c> or <c>email</c>.</summary>
    public string? Medium { get; init; }

    /// <summary>The campaign the link belongs to.</summary>
    public string? Name { get; init; }

    /// <summary>The advertising network whose click identifier the address carried.</summary>
    public AdNetwork? Network { get; init; }
}
