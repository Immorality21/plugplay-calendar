using System.Net;
using System.Net.Sockets;

namespace PlugPlay.DemoSite.Preview;

/// <summary>Decides whether a URL a stranger typed is one this server will fetch.</summary>
/// <remarks>
/// Preview takes a URL from an anonymous visitor and opens it from inside our network,
/// which is server side request forgery unless something refuses the addresses that are
/// only reachable from in here. Cloud metadata endpoints are the reason this matters:
/// <c>169.254.169.254</c> hands out credentials to anything on the host that asks.
/// <para>
/// Checking the hostname is not enough, because a name resolves to whatever its owner
/// wants, including <c>127.0.0.1</c>. The resolved addresses are what gets checked, and
/// every one of them has to pass: a name with one public and one private address is a
/// rebinding attempt, not a website.
/// </para>
/// </remarks>
public static class TargetUrl
{
    public static async Task<(bool Ok, Uri? Url, string? Problem)> ValidateAsync(
        string? candidate,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return (false, null, "Give a URL to preview.");
        }

        if (!Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out var url))
        {
            return (false, null, "That is not a URL. It needs the https:// on the front.");
        }

        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)
        {
            return (false, null, "Only http and https addresses can be previewed.");
        }

        // Credentials in a URL are never a thing a site owner pastes in, and they are a
        // way to reach something that would otherwise refuse.
        if (!string.IsNullOrEmpty(url.UserInfo))
        {
            return (false, null, "Take the username and password out of the address.");
        }

        IPAddress[] addresses;

        try
        {
            addresses = await Dns.GetHostAddressesAsync(url.DnsSafeHost, ct);
        }
        catch (SocketException)
        {
            return (false, null, "That address does not resolve. Check the spelling.");
        }

        if (addresses.Length == 0)
        {
            return (false, null, "That address does not resolve. Check the spelling.");
        }

        if (!addresses.All(IsPublic))
        {
            // Deliberately the same wording whether it resolved to a private range, the
            // loopback or a metadata endpoint. Telling the caller which one is telling
            // them what is behind the door.
            return (false, null, "That address is not reachable from the public internet.");
        }

        return (true, url, null);
    }

    /// <summary>Whether an address is routable on the public internet.</summary>
    /// <remarks>
    /// Written as an allow-nothing-suspicious list rather than a block list of the ranges
    /// that come to mind, because the ranges that come to mind are not all of them.
    /// </remarks>
    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        // An IPv4 address wearing an IPv6 costume still goes to the same place.
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address)
            || address.IsIPv6LinkLocal
            || address.IsIPv6SiteLocal
            || address.IsIPv6Multicast
            || address.IsIPv6UniqueLocal)
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            // Anything left in IPv6 that is not plain unicast: unspecified (::) and the
            // discard prefix among them.
            return !address.Equals(IPAddress.IPv6Any) && !address.Equals(IPAddress.IPv6None);
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = address.GetAddressBytes();

        return b[0] switch
        {
            0 => false,                                   // 0.0.0.0/8, "this network"
            10 => false,                                  // private
            127 => false,                                 // loopback, caught above as well
            100 => b[1] is < 64 or > 127,                  // 100.64/10 carrier-grade NAT
            169 => b[1] != 254,                            // 169.254/16 link-local and metadata
            172 => b[1] is < 16 or > 31,                   // 172.16/12 private
            192 => !(b[1] == 168 || (b[1] == 0 && b[2] == 2)), // private, and TEST-NET-1
            198 => !(b[1] is 18 or 19 || (b[1] == 51 && b[2] == 100)), // benchmarking, TEST-NET-2
            203 => !(b[1] == 0 && b[2] == 113),            // TEST-NET-3
            >= 224 => false,                               // multicast and reserved
            _ => true,
        };
    }
}
