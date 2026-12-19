using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlugPlay.Api.Features;
using PlugPlay.Api.Features.Availability;
using PlugPlay.Api.Features.Bookings;
using PlugPlay.Api.Features.Catalog;
using PlugPlay.Domain.Catalog;
using PlugPlay.Domain.Scheduling;
using PlugPlay.Infrastructure.Persistence;
using PlugPlay.Infrastructure.Tenancy;

namespace PlugPlay.Api.Tests;

[Collection(nameof(BookingApiCollection))]
public class BookingApiTests(BookingApiFixture fixture)
{
    private static readonly TimeZoneInfo Amsterdam =
        TimeZoneInfo.FindSystemTimeZoneById(BookingApiFixture.TimeZoneId);

    // Tests in a collection share one database, and several of them book. Each test
    // therefore works on its own open weekday, so one test's bookings cannot change what
    // another sees. Isolating by date is cheaper than resetting the database per test and
    // keeps every test readable on its own.
    private static readonly DateOnly ReadOnlyDay = new(2026, 3, 2);   // Monday
    private static readonly DateOnly CreateDay = new(2026, 3, 3);
    private static readonly DateOnly NeverOfferedDay = new(2026, 3, 4);
    private static readonly DateOnly FillBothDay = new(2026, 3, 5);
    private static readonly DateOnly RaceDay = new(2026, 3, 6);
    private static readonly DateOnly ManageDay = new(2026, 3, 9);
    private static readonly DateOnly FreeAgainDay = new(2026, 3, 10);
    private static readonly DateOnly CancelTwiceDay = new(2026, 3, 11);
    private static readonly DateOnly ValidationDay = new(2026, 3, 12);
    private static readonly DateOnly LocationDay = new(2026, 3, 13);

    private static DateTimeOffset LocalTime(DateOnly day, int hour, int minute = 0) =>
        Amsterdam.ToInstant(day, new TimeOnly(hour, minute));

    // ---- the key -------------------------------------------------------------------

    [Fact]
    public async Task Rejects_a_request_with_no_widget_key()
    {
        var response = await fixture.CreateClient()
            .GetAsync(AvailabilityUrl());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Rejects_a_key_that_does_not_exist()
    {
        var response = await fixture.CreateWidgetClient(key: PublishableKey.Create(live: false))
            .GetAsync(AvailabilityUrl());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Rejects_a_valid_key_presented_from_an_unregistered_origin()
    {
        // The case the allow-list exists for: a key lifted from the salon's page source
        // and embedded on somebody else's site.
        var response = await fixture.CreateWidgetClient(origin: "https://copycat.example")
            .GetAsync(AvailabilityUrl());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Accepts_a_request_with_no_origin_header_at_all()
    {
        // Not a browser, so there is no Origin to check. Documented behaviour, not an
        // oversight: the origin check constrains browsers, and rate limiting plus the
        // key's low privilege bound everything else.
        var response = await fixture.CreateWidgetClient(origin: null)
            .GetAsync(AvailabilityUrl());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- services --------------------------------------------------------------------

    [Fact]
    public async Task Lists_the_services_a_customer_can_book()
    {
        var body = await fixture.CreateWidgetClient()
            .GetFromJsonAsync<ServiceListResponse>("/v1/public/services");

        Assert.NotNull(body);
        var service = Assert.Single(body.Services);
        Assert.Equal(BookingApiFixture.ServiceId, service.Id);
        Assert.Equal("Cut and blow-dry", service.Name);
        Assert.Equal(30, service.DurationMinutes);
    }

    [Fact]
    public async Task Withholds_services_a_business_has_switched_off()
    {
        await using var scope = fixture.CreateDbScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var retired = new Service
        {
            TenantId = BookingApiFixture.TenantId,
            Name = "Perm",
            Duration = TimeSpan.FromMinutes(90),
            IsActive = false,
        };
        db.Add(retired);
        await db.SaveChangesAsync();

        try
        {
            var body = await fixture.CreateWidgetClient()
                .GetFromJsonAsync<ServiceListResponse>("/v1/public/services");

            Assert.DoesNotContain(body!.Services, s => s.Name == "Perm");
        }
        finally
        {
            db.Remove(retired);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Listing_services_needs_a_widget_key()
    {
        var response = await fixture.CreateClient().GetAsync("/v1/public/services");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- availability --------------------------------------------------------------

    [Fact]
    public async Task Lists_slots_across_the_whole_working_day()
    {
        var body = await GetAvailabilityAsync();

        // 09:00 to 17:00 for a 30-minute service at 15-minute spacing: the last slot that
        // still ends by close starts at 16:30.
        Assert.Equal(BookingApiFixture.TimeZoneId, body.TimeZone);
        Assert.Equal(31, body.Slots.Count);
        Assert.Equal(LocalTime(ReadOnlyDay, 9), body.Slots[0].Start);
        Assert.Equal(LocalTime(ReadOnlyDay, 16, 30), body.Slots[^1].Start);

        // Both members of staff are free, so every slot offers a choice.
        Assert.All(body.Slots, slot => Assert.Equal(2, slot.Resources.Count));
    }

    [Fact]
    public async Task Returns_slots_in_the_tenants_own_offset()
    {
        var body = await GetAvailabilityAsync();

        // Amsterdam is UTC+1 in early March, so 09:00 local is 08:00Z. Returning the local
        // offset is what lets the widget print "09:00" without converting.
        Assert.Equal(TimeSpan.FromHours(1), body.Slots[0].Start.Offset);
        Assert.Equal(9, body.Slots[0].Start.Hour);
    }

    [Fact]
    public async Task Rejects_a_range_longer_than_the_cap()
    {
        var response = await fixture.CreateWidgetClient().GetAsync(
            AvailabilityUrl(from: ReadOnlyDay, to: ReadOnlyDay.AddDays(AvailabilityQuery.MaxRangeDays)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Rejects_an_inverted_range()
    {
        var response = await fixture.CreateWidgetClient()
            .GetAsync(AvailabilityUrl(from: ReadOnlyDay, to: ReadOnlyDay.AddDays(-1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Returns_not_found_for_an_unknown_service()
    {
        var response = await fixture.CreateWidgetClient()
            .GetAsync(AvailabilityUrl(serviceId: Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- booking ---------------------------------------------------------------------

    [Fact]
    public async Task Creates_a_booking_and_removes_the_slot_from_availability()
    {
        var start = LocalTime(CreateDay, 11);
        var client = fixture.CreateWidgetClient();

        var created = await CreateAsync(client, start, BookingApiFixture.MariaId);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var booking = await created.Content.ReadFromJsonAsync<CreateBookingResponse>();
        Assert.NotNull(booking);
        Assert.Equal("Maria", booking.ResourceName);
        Assert.Equal(start, booking.Start);

        // Maria is now busy at 11:00, so that slot is Joran only.
        var body = await GetAvailabilityAsync(client, CreateDay);
        var slot = body.Slots.Single(s => s.Start == start);
        Assert.Equal("Joran", Assert.Single(slot.Resources).Name);
    }

    [Fact]
    public async Task Rejects_a_start_time_the_salon_never_offered()
    {
        // 03:00 is outside opening hours and was never in the slot list.
        var response = await CreateAsync(fixture.CreateWidgetClient(), LocalTime(NeverOfferedDay, 3));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Rejects_a_booking_with_an_invalid_email()
    {
        var response = await fixture.CreateWidgetClient().PostAsJsonAsync(
            "/v1/public/bookings",
            new CreateBookingRequest(
                BookingApiFixture.ServiceId, LocalTime(ValidationDay, 12), "Someone", "not-an-email"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Reports_the_offending_field_when_validation_fails()
    {
        // Confirms the 400 comes from the annotations on CreateBookingRequest rather than
        // from a hand-written check, by asserting the field name reaches the caller.
        var response = await fixture.CreateWidgetClient().PostAsJsonAsync(
            "/v1/public/bookings",
            new CreateBookingRequest(
                BookingApiFixture.ServiceId,
                LocalTime(ValidationDay, 12),
                new string('x', 500),
                "not-an-email"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Contains(nameof(CreateBookingRequest.CustomerEmail), problem.Errors.Keys);
        Assert.Contains(nameof(CreateBookingRequest.CustomerName), problem.Errors.Keys);
    }

    [Fact]
    public async Task Rejects_a_booking_with_no_start_time()
    {
        // Start is a value type, so an omitted one arrives as default and no attribute
        // catches it. It must still be a 400 and not a 409 about availability.
        var response = await fixture.CreateWidgetClient().PostAsJsonAsync(
            "/v1/public/bookings",
            new CreateBookingRequest(
                BookingApiFixture.ServiceId, default, "Someone", "someone@example.com"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Fills_both_members_of_staff_before_refusing_a_slot()
    {
        var start = LocalTime(FillBothDay, 14);
        var client = fixture.CreateWidgetClient();

        var first = await CreateAsync(client, start);
        var second = await CreateAsync(client, start);
        var third = await CreateAsync(client, start);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        // Two staff, two bookings, and nobody left to take a third.
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
    }

    // ---- the race ----------------------------------------------------------------------

    [Fact]
    public async Task Two_simultaneous_bookings_for_one_slot_leave_exactly_one_winner()
    {
        // The case no amount of checking before the insert can prevent, and the reason the
        // exclusion constraint exists. Both requests see the slot free and both commit.
        var start = LocalTime(RaceDay, 15, 30);
        var client = fixture.CreateWidgetClient();

        // Pinned to one member of staff, otherwise the second request legitimately takes
        // the other one and there is no contention to observe.
        var attempts = Enumerable.Range(0, 8)
            .Select(_ => CreateAsync(client, start, BookingApiFixture.MariaId))
            .ToArray();

        var responses = await Task.WhenAll(attempts);

        var created = responses.Count(r => r.StatusCode == HttpStatusCode.Created);
        var conflicted = responses.Count(r => r.StatusCode == HttpStatusCode.Conflict);

        Assert.Equal(1, created);
        Assert.Equal(responses.Length - 1, conflicted);

        // Nothing fell through to a 500: every loser got a clean 409.
        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);

        await using var scope = fixture.CreateDbScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var held = await db.Set<Booking>()
            .IgnoreQueryFilters()
            .CountAsync(b => b.ResourceId == BookingApiFixture.MariaId
                             && b.StartUtc == start
                             && Booking.BlockingStatuses.Contains(b.Status));

        Assert.Equal(1, held);
    }

    // ---- the manage link ------------------------------------------------------------

    [Fact]
    public async Task Customer_can_read_and_cancel_their_booking_without_a_key()
    {
        var start = LocalTime(ManageDay, 10, 30);
        var created = await CreateAsync(fixture.CreateWidgetClient(), start, BookingApiFixture.JoranId);
        var booking = await created.Content.ReadFromJsonAsync<CreateBookingResponse>();
        Assert.NotNull(booking);

        // A plain client: no widget key, which is what a link in an inbox looks like.
        var plain = fixture.CreateClient();
        var url = $"{PublicApi.ManagePrefix}/bookings/{booking.ManageToken}";

        var read = await plain.GetFromJsonAsync<ManageBookingResponse>(url);
        Assert.NotNull(read);
        Assert.Equal("Confirmed", read.Status);
        Assert.Equal("Joran", read.ResourceName);

        var cancelled = await plain.DeleteAsync(url);
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);

        var after = await plain.GetFromJsonAsync<ManageBookingResponse>(url);
        Assert.Equal("Cancelled", after!.Status);
    }

    [Fact]
    public async Task The_created_location_header_is_the_manage_link_and_it_works()
    {
        // Follows Location rather than rebuilding the URL from the constant, so the two
        // halves of the contract cannot drift apart: the header the API hands out has to
        // be a route the API actually serves, on the surface that needs no key.
        var created = await CreateAsync(fixture.CreateWidgetClient(), LocalTime(LocationDay, 15));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var location = created.Headers.Location;
        Assert.NotNull(location);
        Assert.StartsWith($"{PublicApi.ManagePrefix}/bookings/", location.OriginalString, StringComparison.Ordinal);

        var followed = await fixture.CreateClient().GetAsync(location);
        Assert.Equal(HttpStatusCode.OK, followed.StatusCode);
    }

    [Fact]
    public async Task Cancelling_frees_the_slot_for_someone_else()
    {
        var start = LocalTime(FreeAgainDay, 13);
        var client = fixture.CreateWidgetClient();

        var first = await CreateAsync(client, start, BookingApiFixture.MariaId);
        var booking = await first.Content.ReadFromJsonAsync<CreateBookingResponse>();

        await fixture.CreateClient().DeleteAsync($"{PublicApi.ManagePrefix}/bookings/{booking!.ManageToken}");

        // The row is still there with status Cancelled, and the constraint skips it, so
        // Maria can be booked at 13:00 again.
        var again = await CreateAsync(client, start, BookingApiFixture.MariaId);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task Cancelling_twice_is_not_an_error()
    {
        var created = await CreateAsync(fixture.CreateWidgetClient(), LocalTime(CancelTwiceDay, 9, 30));
        var booking = await created.Content.ReadFromJsonAsync<CreateBookingResponse>();
        var plain = fixture.CreateClient();
        var url = $"{PublicApi.ManagePrefix}/bookings/{booking!.ManageToken}";

        Assert.Equal(HttpStatusCode.OK, (await plain.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await plain.DeleteAsync(url)).StatusCode);
    }

    [Fact]
    public async Task An_unknown_manage_token_is_not_found()
    {
        var response = await fixture.CreateClient()
            .GetAsync($"{PublicApi.ManagePrefix}/bookings/{ManageToken.Create()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- helpers ----------------------------------------------------------------------

    private static string AvailabilityUrl(
        Guid? serviceId = null,
        DateOnly? from = null,
        DateOnly? to = null) =>
        $"/v1/public/availability?serviceId={serviceId ?? BookingApiFixture.ServiceId}" +
        $"&from={from ?? ReadOnlyDay:yyyy-MM-dd}&to={to ?? from ?? ReadOnlyDay:yyyy-MM-dd}";

    private async Task<AvailabilityResponse> GetAvailabilityAsync(HttpClient? client = null, DateOnly? day = null)
    {
        var body = await (client ?? fixture.CreateWidgetClient())
            .GetFromJsonAsync<AvailabilityResponse>(AvailabilityUrl(from: day));

        Assert.NotNull(body);
        return body;
    }

    private static Task<HttpResponseMessage> CreateAsync(
        HttpClient client,
        DateTimeOffset start,
        Guid? resourceId = null) =>
        client.PostAsJsonAsync(
            "/v1/public/bookings",
            new CreateBookingRequest(
                BookingApiFixture.ServiceId,
                start,
                "Test Customer",
                "customer@example.com",
                resourceId));
}

[CollectionDefinition(nameof(BookingApiCollection))]
public sealed class BookingApiCollection : ICollectionFixture<BookingApiFixture>;
