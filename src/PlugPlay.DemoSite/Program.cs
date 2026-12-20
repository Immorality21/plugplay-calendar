using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.RateLimiting;

using PlugPlay.DemoSite.Preview;

var builder = WebApplication.CreateBuilder(args);

// Reseeding gives the salon a new publishable key, and this is where it goes. Not checked
// in, reloaded while the process runs, and read per request below, so a reseed does not
// also mean a restart. The end-to-end suite writes this file in its global setup.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

builder.Services.AddSingleton<SiteCapture>();
builder.Services.AddSingleton<PageTemplate>();

// Capturing a page costs a browser tab and a few seconds of someone else's bandwidth, on
// an endpoint with no sign-in in front of it. The limit is per address and deliberately
// low: this is a demonstration, not a screenshot service.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("capture", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

// Base64 of a header has no business carrying capitals for no reason, and the page reads
// these names directly.
var ThemeJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);

var app = builder.Build();

app.UseRateLimiter();

// The widget bundle and the stylesheets, and nothing else: the two HTML pages live in
// Pages/, outside the web root, so that this middleware cannot serve one of them raw with
// its placeholders still in it.
app.UseStaticFiles();

if (string.IsNullOrWhiteSpace(app.Configuration["PlugPlay:PublishableKey"]))
{
    app.Logger.LogWarning(
        "No PlugPlay:PublishableKey configured. Both pages will render and the widget on "
        + "them will not. Seed the API and put the key it prints in appsettings.Local.json.");
}

app.MapGet("/", (PageTemplate pages, IConfiguration config) => pages.Render("index.html", config));
app.MapGet("/preview", (PageTemplate pages, IConfiguration config) => pages.Render("preview.html", config));

/*
 * Returns a PNG of whatever is at ?url=, for the preview page to show the widget on top of.
 *
 * A GET returning an image rather than a POST returning a link: the page can then point an
 * <img> straight at it, and nothing has to store a file or clean one up afterwards.
 */
app.MapGet("/preview/capture", async (
    string? url,
    HttpContext http,
    SiteCapture capture,
    CancellationToken ct) =>
{
    var (ok, target, problem) = await TargetUrl.ValidateAsync(url, ct);

    if (!ok)
    {
        return Results.Problem(detail: problem, statusCode: StatusCodes.Status400BadRequest);
    }

    var result = await capture.CaptureAsync(target!, ct);

    if (result.Png is null)
    {
        return Results.Problem(detail: result.Problem, statusCode: StatusCodes.Status502BadGateway);
    }

    // The theme rides along on a header rather than turning the response into JSON with a
    // megabyte of base64 image inside it. The page is fetching this anyway to read the
    // problem details on failure, so it can read a header just as easily.
    if (result.Theme is { IsEmpty: false })
    {
        var json = JsonSerializer.Serialize(result.Theme, ThemeJson);
        http.Response.Headers["X-Preview-Theme"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    return Results.File(result.Png, "image/png");
})
.RequireRateLimiting("capture");

app.Run();

/// <summary>Serves one of the two HTML pages with the publishable key substituted in.</summary>
/// <remarks>
/// The alternative was the harness trick of building the script tag from JavaScript, which
/// works but means the demo site does not show what a salon actually pastes. A page whose
/// source is a literal script tag is the point of the demo, so the key is substituted
/// server-side and the file on disk carries a placeholder.
/// <para>
/// Read per request rather than cached. This is a demo site on a developer's machine, and
/// editing the HTML and pressing refresh should be all there is to it.
/// </para>
/// </remarks>
public sealed class PageTemplate(IWebHostEnvironment environment)
{
    public IResult Render(string fileName, IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var file = Path.Combine(environment.ContentRootPath, "Pages", fileName);

        if (!File.Exists(file))
        {
            return Results.NotFound();
        }

        var html = File.ReadAllText(file)
            .Replace("{{PLUGPLAY_KEY}}", config["PlugPlay:PublishableKey"] ?? "", StringComparison.Ordinal)
            .Replace("{{PLUGPLAY_API}}", config["PlugPlay:ApiBase"] ?? "http://localhost:5080", StringComparison.Ordinal);

        return Results.Content(html, "text/html; charset=utf-8");
    }
}
