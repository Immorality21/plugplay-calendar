namespace PlugPlay.Api;

/// <summary>Policy names shared between registration in <c>Program</c> and the endpoint
/// groups that opt into them. Constants rather than strings in two places, because a typo
/// in a policy name is not a compile error and silently drops the policy.</summary>
public static class ApiPolicies
{
    public const string PublicCors = "public-widget";

    public const string PublicRateLimit = "public-endpoints";
}
