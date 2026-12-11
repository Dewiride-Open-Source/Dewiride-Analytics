using System.Collections.Frozen;
using System.Collections.Immutable;
using Dewiride.Analytics.Domain.Telemetry;

namespace Dewiride.Analytics.Application.Analytics;

/// <summary>
/// One entry in the catalogue of things that send traffic.
/// </summary>
/// <param name="Key">
/// What is matched. A single word with no full stop is matched against the name a site is known
/// by — the label in front of its public suffix — so one entry covers every address that site
/// answers on. Anything containing a full stop is matched against a whole hostname, for the cases
/// where one site's addresses do different jobs.
/// </param>
/// <param name="Name">What the site is called on screen.</param>
/// <param name="Channel">What kind of thing it is.</param>
/// <param name="Reach">
/// Which of the addresses under a name the entry stands for. Every one of them, unless the site
/// keeps unrelated services on addresses of their own.
/// </param>
public readonly record struct TrafficSource(
    string Key,
    string Name,
    SourceChannel Channel,
    SourceReach Reach = SourceReach.EveryAddress);

/// <summary>
/// Which of the addresses under a site's name a catalogue entry keyed on that name stands for.
/// </summary>
public enum SourceReach
{
    /// <summary>
    /// Every address under the name: <c>search.yahoo.co.jp</c> is Yahoo as much as
    /// <c>yahoo.com</c> is.
    /// </summary>
    EveryAddress = 1,

    /// <summary>
    /// The name under its suffix, with or without <c>www.</c> in front, and nothing else.
    /// </summary>
    /// <remarks>
    /// For a site that keeps unrelated services on addresses of their own. <c>google.co.in</c> is a
    /// search, and <c>classroom.google.com</c> is a teacher sharing a link with a class: filed under
    /// the search engine, it would be counted as somebody searching. Any other address under such a
    /// name is a site in its own right, named by its address and counted as a link, unless the
    /// catalogue names that address itself.
    /// </remarks>
    BareAddress = 2,
}

/// <summary>
/// The sites a visitor is commonly sent by, and what kind of thing each one is.
/// </summary>
/// <remarks>
/// <para>
/// Two problems are solved here, and they are the same problem. One search engine answers on
/// hundreds of addresses — <c>google.com</c>, <c>www.google.com</c> and <c>google.co.in</c> are
/// one place — so without this the busiest source of a site's traffic is spread over a dozen rows
/// and appears on none of them at its real size. And a reader who wants to know how much of their
/// audience search brings them cannot work it out from a list of hostnames unless they already
/// know which hostnames are search engines.
/// </para>
/// <para>
/// <b>A key without a full stop is matched against the site's name rather than its address.</b>
/// The name is the label in front of the public suffix, so <c>google.com</c>,
/// <c>www.google.co.in</c> and <c>search.yahoo.co.jp</c> reduce to <c>google</c>, <c>google</c>
/// and <c>yahoo</c>. That is also what makes the match safe: a referrer is written by whoever
/// visited the site, and somebody who registers <c>google.attacker.test</c> reduces to
/// <c>attacker</c>, not to <c>google</c>. Matching on any label would have let a stranger put
/// their traffic under Google's name on somebody else's dashboard.
/// </para>
/// <para>
/// <b>A key containing a full stop is matched against the whole address</b>, and is checked first.
/// It exists for the addresses where reducing to the site's name gives the wrong answer:
/// <c>mail.google.com</c> is somebody sending a link to somebody, not a search, and counting it
/// under search engines would overstate the one figure this card exists to give honestly.
/// </para>
/// <para>
/// <b>Google's name stands for its search pages alone</b> — <see cref="SourceReach.BareAddress"/>.
/// Google runs dozens of services on addresses of their own, from classrooms to shared documents,
/// and reducing every one of them to the search engine would count a class following its teacher's
/// link as a class searching. Its search pages answer on the bare name under a country's suffix,
/// so that is all the name matches; every other address under it is named by its address and
/// counted as a link unless an entry here names it.
/// </para>
/// <para>
/// <b>Absence from this catalogue is not a failure.</b> Anything unlisted is a link from another
/// website, which is what it is. The catalogue holds what is worth naming and grouping, not
/// everything that exists — there is no list of every website, and a product that pretended
/// otherwise would be inventing precision.
/// </para>
/// <para>
/// <b>The engine reads the kind as well as the screens.</b> Which kind of site sent a visit is
/// part of the evidence a verdict is reached from, and the verdict keeps it among its reasons, so
/// moving an entry from one kind to another moves verdicts too — and ships with new rules rather
/// than on its own.
/// </para>
/// </remarks>
public static class TrafficSources
{
    /// <summary>
    /// Suffix labels that sit in front of a country's own, so that the name of the site is the
    /// label before them rather than the label before the country.
    /// </summary>
    /// <remarks>
    /// Enough of a public suffix list to tell <c>google.co.in</c> from <c>google.attacker.test</c>,
    /// and deliberately no more. The full list is a published file that changes weekly; carrying a
    /// copy of it to improve the spelling of a row on a chart would be a dependency to keep
    /// current for the rest of the product's life.
    /// </remarks>
    public static ImmutableArray<string> SecondLevelSuffixes { get; } =
    [
        "ac", "co", "com", "edu", "go", "gob", "gouv", "gov", "govt", "ne", "net", "or", "org",
    ];

    /// <summary>Every catalogued source, checked whole-address entries first.</summary>
    public static ImmutableArray<TrafficSource> All { get; } =
    [
        // Addresses whose job differs from the rest of their site's, checked before names.
        new("mail.google.com", "Gmail", SourceChannel.Link),
        new("news.google.com", "Google News", SourceChannel.Link),
        new("translate.google.com", "Google Translate", SourceChannel.Link),
        new("classroom.google.com", "Google Classroom", SourceChannel.Link),
        new("gemini.google.com", "Gemini", SourceChannel.Assistant),
        new("chat.openai.com", "ChatGPT", SourceChannel.Assistant),
        new("copilot.microsoft.com", "Copilot", SourceChannel.Assistant),

        // Android applications, which a browser opened from one names by their package.
        new("com.google.android.gm", "Gmail", SourceChannel.Link),
        new("com.google.android.googlequicksearchbox", "Google", SourceChannel.Search),

        // Search engines.
        new("google", "Google", SourceChannel.Search, SourceReach.BareAddress),
        new("bing", "Bing", SourceChannel.Search),
        new("yahoo", "Yahoo", SourceChannel.Search),
        new("duckduckgo", "DuckDuckGo", SourceChannel.Search),
        new("ecosia", "Ecosia", SourceChannel.Search),
        new("qwant", "Qwant", SourceChannel.Search),
        new("startpage", "Startpage", SourceChannel.Search),
        new("brave", "Brave Search", SourceChannel.Search),
        new("kagi", "Kagi", SourceChannel.Search),
        new("mojeek", "Mojeek", SourceChannel.Search),
        new("marginalia", "Marginalia", SourceChannel.Search),
        new("searx", "SearXNG", SourceChannel.Search),
        new("yandex", "Yandex", SourceChannel.Search),
        new("baidu", "Baidu", SourceChannel.Search),
        new("naver", "Naver", SourceChannel.Search),
        new("daum", "Daum", SourceChannel.Search),
        new("seznam", "Seznam", SourceChannel.Search),
        new("sogou", "Sogou", SourceChannel.Search),
        new("ask", "Ask", SourceChannel.Search),
        new("aol", "AOL", SourceChannel.Search),
        new("lycos", "Lycos", SourceChannel.Search),

        // Conversational assistants.
        new("chatgpt", "ChatGPT", SourceChannel.Assistant),
        new("openai", "ChatGPT", SourceChannel.Assistant),
        new("perplexity", "Perplexity", SourceChannel.Assistant),
        new("claude", "Claude", SourceChannel.Assistant),
        new("copilot", "Copilot", SourceChannel.Assistant),
        new("phind", "Phind", SourceChannel.Assistant),
        new("poe", "Poe", SourceChannel.Assistant),

        // Social networks.
        new("facebook", "Facebook", SourceChannel.Social),
        new("instagram", "Instagram", SourceChannel.Social),
        new("threads", "Threads", SourceChannel.Social),
        new("twitter", "X", SourceChannel.Social),
        new("x", "X", SourceChannel.Social),
        new("t", "X", SourceChannel.Social),
        new("linkedin", "LinkedIn", SourceChannel.Social),
        new("lnkd", "LinkedIn", SourceChannel.Social),
        new("reddit", "Reddit", SourceChannel.Social),
        new("youtube", "YouTube", SourceChannel.Social),
        new("youtu", "YouTube", SourceChannel.Social),
        new("pinterest", "Pinterest", SourceChannel.Social),
        new("tiktok", "TikTok", SourceChannel.Social),
        new("bsky", "Bluesky", SourceChannel.Social),
        new("mastodon", "Mastodon", SourceChannel.Social),
        new("tumblr", "Tumblr", SourceChannel.Social),
        new("vk", "VK", SourceChannel.Social),
        new("weibo", "Weibo", SourceChannel.Social),
        new("quora", "Quora", SourceChannel.Social),
    ];

    /// <summary>What each catalogued source is matched by.</summary>
    public static ImmutableArray<string> Keys { get; } = [.. All.Select(source => source.Key)];

    /// <summary>What each catalogued source is called, in the order <see cref="Keys"/> holds.</summary>
    public static ImmutableArray<string> Names { get; } = [.. All.Select(source => source.Name)];

    /// <summary>
    /// The names that stand for their bare address alone — see <see cref="SourceReach.BareAddress"/>.
    /// </summary>
    public static ImmutableArray<string> BareAddressKeys { get; } =
        [.. All.Where(source => source.Reach == SourceReach.BareAddress).Select(source => source.Key)];

    /// <summary>What kind each catalogued source is, in the order <see cref="Keys"/> holds.</summary>
    public static ImmutableArray<string> Channels { get; } =
        [.. All.Select(source => Spelling(source.Channel))];

    /// <summary>
    /// Which kind each spelling names.
    /// </summary>
    /// <remarks>
    /// Built from <see cref="Spelling"/> over the whole enumeration rather than typed out a second
    /// time, so a kind added to the product cannot be written one way and read back another.
    /// </remarks>
    public static FrozenDictionary<string, SourceChannel> Kinds { get; } =
        Enum.GetValues<SourceChannel>().ToFrozenDictionary(Spelling, channel => channel, StringComparer.Ordinal);

    /// <summary>
    /// How a kind is written where it is compared and read back.
    /// </summary>
    /// <param name="channel">The kind.</param>
    /// <returns>Its spelling.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The kind is not one of the five.</exception>
    public static string Spelling(SourceChannel channel) => channel switch
    {
        SourceChannel.Direct => "direct",
        SourceChannel.Search => "search",
        SourceChannel.Assistant => "assistant",
        SourceChannel.Social => "social",
        SourceChannel.Link => "link",
        _ => throw new ArgumentOutOfRangeException(nameof(channel)),
    };
}
