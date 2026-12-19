namespace PlugPlay.Api.Features.Health;

public static class HealthEndpoints
{
    /// <summary>Liveness only: it answers "is the process up", and deliberately does not
    /// touch the database. A probe that fails when Postgres blips takes the API out of
    /// rotation for something a restart cannot fix. Readiness, which should check
    /// dependencies, belongs with the rest of the observability work in phase 7.</summary>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
            .WithName("HealthCheck")
            .WithTags("Operations");

        return app;
    }
}
