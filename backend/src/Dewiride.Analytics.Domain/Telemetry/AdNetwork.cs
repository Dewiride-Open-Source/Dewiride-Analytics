namespace Dewiride.Analytics.Domain.Telemetry;

/// <summary>
/// An advertising network that marks every click on its adverts with an identifier of its own.
/// </summary>
/// <remarks>
/// <para>
/// Only networks whose identifier is added to the clicks on their adverts and to nothing else are
/// here, because the identifier's presence is the whole of the evidence: a visit carrying one was
/// sent by an advert on that network. Facebook's is not, since it adds one to every link followed
/// out of Facebook, paid for or not, and reading it as an advert would count somebody's shared post
/// as a campaign. A network missing from this list is still named by the campaign tags a link
/// carries.
/// </para>
/// <para>
/// The identifier's value is never read. It names one click, which is the network's to resolve, and
/// keeping it would keep something pointing at one person.
/// </para>
/// </remarks>
public enum AdNetwork
{
    /// <summary>Google Ads, whose adverts carry <c>gclid</c>, <c>gbraid</c> or <c>wbraid</c>.</summary>
    Google = 1,

    /// <summary>Microsoft Advertising, whose adverts carry <c>msclkid</c>.</summary>
    Microsoft = 2,
}
