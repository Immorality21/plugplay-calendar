using System.Net;

using PlugPlay.DemoSite.Preview;

namespace PlugPlay.DemoSite.Tests;

/// <summary>
/// Preview opens a URL a stranger typed, from inside our network. These are the tests that
/// stand between that and the cloud metadata endpoint, so they are written as a list of
/// addresses rather than a couple of representative cases: the ranges that come to mind
/// are not all of the ranges.
/// </summary>
public class TargetUrlTests
{
    [Theory]
    // Loopback, both families and the obfuscated spellings of it.
    [InlineData("127.0.0.1")]
    [InlineData("127.1.2.3")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    // The one that matters: instance metadata on every major cloud.
    [InlineData("169.254.169.254")]
    [InlineData("169.254.0.1")]
    // RFC 1918.
    [InlineData("10.0.0.1")]
    [InlineData("10.255.255.255")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.0.1")]
    [InlineData("192.168.255.255")]
    // Carrier-grade NAT.
    [InlineData("100.64.0.1")]
    [InlineData("100.127.255.255")]
    // This network, multicast, broadcast and reserved.
    [InlineData("0.0.0.0")]
    [InlineData("0.1.2.3")]
    [InlineData("224.0.0.1")]
    [InlineData("239.255.255.255")]
    [InlineData("255.255.255.255")]
    // IPv6 link-local, unique-local and unspecified.
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456:789a::1")]
    [InlineData("::")]
    // Documentation ranges. Nobody's salon is on one, and they are a tell.
    [InlineData("192.0.2.1")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("198.18.0.1")]
    public void RefusesAddressesThatAreNotOnThePublicInternet(string address)
    {
        Assert.False(TargetUrl.IsPublic(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("140.82.121.3")]
    [InlineData("172.15.255.255")]  // just below the private block
    [InlineData("172.32.0.1")]      // just above it
    [InlineData("100.63.255.255")]  // just below carrier-grade NAT
    [InlineData("100.128.0.1")]     // just above it
    [InlineData("192.167.255.255")] // just below 192.168/16
    [InlineData("192.169.0.1")]     // just above it
    [InlineData("169.253.0.1")]     // neighbours of link-local
    [InlineData("169.255.0.1")]
    [InlineData("2606:4700:4700::1111")]
    public void AllowsOrdinaryPublicAddresses(string address)
    {
        Assert.True(TargetUrl.IsPublic(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("notaurl")]
    [InlineData("/just/a/path")]
    [InlineData("example.com")]            // no scheme, so not absolute
    [InlineData("file:///c:/windows/win.ini")]
    [InlineData("ftp://example.com/")]
    [InlineData("gopher://example.com/")]
    [InlineData("javascript:alert(1)")]
    public async Task RefusesAnythingThatIsNotAnHttpUrl(string? candidate)
    {
        var (ok, url, problem) = await TargetUrl.ValidateAsync(candidate);

        Assert.False(ok);
        Assert.Null(url);
        Assert.NotNull(problem);
    }

    [Fact]
    public async Task RefusesCredentialsInTheUrl()
    {
        var (ok, _, problem) = await TargetUrl.ValidateAsync("http://user:secret@example.com/");

        Assert.False(ok);
        Assert.Contains("username and password", problem);
    }

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://localhost/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[::1]/")]
    public async Task RefusesAHostThatResolvesSomewherePrivate(string candidate)
    {
        var (ok, _, problem) = await TargetUrl.ValidateAsync(candidate);

        Assert.False(ok);

        // The same wording whichever private thing it was. Telling the caller which range
        // they hit is telling them what is behind the door.
        Assert.Equal("That address is not reachable from the public internet.", problem);
    }

    [Fact]
    public async Task RefusesAHostThatDoesNotResolve()
    {
        var (ok, _, problem) = await TargetUrl.ValidateAsync(
            "https://this-host-does-not-exist.invalid/");

        Assert.False(ok);
        Assert.NotNull(problem);
    }
}
