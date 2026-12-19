# PlugPlay Calendar — Implementation Plan

A plug-and-play booking widget for businesses that never needed appointments until they
suddenly did. A hairdresser with a walk-in policy should be able to paste one line of
HTML into their website and start taking bookings the same afternoon, with those bookings
appearing in the Google or Outlook calendar they already live in.

This document records the decisions taken up front, why each was taken, and the order the
work is being delivered in. Each phase is a separate pull request.

---

## 1. Product shape

Three surfaces, with different constraints:

| Surface | Who uses it | Constraint that decides the technology |
| --- | --- | --- |
| **Booking widget** | The business's own customers | Runs on someone else's website. Must be a small vanilla-JS bundle in a shadow DOM so neither stylesheet can break the other. |
| **Admin dashboard** | The business owner and staff | Free choice. Optimised for how fast one developer can build and change it. |
| **API** | Both of the above, plus calendar sync and webhooks | Must be callable from a browser on a third-party origin, so API-first rather than page-first. |

The widget constraint is the one that drives everything: because it cannot be Blazor
WebAssembly (a multi-megabyte download on a customer's homepage), the backend has to be
an API with its own HTTP contract rather than a server-rendered application.

## 2. Decisions

### 2.1 Admin dashboard: Blazor Server

One language across the dashboard and the backend, no second build pipeline, and
live calendar updates come free over the existing SignalR circuit. The cost is a
persistent connection per user — acceptable for a dashboard measured in dozens of
concurrent staff, not thousands of anonymous visitors.

The widget stays vanilla TypeScript regardless, so there is exactly one place where
JavaScript tooling is needed.

### 2.2 Database: PostgreSQL

The decisive feature is `EXCLUDE USING gist`. Preventing two customers from booking the
same slot is the one genuinely hard correctness problem in this product, and Postgres can
express the rule as a constraint on the data rather than as logic every future code path
has to remember:

```sql
EXCLUDE USING gist (
    "ResourceId" WITH =,
    "SeatIndex"  WITH =,
    tstzrange("BlockedStartUtc", "BlockedEndUtc", '[)') WITH &&
) WHERE ("Status" = ANY (ARRAY[0, 1, 4]))
```

SQL Server has no equivalent; the same guarantee would need serializable transactions or
application locks, written by hand and re-proven under load. Postgres is also cheaper to
host (Neon, Supabase, Railway, Azure Flexible Server all have usable free tiers).

### 2.3 Authentication: ASP.NET Core Identity

Self-hosted, no per-user cost as the tenant count grows, and complete control over the
sign-up flow — which matters because signing up *is* the product's first impression. The
.NET 11 template ships login, registration, email confirmation, 2FA and passkeys, so the
security surface that has to be written by hand is small.

The trade-off accepted: password reset, email deliverability and lockout policy are ours
to own. A managed IdP (Clerk, Auth0, Entra) remains the fallback if enterprise SSO is ever
demanded by a customer.

### 2.4 Architecture: modular monolith, vertical slices

One deployable, organised by feature rather than by technical layer. A change to how
availability is computed touches one folder, not four projects.

```
src/
  PlugPlay.Domain/          entities + scheduling algorithms, no dependencies at all
  PlugPlay.Infrastructure/  EF Core, Identity, calendar providers
  PlugPlay.Api/             Features/{Availability,Booking,CalendarSync,Tenancy}
  PlugPlay.Admin/           Blazor Server dashboard
  PlugPlay.Widget/          Vite + TypeScript web component
tests/
  PlugPlay.Domain.Tests/    pure unit tests, no database
  PlugPlay.Api.Tests/       endpoint tests against a real Postgres container
```

`PlugPlay.Domain` has no package references by deliberate choice. The availability rules
are the part most likely to be wrong and most expensive to debug in production, so they
must be testable without a database, a clock, or a web host.

Microservices were considered and rejected: the operational overhead is not justified
before the first paying customer, and the module boundaries here would allow a later
extraction if it were ever warranted.

### 2.5 Multi-tenancy: shared database, fail-closed row filters

Every tenant-scoped entity implements `ITenantScoped`, and `AppDbContext` attaches a
`TenantId` filter to all of them by reflection — so adding a table cannot forget it.

When no tenant has been resolved, the filter compares against `NULL` and matches nothing.
A handler that forgets to establish a tenant therefore returns an empty result rather than
another company's diary. Code that legitimately spans tenants (sign-up, sync jobs) has to
say so explicitly with `IgnoreQueryFilters()`.

Database-per-tenant was rejected: it makes migrations and the free tier painful. It stays
available for a single customer who contractually requires isolation.

### 2.6 Time is stored as instants, never as local time

Every persisted timestamp is UTC (`timestamptz`). Each tenant stores an IANA zone id such
as `Europe/Amsterdam`, and opening hours are wall-clock times interpreted in that zone.

Storing a fixed UTC offset per tenant instead of a zone id is the classic failure here: an
offset cannot represent "we open at 09:00" across a DST boundary. `TimeZoneExtensions`
handles the two awkward cases explicitly — wall-clock times that never happen (spring
forward) and those that happen twice (autumn) — and both are covered by tests.

### 2.7 Runtime: .NET 11

The current release, matching the EF Core 11 and Npgsql 11 packages. .NET 11 is an STS
release supported to May 2028; **migrating to .NET 12 (LTS, November 2027) is planned**
and is cheap on a codebase this young. The SDK is pinned in `global.json` and the EF tool
in `dotnet-tools.json` so builds are reproducible.

---

## 3. Delivery phases

Each phase is one pull request, reviewable on its own.

### Phase 1 — Foundation ✅
Solution scaffolding, build configuration (central package management, pinned SDK and
tooling), local development stack (`docker compose up -d` gives Postgres and a mail
catcher), and this plan.

### Phase 2 — Data model and persistence ✅
Domain entities, EF Core configuration with indexes and check constraints, fail-closed
tenant isolation, the availability engine with its unit tests, and the two migrations —
including the hand-written exclusion constraint.

**Deliberately deferred to keep the review focused:** nothing in this phase is wired to
HTTP yet.

### Phase 3 — Public booking API
- `GET /v1/public/availability` — slot list for a service over a date range.
- `POST /v1/public/bookings` — create, catching Postgres error `23P01` and translating it
  into a 409 "that slot has just gone".
- `GET`/`DELETE /v1/public/bookings/{manageToken}` — the customer's no-account
  cancel/reschedule link.
- Publishable-key middleware: resolve tenant, enforce per-key allowed origins, rate limit.
- Integration tests against a real Postgres container, including a concurrent
  double-booking test that asserts exactly one of two racing requests succeeds.

### Phase 4 — The embeddable widget
- Vite + TypeScript custom element in a shadow DOM, served from a CDN path.
- One-line install: `<script src="…/w.js" data-key="pk_live_…" async></script>`.
- Service picker → calendar → time picker → details form → confirmation.
- Budget: under 20 KB gzipped, no framework, no external fonts, WCAG 2.2 AA keyboard path.
- Theme via CSS custom properties so it inherits the host site's look.

### Phase 5 — Dashboard and onboarding
- Sign-up creates tenant, owner membership and a test publishable key in one transaction.
- Guided setup: business details → opening hours → services → copy the snippet.
- Day/week calendar, manual booking entry, booking detail and cancellation.
- Transactional email (confirmation, reminder, cancellation) via Postmark or SES.

### Phase 6 — Calendar integrations
- Google Calendar and Microsoft Graph OAuth, refresh tokens encrypted at rest.
- Import external events as busy time; export bookings as events.
- Incremental sync (`syncToken` / `deltaLink`) with push notification channels and a
  renewal job, falling back to polling.
- Authenticated read-only ICS feed as the universal fallback for every other client.

### Phase 7 — Productionisation
- Billing (Stripe), plan limits, hosted booking page at `/book/{slug}`.
- OpenTelemetry traces and metrics, structured logs, health checks.
- CI: build, test, migration check; deploy to a container host.
- Backup and restore rehearsal, GDPR data export and deletion.

---

## 4. Known open questions

These need a decision before the phase that depends on them:

1. **Reschedule semantics** (phase 3) — does moving a booking keep its id and manage
   token, or cancel and recreate? Affects what the customer's emailed link resolves to.
2. **Overbooking policy** (phase 3) — may a business deliberately accept a waitlist
   beyond capacity? The seat-index design supports it; the API currently would not.
3. **Widget versioning** (phase 4) — is `w.js` evergreen (instant fixes, risk of breaking
   a live site) or version-pinned per tenant (safe, but old versions live forever)?
4. **Sync conflict resolution** (phase 6) — if an owner drags a PlugPlay booking to a new
   time inside Google Calendar, does PlugPlay follow, or reject and restore it?
5. **Data residency** (phase 7) — EU-only hosting is likely required for the first
   customers; worth confirming before choosing a region and a mail provider.

---

## 5. Running it locally

```bash
docker compose up -d                                   # Postgres on 5432, Mailpit UI on 8025
dotnet dotnet-ef database update \
  --project src/PlugPlay.Infrastructure                # apply both migrations
dotnet test                                            # domain unit tests
dotnet run --project src/PlugPlay.Admin                # dashboard
dotnet run --project src/PlugPlay.Api                  # API
```

Requires the .NET 11 SDK (pinned in `global.json`) and Docker Desktop running.
