using System.Threading.RateLimiting;
using PlugPlay.Api.Features.Availability;
using PlugPlay.Api.Features.Bookings;
using PlugPlay.Api.Features.Tenancy;
using PlugPlay.Infrastructure;

const string PublicCorsPolicy = "public-widget";
const string PublicRateLimitPolicy = "public-endpoints";

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException(
        "Connection string 'Postgres' not found. Run 'docker compose up -d' first.");

builder.Services.AddPlugPlayPersistence(connectionString);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<AvailabilityQuery>();

// The widget runs on customers' own websites, so every public call is cross-origin.
// Allowing any origin here is safe because these endpoints carry no cookies and no
// credentials: the browser's same-origin policy is not what protects them. Which sites
// may actually use a given key is enforced per request in WidgetKeyFilter, which can see
// the key and therefore the allow-list; a CORS policy is evaluated too early to know
// either.
builder.Services.AddCors(options => options.AddPolicy(PublicCorsPolicy, policy => policy
    .AllowAnyOrigin()
    .AllowAnyMethod()
    .WithHeaders("Content-Type", WidgetKeyFilter.HeaderName)));

// Anyone can read a publishable key off a customer's homepage, so the public endpoints
// are rate limited per key, falling back to the caller's address when no usable key was
// presented. Without this, a key found in page source is an open invitation to fill a
// salon's diary with junk.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy(PublicRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: http.Request.Headers[WidgetKeyFilter.HeaderName].ToString() is { Length: > 0 } key
            ? $"key:{key}"
            : $"ip:{http.Connection.RemoteIpAddress}",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 60,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseHttpsRedirection();
app.UseCors(PublicCorsPolicy);
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .WithName("HealthCheck");

// Called by the widget with a publishable key. The filter establishes the tenant; without
// it the query filters match nothing, so a handler cannot accidentally run untenanted.
var widget = app.MapGroup("/v1/public")
    .AddEndpointFilter<WidgetKeyFilter>()
    .RequireRateLimiting(PublicRateLimitPolicy)
    .WithTags("Public");

GetAvailability.Map(widget);
CreateBooking.Map(widget);

// Reached from the link in the customer's email, where there is no widget and no key. The
// manage token is the credential; see ManageBooking.
var manage = app.MapGroup("/v1/public")
    .RequireRateLimiting(PublicRateLimitPolicy)
    .WithTags("Manage booking");

ManageBooking.Map(manage);

app.Run();

/// <summary>Named so the integration tests can reach the generated entry point.</summary>
public partial class Program;
