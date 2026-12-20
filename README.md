# PlugPlay Calendar

Booking and reservation software for businesses that never needed appointments until they
suddenly did. The hairdresser who always took walk-ins, the garage that ran on phone
calls, the practice that now has to spread arrivals out.

One line on their existing website:

```html
<script src="https://cdn.plugplay.app/w.js" data-key="pk_live_…" async></script>
```

Bookings then appear in the Google or Outlook calendar they already use.

## Start here

Docker is the only thing you need installed. Nothing else: no .NET SDK, no Node.

```bash
docker compose -f docker-compose.yml -f docker-compose.demo.yml up -d --build
```

The first run takes a few minutes, mostly pulling the browser image the preview tool uses.
After that it is seconds. Then:

| | |
|---|---|
| <http://localhost:5090> | **Salon Maria.** A fictional hairdresser with the widget installed and themed. Book an appointment. |
| <http://localhost:5090/preview> | **Preview.** Put in any public URL and see the widget on that site, in that site's colours. |
| <http://localhost:8025> | Mailpit, which catches mail. Nothing sends any yet, so it stays empty. |

[`docs/WALKTHROUGH.md`](docs/WALKTHROUGH.md) is ten minutes through all of it in order,
including the parts worth poking at and the parts that are deliberately missing. The same
command with `down -v` in place of `up -d --build` removes everything, database included.

The API is on <http://localhost:5080>. It serves no page at `/`, which is a 404 rather
than a fault; `/health` and `/openapi/v1.json` are there.

## Status

Early development. [`docs/IMPLEMENTATION_PLAN.md`](docs/IMPLEMENTATION_PLAN.md) has the
decisions, the reasoning, and what is deliberately left out for now.

| Phase | Scope | State |
|---|---|---|
| 1 | Foundation: solution, build config, dev stack | Done |
| 2 | Data model, persistence, availability engine | Done |
| 3 | Booking API | Done |
| 4 | Embeddable widget | Done |
| 5 | Demo site, and the widget previewed on any public page | Done |
| 6 | Dashboard and onboarding | |
| 7 | Google / Microsoft / ICS sync | |
| 8 | Billing, observability, CI/CD | |

A booking taken from a plain HTML page was the first thing that counted as working, and
it does.

There is a one-page visual of this schedule at
<https://claude.ai/artifact/XYHfx5KwL629UwuPwmVi5t>. It carries no detail of its own and
exists to show where the work stands at a glance; its source is
[`docs/roadmap.html`](docs/roadmap.html) in this repository, so it changes in the same
commit as the table above.

## What is not built yet

Five phases of eight. The boundary is deliberate, and
[`docs/IMPLEMENTATION_PLAN.md`](docs/IMPLEMENTATION_PLAN.md) carries the reasoning for
each of these, along with the questions still open.

- **No dashboard.** No sign-up, no login, no diary, no settings screen. A salon's services,
  staff, opening hours and closures are seeded rows, not something anyone can edit through
  a UI. That is phase 6, and it was deliberately put after the demo: the dashboard is how
  an owner runs the business, and it demonstrates nothing until there is something to run.
- **No email.** Bookings are created `Confirmed` because nothing sends mail. The
  confirmation screen's manage link is the only handle a customer gets, and it answers
  JSON rather than a page.
- **No calendar sync.** The Google and Microsoft integration the pitch above describes is
  phase 7. Availability today comes from opening hours, bookings and time off in our own
  database.
- **No billing, no hosted booking page, no CI pipeline.** Phase 8.
- **No reschedule.** Cancel and rebook covers it. Whether moving a booking keeps its id
  and manage token is an open question that has to be answered before the endpoint is
  worth writing.
- **Nothing is deployed.** This runs on a laptop. There is no cloud environment, no
  domain, no CDN for the widget bundle.

Preview has limits of its own rather than missing pieces: it shows the demo salon's
services, because there are no accounts to show yours; the capture is desktop width; pages
are cut at 4000px; and the theme it reads off a site is a heuristic that will sometimes be
wrong, which is why the controls sit next to it.

## Reading rather than running

If you would rather look than install, these are the files where the decisions are.

| | |
|---|---|
| [`docs/IMPLEMENTATION_PLAN.md`](docs/IMPLEMENTATION_PLAN.md) | Every decision and why, what was cut, what is still open. Start here. |
| `src/PlugPlay.Domain/Scheduling/SlotCalculator.cs` | Availability: opening hours minus bookings minus time off, in 136 lines and no database. |
| `…/Migrations/20261219194111_BookingOverlapExclusionConstraint.cs` | Hand-written SQL. Double-booking is refused by Postgres, not by application code. |
| `src/PlugPlay.Infrastructure/Persistence/AppDbContext.cs` | Tenant isolation, applied by reflection to everything implementing `ITenantScoped`, failing closed. |
| `src/PlugPlay.Widget/src/element.ts` | The widget. One custom element, shadow DOM, no framework, 18 KB built. |
| `src/PlugPlay.DemoSite/Preview/TargetUrl.cs` | Refusing to fetch addresses that only resolve inside a network. |
| `src/PlugPlay.DemoSite/Preview/SiteTheme.cs` | Reading a stranger's design tokens out of their rendered page. |
| `tests/PlugPlay.Api.Tests/TenantIsolationTests.cs` | What stands between a refactor and one salon seeing another's diary. |

## Layout

```
src/
  PlugPlay.Domain/          entities and scheduling rules, no package references
  PlugPlay.Infrastructure/  EF Core, Identity storage, migrations
  PlugPlay.Api/             booking API
  PlugPlay.Widget/          the embeddable widget, TypeScript and Vite
  PlugPlay.DemoSite/        a salon site that installs it, and the preview tool
tests/
  PlugPlay.Domain.Tests/    availability and time-zone tests
  PlugPlay.Api.Tests/       endpoint tests
  PlugPlay.DemoSite.Tests/  the address checks preview relies on
  PlugPlay.Widget.E2E/      the widget driven in a browser, end to end
```

## Running it another way

In Visual Studio: set `docker-compose` as the startup project and press F5. It runs the
same two files and opens the salon site.

Plain `docker compose up -d` starts only Postgres and Mailpit, which is what the
development loop below expects. The application services live in the second file, so one
command gives you dependencies and two gives you the lot.

## Getting started

Needs the [.NET 11 SDK](https://dotnet.microsoft.com/download), pinned in `global.json`,
Docker, and Node 22 or later for the widget.

```bash
docker compose up -d                                     # Postgres :5432, Mailpit :8025
dotnet restore
dotnet tool restore                                      # the EF CLI, pinned in .config
dotnet dotnet-ef database update --project src/PlugPlay.Infrastructure
dotnet run --project src/PlugPlay.Api -- --seed          # one salon, prints its key
dotnet test
```

Then run the API and the widget together:

```bash
dotnet run --project src/PlugPlay.Api --urls http://localhost:5080
npm --prefix src/PlugPlay.Widget ci
npm --prefix src/PlugPlay.Widget run dev                 # harness on :5173
```

Open `http://localhost:5173/demo/?key=<the key the seeder printed>`. That page is a
harness for developing the widget against, not a salon site; the demo site is
`src/PlugPlay.DemoSite`, and `CLAUDE.md` has how to run it outside Docker.

### Windows, macOS or Linux

Nothing here is platform specific. Time zones are IANA ids such as
`Europe/Amsterdam`, which .NET resolves on every platform, so the Windows-only
`W. Europe Standard Time` style of id appears nowhere. Both container images
(`postgres:18-alpine`, `axllent/mailpit`) publish `linux/arm64`, so Apple Silicon pulls
native images and needs no emulation. The integration tests start their own Postgres
through Testcontainers and need only a running Docker daemon. Every image Compose uses
publishes `linux/arm64` too, the Playwright image that preview's headless browser comes
from included.

## Two things to know before reading the code

Double-booking is prevented by the database, not by application code. Two customers can
be shown the same slot and both press book, and no check before the insert closes that
gap. A Postgres GiST exclusion constraint refuses the overlap and the API turns the error
into "that slot has just gone". See
`src/PlugPlay.Infrastructure/Persistence/Migrations/20261219194111_BookingOverlapExclusionConstraint.cs`.

Tenant isolation fails closed. Query filters are applied to every `ITenantScoped` entity
by reflection, and with no tenant resolved they match nothing. A handler that forgets to
set a tenant returns an empty list rather than another business's diary.

The schema is eight application tables. The plan lists what was deliberately left out and
when it comes back.
