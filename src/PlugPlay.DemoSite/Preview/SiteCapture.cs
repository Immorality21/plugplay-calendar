using System.Net;
using System.Net.Sockets;

using Microsoft.Playwright;

namespace PlugPlay.DemoSite.Preview;

/// <summary>The outcome of a capture: a PNG, or a reason a visitor can read.</summary>
public sealed record CaptureResult(byte[]? Png, int Height, string? Problem)
{
    public static CaptureResult Failed(string problem) => new(null, 0, problem);
}

/// <summary>Screenshots a public web page with a headless browser.</summary>
/// <remarks>
/// Preview shows the real widget over a picture of the target site rather than over the
/// site itself. Rehosting the page would be interactive, and would also be a small browser
/// to maintain: a client-rendered site comes back blank, its own API calls fail CORS from
/// our origin, and its content security policy refuses our script. The picture cannot be
/// scrolled, and it always works, because the page was rendered by a browser that was
/// genuinely visiting it.
/// <para>
/// One browser for the lifetime of the process, a fresh context per capture. Launching
/// Chromium costs about a second, which is worth paying once; a shared context would let
/// one visitor's cookies and storage reach the next.
/// </para>
/// </remarks>
public sealed class SiteCapture(ILogger<SiteCapture> log) : IAsyncDisposable
{
    /// <summary>A desktop window. Phones are a separate question and not this one.</summary>
    private const int ViewportWidth = 1280;
    private const int ViewportHeight = 800;

    /// <summary>
    /// Long pages are clipped rather than captured whole. A page that scrolls for forty
    /// screens produces a PNG nobody wants to download, and the widget sits near the top
    /// anyway.
    /// </summary>
    private const int MaxHeight = 4000;

    private readonly SemaphoreSlim gate = new(1, 1);
    private IPlaywright? playwright;
    private IBrowser? browser;

    public async Task<CaptureResult> CaptureAsync(Uri url, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(url);

        var instance = await BrowserAsync(ct);

        await using var context = await instance.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = ViewportWidth, Height = ViewportHeight },
            // Said plainly rather than disguised as a visitor. Anyone reading their logs
            // should be able to tell what this was and who to ask about it.
            UserAgent = "Mozilla/5.0 (compatible; PlugPlayPreview/0.1; +https://plugplay.test/preview)",
            JavaScriptEnabled = true,
        });

        var page = await context.NewPageAsync();

        // The URL was checked before we got here, but a redirect is a second URL that
        // nobody checked. This refuses every navigation that lands somewhere private, so
        // a public host cannot bounce the browser into the metadata endpoint.
        var resolved = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        await page.RouteAsync("**/*", async route =>
        {
            var request = route.Request;

            if (!request.IsNavigationRequest || request.Frame != page.MainFrame)
            {
                await route.ContinueAsync();
                return;
            }

            if (await IsPublicHostAsync(new Uri(request.Url).DnsSafeHost, resolved, ct))
            {
                await route.ContinueAsync();
            }
            else
            {
                log.LogWarning("Preview navigation refused: {Url} resolves somewhere private.", request.Url);
                await route.AbortAsync("blockedbyclient");
            }
        });

        var loaded = false;

        try
        {
            // DOMContentLoaded rather than NetworkIdle: an analytics beacon or a chat
            // widget polling forever would otherwise hold the capture open until it times
            // out. The settle below is what gives a client-rendered page time to paint.
            await page.GotoAsync(url.ToString(), new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = 15_000,
            });

            loaded = true;

            await page.WaitForTimeoutAsync(1_500);

            // The larger of the two, not the smaller. A page whose body is shorter than its
            // documentElement is ordinary, and taking the minimum there quietly clips the
            // capture back to one screen. MaxHeight below is what guards against a page
            // that scrolls forever.
            var height = await page.EvaluateAsync<int>(
                "() => Math.max(document.documentElement.scrollHeight, document.body?.scrollHeight ?? 0)");

            var clipped = Math.Clamp(height, ViewportHeight, MaxHeight);

            log.LogInformation("Captured {Url}: page {Height}px, taking {Clipped}px.", url, height, clipped);

            // FullPage as well as Clip. A clip region taller than the window is silently
            // cut back to the window without it, which looks like a working capture of a
            // site that happens to be exactly one screen tall.
            //
            // Stitching a tall page together takes far longer than loading it did, so this
            // gets its own generous timeout rather than the default. Animations are frozen
            // for the same reason: Playwright waits on them otherwise, and a hero section
            // that loops forever never settles.
            var png = await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Type = ScreenshotType.Png,
                FullPage = true,
                Clip = new Clip { X = 0, Y = 0, Width = ViewportWidth, Height = clipped },
                Animations = ScreenshotAnimations.Disabled,
                Caret = ScreenshotCaret.Hide,
                Timeout = 45_000,
            });

            return new CaptureResult(png, clipped, null);
        }
        catch (TimeoutException)
        {
            // Reached from either the navigation or the screenshot. Worth distinguishing,
            // because "it would not load" sends somebody looking at the wrong thing when
            // the page loaded in a second and it was the capture that ran long.
            var problem = loaded
                ? "That page loaded but was too slow to capture. Very long pages sometimes are."
                : "That page took too long to load. Try another one.";

            return CaptureResult.Failed(problem);
        }
        catch (PlaywrightException e)
        {
            log.LogInformation(e, "Preview capture of {Url} failed.", url);
            return CaptureResult.Failed("That page could not be loaded.");
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    private static async Task<bool> IsPublicHostAsync(
        string host,
        Dictionary<string, bool> cache,
        CancellationToken ct)
    {
        if (cache.TryGetValue(host, out var known))
        {
            return known;
        }

        bool ok;

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, ct);
            ok = addresses.Length > 0 && addresses.All(TargetUrl.IsPublic);
        }
        catch (SocketException)
        {
            ok = false;
        }

        cache[host] = ok;
        return ok;
    }

    private async Task<IBrowser> BrowserAsync(CancellationToken ct)
    {
        if (browser is not null)
        {
            return browser;
        }

        await gate.WaitAsync(ct);

        try
        {
            if (browser is null)
            {
                playwright = await Playwright.CreateAsync();
                browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
                {
                    Headless = true,
                });

                log.LogInformation("Preview browser started.");
            }

            return browser;
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (browser is not null)
        {
            await browser.DisposeAsync();
        }

        playwright?.Dispose();
        gate.Dispose();
    }
}
