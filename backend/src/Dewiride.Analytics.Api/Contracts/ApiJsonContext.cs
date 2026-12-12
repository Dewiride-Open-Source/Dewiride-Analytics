using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dewiride.Analytics.Api.Contracts;

/// <summary>
/// Serialisation plan for the API's payloads, generated at compile time.
/// </summary>
/// <remarks>
/// Source-generated rather than reflection-based: the collector deserialises on the busiest path
/// in the product, and this removes the per-request reflection and the start-up cost of building
/// a contract for a type whose shape is already known.
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = false,
    NumberHandling = JsonNumberHandling.Strict,
    ReadCommentHandling = JsonCommentHandling.Disallow,
    AllowTrailingCommas = false)]
[JsonSerializable(typeof(CollectRequest))]
[JsonSerializable(typeof(CollectAnswer))]
[JsonSerializable(typeof(ServerCollectRequest))]
[JsonSerializable(typeof(ServerCollectResponse))]
[JsonSerializable(typeof(CreateServerKeyRequest))]
[JsonSerializable(typeof(IssuedServerKey))]
[JsonSerializable(typeof(IReadOnlyList<ServerKeySummary>))]
[JsonSerializable(typeof(SignInRequest))]
[JsonSerializable(typeof(SetupRequest))]
[JsonSerializable(typeof(ForgotPasswordRequest))]
[JsonSerializable(typeof(ResetPasswordRequest))]
[JsonSerializable(typeof(SessionResponse))]
[JsonSerializable(typeof(ClosedAccountSummary))]
[JsonSerializable(typeof(SetupResponse))]
[JsonSerializable(typeof(OrganizationResponse))]
[JsonSerializable(typeof(RenameOrganizationRequest))]
[JsonSerializable(typeof(ChangeStandingRequest))]
[JsonSerializable(typeof(InvitePersonRequest))]
[JsonSerializable(typeof(RenameAccountRequest))]
[JsonSerializable(typeof(ChangePasswordRequest))]
[JsonSerializable(typeof(InvitationTokenRequest))]
[JsonSerializable(typeof(InvitationPreviewResponse))]
[JsonSerializable(typeof(AcceptInvitationRequest))]
[JsonSerializable(typeof(JoinResponse))]
[JsonSerializable(typeof(IReadOnlyList<SiteSummary>))]
[JsonSerializable(typeof(OverviewResponse))]
[JsonSerializable(typeof(SeriesResponse))]
[JsonSerializable(typeof(AllTimeResponse))]
[JsonSerializable(typeof(AllTimeSeriesResponse))]
[JsonSerializable(typeof(AllTimeTrafficSeriesResponse))]
[JsonSerializable(typeof(InsightsResponse))]
[JsonSerializable(typeof(InsightsPostsResponse))]
[JsonSerializable(typeof(InsightsPostResponse))]
[JsonSerializable(typeof(PostsPageResponse))]
[JsonSerializable(typeof(AllPagesResponse))]
[JsonSerializable(typeof(AddSiteRequest))]
[JsonSerializable(typeof(SiteSummary))]
[JsonSerializable(typeof(ActionsResponse))]
[JsonSerializable(typeof(SiteSettingsResponse))]
[JsonSerializable(typeof(UpdateSiteSettingsRequest))]
[JsonSerializable(typeof(SitemapStatusResponse))]
[JsonSerializable(typeof(PagesResponse))]
[JsonSerializable(typeof(LocationsResponse))]
[JsonSerializable(typeof(SourcesResponse))]
[JsonSerializable(typeof(SourceCrawlersResponse))]
[JsonSerializable(typeof(DevicesResponse))]
[JsonSerializable(typeof(SoftwareResponse))]
[JsonSerializable(typeof(EngagementResponse))]
[JsonSerializable(typeof(PageEngagementResponse))]
[JsonSerializable(typeof(VisitTotalsResponse))]
[JsonSerializable(typeof(VisitPagesResponse))]
[JsonSerializable(typeof(VisitJourneyResponse))]
[JsonSerializable(typeof(TrafficResponse))]
[JsonSerializable(typeof(TrafficSeriesResponse))]
[JsonSerializable(typeof(AiCrawlersResponse))]
[JsonSerializable(typeof(VisitsResponse))]
[JsonSerializable(typeof(VisitFacetsResponse))]
[JsonSerializable(typeof(CampaignsResponse))]
[JsonSerializable(typeof(LiveResponse))]
[JsonSerializable(typeof(LiveTrailResponse))]
public sealed partial class ApiJsonContext : JsonSerializerContext;
