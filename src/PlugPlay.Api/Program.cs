using System.Threading.RateLimiting;
using PlugPlay.Api;
using PlugPlay.Api.Features;
using PlugPlay.Api.Features.Availability;
using PlugPlay.Api.Features.Health;
using PlugPlay.Api.Features.Tenancy;
using PlugPlay.Infrastructure;
using PlugPlay.Infrastructure.Development;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

// Validates request types annotated with DataAnnotations and returns a 400 with the
// field errors, so handlers are left with the rules a validation attribute cannot
// express, such as whether a slot is actually free.
builder.Services.AddValidation();

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException(
        "Connection string 'Postgres' not found. Run 'docker compose up -d' first.");

builder.Services.AddPlugPlayPersistence(connectionString);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<AvailabilityQuery>();

// The widget runs on customers' own websites, so every public call is cross-origin.
// Allowing any origin is safe because these endpoints carry no cookies and no
// credentials: the browser's same-origin policy is not what protects them. Which sites
// may use a given key is enforced per request in WidgetKeyFilter, which can see the key
// and therefore its allow-list; a CORS policy is evaluated too early to know either.
builder.Services.AddCors(options => options.AddPolicy(ApiPolicies.PublicCors, policy => policy
    .AllowAnyOrigin()
    .AllowAnyMethod()
    .WithHeaders("Content-Type", WidgetKeyFilter.HeaderName)));

// Anyone can read a publishable key off a customer's homepage, so public endpoints are
// limited per key, falling back to the caller's address when no usable key was presented.
// Without this, a key found in page source is an open invitation to fill a salon's diary
// with junk.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy(ApiPolicies.PublicRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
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

// Seed and exit, rather than serving. Keeping this behind a command-line flag means there
// is no endpoint that writes demo data, which would be a liability even gated to
// Development.
if (args.Contains("--seed", StringComparer.Ordinal))
{
    if (!app.Environment.IsDevelopment())
    {
        Console.Error.WriteLine("Refusing to seed outside Development.");
        return 1;
    }

    var seeded = await DevelopmentSeeder.RunAsync(
        app.Services,
        fresh: args.Contains("--fresh", StringComparer.Ordinal),
        // Compose sets this so that the demo site can be handed the same key without
        // anyone reading it off this output first.
        key: app.Configuration["PlugPlay:SeedKey"]);

    Console.WriteLine($"Seeded '{DevelopmentSeeder.Slug}'. Publishable key: {seeded.Key}");

    // Printed in a fixed shape because the end-to-end tests read both of these off stdout
    // rather than reaching into the database for them.
    if (seeded.ClosedDate is { } closed)
    {
        Console.WriteLine($"Closed date: {closed:yyyy-MM-dd}");
    }

    if (seeded.ShortenedDate is { } shortened)
    {
        Console.WriteLine($"Shortened date: {shortened:yyyy-MM-dd}");
    }

    Console.WriteLine("Pass --fresh to delete the salon and seed it again.");
    return 0;
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseHttpsRedirection();
app.UseCors(ApiPolicies.PublicCors);
app.UseRateLimiter();

app.MapHealthEndpoints();
app.MapWidgetApi();
app.MapManageApi();

await app.RunAsync();

return 0;

/// <summary>Named so the integration tests can reach the generated entry point.</summary>
public partial class Program;
