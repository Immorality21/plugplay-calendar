using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlugPlay.Api.Features.Bookings;
using PlugPlay.Api.Features.Catalog;
using PlugPlay.Domain.Catalog;
using PlugPlay.Infrastructure.Persistence;
using PlugPlay.Infrastructure.Tenancy;

namespace PlugPlay.Api.Tests;

/// <summary>One business must never see another's data.</summary>
/// <remarks>
/// This is the property the whole product rests on, and the one with no help from the
/// database: there is no row level security and every tenant shares the same tables under
/// the same role. What separates them is a query filter applied in
/// <see cref="AppDbContext"/>, so these tests are the only thing standing between a
/// refactor and a cross-tenant leak.
/// <para>
/// Every assertion below is paired with a check that the other tenant's rows really are in
/// the table. An isolation test against an empty database passes for the wrong reason.
/// </para>
/// </remarks>
[Collection(nameof(BookingApiCollection))]
public class TenantIsolationTests(BookingApiFixture fixture)
{
    [Fact]
    public async Task Both_tenants_rows_share_one_table()
    {
        // The premise of every other test here. If this ever fails, the rest are vacuous.
        await using var scope = fixture.CreateDbScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var byTenant = await db.Set<Service>()
            .IgnoreQueryFilters()
            .GroupBy(s => s.TenantId)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToListAsync();

        Assert.Contains(byTenant, row => row.TenantId == BookingApiFixture.TenantId && row.Count > 0);
        Assert.Contains(byTenant, row => row.TenantId == BookingApiFixture.RivalTenantId && row.Count > 0);
    }

    [Fact]
    public async Task A_key_lists_only_its_own_tenants_services()
    {
        var mine = await fixture.CreateWidgetClient()
            .GetFromJsonAsync<ServiceListResponse>("/v1/public/services");

        var theirs = await fixture.CreateWidgetClient(key: fixture.RivalKeyValue)
            .GetFromJsonAsync<ServiceListResponse>("/v1/public/services");

        Assert.NotNull(mine);
        Assert.NotNull(theirs);

        Assert.DoesNotContain(mine.Services, s => s.Name == BookingApiFixture.RivalServiceName);
        Assert.DoesNotContain(mine.Services, s => s.Id == BookingApiFixture.RivalServiceId);

        // And the other way round, so the test cannot pass because the rival simply has
        // nothing of its own.
        Assert.Equal(BookingApiFixture.RivalServiceId, Assert.Single(theirs.Services).Id);
    }

    [Fact]
    public async Task A_key_cannot_read_availability_for_another_tenants_service()
    {
        // Guessing or leaking a service id must not be enough. The filter makes the id
        // invisible, so the handler reports it as missing.
        var response = await fixture.CreateWidgetClient().GetAsync(
            $"/v1/public/availability?serviceId={BookingApiFixture.RivalServiceId}" +
            "&from=2026-03-02&to=2026-03-02");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_key_cannot_book_another_tenants_service()
    {
        var response = await fixture.CreateWidgetClient().PostAsJsonAsync(
            "/v1/public/bookings",
            new CreateBookingRequest(
                BookingApiFixture.RivalServiceId,
                new DateTimeOffset(2026, 3, 2, 9, 0, 0, TimeSpan.Zero),
                "Opportunist",
                "opportunist@example.com"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        await using var scope = fixture.CreateDbScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.False(
            await db.Set<Domain.Scheduling.Booking>()
                .IgnoreQueryFilters()
                .AnyAsync(b => b.ServiceId == BookingApiFixture.RivalServiceId),
            "nothing should have been written against the other tenant's service");
    }

    [Fact]
    public async Task A_key_cannot_be_used_to_reach_another_tenant_by_resource_id()
    {
        // Same probe through the resource parameter, which is the other id a caller could
        // supply from outside.
        var response = await fixture.CreateWidgetClient().GetAsync(
            $"/v1/public/availability?serviceId={BookingApiFixture.ServiceId}" +
            $"&from=2026-03-02&to=2026-03-02&resourceId={BookingApiFixture.RivalResourceId}");

        // The service resolves, so this is a 200, but the other tenant's staff member is
        // filtered out and therefore offers nothing.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<Features.Availability.AvailabilityResponse>();
        Assert.NotNull(body);
        Assert.Empty(body.Slots);
    }

    [Fact]
    public async Task A_context_with_no_tenant_resolved_reads_nothing()
    {
        // The fail-closed property. A handler that forgets to establish a tenant compares
        // TenantId against NULL, which matches no row, so it returns an empty result
        // instead of every business's data.
        await using var scope = fixture.CreateDbScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Null(tenantContext.TenantId);
        Assert.Empty(await db.Set<Service>().ToListAsync());

        // Not because the table is empty.
        Assert.NotEmpty(await db.Set<Service>().IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task The_filter_follows_the_tenant_set_on_the_current_scope()
    {
        // The model is built once for the whole application, so it is worth proving that
        // the filter reads the tenant of the scope running the query and not whichever one
        // happened to be current when the model was first built.
        await using (var scope = fixture.CreateDbScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(BookingApiFixture.TenantId);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            Assert.All(await db.Set<Service>().ToListAsync(),
                s => Assert.Equal(BookingApiFixture.TenantId, s.TenantId));
        }

        await using (var scope = fixture.CreateDbScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(BookingApiFixture.RivalTenantId);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var only = Assert.Single(await db.Set<Service>().ToListAsync());
            Assert.Equal(BookingApiFixture.RivalServiceId, only.Id);
        }
    }
}
