using System.Threading.RateLimiting;
using PlugPlay.Api;
using PlugPlay.Api.Features;
using PlugPlay.Api.Features.Availability;
using PlugPlay.Api.Features.Health;
using PlugPlay.Api.Features.Tenancy;
using PlugPlay.Infrastructure;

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

app.Run();

/// <summary>Named so the integration tests can reach the generated entry point.</summary>
public partial class Program;
